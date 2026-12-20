using Microsoft.AspNetCore.Mvc;
using MSLX.Plugin.KajiuliKook.Core;
using MSLX.SDK.Interfaces;
using MSLX.SDK.IServices;
using Newtonsoft.Json.Linq;

namespace MSLX.Plugin.KajiuliKook.Controllers;

[ApiController]
// 路由规范：/api/plugin/{plugin-id}/[controller]
[Route("api/plugin/mslx-plugin-kajiuli-kook/kook")]
public class KookController : ControllerBase
{
    public KookController(IServiceProvider sp)
    {
        // 请求级容器能解析到宿主注册的全部服务，第一次请求就把缺的服务补齐
        SdkServices.Probe(sp, "KookController");
    }

    private static IInstanceLifecycleService? Life => SdkServices.Life;
    private static IServerConfigBridge? Servers => SdkServices.Servers;

    private static BotRuntime? Rt => MSLXPluginEntry.Instance?.Runtime;

    private static IActionResult Json(object? data) => new Microsoft.AspNetCore.Mvc.OkObjectResult(new
    {
        code = 200,
        message = "ok",
        data
    });

    private static IActionResult Fail(string msg) => new Microsoft.AspNetCore.Mvc.OkObjectResult(new
    {
        code = 400,
        message = msg,
        data = (object?)null
    });

    // ---------- 状态 ----------

    [HttpGet("status")]
    public IActionResult Status()
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        var cfg = rt.Settings.Current;
        return Json(new
        {
            kook = new
            {
                status = rt.Gateway?.Status ?? "off",
                error = rt.Gateway?.LastError ?? "",
                selfId = rt.Gateway?.SelfId ?? "",
                selfName = rt.Gateway?.SelfName ?? "",
                msgType = cfg.Kook.MsgType,
                guildId = cfg.Kook.GuildId,
                hasToken = !string.IsNullOrWhiteSpace(cfg.Kook.Token),
                tokenMask = Mask(cfg.Kook.Token)
            },
            stats = new
            {
                claimsOk = rt.Counters.ClaimsOk,
                claimsFail = rt.Counters.ClaimsFail,
                msgsIn = rt.Counters.MsgsIn,
                cmds = rt.Counters.Cmds,
                bindings = rt.Bindings.All().Count,
                orders = rt.Orders.Count,
                startedAt = rt.Counters.StartedAt
            },
            servers = cfg.Servers.Select(s =>
            {
                var running = Life?.IsServerRunning((uint)s.InstanceId) ?? false;
                var players = running ? (Life?.GetOnlinePlayers((uint)s.InstanceId) ?? new List<string>()) : new List<string>();
                return new
                {
                    instanceId = s.InstanceId,
                    name = string.IsNullOrWhiteSpace(s.Name) ? NameOfInstance(s.InstanceId) : s.Name,
                    running,
                    players = players.Count,
                    playerList = players,
                    kookChannel = s.KookChannel,
                    noticeChannel = s.NoticeChannel,
                    cmdChannel = s.CmdChannel,
                    chatBridge = s.ChatBridge,
                    allowCmd = s.AllowCmd,
                    syncCode = s.SyncCode,
                    events = s.Events
                };
            }),
            dataPath = rt.DataDir
        });
    }

    private string NameOfInstance(int id)
    {
        try
        {
            var info = Servers?.GetServer((uint)id);
            if (info != null && !string.IsNullOrWhiteSpace(info.Name)) return info.Name;
        }
        catch { }
        return $"实例 {id}";
    }

    // ---------- 可用实例 / 频道 ----------

    [HttpGet("instances")]
    public IActionResult Instances()
    {
        var list = Servers?.GetServerList() ?? new List<MSLX.SDK.Models.McServerInfo.ServerInfo>();
        return Json(list.Select(s => new
        {
            id = s.ID,
            name = s.Name,
            running = Life?.IsServerRunning((uint)s.ID) ?? false
        }).OrderBy(x => x.id).ToList());
    }

    [HttpGet("channels")]
    public async Task<IActionResult> Channels([FromQuery] string? guildId)
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        try
        {
            var gid = string.IsNullOrWhiteSpace(guildId) ? rt.Settings.Current.Kook.GuildId : guildId;
            var data = await rt.Api.ChannelsAsync(gid);
            var items = data["items"] as JArray ?? new JArray();
            return Json(items.Select(c => new
            {
                id = c["id"]?.Value<string>() ?? "",
                name = c["name"]?.Value<string>() ?? "",
                type = c["type"]?.Value<int>() ?? 0
            }).Where(c => c.type == 1 || c.type == 2).ToList());
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    [HttpGet("guilds")]
    public async Task<IActionResult> Guilds()
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        try
        {
            var data = await rt.Api.GuildsAsync();
            var items = data["items"] as JArray ?? new JArray();
            return Json(items.Select(g => new
            {
                id = g["id"]?.Value<string>() ?? "",
                name = g["name"]?.Value<string>() ?? ""
            }).ToList());
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    // ---------- 配置 ----------

    [HttpGet("config")]
    public IActionResult GetConfig()
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        var cfg = rt.Settings.Current;
        return Json(new
        {
            config = cfg,
            hasToken = !string.IsNullOrWhiteSpace(cfg.Kook.Token),
            tokenTail = Mask(cfg.Kook.Token),
            configFile = rt.Settings.FilePath
        });
    }

    private static string Mask(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length < 12) return "";
        return token[..4] + "…" + token[^4..];
    }

    public class SaveConfigRequest
    {
        public BotConfig? Config { get; set; }
        /// <summary>只改 token 时用，避免前端拿不到明文就覆盖掉</summary>
        public string? Token { get; set; }
        public bool RestartGateway { get; set; } = true;
    }

    [HttpPost("config")]
    public async Task<IActionResult> SaveConfig([FromBody] SaveConfigRequest req)
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        if (req?.Config == null) return Fail("没有收到配置内容");
        var cfg = req.Config;
        if (!string.IsNullOrWhiteSpace(req.Token)) cfg.Kook.Token = req.Token!.Trim();
        else if (string.IsNullOrWhiteSpace(cfg.Kook.Token)) cfg.Kook.Token = rt.Settings.Current.Kook.Token;

        rt.Settings.Save(cfg);
        rt.Log("info", "配置已保存");

        if (req.RestartGateway)
        {
            await RestartGatewayAsync();
        }
        return Json(new { saved = true, configFile = rt.Settings.FilePath });
    }

    [HttpPost("gateway/restart")]
    public async Task<IActionResult> RestartGateway()
    {
        await RestartGatewayAsync();
        return Json(new { status = Rt?.Gateway?.Status ?? "off" });
    }

    [HttpPost("gateway/stop")]
    public async Task<IActionResult> StopGateway()
    {
        if (Rt?.Gateway != null) await Rt.Gateway.StopAsync();
        return Json(new { status = "off" });
    }

    private static async Task RestartGatewayAsync()
    {
        var rt = Rt;
        if (rt?.Gateway == null) return;
        await rt.Gateway.StopAsync();
        if (!string.IsNullOrWhiteSpace(rt.Settings.Current.Kook.Token))
        {
            rt.Log("info", "正在按新配置重连 KOOK");
            rt.Gateway.Start();
        }
        else
        {
            rt.Log("warn", "没有配置 KOOK token，跳过连接");
        }
    }

    // ---------- 日志 / 测试 ----------

    [HttpGet("logs")]
    public IActionResult Logs([FromQuery] long after = 0, [FromQuery] int count = 200)
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        return Json(rt.Tail(count, after));
    }

    public class TestRequest
    {
        public string? ChannelId { get; set; }
        public string? Text { get; set; }
    }

    [HttpPost("test")]
    public async Task<IActionResult> Test([FromBody] TestRequest? req)
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        var cfg = rt.Settings.Current;
        var ch = req?.ChannelId;
        if (string.IsNullOrWhiteSpace(ch))
        {
            ch = cfg.Servers.Select(s => string.IsNullOrEmpty(s.NoticeChannel) ? s.KookChannel : s.NoticeChannel)
                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        }
        if (string.IsNullOrWhiteSpace(ch)) return Fail("还没有配任何频道，先去下面填一个频道 ID");
        var text = string.IsNullOrWhiteSpace(req?.Text)
            ? $"`{DateTime.Now:HH:mm:ss}` 这是一条测试消息，看到就说明卡片通路是好的。"
            : req!.Text!;
        try
        {
            await rt.SendAsync(false, "", ch!, text);
            return Json(new { sent = true, channel = ch, msgType = cfg.Kook.MsgType });
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    [HttpGet("bindings")]
    public IActionResult Bindings()
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        return Json(rt.Bindings.All().OrderByDescending(b => b.At).ToList());
    }

    [HttpPost("bindings/remove")]
    public IActionResult RemoveBinding([FromBody] JObject body)
    {
        var rt = Rt;
        if (rt == null) return Fail("插件还没加载完");
        var id = body["kookId"]?.Value<string>() ?? "";
        if (id.Length == 0) return Fail("要给 kookId");
        return Json(new { removed = rt.Bindings.Unbind(id) });
    }
}
