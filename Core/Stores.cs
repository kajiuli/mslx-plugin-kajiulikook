using System.Text.Encodings.Web;
using System.Text.Json;

namespace MSLX.Plugin.KajiuliKook.Core;

public class Binding
{
    public string KookId { get; set; } = "";
    public string KookName { get; set; } = "";
    public string Mc { get; set; } = "";
    public string McUuid { get; set; } = "";
    public long At { get; set; }
}

/// <summary>KOOK 账号 ↔ 游戏名 绑定（data/bindings.json，格式与旧版本一致）</summary>
public class BindStore
{
    private readonly string _path;
    private readonly object _lock = new();
    private List<Binding> _list = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public BindStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "bindings.json");
        try
        {
            if (File.Exists(_path))
            {
                _list = JsonSerializer.Deserialize<List<Binding>>(File.ReadAllText(_path), Json) ?? new List<Binding>();
            }
        }
        catch { _list = new List<Binding>(); }
    }

    private void Flush()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_list, Json));
            if (File.Exists(_path)) File.Delete(_path);
            File.Move(tmp, _path);
        }
        catch (Exception ex)
        {
            SDK.MSLX.Logger.Warn($"保存绑定失败：{ex.Message}");
        }
    }

    public List<Binding> All()
    {
        lock (_lock) return _list.ToList();
    }

    public Binding? ByKook(string kookId)
    {
        lock (_lock) return _list.FirstOrDefault(b => b.KookId == kookId);
    }

    public Binding? ByMc(string mc)
    {
        var key = (mc ?? "").ToLowerInvariant();
        lock (_lock) return _list.FirstOrDefault(b => b.Mc.ToLowerInvariant() == key);
    }

    /// <summary>一个 KOOK 只绑一个玩家，一个玩家也只被一个 KOOK 绑（后绑覆盖先绑）</summary>
    public Binding Bind(string kookId, string kookName, string mc, string mcUuid = "")
    {
        lock (_lock)
        {
            _list.RemoveAll(b => b.KookId == kookId || b.Mc.Equals(mc, StringComparison.OrdinalIgnoreCase));
            var rec = new Binding
            {
                KookId = kookId,
                KookName = kookName ?? "",
                Mc = mc,
                McUuid = mcUuid ?? "",
                At = DateTimeOffset.Now.ToUnixTimeMilliseconds()
            };
            _list.Add(rec);
            Flush();
            return rec;
        }
    }

    public bool Unbind(string kookId)
    {
        lock (_lock)
        {
            var n = _list.RemoveAll(b => b.KookId == kookId);
            if (n > 0) Flush();
            return n > 0;
        }
    }
}

public class ClaimedOrder
{
    public string UserId { get; set; } = "";
    public long At { get; set; }
    public string Plan { get; set; } = "";
}

/// <summary>已用过的订单号（data/claimed-orders.json）</summary>
public class OrderStore
{
    private readonly string _path;
    private readonly object _lock = new();
    private Dictionary<string, ClaimedOrder> _map = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public OrderStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "claimed-orders.json");
        try
        {
            if (File.Exists(_path))
            {
                _map = JsonSerializer.Deserialize<Dictionary<string, ClaimedOrder>>(File.ReadAllText(_path), Json)
                       ?? new Dictionary<string, ClaimedOrder>();
            }
        }
        catch { _map = new Dictionary<string, ClaimedOrder>(); }
    }

    private void Flush()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_map, Json));
            if (File.Exists(_path)) File.Delete(_path);
            File.Move(tmp, _path);
        }
        catch (Exception ex)
        {
            SDK.MSLX.Logger.Warn($"保存订单记录失败：{ex.Message}");
        }
    }

    public ClaimedOrder? Get(string orderNo)
    {
        var key = (orderNo ?? "").Trim();
        if (key.Length == 0) return null;
        lock (_lock) return _map.TryGetValue(key, out var v) ? v : null;
    }

    public int Count
    {
        get { lock (_lock) return _map.Count; }
    }

    public void Mark(string orderNo, string userId, string plan)
    {
        var key = (orderNo ?? "").Trim();
        if (key.Length == 0) return;
        lock (_lock)
        {
            _map[key] = new ClaimedOrder { UserId = userId, Plan = plan, At = DateTimeOffset.Now.ToUnixTimeMilliseconds() };
            Flush();
        }
    }

    public bool Forget(string orderNo)
    {
        lock (_lock)
        {
            var ok = _map.Remove((orderNo ?? "").Trim());
            if (ok) Flush();
            return ok;
        }
    }
}
