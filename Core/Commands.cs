using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>一条消息的上下文：在哪问就在哪答，通知类提示统一走通知频道</summary>
public class MsgContext
{
    public bool IsDm { get; set; }
    public string UserId { get; set; } = "";
    public string ChannelId { get; set; } = "";
    public string KookName { get; set; } = "";
    public string NoticeChannel { get; set; } = "";
    public string MsgId { get; set; } = "";
}

public static class CmdText
{
    public static string Help => string.Join("\n", new[]
    {
        "**机器人命令（中文）**",
        "状态 — 所有服务器在线情况",
        "玩家 <服名> — 这台服当前在线玩家",
        "绑定 <玩家名> — 把 KOOK 账号绑到游戏名",
        "解绑 — 解除绑定",
        "我是谁 — 看自己的 KOOK ID 和绑定",
        "同步码 — 看这台服的同步码（在对应频道里发）",
        "认证 <订单号> — 和直接发订单号一样，开通赞赏档位（一个订单号只能用一次）",
        "帮助 — 再看一遍这个列表",
        "**—— 仅服主 ——**",
        "说话 <服名> <内容> — 往游戏里说话",
        "执行 <服名> <原版命令> — 跨服执行命令",
        "停服 <服名> / 重启 <服名> / 开服 <服名>",
        "消息 — 看/切换机器人回复样式（文字 / 卡片）",
        "**在哪问在哪答**",
        "群里发就在群里回，私信发就私信回。私信里不用加前缀。",
        "**游戏命令**",
        "在服务器的命令频道里直接发 `/say`、`/time set day` 这类英文命令，就作用那台服。",
        "**批量**",
        "命令末尾加 `x数量` 就连着执行，例如 `/summon zombie ~ ~ ~ x5` 一次叫 5 只。"
    });

    public const string NoServer = "现在还没有接入任何服务器，去插件里把实例和频道配上。";
    public static string NotFound(string kw) => $"没找到叫「{kw}」的服务器，发「状态」看有哪些。";
    public static string NotOnline(string name) => $"**{name}** 现在没连上，先「开服」一下。";
    public const string NotOwner = "这个命令只有服主能用。";
    public static string Bound(string mc) => $"已绑定：你的 KOOK 账号 ↔ **{mc}**";
    public static string BoundOffline(string mc) => $"已绑定 **{mc}**（这个玩家现在不在线，等你进服就生效）";
    public static string AlreadyBound(string mc) => $"你之前绑的是 **{mc}**，已改成新的。";
    public static string BindUsed(string mc, string who) => $"**{mc}** 已经绑在 {who} 的 KOOK 账号上了。一个游戏角色只能绑一个 KOOK，想换人得先让 {who} 解绑。";
    public static string NeedRegister(string mc, string url) =>
        $"**{mc}** 还没在通行证注册，这样进不了服，也绑不上。\n先去注册（注册时游戏 ID 就填这个名字）：{(string.IsNullOrWhiteSpace(url) ? "去服务器面板问服主要注册地址" : url)}";
    public static string Switched(string oldMc, string newMc) => $"你原来绑的是 **{oldMc}**，现在改成 **{newMc}**。";
    public const string NoArg = "要带名字，例如「绑定 Steve」。";
    public const string NoBinding = "你还没绑定，发「绑定 <你的游戏名>」。";
    public static string Unbound(string mc) => $"已解除和 **{mc}** 的绑定。";
    public static string Whoami(string id, string mc) => $"你的 KOOK ID：`{id}`\n绑定玩家：{(string.IsNullOrEmpty(mc) ? "还没绑定" : "**" + mc + "**")}";
    public const string StatusTitle = "**服务器状态**";
    public const string Empty = "（空）";
    public static string CmdSent(string name, string cmd) => $"已在 **{name}** 执行：`/{cmd}`";
    public static string CmdSentTimes(string name, string cmd, int n) => $"已在 **{name}** 连续执行 {n} 次：`/{cmd}`";
    public static string SaySent(string name) => $"已发到 **{name}** 的聊天栏。";
    public static string StopSent(string name) => $"正在关闭 **{name}**，稍等几秒。";
    public static string RestartSent(string name) => $"正在重启 **{name}**，起来后会自动重连。";
    public static string StartSent(string name) => $"正在启动 **{name}**…";
    public const string MslxMissing = "这台服没配上 MSLX 实例，开不了。";
    public static string MslxFail(string msg) => $"MSLX 返回失败：{msg}";
    public static string MsgTypeNow(string t) => $"当前机器人用{(t == "text" ? "纯文字" : "卡片（富文本）")}消息回复。";
    public const string MsgTypeUsage = "改格式发「消息 文字」或「消息 卡片」。";
    public static string MsgTypeSet(string t) => $"好，之后都改用{(t == "text" ? "纯文字" : "卡片（富文本）")}消息。";
    public const string AlreadyOnline = "已经在线了。";
}

public class Commands
{
    private readonly BotRuntime _rt;
    private readonly ServerHub _hub;
    private readonly Func<MsgContext, string, Task> _reply;
    private readonly Func<MsgContext, string, Task> _replyNotice;

    private static readonly Regex Prefix = new(@"^[/!！／]\s*", RegexOptions.Compiled);

    public static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "help", "帮助", "?",
        "status", "状态",
        "msgtype", "消息", "格式",
        "list", "玩家",
        "bind", "绑定",
        "unbind", "解绑",
        "whoami", "我是谁",
        "say", "说话",
        "cmd", "命令", "执行",
        "stop", "停服", "关服",
        "restart", "重启",
        "start", "开服"
    };

    public static readonly HashSet<string> McCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "advancement","attribute","ban","ban-ip","banlist","bossbar","clear","clone","damage","data",
        "datapack","debug","defaultgamemode","deop","difficulty","effect","enchant","execute","experience",
        "fill","fillbiome","forceload","function","gamemode","gamerule","give","help","item","jfr","kick",
        "kill","list","locate","loot","me","msg","op","pardon","particle","playsound","publish","random",
        "recipe","reload","return","ride","save-all","save-off","save-on","say","schedule","scoreboard",
        "seed","setblock","setidletimeout","setworldspawn","spawnpoint","spectate","spreadplayers","stop",
        "stopsound","summon","tag","team","teammsg","teleport","tell","tellraw","tick","time","title","tm",
        "tp","transfer","trigger","version","weather","whitelist","worldborder","xp","listbans"
    };

    public Commands(BotRuntime rt, ServerHub hub, Func<MsgContext, string, Task> reply, Func<MsgContext, string, Task> replyNotice)
    {
        _rt = rt;
        _hub = hub;
        _reply = reply;
        _replyNotice = replyNotice;
    }

    public static bool IsCommand(string text) => Prefix.IsMatch(text.Trim());

    public static bool LooksLikeCommand(string text)
    {
        var head = text.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return Names.Contains(head);
    }

    public static bool IsKnown(string head) => Names.Contains(head);
    public static bool IsMcCommand(string head) => McCommands.Contains(head);

    public bool IsOwner(string userId)
    {
        var list = _rt.Settings.Current.Kook.OwnerIds;
        if (list.Count == 0) return true; // 面板里还没填主人 ID 时不锁
        return list.Contains(userId);
    }

    private List<ServerSection> Servers => _rt.Settings.Current.Servers;

    private (ServerSection? srv, string error, string kw) FindServer(string arg)
    {
        var list = Servers;
        if (list.Count == 0) return (null, "empty", "");
        var kw = (arg ?? "").Trim();
        if (kw.Length == 0)
        {
            if (list.Count == 1) return (list[0], "", "");
            return (null, "needArg", "");
        }
        var low = kw.ToLowerInvariant();
        var exact = list.FirstOrDefault(s => NameOf(s).ToLowerInvariant() == low || s.InstanceId.ToString() == low);
        if (exact != null) return (exact, "", kw);
        var prefix = list.FirstOrDefault(s =>
            s.InstanceId.ToString().StartsWith(low) ||
            NameOf(s).ToLowerInvariant().Contains(low));
        if (prefix != null) return (prefix, "", kw);
        return (null, "notFound", kw);
    }

    public string NameOf(ServerSection s) =>
        string.IsNullOrWhiteSpace(s.Name) ? _hub.NameOf(s.InstanceId) : s.Name;

    /// <summary>服名可能带空格，先按已知名字整段匹配，退化成按空格切</summary>
    private (ServerSection? srv, string rest, string kw) SplitServerAndRest(string argLine)
    {
        var line = (argLine ?? "").Trim();
        foreach (var s in Servers.OrderByDescending(x => NameOf(x).Length))
        {
            var name = NameOf(s);
            if (name.Length == 0) continue;
            if (line.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[name.Length..];
                if (rest.Length == 0 || char.IsWhiteSpace(rest[0])) return (s, rest.Trim(), name);
            }
        }
        var m = Regex.Match(line, @"^(\S+)\s*([\s\S]*)$");
        if (!m.Success) return (null, "", "");
        var found = FindServer(m.Groups[1].Value);
        return (found.srv, m.Groups[2].Value.Trim(), m.Groups[1].Value);
    }

    public string StatusText()
    {
        var list = Servers;
        if (list.Count == 0) return CmdText.NoServer;
        var lines = new List<string> { CmdText.StatusTitle };
        foreach (var s in list)
        {
            var rt = _rt.Servers.TryGetValue(s.InstanceId, out var r) ? r : null;
            var running = _hub.IsRunning(s.InstanceId);
            var dot = running ? "🟢" : "⚫";
            var extra = running ? $"{rt?.PlayerCount ?? _hub.OnlinePlayers(s.InstanceId).Count} 人在线" : "离线";
            lines.Add($"{dot} **{NameOf(s)}** · {extra}");
        }
        return string.Join("\n", lines);
    }

    /// <summary>返回 true 表示这条消息已经被当命令处理掉了</summary>
    public async Task<bool> RunAsync(string text, MsgContext ctx)
    {
        var raw = Prefix.Replace(text.Trim(), "");
        var parts = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        var name = parts[0].ToLowerInvariant();
        var argLine = string.Join(" ", parts.Skip(1)).Trim();
        var userId = ctx.UserId;

        switch (name)
        {
            case "help":
            case "帮助":
            case "?":
                await _reply(ctx, CmdText.Help);
                return true;

            case "msgtype":
            case "消息":
            case "格式":
            {
                if (!IsOwner(userId)) { await _reply(ctx, CmdText.NotOwner); return true; }
                var cfg = _rt.Settings.Current;
                var arg = argLine.ToLowerInvariant();
                if (arg.Length == 0)
                {
                    await _reply(ctx, CmdText.MsgTypeNow(cfg.Kook.MsgType) + "\n" + CmdText.MsgTypeUsage);
                    return true;
                }
                string next = "";
                if (Regex.IsMatch(arg, "^(文字|纯文字|text|txt)$")) next = "text";
                else if (Regex.IsMatch(arg, "^(卡片|富文本|card|md|markdown)$")) next = "card";
                if (next.Length == 0) { await _reply(ctx, CmdText.MsgTypeUsage); return true; }
                cfg.Kook.MsgType = next;
                _rt.Settings.Save(cfg);
                await _reply(ctx, CmdText.MsgTypeSet(next));
                return true;
            }

            case "status":
            case "状态":
                await _reply(ctx, StatusText());
                return true;

            case "list":
            case "玩家":
            {
                var found = FindServer(argLine);
                if (found.error == "empty") { await _reply(ctx, CmdText.NoServer); return true; }
                if (found.error == "needArg") { await _reply(ctx, "要带服名，例如「玩家 主服务器」。"); return true; }
                if (found.error == "notFound") { await _reply(ctx, CmdText.NotFound(found.kw)); return true; }
                var s = found.srv!;
                if (!_hub.IsRunning(s.InstanceId)) { await _reply(ctx, CmdText.NotOnline(NameOf(s))); return true; }
                var players = _hub.OnlinePlayers(s.InstanceId);
                await _reply(ctx, $"**{NameOf(s)}** 在线 {players.Count} 人\n{(players.Count == 0 ? CmdText.Empty : string.Join("、", players))}");
                return true;
            }

            case "bind":
            case "绑定":
            {
                var mc = argLine.Trim();
                if (mc.Length == 0) { await _reply(ctx, CmdText.NoArg); return true; }
                if (!Regex.IsMatch(mc, "^[A-Za-z0-9_]{3,16}$"))
                {
                    await _reply(ctx, "玩家名只能是 3–16 位字母数字下划线。");
                    return true;
                }
                var prev = _rt.Bindings.ByKook(userId);
                var taken = _rt.Bindings.ByMc(mc);
                if (taken != null && taken.KookId != userId)
                {
                    await _reply(ctx, CmdText.BindUsed(mc, string.IsNullOrEmpty(taken.KookName) ? "别人" : taken.KookName));
                    return true;
                }
                var profile = await LookupProfileAsync(mc);
                if (profile.missing)
                {
                    await _reply(ctx, CmdText.NeedRegister(mc, _rt.Settings.Current.Kook.Auth.RegisterUrl));
                    return true;
                }
                _rt.Bindings.Bind(userId, ctx.KookName, mc, profile.id);
                var online = Servers.Any(s => _hub.OnlinePlayers(s.InstanceId).Any(p => p.Equals(mc, StringComparison.OrdinalIgnoreCase)));
                _rt.Log("info", $"绑定：{ctx.KookName}（{userId}）↔ {mc}");
                if (prev != null && !prev.Mc.Equals(mc, StringComparison.OrdinalIgnoreCase))
                    await _replyNotice(ctx, CmdText.Switched(prev.Mc, mc));
                else
                    await _replyNotice(ctx, online ? CmdText.Bound(mc) : CmdText.BoundOffline(mc));
                return true;
            }

            case "unbind":
            case "解绑":
            {
                var prev = _rt.Bindings.ByKook(userId);
                if (prev == null) { await _reply(ctx, CmdText.NoBinding); return true; }
                _rt.Bindings.Unbind(userId);
                await _replyNotice(ctx, CmdText.Unbound(prev.Mc));
                return true;
            }

            case "whoami":
            case "我是谁":
            {
                var b = _rt.Bindings.ByKook(userId);
                await _reply(ctx, CmdText.Whoami(userId, b?.Mc ?? ""));
                return true;
            }

            case "say":
            case "说话":
            {
                if (!IsOwner(userId)) { await _reply(ctx, CmdText.NotOwner); return true; }
                var sp = SplitServerAndRest(argLine);
                if (sp.srv == null) { await _reply(ctx, "格式：「说话 <服名> <内容>」"); return true; }
                if (sp.rest.Length == 0) { await _reply(ctx, "要说话的内容呢，格式：「说话 <服名> <内容>」"); return true; }
                if (!_hub.IsRunning(sp.srv.InstanceId)) { await _reply(ctx, CmdText.NotOnline(NameOf(sp.srv))); return true; }
                _hub.SendCommand(sp.srv.InstanceId, $"say [KOOK] {(string.IsNullOrEmpty(ctx.KookName) ? "服主" : ctx.KookName)}: {sp.rest}");
                await _reply(ctx, CmdText.SaySent(NameOf(sp.srv)));
                return true;
            }

            case "cmd":
            case "命令":
            case "执行":
            {
                if (!IsOwner(userId)) { await _reply(ctx, CmdText.NotOwner); return true; }
                var sp = SplitServerAndRest(argLine);
                if (sp.srv == null) { await _reply(ctx, "格式：「执行 <服名> <原版命令>」，例如「执行 main time set day」"); return true; }
                if (sp.rest.Length == 0) { await _reply(ctx, "要执行的命令呢，格式：「执行 <服名> <原版命令>」"); return true; }
                if (!_hub.IsRunning(sp.srv.InstanceId)) { await _reply(ctx, CmdText.NotOnline(NameOf(sp.srv))); return true; }
                if (!sp.srv.AllowCmd) { await _reply(ctx, $"**{NameOf(sp.srv)}** 没开「允许接收控制台指令」，去插件里打开。"); return true; }
                var (cmd, times) = ParseBatch(sp.rest.TrimStart('/'));
                if (cmd.Length == 0) { await _reply(ctx, "批量要写在命令后面，例如 `/summon zombie ~ ~ ~ x5`。"); return true; }

                var lastOutput = "";
                var timedOut = false;
                for (var i = 0; i < times; i++)
                {
                    var r = await _hub.SendCommandWithOutputAsync(sp.srv.InstanceId, cmd);
                    if (!r.ok) { await _reply(ctx, "发送失败，看看这台服是不是刚停。" ); return true; }
                    if (r.timeout) timedOut = true;
                    if (!string.IsNullOrWhiteSpace(r.output)) lastOutput = r.output;
                }
                var headText = times > 1
                    ? CmdText.CmdSentTimes(NameOf(sp.srv), cmd, times)
                    : CmdText.CmdSent(NameOf(sp.srv), cmd);
                var tail = "";
                if (!string.IsNullOrWhiteSpace(lastOutput))
                {
                    var cut = lastOutput.Length > 1200 ? lastOutput[..1200] + "\n…（输出太长，截断了）" : lastOutput;
                    tail = $"\n```\n{cut}\n```";
                }
                else if (timedOut) tail = "\n（服务器没回显，这条命令可能没有输出）";
                await _reply(ctx, headText + tail);
                return true;
            }

            case "stop":
            case "停服":
            case "关服":
            {
                if (!IsOwner(userId)) { await _reply(ctx, CmdText.NotOwner); return true; }
                var found = FindServer(argLine);
                if (found.error == "empty") { await _reply(ctx, CmdText.NoServer); return true; }
                if (found.error == "needArg") { await _reply(ctx, "要带服名，例如「停服 主服务器」。"); return true; }
                if (found.error == "notFound") { await _reply(ctx, CmdText.NotFound(argLine)); return true; }
                var s = found.srv!;
                if (!_hub.IsRunning(s.InstanceId)) { await _reply(ctx, CmdText.NotOnline(NameOf(s))); return true; }
                _hub.StopInstance(s.InstanceId);
                await _reply(ctx, CmdText.StopSent(NameOf(s)));
                return true;
            }

            case "restart":
            case "重启":
            {
                if (!IsOwner(userId)) { await _reply(ctx, CmdText.NotOwner); return true; }
                var found = FindServer(argLine);
                if (found.error == "empty") { await _reply(ctx, CmdText.NoServer); return true; }
                if (found.error == "needArg") { await _reply(ctx, "要带服名，例如「重启 主服务器」。"); return true; }
                if (found.error == "notFound") { await _reply(ctx, CmdText.NotFound(argLine)); return true; }
                var s = found.srv!;
                if (_hub.IsRunning(s.InstanceId))
                {
                    _hub.StopInstance(s.InstanceId);
                    await Task.Delay(1200);
                    var r = _hub.StartInstance(s.InstanceId);
                    if (!r.ok) _rt.Log("warn", $"重启 {NameOf(s)} 时启动没成功：{r.msg}");
                    await _reply(ctx, CmdText.RestartSent(NameOf(s)));
                    return true;
                }
                var rr = _hub.StartInstance(s.InstanceId);
                await _reply(ctx, rr.ok ? CmdText.StartSent(NameOf(s)) : CmdText.MslxFail(rr.msg));
                return true;
            }

            case "start":
            case "开服":
            {
                if (!IsOwner(userId)) { await _reply(ctx, CmdText.NotOwner); return true; }
                var found = FindServer(argLine);
                if (found.error == "empty") { await _reply(ctx, CmdText.NoServer); return true; }
                if (found.error == "needArg") { await _reply(ctx, "要带服名，例如「开服 主服务器」。"); return true; }
                if (found.error == "notFound") { await _reply(ctx, CmdText.NotFound(argLine)); return true; }
                var s = found.srv!;
                if (_hub.IsRunning(s.InstanceId)) { await _reply(ctx, $"**{NameOf(s)}** {CmdText.AlreadyOnline}"); return true; }
                var r = _hub.StartInstance(s.InstanceId);
                await _reply(ctx, r.ok ? CmdText.StartSent(NameOf(s)) : CmdText.MslxFail(r.msg));
                return true;
            }
        }
        return false;
    }

    public static (string cmd, int times) ParseBatch(string raw)
    {
        var cmd = (raw ?? "").Trim();
        var times = 1;
        var m = Regex.Match(cmd, @"\s+[x*](\d{1,5})$", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            times = Math.Clamp(int.TryParse(m.Groups[1].Value, out var n) ? n : 1, 1, 100);
            cmd = cmd[..m.Index].Trim();
        }
        return (cmd, times);
    }

    /// <summary>绑定前先确认这个名字在通行证里注册过；没配通行证地址就直接放行</summary>
    public async Task<(bool missing, string id)> LookupProfileAsync(string mc)
    {
        var auth = _rt.Settings.Current.Kook.Auth;
        if (string.IsNullOrWhiteSpace(auth.ApiRoot)) return (false, "");
        try
        {
            var baseUrl = auth.ApiRoot.TrimEnd('/');
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            var res = await http.GetAsync($"{baseUrl}/api/profiles/minecraft/{Uri.EscapeDataString(mc)}");
            if (res.StatusCode == System.Net.HttpStatusCode.NoContent) return (true, "");
            if (!res.IsSuccessStatusCode) return (false, "");
            var json = JToken.Parse(await res.Content.ReadAsStringAsync());
            if (json is JArray arr && arr.Count == 0) return (true, "");
            var id = json is JArray a ? a[0]?["id"]?.Value<string>() ?? "" : json["id"]?.Value<string>() ?? "";
            return (false, id);
        }
        catch (Exception ex)
        {
            _rt.Log("warn", $"查通行证失败（{ex.Message}），这次先放行绑定");
            return (false, "");
        }
    }
}
