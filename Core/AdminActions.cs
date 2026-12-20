using System.Text.RegularExpressions;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>
/// 面板里能点出来的「管理动作」：前端只传动作名和几个参数，真正的游戏命令在这里拼。
/// 参数全部经过白名单校验，不给面板留任意命令通道（要跑任意命令请在 KOOK 命令频道里发「执行」）。
/// </summary>
public static class AdminActions
{
    /// <summary>动作名 → 中文说明（顺手给面板做按钮用）</summary>
    public static readonly (string Key, string Label, string Group)[] Catalog =
    {
        ("kick", "踢出玩家", "在线管理"),
        ("ban", "封禁玩家", "在线管理"),
        ("pardon", "解除封禁", "在线管理"),
        ("op", "设为管理员", "权限"),
        ("deop", "取消管理员", "权限"),
        ("whitelist_add", "加入白名单", "白名单"),
        ("whitelist_remove", "移出白名单", "白名单"),
        ("whitelist_list", "查看白名单", "白名单"),
        ("whitelist_reload", "重载白名单", "白名单"),
        ("whitelist_on", "开启白名单", "白名单"),
        ("whitelist_off", "关闭白名单", "白名单"),
        ("gamemode", "切换游戏模式", "玩家操作"),
        ("give", "给予物品", "玩家操作"),
        ("tp", "传送玩家", "玩家操作"),
        ("time", "设置时间", "世界"),
        ("weather", "设置天气", "世界"),
        ("save", "保存世界", "维护"),
        ("say", "游戏内公告", "维护"),
        ("tps", "查看 TPS", "维护"),
        ("list", "在线玩家列表", "维护")
    };

    private static readonly Regex PlayerRx = new("^[A-Za-z0-9_]{1,16}$", RegexOptions.Compiled);
    private static readonly Regex ItemRx = new("^[a-z0-9_:.]{1,64}$", RegexOptions.Compiled);
    private static readonly Regex NumberRx = new("^-?[0-9]{1,10}$", RegexOptions.Compiled);
    private static readonly Regex ModeRx = new("^(survival|creative|adventure|spectator|0|1|2|3)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TimeRx = new("^(day|noon|night|midnight|[0-9]{1,5}|[0-9]{1,5}(t|s|d))$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WeatherRx = new("^(clear|rain|thunder)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool Exists(string action) => Catalog.Any(x => x.Key == action);

    private static string Player(string? s, string label = "玩家名")
    {
        s = (s ?? "").Trim();
        if (!PlayerRx.IsMatch(s)) throw new ArgumentException($"{label}只能是 1-16 位字母、数字或下划线");
        return s;
    }

    /// <summary>自由文本：去掉换行、压长度，避免把多行内容塞进控制台</summary>
    private static string Text(string? s, string label, int max)
    {
        s = Regex.Replace(s ?? "", @"[\r\n\t]+", " ").Trim();
        if (s.Length == 0) throw new ArgumentException($"{label}不能为空");
        return s.Length > max ? s[..max] : s;
    }

    /// <summary>把动作翻成一条原版命令</summary>
    public static string Build(string action, string? a, string? b, string? c)
    {
        switch (action)
        {
            case "kick":
                return string.IsNullOrWhiteSpace(b) ? $"kick {Player(a)}" : $"kick {Player(a)} {Text(b, "理由", 80)}";
            case "ban":
                return string.IsNullOrWhiteSpace(b) ? $"ban {Player(a)}" : $"ban {Player(a)} {Text(b, "理由", 80)}";
            case "pardon":
                return $"pardon {Player(a)}";
            case "op":
                return $"op {Player(a)}";
            case "deop":
                return $"deop {Player(a)}";
            case "whitelist_add":
                return $"whitelist add {Player(a)}";
            case "whitelist_remove":
                return $"whitelist remove {Player(a)}";
            case "whitelist_list":
                return "whitelist list";
            case "whitelist_reload":
                return "whitelist reload";
            case "whitelist_on":
                return "whitelist on";
            case "whitelist_off":
                return "whitelist off";
            case "gamemode":
            {
                var mode = (b ?? "").Trim();
                if (!ModeRx.IsMatch(mode)) throw new ArgumentException("游戏模式只能是 survival / creative / adventure / spectator");
                return $"gamemode {mode} {Player(a)}";
            }
            case "give":
            {
                var item = (b ?? "").Trim();
                if (!ItemRx.IsMatch(item)) throw new ArgumentException("物品 ID 形如 minecraft:diamond_sword");
                var n = (c ?? "").Trim();
                if (n.Length > 0 && !NumberRx.IsMatch(n)) throw new ArgumentException("数量得是数字");
                return n.Length > 0 ? $"give {Player(a)} {item} {n}" : $"give {Player(a)} {item}";
            }
            case "tp":
            {
                var target = (b ?? "").Trim();
                if (target.Length == 0) throw new ArgumentException("目标不能为空");
                // 目标可以是玩家名，也可以是 x y z
                if (PlayerRx.IsMatch(target)) return $"tp {Player(a)} {target}";
                var parts = target.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 3 || parts.Any(p => !NumberRx.IsMatch(p.Replace(".", "")) && !NumberRx.IsMatch(p)))
                    throw new ArgumentException("目标要么是玩家名，要么是三个坐标");
                return $"tp {Player(a)} {string.Join(' ', parts)}";
            }
            case "time":
            {
                var v = (a ?? "").Trim();
                if (!TimeRx.IsMatch(v)) throw new ArgumentException("时间可以填 day / noon / night / midnight 或数字");
                return $"time set {v}";
            }
            case "weather":
            {
                var v = (a ?? "").Trim();
                if (!WeatherRx.IsMatch(v)) throw new ArgumentException("天气只能是 clear / rain / thunder");
                return $"weather {v}";
            }
            case "save":
                return "save-all";
            case "say":
                return $"say {Text(a, "公告内容", 200)}";
            case "tps":
                return "forge tps";
            case "list":
                return "list";
            default:
                throw new ArgumentException($"不认识的动作：{action}");
        }
    }

    /// <summary>这些命令的回显慢一些（要查 Mojang 或者翻日志）</summary>
    public static int WaitMs(string action) => action switch
    {
        "whitelist_add" or "whitelist_remove" or "whitelist_list" or "pardon" => 6000,
        "tps" => 3000,
        _ => 2500
    };
}
