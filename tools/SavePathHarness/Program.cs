using System.IO;
using System.Windows.Forms;
using OCSReceiver;
using SD = System.Drawing;

// 保存路径最小复现器：逐步执行 SettingsWindow.SaveBtn_Click 里的每个调用，
// 定位 0xe0434352 崩溃的确切来源。
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var cfg = new AppConfig
        {
            ServerUrl = "http://127.0.0.1:9", // 立即连接拒绝，不依赖外网
            User = "u", Secret = "s", Tag = "t",
            PollSeconds = 2, KeepHours = 24, KeepMax = 100, PasswordHash = ""
        };

        Step("1. ConfigStore.Save（写 config.json + 序列化）", () =>
        {
            ConfigStore.Save(cfg);
            Console.WriteLine("   config.json 存在: " + File.Exists(ConfigStore.FilePath));
            var content = File.ReadAllText(ConfigStore.FilePath);
            Console.WriteLine("   内容前 80 字: " + content.Substring(0, Math.Min(80, content.Length)));
        });

        Step("2. AutoStart.Apply(true)（写注册表）", () => AutoStart.Apply(true));
        Step("3. AutoStart.Apply(false)", () => AutoStart.Apply(false));

        Step("4. NotifyIcon.ShowBalloonTip（托盘气泡）", () =>
        {
            Exception? inner = null;
            var form = new Form();
            form.Load += (_, _) =>
            {
                try
                {
                    using var icon = new NotifyIcon { Icon = SD.SystemIcons.Application, Visible = true, Text = "t" };
                    icon.ShowBalloonTip(1000, "oCS 接收端", "设置已保存，轮询已按新配置重启。", ToolTipIcon.Info);
                    Thread.Sleep(300);
                }
                catch (Exception e) { inner = e; }
                finally { form.Close(); }
            };
            Application.Run(form);
            if (inner != null) throw inner;
        });

        Step("5. Poller.Configure ×3（模拟保存前后重启轮询）", () =>
        {
            var p = new Poller();
            p.Configure(cfg);
            Thread.Sleep(600);
            p.Configure(cfg);
            Thread.Sleep(600);
            p.Configure(new AppConfig()); // 未配置 → 停止
            p.Configure(cfg);
            Thread.Sleep(300);
            p.Configure(new AppConfig());
        });

        Step("6. ConfigStore.Load（重新读取）", () =>
        {
            ConfigStore.Save(cfg);
            ConfigStore.Load();
            Console.WriteLine("   读回 Tag=" + ConfigStore.Current.Tag);
        });

        Console.WriteLine("\n全部步骤执行完毕。");
    }

    private static void Step(string name, Action action)
    {
        Console.WriteLine(name);
        try
        {
            action();
            Console.WriteLine("   → OK");
        }
        catch (Exception ex)
        {
            Console.WriteLine("   → 异常！" + ex.GetType().FullName + ": " + ex.Message);
            Console.WriteLine(ex.StackTrace);
            if (ex.InnerException != null)
                Console.WriteLine("内部异常: " + ex.InnerException);
        }
        Console.WriteLine();
    }
}