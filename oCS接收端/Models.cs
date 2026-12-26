using System.Text.Json.Serialization;

namespace OCSReceiver;

/// <summary>
/// 数据库中的一条呼叫。数据格式约定：
/// {"notice": { "<ts>-<随机数>": { "mess": "...", "time": 60, "show": 0, "ts": 1766000000 } }}
/// time 为正整数（秒）或 -1（一直显示直到手动关闭）；show：0=未展示，1=已展示。
/// </summary>
public class NoticeEntry
{
    [JsonPropertyName("mess")] public string Mess { get; set; } = "";
    [JsonPropertyName("time")] public int Time { get; set; } = -1;
    [JsonPropertyName("show")] public int Show { get; set; } = 0;
    [JsonPropertyName("ts")] public long Ts { get; set; }
}

/// <summary>notice 对象的根节点。按约定，notice 下按 id 分条（不是扁平对象）。</summary>
public class NoticeRoot
{
    [JsonPropertyName("notice")] public Dictionary<string, NoticeEntry> Notice { get; set; } = new();
}

/// <summary>待展示队列中的一项（带数据库条目 id，便于回写 show=1）。</summary>
public sealed record CallItem(string Id, NoticeEntry Entry);

/// <summary>业务异常：消息已被脱敏（不含密钥），可安全写日志。</summary>
public class OcsException : Exception
{
    public OcsException(string message) : base(message) { }
}