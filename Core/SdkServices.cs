using MSLX.SDK.Interfaces;
using MSLX.SDK.IServices;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>
/// 宿主服务的统一入口。
/// MSLX 的 IServiceProvider 在不同回调里能解析到的服务不一样（OnPluginInitialize 拿到的往往是
/// 插件自己的子容器），所以这里在多个时机反复尝试，谁先拿到就缓存谁，后续全局复用。
/// </summary>
public static class SdkServices
{
    public static IInstanceLifecycleService? Life { get; private set; }
    public static IInstanceConsoleService? Console { get; private set; }
    public static IServerConfigBridge? Servers { get; private set; }

    public static bool Ready => Life != null && Console != null && Servers != null;

    /// <summary>探测过程记录，插件载入时写进日志，方便排查宿主版本差异。</summary>
    public static readonly List<string> Trace = new();

    private static bool _diagnosed;

    /// <summary>尝试从给定容器里捞服务，已经拿到的不会被覆盖。</summary>
    public static void Probe(IServiceProvider? sp, string tag)
    {
        if (sp == null)
        {
            Trace.Add($"{tag}: 容器为 null");
            return;
        }

        try { Life ??= sp.GetService(typeof(IInstanceLifecycleService)) as IInstanceLifecycleService; }
        catch (Exception ex) { Trace.Add($"{tag} Life 异常: {ex.GetType().Name}"); }

        try { Console ??= sp.GetService(typeof(IInstanceConsoleService)) as IInstanceConsoleService; }
        catch (Exception ex) { Trace.Add($"{tag} Console 异常: {ex.GetType().Name}"); }

        try { Servers ??= sp.GetService(typeof(IServerConfigBridge)) as IServerConfigBridge; }
        catch (Exception ex) { Trace.Add($"{tag} Servers 异常: {ex.GetType().Name}"); }

        // 宿主把实例配置桥接挂在 MSLX.Config 上（官方地图插件也是这么用的），这条最可靠
        if (Servers == null)
        {
            try { Servers = MSLX.SDK.MSLX.Config?.Servers; }
            catch (Exception ex) { Trace.Add($"{tag} MSLX.Config.Servers 异常: {ex.GetType().Name}"); }
        }

        Trace.Add($"{tag}: Life={Life != null} Console={Console != null} Servers={Servers != null}");

        if (!_diagnosed) { _diagnosed = true; Diagnose(sp, tag); }
    }

    private static void Diagnose(IServiceProvider sp, string tag)
    {
        try
        {
            var ok = new List<string>();
            foreach (var t in typeof(MSLX.SDK.IPlugin).Assembly.GetTypes())
            {
                if (!t.IsInterface) continue;
                try { if (sp.GetService(t) != null) ok.Add(t.Name); } catch { }
            }
            Trace.Add($"{tag} 可解析的 SDK 接口({ok.Count}): {string.Join(", ", ok)}");
        }
        catch (Exception ex)
        {
            Trace.Add($"接口探测失败: {ex.GetType().Name}");
        }
    }

    public static void Reset()
    {
        Life = null;
        Console = null;
        Servers = null;
        _diagnosed = false;
        Trace.Clear();
    }
}
