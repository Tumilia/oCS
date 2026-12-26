using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
// 本项目同时引用了 WPF 与 WinForms（托盘图标），Color/Button 等类型有歧义，用别名消歧
using WButton = System.Windows.Controls.Button;
using WColor = System.Windows.Media.Color;

namespace OCSReceiver;

/// <summary>
/// 呼叫墙窗口：单个置顶窗口内堆叠显示多条呼叫卡片（与网页接收端"呼叫墙"同款样式，一个窗口足矣）。
/// 显示规则：
///   time &gt; 0（强制显示）：time 秒内不可关闭（✕ 禁用 / Esc 拦截 / Alt+F4 拦截）；
///                          时间到后卡片【保留】并转为可手动关闭（不自动消失）。
///   time &lt;= 0（仅展示，含历史 -1）：随时可手动关闭，不自动关闭。
/// 所有卡片都被手动关闭后窗口自动关闭；新呼叫到达时由 App 重新创建。
/// </summary>
public partial class CallWallWindow : Window
{
    private sealed class Card
    {
        public Border Container { get; set; } = null!;
        public TextBlock? CountdownText { get; set; }
        public TextBlock? HintText { get; set; }
        public WButton? CloseBtn { get; set; }
        public int Duration { get; set; }              // >0 强制显示；<=0 仅展示
        public bool Expired { get; set; }              // 强制显示的卡片：倒计时已结束（转为可关闭）
        public DateTime Start { get; } = DateTime.Now;
    }

    private readonly List<Card> _cards = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public CallWallWindow()
    {
        InitializeComponent();
        MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 60);
        _timer.Tick += (_, _) => Tick();
        // 有"强制显示期内"的卡片时，拦截一切关闭途径（Alt+F4 等系统级关闭同样拦截）；
        // 强制期已过或全部为"仅展示"卡片时才允许关闭
        Closing += (_, e) =>
        {
            if (HasActiveForced())
            {
                e.Cancel = true;
                UpdateCloseButton();
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !HasActiveForced()) Close();
        };
        Loaded += (_, _) => { Activate(); Topmost = true; };
    }

    /// <summary>是否存在"强制显示期内"（倒计时未结束）的卡片。</summary>
    private bool HasActiveForced() => _cards.Any(c => c.Duration > 0 && !c.Expired);

    /// <summary>✕ 按钮可用性：有强制显示期内的卡片时禁用。</summary>
    private void UpdateCloseButton()
    {
        bool blocked = HasActiveForced();
        CloseWallBtn.IsEnabled = !blocked;
        CloseWallBtn.ToolTip = blocked
            ? "有强制显示期内的呼叫，暂不可关闭（时间到后自动变为可关闭）"
            : "关闭本窗口（已展示的呼叫不会重复弹出）";
    }

    /// <summary>加入一条呼叫卡片。</summary>
    public void AddCall(NoticeEntry entry)
    {
        bool forced = entry.Time > 0;

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = entry.Mess,
            FontSize = 30,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(WColor.FromRgb(0x7C, 0x2D, 0x12))
        });

        var card = new Card { Duration = forced ? entry.Time : 0 };

        if (forced)
        {
            card.CountdownText = new TextBlock
            {
                FontSize = 14,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 12, 0, 0),
                Foreground = new SolidColorBrush(WColor.FromRgb(0xB4, 0x53, 0x09))
            };
            panel.Children.Add(card.CountdownText);

            card.HintText = new TextBlock
            {
                Text = "强制显示中 · 此期间不可手动关闭",
                FontSize = 11,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = new SolidColorBrush(WColor.FromRgb(0xB4, 0x53, 0x09)),
                Opacity = 0.8
            };
            panel.Children.Add(card.HintText);

            // 关闭按钮：强制期内隐藏，时间到后显示
            card.CloseBtn = MakeCloseButton(card);
            card.CloseBtn.Visibility = Visibility.Collapsed;
            panel.Children.Add(card.CloseBtn);
        }
        else
        {
            // 仅展示：随时可手动关闭，不自动关闭
            card.CloseBtn = MakeCloseButton(card);
            panel.Children.Add(card.CloseBtn);
            card.HintText = new TextBlock
            {
                Text = "仅展示 · 可手动关闭，不自动关闭",
                FontSize = 11,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = new SolidColorBrush(WColor.FromRgb(0xB4, 0x53, 0x09)),
                Opacity = 0.8
            };
            panel.Children.Add(card.HintText);
        }

        card.Container = new Border
        {
            BorderBrush = new SolidColorBrush(WColor.FromRgb(0xEA, 0x58, 0x0C)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(WColor.FromRgb(0xFF, 0xFB, 0xEB)),
            Padding = new Thickness(18, 16, 18, 16),
            Margin = new Thickness(0, 0, 0, 10),
            Child = panel
        };

        _cards.Add(card);
        WallPanel.Children.Add(card.Container);
        UpdateCloseButton();
        if (!_timer.IsEnabled) _timer.Start();
        Tick();
    }

    private WButton MakeCloseButton(Card card)
    {
        var btn = new WButton
        {
            Content = "✕ 关闭",
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Padding = new Thickness(16, 4, 16, 4),
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        btn.Click += (_, _) => RemoveCard(card);
        return btn;
    }

    private void RemoveCard(Card card)
    {
        _cards.Remove(card);
        WallPanel.Children.Remove(card.Container);
        UpdateCloseButton();
        if (_cards.Count == 0) { Close(); return; }
        if (!HasActiveForced()) _timer.Stop();
    }

    private void Tick()
    {
        bool anyActive = false;
        for (int i = _cards.Count - 1; i >= 0; i--)
        {
            var c = _cards[i];
            if (c.Duration <= 0) continue;   // 仅展示的卡片不倒计时
            if (c.Expired) continue;         // 强制期已过的卡片：保留，等手动关闭
            anyActive = true;

            int remain = c.Duration - (int)(DateTime.Now - c.Start).TotalSeconds;
            if (remain <= 0)
            {
                // 时间到：卡片保留，转为可手动关闭（不自动消失）
                c.Expired = true;
                c.CountdownText!.Text = "⏰ 时间到 · 可关闭";
                c.HintText!.Text = "强制显示期已结束";
                c.CloseBtn!.Visibility = Visibility.Visible;
                continue;
            }
            c.CountdownText!.Text = $"剩余时间 {remain / 60:00}:{remain % 60:00}";
        }
        UpdateCloseButton();
        if (!anyActive) _timer.Stop();
    }

    private void CloseWallBtn_Click(object sender, RoutedEventArgs e)
    {
        if (HasActiveForced()) { UpdateCloseButton(); return; } // 双保险
        Close();
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            try { DragMove(); } catch { /* 忽略 */ }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}