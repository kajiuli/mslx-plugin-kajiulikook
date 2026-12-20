using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MSLX.Plugin.KajiuliKook.Core;

/// <summary>KOOK 开放接口的薄封装，字段跟 KOOK 文档一致</summary>
public class KookApi
{
    private const string Base = "https://www.kookapp.cn/api/v3";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly Func<string> _token;

    public KookApi(Func<string> token) => _token = token;

    public class KookException : Exception
    {
        public int Code { get; }
        public KookException(string message, int code = 0) : base(message) => Code = code;
    }

    public async Task<JObject> CallAsync(HttpMethod method, string endpoint, object? body = null)
    {
        var token = _token();
        if (string.IsNullOrWhiteSpace(token)) throw new KookException("KOOK token 未配置");
        using var req = new HttpRequestMessage(method, Base + endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bot", token);
        if (body != null)
        {
            var json = JsonConvert.SerializeObject(body);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }
        using var res = await Http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        JObject? obj;
        try { obj = JsonConvert.DeserializeObject<JObject>(text); }
        catch { throw new KookException($"KOOK {endpoint} 返回非 JSON：{Truncate(text, 200)}"); }
        var code = obj?["code"]?.Value<int>() ?? -1;
        if (code != 0)
        {
            throw new KookException($"KOOK {endpoint} 失败 code={code} {obj?["message"]}", code);
        }
        return obj?["data"] as JObject ?? new JObject();
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];

    public Task<JObject> MeAsync() => CallAsync(HttpMethod.Get, "/user/me");

    public Task<JObject> GatewayUrlAsync() => CallAsync(HttpMethod.Get, "/gateway/index?compress=0");

    public Task<JObject> SendChannelAsync(string channelId, string content, int type = 9, string quote = "")
    {
        if (string.IsNullOrWhiteSpace(channelId)) throw new KookException("频道 ID 为空，没法发消息");
        var body = new Dictionary<string, object> { ["target_id"] = channelId, ["content"] = content, ["type"] = type };
        if (!string.IsNullOrEmpty(quote)) body["quote"] = quote;
        return CallAsync(HttpMethod.Post, "/message/create", body);
    }

    public Task<JObject> SendDmAsync(string userId, string content, int type = 9, string quote = "")
    {
        if (string.IsNullOrWhiteSpace(userId)) throw new KookException("用户 ID 为空，没法发私信");
        var body = new Dictionary<string, object> { ["target_id"] = userId, ["content"] = content, ["type"] = type };
        if (!string.IsNullOrEmpty(quote)) body["quote"] = quote;
        return CallAsync(HttpMethod.Post, "/direct-message/create", body);
    }

    public Task<JObject> DeleteMessageAsync(string msgId)
    {
        if (string.IsNullOrWhiteSpace(msgId)) throw new KookException("消息 ID 为空，没法删");
        return CallAsync(HttpMethod.Post, "/message/delete", new Dictionary<string, object> { ["msg_id"] = msgId });
    }

    public Task<JObject> GrantRoleAsync(string guildId, string userId, string roleId) =>
        CallAsync(HttpMethod.Post, "/guild-role/grant",
            new Dictionary<string, object> { ["guild_id"] = guildId, ["user_id"] = userId, ["role_id"] = roleId });

    public Task<JObject> RevokeRoleAsync(string guildId, string userId, string roleId) =>
        CallAsync(HttpMethod.Post, "/guild-role/revoke",
            new Dictionary<string, object> { ["guild_id"] = guildId, ["user_id"] = userId, ["role_id"] = roleId });

    public Task<JObject> ChannelsAsync(string guildId) =>
        CallAsync(HttpMethod.Get, $"/channel/list?guild_id={Uri.EscapeDataString(guildId)}");

    public Task<JObject> GuildsAsync() => CallAsync(HttpMethod.Get, "/guild/list");

    public Task<JObject> RolesAsync(string guildId) =>
        CallAsync(HttpMethod.Get, $"/guild-role/list?guild_id={Uri.EscapeDataString(guildId)}");
}
