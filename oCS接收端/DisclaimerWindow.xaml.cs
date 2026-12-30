using System.Windows;

namespace OCSReceiver;

/// <summary>
/// 免责声明窗口：首次启动必须点击「我已阅读并继续」后才能继续；
/// 点击前任何关闭途径（标题栏 ✕ / Alt+F4）都会被拦截。
/// </summary>
public partial class DisclaimerWindow : Window
{
    /// <summary>用户是否已点击「我已阅读并继续」。</summary>
    public bool Accepted { get; private set; }

    public DisclaimerWindow()
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            if (!Accepted) e.Cancel = true; // 未同意前不允许关闭
        };
    }

    private void AcceptBtn_Click(object sender, RoutedEventArgs e)
    {
        Accepted = true;
        Close();
    }
}