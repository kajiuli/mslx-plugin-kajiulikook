using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace MSLX.Plugin.KajiuliKook.Core;

public static class ClaimText
{
    public static string Granted(string user, string plan) => $"(met){user}(met) 已为你开通「{plan}」会员角色，进服愉快～";
    public const string NotFound = "没有查到这笔订单。请确认复制的是爱发电「我的 → 订单」里那串订单号，付款后大约 1 分钟才会出现。";
    public const string Unpaid = "这笔订单还没支付成功，等付款到账后再试一次。";
    public const string Mismatch = "这笔订单的档位不在可开通范围内，请联系服主确认。";
    public const string Unauthorized = "机器人密钥不对，请联系服主检查配置。";
    public const string Upstream = "爱发电接口暂时不可用，稍后再试。";
    public const string Network = "暂时连不上校验服务，稍后再试。";
    public const string BadOrder = "看起来不像订单号，把爱发电「我的 → 订单」里的订单号单独发给我就行。";
    public const string Help = "把爱发电「我的 → 订单」里的订单号单独发给我，我帮你开通对应角色。";
    public const string GrantFailed = "订单没问题，但发角色失败了，请联系服主检查机器人权限。";
    public const string TooFast = "别急，上一条还在处理，稍等几秒。";
}

public class MessageRouter
{
    private readonly BotRuntime _rt;
    private readonly ServerHub _hub;
    private readonly Commands _cmds;

    /// <summary>同一笔订单不并发处理</summary>
    private readonly HashSet<string> _inFlight = new();
    /// <summary>最近处理过的订单 / 消息，避免重连补发重复开角色</summary>
    private readonly Dictionary<string, long> _recent = new();
    private readonly object _lock = new();

    private static readonly HashSet<string> ClaimHeads = new(StringComparer.OrdinalIgnoreCase) { "认证", "赞赏", "订单", "领取", "claim" };
    private static readonly HashSet<string> SyncHeads = new(StringComparer.OrdinalIgnoreCase) { "同步码", "sync", "同步" };
    private static readonly HashSet<string> SelfCmds = new(StringComparer.OrdinalIgnoreCase) { "我是谁", "whoami", "绑定", "bind", "解绑", "unbind", "帮助", "help", "?", "状态", "status" };

    public MessageRouter(BotRuntime rt, ServerHub hub)
    {
        _rt = rt;
        _hub = hub;
        _cmds = new Commands(rt, hub, ReplyAsync, (ctx, text) =>
        {
            var ch = string.IsNullOrEmpty(ctx.NoticeChannel) ? ctx.ChannelId : ctx.NoticeChannel;
            return _rt.SendAsync(false, ctx.UserId, ch, text);
        });
    }

    public Commands Commands => _cmds;

    private async Task ReplyAsync(MsgContext ctx, string text)
    {
        await _rt.SendAsync(ctx.IsDm, ctx.UserId, ctx.ChannelId, text);
    }

    private void Remember(string key)
    {
        lock (_lock)
        {
            _recent[key] = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        }
    }

    private bool Seen(string key)
    {
        lock (_lock) return _recent.ContainsKey(key);
    }

    private void Sweep()
    {
        var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        lock (_lock)
        {
            foreach (var k in _recent.Where(kv => now - kv.Value > 30 * 60 * 1000).Select(kv => kv.Key).ToList())
            {
                _recent.Remove(k);
            }
        }
    }

    // ---------- 入口 ----------

    public async Task OnEventAsync(JObject d)
    {
        Sweep();
        if (d == null) return;
        var type = d["type"]?.Value<int>() ?? 0;
        if (type == 255) return;
        var author = d["extra"]?["author"];
        if (author?["bot"]?.Value<bool>() == true) return;

        var userId = d["author_id"]?.Value<string>() ?? "";
        var channelId = d["target_id"]?.Value<string>() ?? "";
        if (userId.Length == 0 || channelId.Length == 0) return;

        var cfg = _rt.Settings.Current;
        var guildId = d["extra"]?["guild_id"]?.Value<string>() ?? "";
        var channelType = d["channel_type"]?.Value<int>() ?? 0;
        var isDm = channelType == 3 || guildId.Length == 0 || guildId == "0";

        // 只处理自己服的消息，防止同一个 bot 在多个服务器时串台
        if (!isDm && !string.IsNullOrEmpty(cfg.Kook.GuildId) && guildId.Length > 0 && guildId != cfg.Kook.GuildId) return;

        var text = (type == 1 || type == 9) ? (d["content"]?.Value<string>() ?? "") : "";
        if (string.IsNullOrWhiteSpace(text)) return;
        text = text.Trim();
        var deMentioned = Regex.Replace(text, @"\(met\)[^()]*?\(met\)", " ").Trim();
        deMentioned = Regex.Replace(deMentioned, @"\s{2,}", " ");
        if (deMentioned.Length > 0) text = deMentioned;

        var kookName = author?["nickname"]?.Value<string>() ?? author?["username"]?.Value<string>() ?? "";
        var chSrv = isDm ? null : cfg.ServerOfChannel(channelId);
        var noticeCh = (!isDm && chSrv != null && !string.IsNullOrEmpty(chSrv.NoticeChannel)) ? chSrv.NoticeChannel : "";
        var ctx = new MsgContext
        {
            IsDm = isDm,
            UserId = userId,
            ChannelId = channelId,
            KookName = kookName,
            NoticeChannel = noticeCh,
            MsgId = d["msg_id"]?.Value<string>() ?? ""
        };

        // 通知频道是机器人的公告区：玩家在这里发什么都删掉（跟互通/命令频道重合时不删）
        var isNoticeOnly = !isDm && chSrv != null
            && chSrv.NoticeChannel == channelId
            && chSrv.NoticeChannel != chSrv.KookChannel
            && chSrv.NoticeChannel != chSrv.CmdChannel;
        if (isNoticeOnly)
        {
            if (!_rt.NoticeDeleteBroken)
            {
                try
                {
                    await _rt.Api.DeleteMessageAsync(ctx.MsgId);
                }
                catch (Exception ex)
                {
                    _rt.NoticeDeleteBroken = true;
                    _rt.Log("warn", $"通知频道删消息失败：{ex.Message}（给机器人「管理消息」权限才能删别人的，10 分钟内不再尝试）");
                }
            }
            return;
        }

        // 同步码：在哪台服的频道问就回哪台服的
        var bare = Regex.Replace(text, @"^[/!！／]\s*", "").Trim();
        var bareHead = (bare.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToLowerInvariant();
        if (SyncHeads.Contains(bareHead))
        {
            var rest = string.Join(" ", bare.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Skip(1)).Trim();
            ServerSection? srv = null;
            if (rest.Length > 0)
            {
                srv = cfg.Servers.FirstOrDefault(s =>
                    _cmds.NameOf(s) == rest || s.InstanceId.ToString() == rest ||
                    _cmds.NameOf(s).ToLowerInvariant() == rest.ToLowerInvariant());
            }
            srv ??= isDm ? null : chSrv;
            if (srv == null)
            {
                await ReplyAsync(ctx, isDm
                    ? "私信里不知道你要哪台服的同步码，发「同步码 服名」，比如「同步码 main」。"
                    : "这个频道还没绑定服务器，不知道该回哪台的同步码。去插件里把这台服的频道填上，或者发「同步码 服名」。");
                return;
            }
            if (string.IsNullOrWhiteSpace(srv.SyncCode))
            {
                await ReplyAsync(ctx, $"「{_cmds.NameOf(srv)}」还没设置同步码，让服主去插件里补一下。");
                return;
            }
            await ReplyAsync(ctx, srv.SyncCode);
            return;
        }

        // 带前缀的：先看是不是领奖，再看是不是游戏命令，再当机器人命令
        if (Commands.IsCommand(text))
        {
            if (await TryClaimCommandAsync(text, ctx)) return;
            var bang = text.StartsWith("!") || text.StartsWith("！");
            var inner = Regex.Replace(text, @"^[/!！／]\s*", "").Trim();
            var head = (inner.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToLowerInvariant();

            if (!bang && chSrv != null && Commands.IsMcCommand(head))
            {
                await RunGameCommandAsync(chSrv, inner, ctx);
                return;
            }

            var custom = cfg.Kook.CustomCommands.FirstOrDefault(c => (c.Name ?? "").ToLowerInvariant() == head);
            if (custom != null)
            {
                await RunCustomAsync(custom, ctx, channelId);
                return;
            }

            if (Commands.IsKnown(head))
            {
                if (await _cmds.RunAsync(bang ? "!" + inner : text, ctx)) return;
            }

            if (chSrv != null)
            {
                await RunGameCommandAsync(chSrv, inner, ctx);
                return;
            }
            if (!bang && !isDm)
            {
                await ReplyAsync(ctx, "这个频道没绑定服务器，命令不知道该发给谁。去插件里把这台服的「命令频道」填成这个频道。");
                return;
            }
        }

        // 命令频道里不带前缀也认
        var ownerIds = cfg.Kook.OwnerIds;
        var isOwnerUser = ownerIds.Count == 0 || ownerIds.Contains(userId);
        var plainHead = (Regex.Replace(text, @"^[/!！／]\s*", "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToLowerInvariant();
        var isCmdChannel = (isDm && (isOwnerUser || SelfCmds.Contains(plainHead))) ||
                           (!isDm && ((chSrv != null && chSrv.CmdChannel == channelId)));
        if (isCmdChannel)
        {
            var bareCustom = cfg.Kook.CustomCommands.FirstOrDefault(c => (c.Name ?? "").ToLowerInvariant() == plainHead);
            if (bareCustom != null)
            {
                await RunCustomAsync(bareCustom, ctx, channelId);
                return;
            }
            if (Commands.IsKnown(plainHead))
            {
                if (await _cmds.RunAsync("!" + text, ctx)) return;
            }
        }

        if (await TryClaimCommandAsync(text, ctx)) return;

        var orderNo = isDm ? ExtractOrderNo(text) : "";
        if (orderNo.Length > 0)
        {
            if (!Seen("msg:" + ctx.MsgId)) await HandleOrderAsync(orderNo, ctx);
            return;
        }

        if (isDm && !isOwnerUser)
        {
            if (Commands.IsKnown(plainHead)) await ReplyAsync(ctx, "这个命令只有服主能用。私信直接发订单号就行。");
            return;
        }

        if (!isDm)
        {
            var srv = cfg.Servers.FirstOrDefault(s => !string.IsNullOrEmpty(s.KookChannel) && s.KookChannel == channelId);
            if (srv != null && srv.ChatBridge)
            {
                var plain = type == 9 ? Regex.Replace(text, @"\(met\)[^)]*\(met\)", "").Trim() : text;
                if (plain.Length > 0)
                {
                    _hub.SendCommand(srv.InstanceId, $"say [KOOK] {kookName}: {plain}");
                    _rt.Counters.MsgsIn++;
                }
                return;
            }
            // 没绑定互通频道的普通聊天不用理
            return;
        }

        await ReplyAsync(ctx, ClaimText.Help).ContinueWith(t =>
        {
            if (t.Exception != null) _rt.Log("warn", $"帮助回复失败：{t.Exception.GetBaseException().Message}");
        });
    }

    // ---------- 游戏命令 ----------

    private async Task RunGameCommandAsync(ServerSection srv, string rawCmd, MsgContext ctx)
    {
        var cmd = rawCmd.TrimStart('/').Trim();
        if (cmd.Length == 0)
        {
            await ReplyAsync(ctx, "`/` 后面要跟命令，例如 `/time set day`。");
            return;
        }
        if (!_cmds.IsOwner(ctx.UserId))
        {
            await ReplyAsync(ctx, "这个命令只有服主能用。");
            return;
        }
        if (!_hub.IsRunning(srv.InstanceId))
        {
            await ReplyAsync(ctx, $"**{_cmds.NameOf(srv)}** 现在没连上。");
            return;
        }
        if (!srv.AllowCmd)
        {
            await ReplyAsync(ctx, $"**{_cmds.NameOf(srv)}** 没开「允许接收控制台指令」，去插件里打开。");
            return;
        }
        var (real, times) = Commands.ParseBatch(cmd);
        if (real.Length == 0)
        {
            await ReplyAsync(ctx, "批量要写在命令后面，例如 `/summon zombie ~ ~ ~ x5`。");
            return;
        }

        var output = "";
        var timedOut = false;
        for (var i = 0; i < times; i++)
        {
            var r = await _hub.SendCommandWithOutputAsync(srv.InstanceId, real);
            if (!r.ok)
            {
                await ReplyAsync(ctx, "下发失败了，看看服务器连着没。");
                return;
            }
            if (r.timeout) timedOut = true;
            if (!string.IsNullOrWhiteSpace(r.output)) output = r.output;
        }
        _rt.Log("info", $"KOOK 执行：{_cmds.NameOf(srv)} ← {real}{(times > 1 ? $" ×{times}" : "")}");

        var head = times > 1
            ? $"已在 **{_cmds.NameOf(srv)}** 连续执行 {times} 次：`/{real}`"
            : $"已在 **{_cmds.NameOf(srv)}** 执行：`/{real}`";
        var body = (output ?? "").Trim();
        var tail = "";
        if (body.Length > 0)
        {
            var cut = body.Length > 1200 ? body[..1200] + "\n…（输出太长，截断了）" : body;
            tail = $"\n```\n{cut}\n```";
        }
        else if (timedOut)
        {
            tail = "\n（服务器没回显，这条命令可能没有输出）";
        }
        await ReplyAsync(ctx, head + tail);
    }

    private async Task RunCustomAsync(CustomCommand custom, MsgContext ctx, string channelId)
    {
        var cfg = _rt.Settings.Current;
        if (cfg.Kook.CustomOwnerOnly && !cfg.Kook.OwnerIds.Contains(ctx.UserId))
        {
            await ReplyAsync(ctx, "这个命令只有服主能用。");
            return;
        }
        if (ctx.IsDm)
        {
            await ReplyAsync(ctx, "自定义命令要在服务器的命令频道里用，私信里不知道发给哪台服。");
            return;
        }
        var target = cfg.ServerOfChannel(channelId)
                     ?? cfg.Servers.FirstOrDefault(s => s.CmdChannel == channelId)
                     ?? cfg.Servers.FirstOrDefault(s => s.KookChannel == channelId);
        if (target == null)
        {
            await ReplyAsync(ctx, "这个频道没绑定服务器，自定义命令不知道该发给谁。");
            return;
        }
        if (!_hub.IsRunning(target.InstanceId))
        {
            await ReplyAsync(ctx, $"**{_cmds.NameOf(target)}** 现在没连上。");
            return;
        }
        var body = (custom.Cmd ?? "").TrimStart('/');
        _hub.SendCommand(target.InstanceId, body, ctx.KookName);
        _rt.Log("info", $"自定义命令 {custom.Name} → {_cmds.NameOf(target)} ← {body}");
        await ReplyAsync(ctx, $"已在 **{_cmds.NameOf(target)}** 执行：`/{body}`");
    }

    // ---------- 领奖 ----------

    public static string ExtractOrderNo(string text)
    {
        var raw = (text ?? "").Replace("\u200b", "").Trim();
        if (raw.Length == 0) return "";
        var compact = Regex.Replace(raw, @"\s+", "");
        if (Regex.IsMatch(compact, @"^\d{12,32}$")) return compact;
        var m = Regex.Match(raw, @"(?:^|[^\d])(\d{16,32})(?!\d)");
        return m.Success ? m.Groups[1].Value : "";
    }

    private static string ErrorText(string kind) => kind switch
    {
        "not found" => ClaimText.NotFound,
        "unpaid" => ClaimText.Unpaid,
        "plan mismatch" => ClaimText.Mismatch,
        "unauthorized" => ClaimText.Unauthorized,
        "server not configured" => ClaimText.Unauthorized,
        "upstream error" => ClaimText.Upstream,
        "network" => ClaimText.Network,
        _ => string.IsNullOrWhiteSpace(kind) ? ClaimText.Network : kind
    };

    private async Task<bool> TryClaimCommandAsync(string rawText, MsgContext ctx)
    {
        if (!ctx.IsDm) return false;
        var plain = Regex.Replace((rawText ?? "").Trim(), @"^[/!！／]\s*", "").Trim();
        var head = (plain.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToLowerInvariant();
        if (!ClaimHeads.Contains(head)) return false;
        var tail = Regex.Replace(plain, @"^\S+\s*", "").Trim();
        var no = ExtractOrderNo(tail);
        if (no.Length == 0) no = Regex.Replace(tail, @"\D", "");
        if (no.Length < 12)
        {
            await ReplyAsync(ctx, "把订单号跟在后面，例如「认证 2026121412345678」。");
            return true;
        }
        if (Seen("msg:" + ctx.MsgId)) return true;
        await HandleOrderAsync(no, ctx);
        return true;
    }

    private async Task HandleOrderAsync(string orderNo, MsgContext ctx)
    {
        var cfg = _rt.Settings.Current;
        var used = _rt.Orders.Get(orderNo);
        if (used != null)
        {
            await ReplyAsync(ctx, used.UserId == ctx.UserId
                ? "这笔订单你已经领过了，一个订单号只能用一次。"
                : "这个订单号已经被用过了，一个订单号只能用一次。");
            return;
        }
        var flightKey = $"{ctx.UserId}:{orderNo}";
        lock (_lock)
        {
            if (!_inFlight.Add(flightKey))
            {
                _ = ReplyAsync(ctx, ClaimText.TooFast);
                return;
            }
        }
        try
        {
            var claimed = await CallPclAsync(orderNo, ctx.UserId, cfg);
            var planId = claimed?["plan_id"]?.Value<string>() ?? "";
            var roleId = claimed?["role_id"]?.Value<string>() ?? "";
            if (roleId.Length == 0) roleId = cfg.Kook.Roles.TryGetValue(planId, out var r) ? r : "";
            var planName = claimed?["plan"]?.Value<string>() ?? "";
            if (planName.Length == 0) planName = cfg.Kook.PlanNames.TryGetValue(planId, out var p) ? p : planId;
            if (string.IsNullOrWhiteSpace(planName)) planName = "会员";
            if (roleId.Length == 0) throw new KookApi.KookException("no role mapping");

            try
            {
                await _rt.Api.GrantRoleAsync(cfg.Kook.GuildId, ctx.UserId, roleId);
            }
            catch (Exception ex)
            {
                _rt.Log("error", $"发角色失败 {ex.Message}");
                _rt.Counters.ClaimsFail++;
                await ReplyAsync(ctx, ClaimText.GrantFailed);
                return;
            }
            _rt.Counters.ClaimsOk++;
            _rt.Orders.Mark(orderNo, ctx.UserId, planName);
            Remember("order:" + orderNo);
            _rt.Log("info", $"订单 {orderNo[..Math.Min(6, orderNo.Length)]}*** → 用户 {ctx.UserId} 已开通「{planName}」");
            await ReplyAsync(ctx, ClaimText.Granted(ctx.UserId, planName));
        }
        catch (Exception ex)
        {
            var kind = ex is KookApi.KookException k && k.Code == 0 ? ex.Message : (ex is KookApi.KookException ke ? "unauthorized" : ex.Message);
            if (ex.Data.Contains("kind")) kind = ex.Data["kind"]?.ToString() ?? kind;
            _rt.Counters.ClaimsFail++;
            _rt.Log("warn", $"订单校验失败 [{kind}] {ex.Message}");
            await ReplyAsync(ctx, ErrorText(kind));
        }
        finally
        {
            lock (_lock) _inFlight.Remove(flightKey);
            if (!string.IsNullOrEmpty(ctx.MsgId)) Remember("msg:" + ctx.MsgId);
        }
    }

    private async Task<JObject?> CallPclAsync(string orderNo, string userId, BotConfig cfg)
    {
        var baseUrl = (cfg.Pcl.BaseUrl ?? "").TrimEnd('/');
        if (baseUrl.Length == 0 || string.IsNullOrWhiteSpace(cfg.Pcl.BotSecret))
        {
            var e = new Exception("server not configured");
            e.Data["kind"] = "server not configured";
            throw e;
        }
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/kook-claim");
        req.Headers.Add("X-Bot-Secret", cfg.Pcl.BotSecret);
        req.Content = new System.Net.Http.StringContent(
            Newtonsoft.Json.JsonConvert.SerializeObject(new { order_no = orderNo, user_id = userId }),
            System.Text.Encoding.UTF8, "application/json");
        JObject? payload;
        try
        {
            using var res = await http.SendAsync(req);
            payload = JObject.Parse(await res.Content.ReadAsStringAsync());
        }
        catch (Exception ex)
        {
            var e = new Exception(ex.Message);
            e.Data["kind"] = "network";
            throw e;
        }
        if (payload?["ok"]?.Value<bool>() != true)
        {
            var kind = payload?["msg"]?.Value<string>() ?? "unknown";
            var e = new Exception(kind);
            e.Data["kind"] = kind;
            throw e;
        }
        return payload;
    }
}
