using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace OCSReceiver;

/// <summary>
/// TinyWebDB（tinywebdb.appinventor.space 及兼容服务器）客户端。
/// 协议（与 App Inventor TinyWebDB 组件一致）：
///   读：POST {ServerUrl}/webdb-{User}-{Secret}/getvalue     表单 tag=xxx
///       返回 ["VALUE", tag, 值字符串]；值字符串为 "" 表示该 tag 不存在。
///   写：POST {ServerUrl}/webdb-{User}-{Secret}/storeavalue  表单 tag=xxx&value=JSON文本
///   凭据错误时服务器返回 HTTP 404。
/// 所有异常消息均已脱敏（不含密钥），可安全展示/写日志。
/// </summary>
public sealed class TinyDbClient : IDisposable
{
    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        WriteIndented = false
    };

    private readonly HttpClient _http;

    public string ServerUrl { get; }
    public string User { get; }
    public string Secret { get; }
    public string Tag { get; }

    public TinyDbClient(AppConfig cfg)
    {
        ServerUrl = (cfg.ServerUrl ?? "").TrimEnd('/');
        User = cfg.User ?? "";
        Secret = cfg.Secret ?? "";
        Tag = cfg.Tag ?? "";
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    /// <summary>数据库地址（含密钥，切勿写入日志或界面）。</summary>
    public string ServiceUrl => $"{ServerUrl}/webdb-{User}-{Secret}";

    private string Sanitize(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return msg;
        if (!string.IsNullOrEmpty(Secret) && !string.IsNullOrEmpty(User))
            msg = msg.Replace($"webdb-{User}-{Secret}", "webdb-***-***");
        if (!string.IsNullOrEmpty(Secret))
            msg = msg.Replace(Secret, "***");
        return msg;
    }

    private static string Truncate(string s, int max = 120)
    {
        if (string.IsNullOrEmpty(s)) return "(空)";
        s = s.Replace('\r', ' ').Replace('\n', ' ');
        return s.Length <= max ? s : s.Substring(0, max) + "…";
    }

    /// <summary>读取 tag 的值（原始 JSON 文本）；tag 不存在时返回 null。</summary>
    public async Task<string?> GetValueAsync(string tag, CancellationToken ct)
    {
        string text;
        try
        {
            using var content = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("tag", tag)
            });
            using var resp = await _http.PostAsync(ServiceUrl + "/getvalue", content, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new OcsException("HTTP 404：用户名或密钥不正确（数据库地址不存在），请检查设置");
            resp.EnsureSuccessStatusCode();
            text = await resp.Content.ReadAsStringAsync(ct);
        }
        catch (OcsException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new OcsException("读取失败：" + Sanitize(ex.Message));
        }

        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 3)
                throw new OcsException("服务器返回格式异常（应为 [\"VALUE\", tag, 值]）：" + Truncate(text));
            var v = doc.RootElement[2];
            var s = v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
            return string.IsNullOrEmpty(s) ? null : s;
        }
        catch (OcsException) { throw; }
        catch (JsonException)
        {
            throw new OcsException("服务器返回内容不是 JSON：" + Truncate(text));
        }
    }

    /// <summary>把 JSON 文本写入 tag（整体覆盖）。</summary>
    public async Task StoreValueAsync(string tag, string jsonValue, CancellationToken ct)
    {
        try
        {
            using var content = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("tag", tag),
                new KeyValuePair<string, string>("value", jsonValue)
            });
            using var resp = await _http.PostAsync(ServiceUrl + "/storeavalue", content, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new OcsException("HTTP 404：用户名或密钥不正确（数据库地址不存在），请检查设置");
            resp.EnsureSuccessStatusCode();
        }
        catch (OcsException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new OcsException("写入失败：" + Sanitize(ex.Message));
        }
    }

    /// <summary>
    /// 把读回的原始文本解析为 NoticeRoot。
    /// 空 → 空的 {"notice":{}}；非法 JSON → 抛 OcsException（调用方应放弃本轮写入，避免覆盖坏数据）。
    /// </summary>
    public static NoticeRoot ParseRoot(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new NoticeRoot();
        try
        {
            var root = JsonSerializer.Deserialize<NoticeRoot>(raw, JsonOpts);
            if (root == null) return new NoticeRoot();
            root.Notice ??= new Dictionary<string, NoticeEntry>();
            return root;
        }
        catch (JsonException)
        {
            throw new OcsException("数据库中的内容不是合法 JSON（应为 {\"notice\":{…}} 格式），本轮不写入，请人工检查");
        }
    }

    public void Dispose() => _http.Dispose();
}