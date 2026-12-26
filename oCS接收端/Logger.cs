using System.IO;

namespace OCSReceiver;

/// <summary>
/// 简单日志：追加写 %APPDATA%\oCS\ocs-receiver.log，超过 512KB 轮转为 .old。
/// 所有写入都会先脱敏：把密钥、webdb-用户-密钥 片段替换为 ***，绝不落盘密钥。
/// </summary>
public static class Logger
{
    private static readonly object Gate = new();
    private static string _secret = "";
    private static string _user = "";

    public static string Dir => ConfigStore.Dir;
    public static string LogPath => Path.Combine(Dir, "ocs-receiver.log");

    public static void Configure(string secret, string user)
    {
        _secret = secret ?? "";
        _user = user ?? "";
    }

    public static string Sanitize(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return msg;
        if (!string.IsNullOrEmpty(_secret) && !string.IsNullOrEmpty(_user))
            msg = msg.Replace($"webdb-{_user}-{_secret}", "webdb-***-***");
        if (!string.IsNullOrEmpty(_secret))
            msg = msg.Replace(_secret, "***");
        return msg;
    }

    public static void Log(string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                try
                {
                    if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 512 * 1024)
                        File.Move(LogPath, LogPath + ".old", true);
                }
                catch { /* 轮转失败不影响写日志 */ }
                File.AppendAllText(LogPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {Sanitize(msg)}{Environment.NewLine}");
            }
        }
        catch
        {
            // 日志绝不允许导致程序崩溃
        }
    }
}