using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;

namespace MSLX.Plugin.KajiuliKook.Core;

public class LogLine
{
    public long Seq { get; set; }
    public string Clock { get; set; } = "";
    public string Level { get; set; } = "info";
    public string Message { get; set; } = "";
    public long Time { get; set; }
}

/// <summary>某台实例的运行态（不落盘）</summary>
public class ServerRuntime
{
    public int InstanceId { get; set; }
    public string Name { get; set; } = "";
    public bool Running { get; set; }
    public HashSet<string> Players { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int PlayerCount => Players.Count;
    public long LastSeen { get; set; }
    public long DownAt { get; set; }
    public bool CloseNotified { get; set; }
    public bool OfflineNotified { get; set; }
    public bool OnlineNotified { get; set; }
    public CancellationTokenSource? CloseTimer { get; set; }
    public CancellationTokenSource? OfflineTimer { get; set; }
    public string Version { get; set; } = "";
}

/// <summary>
/// 插件运行态的集合点：配置、绑定、订单、日志、KOOK 连接、各实例状态都从这里拿。
/// </summary>
public class BotRuntime
{
    private const int MaxLogLines = 600;

    public string DataDir { get; }
    public SettingsStore Settings { get; }
    public BindStore Bindings { get; }
    public OrderStore Orders { get; }
    public KookApi Api { get; }
    public KookGateway Gateway { get; private set; } = null!;

    public ConcurrentDictionary<int, ServerRuntime> Servers { get; } = new();
    public Stats Counters { get; } = new();

    private readonly List<LogLine> _logs = new();
    private readonly object _logLock = new();
    private long _logSeq;

    /// <summary>卡片发送失败后先降级，10 分钟后再试</summary>
    private long _cardBrokenAt;
    /// <summary>通知频道删不动消息（缺「管理消息」权限）时先歇一会</summary>
    private long _noticeDeleteBrokenAt;
    private const long CardRetryMs = 10 * 60 * 1000;

    public BotRuntime(string dataDir)
    {
        DataDir = dataDir;
        Directory.CreateDirectory(dataDir);
        Settings = new SettingsStore(dataDir);
        Bindings = new BindStore(dataDir);
        Orders = new OrderStore(dataDir);
        Api = new KookApi(() => Settings.Current.Kook.Token);
    }

    public class Stats
    {
        public int ClaimsOk;
        public int ClaimsFail;
        public int MsgsIn;
        public int Cmds;
        public long StartedAt = DateTimeOffset.Now.ToUnixTimeMilliseconds();
    }

    public void InitGateway(Func<Newtonsoft.Json.Linq.JObject, Task> onEvent)
    {
        Gateway = new KookGateway(Api, onEvent, (status, extra) =>
        {
            if (status == "online")
            {
                _ = RefreshSelfAsync();
            }
            if (status == "error") Log("warn", $"KOOK 连接异常：{extra}");
            if (status == "online") Log("info", "KOOK 已上线");
        });
    }

    public async Task RefreshSelfAsync()
    {
        try
        {
            var me = await Api.MeAsync();
            Gateway.SelfId = me["id"]?.Value<string>() ?? "";
            Gateway.SelfName = me["username"]?.Value<string>() ?? me["nickname"]?.Value<string>() ?? "";
            Log("info", $"KOOK 机器人身份：{Gateway.SelfName}（{Gateway.SelfId}）");
        }
        catch (Exception ex)
        {
            Log("warn", $"获取 KOOK 自身信息失败：{ex.Message}");
        }
    }

    // ---------- 日志 ----------

    public void Log(string level, string message)
    {
        var line = new LogLine
        {
            Seq = Interlocked.Increment(ref _logSeq),
            Clock = DateTime.Now.ToString("HH:mm:ss"),
            Level = level,
            Message = message,
            Time = DateTimeOffset.Now.ToUnixTimeMilliseconds()
        };
        lock (_logLock)
        {
            _logs.Add(line);
            if (_logs.Count > MaxLogLines) _logs.RemoveRange(0, _logs.Count - MaxLogLines);
        }
        switch (level)
        {
            case "error": SDK.MSLX.Logger.Error(message, null!); break;
            case "warn": SDK.MSLX.Logger.Warn(message); break;
            case "debug": SDK.MSLX.Logger.Debug(message); break;
            default: SDK.MSLX.Logger.Info(message); break;
        }
    }

    public List<LogLine> Tail(int count = 200, long afterSeq = 0)
    {
        lock (_logLock)
        {
            if (afterSeq > 0) return _logs.Where(l => l.Seq > afterSeq).ToList();
            return _logs.Skip(Math.Max(0, _logs.Count - count)).ToList();
        }
    }

    // ---------- 发送 ----------

    /// <summary>
    /// 统一发送：按面板选的「消息格式」走卡片 / 富文本 / 纯文字，
    /// 上一种发不出去就退下一种，别让播报和回复整条丢掉。
    /// </summary>
    public async Task SendAsync(bool isDm, string userId, string channelId, string text, string? theme = null, string? size = null, string? title = null)
    {
        var cfg = Settings.Current;
        var mode = cfg.Kook.MsgType;
        var plain = text ?? "";
        if (isDm) plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\(met\)[^()]*?\(met\)", "").Trim();

        var plans = new List<(int type, string body)>();
        if (mode == "card" && DateTimeOffset.Now.ToUnixTimeMilliseconds() - _cardBrokenAt > CardRetryMs)
        {
            var style = cfg.Kook.Card;
            plans.Add((10, KookCards.Build(plain,
                theme ?? style.Theme,
                size ?? style.Size,
                title ?? style.Title,
                style.Color)));
        }
        if (mode != "text") plans.Add((9, plain));
        plans.Add((1, KookCards.StripMd(plain)));

        Exception? last = null;
        foreach (var (type, body) in plans)
        {
            try
            {
                if (isDm) await Api.SendDmAsync(userId, body, type);
                else await Api.SendChannelAsync(channelId, body, type);
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                if (type == 10)
                {
                    _cardBrokenAt = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                    Log("warn", $"卡片发送失败（{ex.Message}），10 分钟内改用富文本，之后自动重试");
                }
                else
                {
                    Log("warn", $"{(isDm ? "私信" : "频道")}发送失败（type {type}：{ex.Message}）");
                }
            }
        }
        if (last != null) throw last;
    }

    /// <summary>播报：异常类走通知频道，其余走互通频道；每条前面带时间</summary>
    public async Task NotifyAsync(ServerSection srv, string text)
    {
        var ch = !string.IsNullOrEmpty(srv.NoticeChannel) ? srv.NoticeChannel : srv.KookChannel;
        if (string.IsNullOrEmpty(ch)) return;
        var brief = text.Replace("\n", " ");
        if (brief.Length > 40) brief = brief[..40];
        if (string.IsNullOrWhiteSpace(Settings.Current.Kook.Token))
        {
            Log("warn", $"播报「{srv.Name}」未发送（还没有 KOOK token）：{brief}");
            return;
        }
        var body = $"`{DateTime.Now:HH:mm:ss}` {text}";
        try
        {
            await SendAsync(false, "", ch, body);
        }
        catch (Exception ex)
        {
            Log("warn", $"播报「{srv.Name}」失败：{ex.Message}（{brief}）");
        }
    }

    public bool NoticeDeleteBroken
    {
        get => DateTimeOffset.Now.ToUnixTimeMilliseconds() - _noticeDeleteBrokenAt <= CardRetryMs;
        set { if (value) _noticeDeleteBrokenAt = DateTimeOffset.Now.ToUnixTimeMilliseconds(); }
    }

    public ServerRuntime RuntimeOf(int instanceId, string name = "")
    {
        return Servers.GetOrAdd(instanceId, id => new ServerRuntime { InstanceId = id, Name = name });
    }

    public void ResetCounters()
    {
        Counters.ClaimsOk = 0;
        Counters.ClaimsFail = 0;
        Counters.MsgsIn = 0;
        Counters.Cmds = 0;
    }
}
