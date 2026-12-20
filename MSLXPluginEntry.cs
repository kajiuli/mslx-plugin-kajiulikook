using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;
using MSLX.Plugin.KajiuliKook.Core;
using MSLX.SDK;
using MSLX.SDK.Interfaces;
using MSLX.SDK.IServices;

[assembly: ApplicationPart("mslx.plugin.kajiulikook")]

namespace MSLX.Plugin.KajiuliKook;

public class MSLXPluginEntry : IPlugin
{
    public static MSLXPluginEntry Instance { get; private set; } = null!;

    public BotRuntime? Runtime { get; private set; }
    public ServerHub? Hub => _hub;
    private ServerHub? _hub;
    private MessageRouter? _router;
    private Scheduler? _scheduler;
    private IServiceProvider? _sp;

    public string Id => "mslx-plugin-kajiuli-kook";
    public string Name => "Kajiuli KOOK 互通";
    public string Description => "把 KOOK 频道和 MSLX 里的服务器接起来：开服停服通知、聊天互通、跨服执行命令、KOOK 账号绑定、定时播报与日志告警，全部在插件里跑，不用再单开面板和 Node 进程。";
    public string Version => "1.2.0";
    public string Icon => "icon.png";
    public string MinSDKVersion => "1.8.0";
    public string Developer => "kajiuli";
    public string AuthorUrl => "https://github.com/kajiuli";
    public string PluginUrl => "https://github.com/kajiuli/mslx-plugin-kajiuli-kook";

    public void OnPluginInitialize(IServiceProvider serviceProvider)
    {
        Instance = this;
        _sp = serviceProvider;
        SdkServices.Probe(serviceProvider, "OnPluginInitialize");
    }

    public void OnRegisterServices(IServiceCollection services)
    {
        // BotRuntime 在 OnLoad 里才会建（要先知道插件数据目录），这里不用注册
    }

    public void OnLoad()
    {
        try
        {
            var dataDir = SDK.MSLX.Config.GetPluginConfig(Id).GetDataPath();
            Runtime = new BotRuntime(dataDir);
            Runtime.Log("info", $"Kajiuli KOOK 插件载入，数据目录：{dataDir}");

            SdkServices.Probe(_sp, "OnLoad");

            _hub = new ServerHub(Runtime);
            _router = new MessageRouter(Runtime, _hub);

            Runtime.InitGateway(d => _router.OnEventAsync(d));
            _hub.Attach();
            _hub.StartPolling();

            _scheduler ??= new Scheduler(Runtime, _hub);
            _scheduler.Start();

            foreach (var line in SdkServices.Trace) Runtime.Log("info", "服务探测 " + line);
            if (!SdkServices.Ready)
            {
                Runtime.Log("warn", $"实例服务尚未就绪（Life={SdkServices.Life != null} Console={SdkServices.Console != null} Servers={SdkServices.Servers != null}），打开一次面板会自动补齐");
            }

            var cfg = Runtime.Settings.Current;
            Runtime.Log("info", $"已配置实例 {cfg.Servers.Count} 个，KOOK 主服 {cfg.Kook.GuildId}，消息格式 {cfg.Kook.MsgType}");

            if (!string.IsNullOrWhiteSpace(cfg.Kook.Token))
            {
                Runtime.Gateway.Start();
            }
            else
            {
                Runtime.Log("warn", "还没有配置 KOOK token，去插件页面填上再点「重连 KOOK」");
            }
        }
        catch (Exception ex)
        {
            SDK.MSLX.Logger.Error($"Kajiuli KOOK 插件初始化失败：{ex.Message}", ex);
        }
    }

    public void OnUnload()
    {
        try
        {
            _scheduler?.Stop();
            _hub?.StopPolling();
            Runtime?.Gateway?.StopAsync().Wait(3000);
            Runtime?.Log("info", "Kajiuli KOOK 插件已卸载");
            SdkServices.Reset();
        }
        catch { }
    }

    public void OnRegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
        // IEndpointRouteBuilder.ServiceProvider 就是宿主根容器，是最靠谱的取服务入口
        SdkServices.Probe(endpoints.ServiceProvider, "OnRegisterEndpoints");
    }
}
