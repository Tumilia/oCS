using System.Windows;

namespace OCSReceiver;

/// <summary>密码验证小对话框。返回 (是否点击确定, 输入的密码)。</summary>
public partial class PasswordPromptWindow : Window
{
    public string Password { get; private set; } = "";

    public PasswordPromptWindow(string prompt)
    {
        InitializeComponent();
        PromptText.Text = prompt;
        Loaded += (_, _) => PwdBox.Focus();
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
        Password = PwdBox.Password;
        DialogResult = true;
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    /// <summary>在拥有者窗口上弹出；返回是否点击了确定（密码正确与否由调用方比对）。</summary>
    public static bool Ask(Window? owner, string prompt, out string password)
    {
        var win = new PasswordPromptWindow(prompt);
        if (owner != null) win.Owner = owner;
        var ok = win.ShowDialog() == true;
        password = win.Password;
        return ok;
    }
}