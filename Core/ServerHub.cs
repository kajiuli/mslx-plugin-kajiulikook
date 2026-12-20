using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MSLX.SDK.Interfaces;
using MSLX.SDK.IServices;
using MSLX.SDK.Models;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>
/// 把 MSLX 的实例事件接到 KOOK：开服/停服/崩溃/玩家进出/聊天/死亡/在线人数。
/// 原来这些是 Bukkit 插件通过 5701 桥上报的，现在直接用宿主事件，插件可以退役。
/// </summary>
public class ServerHub
{
    private readonly BotRuntime _rt;

    private CancellationTokenSource? _pollCts;
    private readonly ConcurrentDictionary<int, List<string>> _capture = new();

    // 原版日志： [12:00:00] [Server thread/INFO]: <Steve> hello
    private static readonly Regex ChatRx = new(@"^\[[^\]]*\]\s*\[[^\]]*\]\s*:\s*<([^>]{1,16})>\s?(.*)$", RegexOptions.Compiled);
    private static readonly Regex ChatRx2 = new(@"\]\s*<([^>]{1,16})>\s?(.*)$", RegexOptions.Compiled);
    private static readonly Regex JoinRx = new(@"\]:\s*([A-Za-z0-9_]{1,16}) joined the game", RegexOptions.Compiled);
    private static readonly Regex QuitRx = new(@"\]:\s*([A-Za-z0-9_]{1,16}) left the game", RegexOptions.Compiled);

    private static readonly string[] DeathWords =
    {
        "was slain", "was shot", "was killed", "was blown up", "was fireballed", "was pummeled",
        "was impaled", "was squashed", "was struck by lightning", "was withered", "was pricked",
        "drowned", "blew up", "fell from a high place", "fell off", "fell while climbing", "hit the ground too hard",
        "burned to death", "went up in flames", "starved to death", "suffocated in a wall", "tried to swim in lava",
        "froze to death", "died", "discovered the floor was lava", "experienced kinetic energy",
        "walked into a cactus", "walked into fire", "was doomed to fall", "was burnt to a crisp"
    };

    public ServerHub(BotRuntime rt)
    {
        _rt = rt;
    }

    public string NameOf(int instanceId, string fallback = "")
    {
        var cfg = _rt.Settings.Current.FindServer(instanceId);
        if (cfg != null && !string.IsNullOrWhiteSpace(cfg.Name)) return cfg.Name;
        try
        {
            var info = SdkServices.Servers?.GetServer((uint)instanceId);
            if (info != null && !string.IsNullOrWhiteSpace(info.Name)) return info.Name;
        }
        catch { }
        return string.IsNullOrWhiteSpace(fallback) ? $"实例 {instanceId}" : fallback;
    }

    public void Attach()
    {
        SDK.MSLX.Events.OnServerStarted += (_, e) => _ = Task.Run(() => OnStartedAsync((int)e.InstanceId));
        SDK.MSLX.Events.OnServerStopped += (_, e) => _ = Task.Run(() => OnStoppedAsync((int)e.InstanceId, e.ExitCode));
        SDK.MSLX.Events.OnServerCrashed += (_, e) => _ = Task.Run(() => OnCrashedAsync((int)e.InstanceId, e.CrashMessage, e.ExitCode));
        SDK.MSLX.Events.OnServerLogReceived += (_, e) => OnLog((int)e.InstanceId, e.LogLine ?? "");
    }

    public void StartPolling()
    {
        _pollCts?.Cancel();
        _pollCts = new CancellationTokenSource();
        var token = _pollCts.Token;
        _ = Task.Run(() => PollLoopAsync(token), token);
    }

    public void StopPolling()
    {
        try { _pollCts?.Cancel(); } catch { }
        _pollCts = null;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        // 第一次同步只对齐状态，不播报，免得插件一装好就刷一串假通知
        var first = true;
        while (!ct.IsCancellationRequested)
        {
            foreach (var cfg in _rt.Settings.Current.Servers.ToList())
            {
                try
                {
                    var id = cfg.InstanceId;
                    var running = SdkServices.Life?.IsServerRunning((uint)id) ?? false;
                    var rt = _rt.RuntimeOf(id, cfg.Name);
                    rt.Name = NameOf(id, cfg.Name);

                    if (!running)
                    {
                        if (rt.Running)
                        {
                            rt.Running = false;
                            rt.Players.Clear();
                            rt.LastSeen = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                            HandleLinkDown(cfg, rt, "stop");
                        }
                        continue;
                    }

                    rt.Running = true;
                    var players = SdkServices.Life?.GetOnlinePlayers((uint)id) ?? new List<string>();
                    var next = new HashSet<string>(players, StringComparer.OrdinalIgnoreCase);
                    var prev = rt.Players.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    rt.Players.Clear();
                    foreach (var p in next) rt.Players.Add(p);
                    rt.LastSeen = DateTimeOffset.Now.ToUnixTimeMilliseconds();

                    if (!first)
                    {
                        foreach (var p in next.Where(p => !prev.Contains(p)))
                        {
                            await OnPlayerJoinAsync(cfg, p);
                        }
                        foreach (var p in prev.Where(p => !next.Contains(p)))
                        {
                            await OnPlayerQuitAsync(cfg, p);
                        }
                        if (cfg.Events.Count && prev.Count != next.Count)
                        {
                            await _rt.NotifyAsync(cfg, $"**{rt.Name}** 在线 {prev.Count} → {next.Count} 人");
                        }
                    }
                }
                catch (Exception ex)
                {
                    _rt.Log("warn", $"同步实例 {cfg.InstanceId} 状态失败：{ex.Message}");
                }
            }
            first = false;
            try { await Task.Delay(3000, ct); } catch { break; }
        }
    }

    // ---------- 启停 ----------

    private async Task OnStartedAsync(int instanceId)
    {
        var cfg = _rt.Settings.Current.FindServer(instanceId);
        if (cfg == null) return;
        var rt = _rt.RuntimeOf(instanceId, cfg.Name);
        rt.Name = NameOf(instanceId, cfg.Name);
        rt.Running = true;
        rt.LastSeen = DateTimeOffset.Now.ToUnixTimeMilliseconds();

        var was = rt.DownAt;
        var downMs = was > 0 ? DateTimeOffset.Now.ToUnixTimeMilliseconds() - was : 0;
        var restarted = was > 0 && downMs <= cfg.RestartWindow * 1000L;
        var wasClosed = rt.CloseNotified;
        rt.DownAt = 0;
        rt.CloseNotified = false;
        rt.OfflineNotified = false;
        CancelTimers(rt);

        if (restarted && !wasClosed)
        {
            if (cfg.Events.Restart) await _rt.NotifyAsync(cfg, $"**{rt.Name}** 正在重启");
            return;
        }
        if (wasClosed)
        {
            if (cfg.Events.Open) await _rt.NotifyAsync(cfg, $"**{rt.Name}** 已开服");
            else if (cfg.Events.Recover) await _rt.NotifyAsync(cfg, $"✅ **{rt.Name}** 已恢复");
            return;
        }
        if (cfg.Events.Open && !rt.OnlineNotified)
        {
            rt.OnlineNotified = true;
            await _rt.NotifyAsync(cfg, $"**{rt.Name}** 已开服");
        }
    }

    private async Task OnStoppedAsync(int instanceId, int exitCode)
    {
        var cfg = _rt.Settings.Current.FindServer(instanceId);
        if (cfg == null) return;
        var rt = _rt.RuntimeOf(instanceId, cfg.Name);
        rt.Running = false;
        rt.Players.Clear();
        rt.OnlineNotified = false;
        HandleLinkDown(cfg, rt, "stop");
        await Task.CompletedTask;
    }

    private async Task OnCrashedAsync(int instanceId, string? message, int exitCode)
    {
        var cfg = _rt.Settings.Current.FindServer(instanceId);
        if (cfg == null) return;
        var rt = _rt.RuntimeOf(instanceId, cfg.Name);
        rt.Running = false;
        rt.Players.Clear();
        rt.OnlineNotified = false;
        if (cfg.Events.Offline)
        {
            await _rt.NotifyAsync(cfg, $"⚠ **{rt.Name}** 异常中断（退出码 {exitCode}）{(string.IsNullOrWhiteSpace(message) ? "" : "：" + message)}");
        }
        HandleLinkDown(cfg, rt, "crash");
    }

    private void HandleLinkDown(ServerSection cfg, ServerRuntime rt, string reason)
    {
        rt.DownAt = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        rt.CloseNotified = false;
        rt.OfflineNotified = false;
        CancelTimers(rt);

        // 停服确认只等 15 秒：等太久看着就像「关服不提示」
        rt.CloseTimer = new CancellationTokenSource();
        var closeCt = rt.CloseTimer.Token;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(15000, closeCt); } catch { return; }
            if (rt.Running) return;
            rt.CloseNotified = true;
            if (cfg.Events.Close) await _rt.NotifyAsync(cfg, $"**{rt.Name}** 已停服");
        }, closeCt);

        rt.OfflineTimer = new CancellationTokenSource();
        var offCt = rt.OfflineTimer.Token;
        var minutes = Math.Max(1, cfg.OfflineMinutes);
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(minutes * 60000, offCt); } catch { return; }
            if (rt.Running) return;
            rt.OfflineNotified = true;
            if (cfg.Events.Offline) await _rt.NotifyAsync(cfg, $"⚠ **{rt.Name}** 已离线 {minutes} 分钟");
        }, offCt);

        _rt.Log("info", $"实例 {rt.InstanceId} 断开（{reason}）");
    }

    private static void CancelTimers(ServerRuntime rt)
    {
        try { rt.CloseTimer?.Cancel(); } catch { }
        try { rt.OfflineTimer?.Cancel(); } catch { }
        rt.CloseTimer = null;
        rt.OfflineTimer = null;
    }

    // ---------- 玩家与聊天 ----------

    private async Task OnPlayerJoinAsync(ServerSection cfg, string player)
    {
        if (cfg.Events.Join || cfg.ChatBridge)
        {
            await _rt.NotifyAsync(cfg, $"**{player}** 加入了服务器");
        }
    }

    private async Task OnPlayerQuitAsync(ServerSection cfg, string player)
    {
        if (cfg.Events.Quit)
        {
            await _rt.NotifyAsync(cfg, $"**{player}** 离开了服务器");
        }
    }

    private void OnLog(int instanceId, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;

        // 命令输出回显收集
        if (_capture.TryGetValue(instanceId, out var buf))
        {
            lock (buf) { if (buf.Count < 200) buf.Add(line); }
        }

        var cfg = _rt.Settings.Current.FindServer(instanceId);
        if (cfg == null) return;
        Scheduler.CheckAlert(_rt, cfg, line);
        var rt = _rt.RuntimeOf(instanceId, cfg.Name);

        var m = JoinRx.Match(line);
        if (m.Success)
        {
            rt.Players.Add(m.Groups[1].Value);
            _ = OnPlayerJoinAsync(cfg, m.Groups[1].Value);
            return;
        }
        m = QuitRx.Match(line);
        if (m.Success)
        {
            rt.Players.Remove(m.Groups[1].Value);
            _ = OnPlayerQuitAsync(cfg, m.Groups[1].Value);
            return;
        }

        // 死亡
        if (cfg.Events.Death)
        {
            var body = Regex.Replace(line, @"^\[[^\]]*\]\s*", "");
            body = Regex.Replace(body, @"^\[[^\]]*\]\s*:\s*", "");
            var who = body.Split(' ').FirstOrDefault() ?? "";
            if (who.Length is >= 1 and <= 16 && DeathWords.Any(w => body.Contains(w, StringComparison.OrdinalIgnoreCase)))
            {
                _ = _rt.NotifyAsync(cfg, $"**{body.Trim()}**");
                return;
            }
        }

        // 聊天转发
        if (!cfg.ChatBridge) return;
        var cm = ChatRx.Match(line);
        if (!cm.Success) cm = ChatRx2.Match(line);
        if (!cm.Success) return;
        var player = cm.Groups[1].Value;
        var text = cm.Groups[2].Value.Trim();
        if (text.Length == 0) return;
        _ = _rt.NotifyAsync(cfg, $"**{player}**：{text}");
    }

    // ---------- 控制台 ----------

    public bool SendCommand(int instanceId, string command, string by = "KOOK")
    {
        var ok = SdkServices.Console?.SendCommand((uint)instanceId, command, true) ?? false;
        if (ok) _rt.Counters.Cmds++;
        return ok;
    }

    /// <summary>发一条命令并收集接下来几秒的控制台输出，用于在 KOOK 里回显</summary>
    public async Task<(bool ok, string output, bool timeout)> SendCommandWithOutputAsync(int instanceId, string command, int waitMs = 4000)
    {
        var buf = new List<string>();
        _capture[instanceId] = buf;
        try
        {
            var ok = SdkServices.Console?.SendCommand((uint)instanceId, command, true) ?? false;
            if (!ok) return (false, "", false);
            _rt.Counters.Cmds++;
            await Task.Delay(waitMs);
            List<string> copy;
            lock (buf) copy = buf.ToList();
            // 去掉我们自己那条 "issued server command" 噪声和空行
            var lines = copy
                .Where(l => !l.Contains("issued server command", StringComparison.OrdinalIgnoreCase))
                .Select(l => Regex.Replace(l, @"^\[[^\]]*\]\s*", ""))
                .Select(l => Regex.Replace(l, @"^\[[^\]]*\]\s*:\s*", ""))
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .ToList();
            return (true, string.Join("\n", lines), lines.Count == 0);
        }
        finally
        {
            _capture.TryRemove(instanceId, out _);
        }
    }

    public bool IsRunning(int instanceId) => SdkServices.Life?.IsServerRunning((uint)instanceId) ?? false;

    public List<string> OnlinePlayers(int instanceId) => SdkServices.Life?.GetOnlinePlayers((uint)instanceId) ?? new List<string>();

    public (bool ok, string msg) StartInstance(int instanceId)
    {
        var life = SdkServices.Life; if (life == null) return (false, "实例服务还没就绪"); var r = life.StartServer((uint)instanceId, false, false);
        return (r.Item1, r.Item2 ?? "");
    }

    public bool StopInstance(int instanceId) => SdkServices.Life?.StopServer((uint)instanceId) ?? false;
}
