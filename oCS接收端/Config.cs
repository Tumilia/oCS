using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace OCSReceiver;

/// <summary>接收端配置（保存在 %APPDATA%\oCS\config.json，其中含密钥明文，仅保存在本机）。</summary>
public class AppConfig
{
    public string ServerUrl { get; set; } = "https://tinywebdb.appinventor.space";
    public string User { get; set; } = "";
    public string Secret { get; set; } = "";
    public string Tag { get; set; } = "";
    public int PollSeconds { get; set; } = 5;
    public bool AutoStart { get; set; } = false;
    /// <summary>接收端密码的 SHA256（小写 hex）。空字符串表示未设置密码。</summary>
    public string PasswordHash { get; set; } = "";
    /// <summary>清理策略：已展示（show=1）且超过 KeepHours 小时的条目删除。</summary>
    public int KeepHours { get; set; } = 24;
    /// <summary>清理策略：notice 最多保留最近 KeepMax 条（按 ts）。</summary>
    public int KeepMax { get; set; } = 100;
    /// <summary>用户是否已同意免责声明（首次启动展示，之后不再自动弹出；同意前不启动接收）。</summary>
    public bool DisclaimerAccepted { get; set; }

    [JsonIgnore]
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(User) && !string.IsNullOrWhiteSpace(Secret) && !string.IsNullOrWhiteSpace(Tag);

    public static string HashPassword(string plain)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(plain));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

public static class ConfigStore
{
    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "oCS");

    public static string FilePath => Path.Combine(Dir, "config.json");

    public static AppConfig Current { get; private set; } = new();

    public static bool Exists => File.Exists(FilePath);

    /// <summary>校验配置字段（设置网页保存/导入共用）。</summary>
    public static bool TryValidate(AppConfig cfg, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(cfg.ServerUrl)) { error = "请填写服务器地址。"; return false; }
        if (!cfg.ServerUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !cfg.ServerUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        { error = "服务器地址必须以 http:// 或 https:// 开头。"; return false; }
        if (string.IsNullOrWhiteSpace(cfg.User)) { error = "请填写用户名。"; return false; }
        if (string.IsNullOrWhiteSpace(cfg.Secret)) { error = "请填写 API 密钥。"; return false; }
        if (string.IsNullOrWhiteSpace(cfg.Tag)) { error = "请填写变量名（tag）。"; return false; }
        if (cfg.PollSeconds < 1 || cfg.PollSeconds > 3600) { error = "轮询间隔必须是 1～3600 之间的整数（秒）。"; return false; }
        if (cfg.KeepHours < 1 || cfg.KeepHours > 8760) { error = "保留时长必须是 1～8760 之间的整数（小时）。"; return false; }
        if (cfg.KeepMax < 10 || cfg.KeepMax > 10000) { error = "最多保留条数必须是 10～10000 之间的整数。"; return false; }
        return true;
    }

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json);
                Current = cfg ?? new AppConfig();
            }
            else
            {
                Current = new AppConfig();
            }
        }
        catch
        {
            Current = new AppConfig(); // 配置损坏时用默认值兜底，不崩溃
        }
    }

    /// <summary>
    /// 保存配置。对目录"待删除"、杀毒/安全软件瞬时锁定等异常做重试；
    /// 最终失败时返回友好错误（而不是抛异常把程序崩掉——历史教训：v1.0 保存崩溃的根因）。
    /// </summary>
    public static (bool ok, string error) TrySave(AppConfig cfg)
    {
        const int maxAttempts = 5;
        string lastError = "";
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
                Current = cfg;
                return (true, "");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lastError = ex.Message;
                if (attempt < maxAttempts) Thread.Sleep(400 * attempt);
            }
            catch (Exception ex)
            {
                return (false, "保存配置失败：" + ex.Message);
            }
        }
        return (false,
            $"配置目录无法写入（已重试 {maxAttempts} 次）：{lastError}。" +
            "常见原因：程序放在受安全软件保护的特殊目录（如含撇号的路径）下运行，" +
            "或目录被瞬时锁定。请把 publish 文件夹复制到普通路径（如 D:\\oCS接收端\\）再运行。");
    }

    /// <summary>保存配置；失败抛 OcsException（消息已友好化）。</summary>
    public static void Save(AppConfig cfg)
    {
        var (ok, err) = TrySave(cfg);
        if (!ok) throw new OcsException(err);
    }
}

/// <summary>开机自启：写 HKCU\Software\Microsoft\Windows\CurrentVersion\Run。</summary>
internal static class AutoStart
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "OCSReceiver";

    public static void Apply(bool enable)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(KeyPath, true)
                            ?? Microsoft.Win32.Registry.CurrentUser.CreateSubKey(KeyPath);
            if (key == null) return;
            if (enable)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe)) key.SetValue(ValueName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"设置开机自启失败：{ex.Message}");
        }
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue(ValueName) != null;
        }
        catch { return false; }
    }
}