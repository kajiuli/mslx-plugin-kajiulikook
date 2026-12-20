using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>COOK 卡片外观</summary>
public class CardStyle
{
    public string Theme { get; set; } = "primary";
    public string Size { get; set; } = "sm";
    public string Title { get; set; } = "";
    public string Color { get; set; } = "";
}

/// <summary>面板里配的自定义命令：名字 → 游戏命令</summary>
public class CustomCommand
{
    public string Name { get; set; } = "";
    public string Cmd { get; set; } = "";
}

/// <summary>某台 MSLX 实例的接法</summary>
public class ServerSection
{
    /// <summary>MSLX 实例 ID</summary>
    public int InstanceId { get; set; }
    /// <summary>在 KOOK 里显示的名字，留空就用实例名</summary>
    public string Name { get; set; } = "";
    /// <summary>互通频道：游戏聊天转发到这里，这里说话也转进游戏</summary>
    public string KookChannel { get; set; } = "";
    /// <summary>通知频道：开服停服、异常、绑定提示</summary>
    public string NoticeChannel { get; set; } = "";
    /// <summary>命令频道：不带前缀直接发命令</summary>
    public string CmdChannel { get; set; } = "";
    /// <summary>同步码：玩家在频道里发「同步码」能查到</summary>
    public string SyncCode { get; set; } = "";
    public bool ChatBridge { get; set; } = true;
    public bool AllowCmd { get; set; } = true;
    public int OfflineMinutes { get; set; } = 10;
    public int RestartWindow { get; set; } = 300;
    public ServerEvents Events { get; set; } = new();
}

public class ServerEvents
{
    public bool Open { get; set; }
    public bool Close { get; set; }
    public bool Restart { get; set; }
    public bool Offline { get; set; }
    public bool Recover { get; set; }
    public bool Join { get; set; }
    public bool Quit { get; set; }
    public bool Death { get; set; }
    public bool Count { get; set; }
}

public class KookSection
{
    public string Token { get; set; } = "";
    public string GuildId { get; set; } = "";
    public List<string> OwnerIds { get; set; } = new();
    /// <summary>card | md | text</summary>
    public string MsgType { get; set; } = "card";
    public CardStyle Card { get; set; } = new();
    public List<CustomCommand> CustomCommands { get; set; } = new();
    public bool CustomOwnerOnly { get; set; } = true;
    public Dictionary<string, string> Roles { get; set; } = new();
    public Dictionary<string, string> PlanNames { get; set; } = new();
    public AuthSection Auth { get; set; } = new();
}

/// <summary>爱发电验证走的是你自己的 pcl 站点</summary>
public class PclSection
{
    public string BaseUrl { get; set; } = "";
    public string BotSecret { get; set; } = "";
}

/// <summary>通行证（外置登录）查询，绑定前确认这名字注册过</summary>
public class AuthSection
{
    public string ApiRoot { get; set; } = "";
    public string RegisterUrl { get; set; } = "";
}

public class BotConfig
{
    public KookSection Kook { get; set; } = new();
    public PclSection Pcl { get; set; } = new();
    public List<ServerSection> Servers { get; set; } = new();

    public ServerSection? FindServer(int instanceId) => Servers.FirstOrDefault(s => s.InstanceId == instanceId);

    public ServerSection? ServerOfChannel(string channelId)
    {
        if (string.IsNullOrWhiteSpace(channelId)) return null;
        return Servers.FirstOrDefault(s => !string.IsNullOrEmpty(s.CmdChannel) && s.CmdChannel == channelId)
            ?? Servers.FirstOrDefault(s => !string.IsNullOrEmpty(s.KookChannel) && s.KookChannel == channelId)
            ?? Servers.FirstOrDefault(s => !string.IsNullOrEmpty(s.NoticeChannel) && s.NoticeChannel == channelId);
    }
}

/// <summary>配置落盘：插件数据目录下的 config.json，字段名跟旧面板一致，旧配置能直接搬过来</summary>
public class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private readonly string _path;
    private readonly object _lock = new();
    private BotConfig _cfg = new();

    public SettingsStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "config.json");
        Load();
    }

    public string FilePath => _path;

    public BotConfig Current
    {
        get { lock (_lock) return _cfg; }
    }

    public void Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(_path))
                {
                    var text = File.ReadAllText(_path);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        _cfg = JsonSerializer.Deserialize<BotConfig>(text, Json) ?? new BotConfig();
                    }
                }
            }
            catch (Exception ex)
            {
                SDK.MSLX.Logger.Warn($"读取插件配置失败，先用默认值：{ex.Message}");
                _cfg = new BotConfig();
            }
            Normalize(_cfg);
        }
    }

    public void Save(BotConfig cfg)
    {
        lock (_lock)
        {
            Normalize(cfg);
            _cfg = cfg;
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, Json));
            if (File.Exists(_path)) File.Delete(_path);
            File.Move(tmp, _path);
        }
    }

    public void Save() => Save(Current);

    private static void Normalize(BotConfig cfg)
    {
        cfg.Kook ??= new KookSection();
        cfg.Kook.Card ??= new CardStyle();
        cfg.Kook.OwnerIds ??= new List<string>();
        cfg.Kook.CustomCommands ??= new List<CustomCommand>();
        cfg.Kook.Roles ??= new Dictionary<string, string>();
        cfg.Kook.PlanNames ??= new Dictionary<string, string>();
        cfg.Kook.Auth ??= new AuthSection();
        cfg.Pcl ??= new PclSection();
        cfg.Servers ??= new List<ServerSection>();
        cfg.Kook.OwnerIds = cfg.Kook.OwnerIds.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct().ToList();
        foreach (var s in cfg.Servers)
        {
            s.Events ??= new ServerEvents();
            s.SyncCode ??= "";
            s.Name ??= "";
            s.KookChannel ??= "";
            s.NoticeChannel ??= "";
            s.CmdChannel ??= "";
            if (s.OfflineMinutes <= 0) s.OfflineMinutes = 10;
            if (s.RestartWindow <= 0) s.RestartWindow = 300;
        }
        // 同一个实例只留一条，同一个频道不给两台服抢
        var seen = new HashSet<int>();
        cfg.Servers = cfg.Servers.Where(s => seen.Add(s.InstanceId)).ToList();
        if (cfg.Kook.MsgType is not ("card" or "md" or "text")) cfg.Kook.MsgType = "card";
    }
}
