using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>
/// 后台小闹钟：定时播报（每隔 N 分钟往频道里发一条）+ 日志关键词告警。
/// 都不落盘额外状态，重启插件后重新计时，够用。
/// </summary>
public class Scheduler
{
    private readonly BotRuntime _rt;
    private readonly ServerHub _hub;
    private Timer? _timer;

    private readonly ConcurrentDictionary<int, long> _lastBroadcast = new();
    private static readonly ConcurrentDictionary<string, long> _lastAlert = new();

    public Scheduler(BotRuntime rt, ServerHub hub)
    {
        _rt = rt;
        _hub = hub;
    }

    public void Start()
    {
        _timer ??= new Timer(_ => Tick(), null, 15_000, 15_000);
        _rt.Log("info", "定时播报与告警已启动");
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void Tick()
    {
        try
        {
            var cfg = _rt.Settings.Current;
            var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            foreach (var srv in cfg.Servers)
            {
                var b = srv.Broadcast;
                if (b == null || !b.Enabled || b.Minutes < 1) continue;
                if (string.IsNullOrWhiteSpace(srv.NoticeChannel) && string.IsNullOrWhiteSpace(srv.KookChannel)) continue;
                if (string.IsNullOrWhiteSpace(b.Text)) continue;
                if (!_hub.IsRunning(srv.InstanceId)) continue;

                var last = _lastBroadcast.GetOrAdd(srv.InstanceId, now);
                if (now - last < b.Minutes * 60_000L) continue;
                _lastBroadcast[srv.InstanceId] = now;

                var players = _hub.OnlinePlayers(srv.InstanceId);
                var text = (b.Text ?? "")
                    .Replace("{服名}", _hub.NameOf(srv.InstanceId, srv.Name))
                    .Replace("{在线}", players.Count.ToString())
                    .Replace("{玩家}", players.Count == 0 ? "暂时没人" : string.Join("、", players.Take(8)))
                    .Replace("{时间}", DateTime.Now.ToString("HH:mm"));
                _ = _rt.NotifyAsync(srv, text);
                _rt.Log("info", $"定时播报已发出（{srv.Name}）");
            }
        }
        catch (Exception ex)
        {
            _rt.Log("warn", $"定时播报出错：{ex.Message}");
        }
    }

    /// <summary>日志命中关键词就播报（每台服每个关键词各自限流）</summary>
    public static void CheckAlert(BotRuntime rt, ServerSection cfg, string line)
    {
        try
        {
            var al = cfg.Alert;
            if (al == null || !al.Enabled) return;
            var kws = (al.Keywords ?? new List<string>())
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim())
                .ToList();
            if (kws.Count == 0) return;

            var hit = kws.FirstOrDefault(k => line.Contains(k, StringComparison.OrdinalIgnoreCase));
            if (hit == null) return;

            var key = cfg.InstanceId + "|" + hit.ToLowerInvariant();
            var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            if (_lastAlert.TryGetValue(key, out var at) && now - at < Math.Max(1, al.CooldownMinutes) * 60_000L) return;
            _lastAlert[key] = now;

            var body = Regex.Replace(line, @"\s+", " ").Trim();
            if (body.Length > 180) body = body[..180] + "…";
            _ = rt.NotifyAsync(cfg, $"⚠️ 日志命中「{hit}」\n{body}");
            rt.Log("warn", $"关键词告警「{hit}」（{cfg.Name}）");
        }
        catch { }
    }
}
