using System.Text.Json;
using System.Text.Json.Nodes;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>
/// KOOK 卡片消息（type=10）构造：一条回复 = 一张卡片。
/// 注意卡片自身的 type 必须是字符串 "card"；消息类型 10 是发送时的 type 参数，不能写进 content。
/// </summary>
public static class KookCards
{
    private static readonly HashSet<string> Themes = new() { "primary", "success", "danger", "warning", "info", "secondary", "none" };
    private static readonly HashSet<string> Sizes = new() { "sm", "lg" };

    /// <summary>KOOK 的 theme 渲染出来跟面板预览的颜色不一致，所以同时给 color 兜住视觉</summary>
    public static readonly Dictionary<string, string> ThemeHex = new()
    {
        ["primary"] = "#4a6cf7",
        ["success"] = "#3aa76d",
        ["danger"] = "#e05555",
        ["warning"] = "#e0a03a",
        ["info"] = "#30a6c8",
        ["secondary"] = "#8a93a6",
        ["none"] = ""
    };

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const int MaxSections = 12;

    public static string Build(string text, string theme = "primary", string size = "sm", string title = "", string color = "")
    {
        theme = Themes.Contains(theme) ? theme : "primary";
        size = Sizes.Contains(size) ? size : "sm";
        title = (title ?? "").Trim();
        var raw = text ?? "";

        var modules = new JsonArray();
        if (!string.IsNullOrEmpty(title))
        {
            modules.Add(new JsonObject
            {
                ["type"] = "header",
                ["text"] = new JsonObject { ["type"] = "plain-text", ["content"] = title }
            });
        }

        var lines = raw.Replace("\r\n", "\n").Split('\n');
        if (lines.Length > MaxSections) lines = new[] { raw };

        var buf = new List<string>();
        void Flush()
        {
            var content = string.Join("\n", buf).Trim('\n');
            buf.Clear();
            if (content.Length == 0) return;
            modules.Add(new JsonObject
            {
                ["type"] = "section",
                ["text"] = new JsonObject { ["type"] = "kmarkdown", ["content"] = content }
            });
        }

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                Flush();
                if (modules.Count > 0 && modules[^1]?["type"]?.GetValue<string>() != "divider")
                {
                    modules.Add(new JsonObject { ["type"] = "divider" });
                }
                continue;
            }
            buf.Add(line);
        }
        Flush();

        if (modules.Count == 0)
        {
            modules.Add(new JsonObject
            {
                ["type"] = "section",
                ["text"] = new JsonObject { ["type"] = "kmarkdown", ["content"] = raw.Length == 0 ? " " : raw }
            });
        }

        var card = new JsonObject
        {
            ["type"] = "card",
            ["theme"] = theme,
            ["size"] = size,
            ["modules"] = modules
        };

        var c = (color ?? "").Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$"))
        {
            c = theme == "none" ? "" : ThemeHex.GetValueOrDefault(theme, ThemeHex["primary"]);
        }
        if (c.Length > 0) card["color"] = c;

        var arr = new JsonArray { card };
        return arr.ToJsonString(Json);
    }

    /// <summary>纯文字模式下把 KMarkdown 标记去掉，免得满屏 ** 和反引号</summary>
    public static string StripMd(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\(met\)([^)]*?)\(met\)", "@$1");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\*\*(.+?)\*\*", "$1");
        s = System.Text.RegularExpressions.Regex.Replace(s, "`([^`]*)`", "$1");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"^#{1,6}\s*", "", System.Text.RegularExpressions.RegexOptions.Multiline);
        return s;
    }
}
