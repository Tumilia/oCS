using System.Diagnostics;
using System.IO;
using System.Windows;

namespace OCSReceiver;

/// <summary>状态窗口：显示连接状态、最后轮询时间、条目统计；提供手动检查/设置/日志入口。</summary>
public partial class StatusWindow : Window
{
    private readonly Poller _poller;
    public event Action? OpenSettingsRequested;

    public StatusWindow(Poller poller)
    {
        InitializeComponent();
        _poller = poller;
        UpdateInfo();
        _poller.StatusChanged += _ => Dispatcher.BeginInvoke(new Action(UpdateInfo));
    }

    private void UpdateInfo()
    {
        try
        {
            StatusText.Text = ConfigStore.Current.IsConfigured
                ? "已配置，轮询中…"
                : "⚠ 尚未配置：请打开设置填写 TinyWebDB 连接信息";
            LastPollText.Text = "最后轮询：" + _poller.LastSuccessText;
            StatsText.Text = $"notice 条目：{_poller.TotalCount}（未展示 {_poller.PendingCount}）";
            if (!string.IsNullOrEmpty(_poller.LastErrorText))
            {
                ErrorText.Text = "最近错误：" + _poller.LastErrorText;
                ErrorText.Visibility = Visibility.Visible;
            }
            else
            {
                ErrorText.Visibility = Visibility.Collapsed;
            }
        }
        catch { /* 状态窗口永不崩溃 */ }
    }

    private void CheckNowBtn_Click(object sender, RoutedEventArgs e)
    {
        _poller.TriggerNow();
        StatusText.Text = "已触发立即检查…";
    }

    private void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        OpenSettingsRequested?.Invoke();
    }

    private void LogBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (File.Exists(Logger.LogPath))
                Process.Start("explorer.exe", $"/select,\"{Logger.LogPath}\"");
            else
                Process.Start("explorer.exe", $"\"{Logger.Dir}\"");
        }
        catch { /* 忽略 */ }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}