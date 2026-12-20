using System.IO.Compression;
using System.Net.WebSockets;
using System.Text;
using Newtonsoft.Json.Linq;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>
/// KOOK 网关长连接（signal 协议）。
/// s=0 事件 / s=1 握手 / s=2 心跳 / s=3 pong / s=5 要求重连 / s=6 resume。
/// </summary>
public class KookGateway
{
    private readonly KookApi _api;
    private readonly Func<JObject, Task> _onEvent;
    private readonly Action<string, string> _onStatus;

    private CancellationTokenSource? _cts;
    private Task? _runTask;
    private ClientWebSocket? _ws;
    private int _lastSn;
    private readonly object _gate = new();

    public string Status { get; private set; } = "off";
    public string LastError { get; private set; } = "";
    public string SelfId { get; set; } = "";
    public string SelfName { get; set; } = "";

    public KookGateway(KookApi api, Func<JObject, Task> onEvent, Action<string, string> onStatus)
    {
        _api = api;
        _onEvent = onEvent;
        _onStatus = onStatus;
    }

    public bool IsRunning => _runTask is { IsCompleted: false };

    private void SetStatus(string status, string extra = "")
    {
        Status = status;
        if (status == "error") LastError = extra;
        if (status == "online") LastError = "";
        _onStatus(status, extra);
    }

    public void Start()
    {
        lock (_gate)
        {
            if (IsRunning) return;
            _cts = new CancellationTokenSource();
            _runTask = Task.Run(() => RunAsync(_cts.Token));
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? task;
        lock (_gate)
        {
            cts = _cts;
            task = _runTask;
            _cts = null;
            _runTask = null;
        }
        try { cts?.Cancel(); } catch { }
        try { _ws?.Abort(); } catch { }
        if (task != null)
        {
            try { await Task.WhenAny(task, Task.Delay(3000)); } catch { }
        }
        cts?.Dispose();
        SetStatus("off");
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var retry = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                SetStatus("connecting");
                await ConnectOnceAsync(ct);
                retry = 0;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                SetStatus("error", ex.Message);
                SDK.MSLX.Logger.Error($"KOOK 连接失败：{ex.Message}", ex);
            }
            if (ct.IsCancellationRequested) break;
            var wait = Math.Min(3000 * Math.Pow(1.6, retry++), 30000);
            try { await Task.Delay((int)wait, ct); } catch { break; }
        }
        SetStatus("off");
    }

    private async Task ConnectOnceAsync(CancellationToken ct)
    {
        var data = await _api.GatewayUrlAsync();
        var url = data["url"]?.Value<string>();
        if (string.IsNullOrEmpty(url)) throw new Exception("KOOK gateway 未返回 url");

        using var ws = new ClientWebSocket();
        _ws = ws;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await ws.ConnectAsync(new Uri(url), timeout.Token);

        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();

        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            ms.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    throw new Exception("KOOK 网关已断开");
                }
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            var text = DecodeFrame(ms.ToArray(), result.MessageType == WebSocketMessageType.Text);
            if (string.IsNullOrWhiteSpace(text)) continue;

            JObject? msg;
            try { msg = JObject.Parse(text); } catch { continue; }
            var s = msg["s"]?.Value<int>() ?? -1;

            if (s == 1)
            {
                SetStatus("online");
                SDK.MSLX.Logger.Info("KOOK 网关握手成功");
                _ = Task.Run(() => HeartbeatLoopAsync(ws, heartbeatCts.Token), CancellationToken.None);
            }
            else if (s == 0)
            {
                var sn = msg["sn"]?.Value<int>();
                if (sn.HasValue) _lastSn = sn.Value;
                var d = msg["d"] as JObject;
                if (d != null)
                {
                    try { await _onEvent(d); }
                    catch (Exception ex) { SDK.MSLX.Logger.Error($"KOOK 事件处理异常：{ex.Message}", ex); }
                }
            }
            else if (s == 5)
            {
                throw new Exception("KOOK 服务端要求重连");
            }
        }
    }

    private async Task HeartbeatLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            try { await Task.Delay(30000, ct); } catch { return; }
            try
            {
                var payload = $"{{\"s\":2,\"sn\":{_lastSn}}}";
                var bytes = Encoding.UTF8.GetBytes(payload);
                await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
            }
            catch
            {
                try { ws.Abort(); } catch { }
                return;
            }
        }
    }

    /// <summary>KOOK 可能发压缩帧，先按 zlib 解，不行就当纯文本</summary>
    private static string DecodeFrame(byte[] data, bool isText)
    {
        if (data.Length == 0) return "";
        if (isText) return Encoding.UTF8.GetString(data);
        try
        {
            using var input = new MemoryStream(data);
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            z.CopyTo(output);
            return Encoding.UTF8.GetString(output.ToArray());
        }
        catch
        {
            return Encoding.UTF8.GetString(data);
        }
    }
}
