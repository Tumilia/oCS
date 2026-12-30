using System.IO;
using System.Windows;

namespace OCSReceiver;

/// <summary>设置窗口（WPF）：连接信息、轮询间隔、清理策略、开机自启、接收端密码、配置导入/导出。</summary>
public partial class SettingsWindow : Window
{
    private readonly AppConfig _cfg;
    /// <summary>保存成功后触发（App 据此重启轮询）。</summary>
    public event Action? Saved;

    public SettingsWindow(AppConfig current)
    {
        InitializeComponent();
        _cfg = current;
        ServerBox.Text = current.ServerUrl;
        UserBox.Text = current.User;
        SecretBox.Password = current.Secret;
        TagBox.Text = current.Tag;
        PollBox.Text = current.PollSeconds.ToString();
        KeepHoursBox.Text = current.KeepHours.ToString();
        KeepMaxBox.Text = current.KeepMax.ToString();
        AutoStartCheck.IsChecked = AutoStart.IsEnabled();
        Loaded += (_, _) => ServerBox.Focus();
    }

    private void ShowError(string msg)
    {
        ErrorText.Text = msg;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        var server = ServerBox.Text.Trim().TrimEnd('/');
        var user = UserBox.Text.Trim();
        var secret = SecretBox.Password.Trim();
        var tag = TagBox.Text.Trim();

        if (server.Length == 0) { ShowError("请填写服务器地址。"); return; }
        if (!server.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !server.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        { ShowError("服务器地址必须以 http:// 或 https:// 开头。"); return; }
        if (user.Length == 0) { ShowError("请填写用户名。"); return; }
        if (secret.Length == 0) { ShowError("请填写 API 密钥。"); return; }
        if (tag.Length == 0) { ShowError("请填写变量名（tag）。"); return; }

        if (!int.TryParse(PollBox.Text.Trim(), out int poll) || poll < 1 || poll > 3600)
        { ShowError("轮询间隔必须是 1～3600 之间的整数（秒）。"); return; }
        if (!int.TryParse(KeepHoursBox.Text.Trim(), out int keepHours) || keepHours < 1 || keepHours > 8760)
        { ShowError("保留时长必须是 1～8760 之间的整数（小时）。"); return; }
        if (!int.TryParse(KeepMaxBox.Text.Trim(), out int keepMax) || keepMax < 10 || keepMax > 10000)
        { ShowError("最多保留条数必须是 10～10000 之间的整数。"); return; }

        var newPwd = NewPwdBox.Password;
        var newPwd2 = NewPwd2Box.Password;
        string passwordHash = _cfg.PasswordHash;
        if (newPwd.Length > 0 || newPwd2.Length > 0)
        {
            if (newPwd.Length == 0 || newPwd != newPwd2)
            { ShowError("设置新密码时，两次输入必须一致且不能为空。"); return; }
            passwordHash = AppConfig.HashPassword(newPwd);
        }

        var next = new AppConfig
        {
            ServerUrl = server,
            User = user,
            Secret = secret,
            Tag = tag,
            PollSeconds = poll,
            KeepHours = keepHours,
            KeepMax = keepMax,
            PasswordHash = passwordHash,
            AutoStart = AutoStartCheck.IsChecked == true,
            DisclaimerAccepted = _cfg.DisclaimerAccepted // 保存配置不改变免责声明同意状态
        };

        AutoStart.Apply(next.AutoStart);
        var (ok, err) = ConfigStore.TrySave(next);
        if (!ok) { ShowError(err); return; } // 保存失败不崩溃，窗口内显示原因
        Logger.Log($"设置已保存（轮询 {poll} 秒，清理 {keepHours} 小时/{keepMax} 条，自启 {next.AutoStart}）");

        Saved?.Invoke();
        Close();
    }

    private void ExportBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"oCS-config-{(string.IsNullOrWhiteSpace(_cfg.Tag) ? "default" : _cfg.Tag)}-{DateTime.Now:yyyyMMdd-HHmmss}.json",
            Filter = "oCS 配置文件 (*.json)|*.json|所有文件 (*.*)|*.*",
            Title = "导出配置（包含 API 密钥，请妥善保管）"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dlg.FileName,
                System.Text.Json.JsonSerializer.Serialize(ConfigStore.Current,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Logger.Log($"配置已导出：{dlg.FileName}");
            ShowSavedHint();
        }
        catch (Exception ex)
        {
            ShowError("导出失败：" + ex.Message);
        }
    }

    private void ImportBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "oCS 配置文件 (*.json)|*.json|所有文件 (*.*)|*.*",
            Title = "导入配置（覆盖当前全部配置；文件不含密码字段时保留当前密码）"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var body = File.ReadAllText(dlg.FileName);
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var cfg = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(doc.RootElement.GetRawText(),
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (cfg == null) { ShowError("文件内容不是有效的配置对象。"); return; }
            if (!doc.RootElement.TryGetProperty("PasswordHash", out _))
                cfg.PasswordHash = _cfg.PasswordHash; // 文件无密码字段 → 保留当前密码
            if (!doc.RootElement.TryGetProperty("DisclaimerAccepted", out _))
                cfg.DisclaimerAccepted = _cfg.DisclaimerAccepted; // 文件无免责声明字段 → 保留本机同意状态
            if (!ConfigStore.TryValidate(cfg, out var verr)) { ShowError("导入失败：" + verr); return; }
            AutoStart.Apply(cfg.AutoStart);
            var (ok, err) = ConfigStore.TrySave(cfg);
            if (!ok) { ShowError(err); return; }
            Logger.Log($"配置已导入：{dlg.FileName}");
            // 用导入后的配置刷新界面
            ServerBox.Text = cfg.ServerUrl;
            UserBox.Text = cfg.User;
            SecretBox.Password = cfg.Secret;
            TagBox.Text = cfg.Tag;
            PollBox.Text = cfg.PollSeconds.ToString();
            KeepHoursBox.Text = cfg.KeepHours.ToString();
            KeepMaxBox.Text = cfg.KeepMax.ToString();
            AutoStartCheck.IsChecked = AutoStart.IsEnabled();
            Saved?.Invoke();
            ShowSavedHint();
        }
        catch (System.Text.Json.JsonException)
        {
            ShowError("导入失败：文件不是合法 JSON。");
        }
        catch (Exception ex)
        {
            ShowError("导入失败：" + ex.Message);
        }
    }

    private void ShowSavedHint()
    {
        ErrorText.Foreground = System.Windows.Media.Brushes.Green;
        ErrorText.Text = "✅ 操作成功（记得点「保存」使配置生效；导入已即时生效）";
        ErrorText.Visibility = Visibility.Visible;
    }

    private void ShowDisclaimerBtn_Click(object sender, RoutedEventArgs e)
    {
        new DisclaimerWindow().Show();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => Close();
}