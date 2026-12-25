using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Injection.Desktop;

static class Program
{
    public const int Port = 5000;

    // Creates a Desktop shortcut on first run (and repairs it if the program folder was moved). Never blocks startup.
    static void EnsureShortcut()
    {
        try
        {
            var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "إنتاج الحقن.lnk");
            var exe = Environment.ProcessPath!;
            var shell = Type.GetTypeFromProgID("WScript.Shell");
            if (shell is null) return;
            dynamic sh = Activator.CreateInstance(shell)!;
            if (File.Exists(link) && (string)sh.CreateShortcut(link).TargetPath == exe) return;
            var sc = sh.CreateShortcut(link);
            sc.TargetPath = exe;
            sc.WorkingDirectory = Path.GetDirectoryName(exe);
            sc.IconLocation = exe + ",0";
            sc.Description = "إدارة إنتاج ماكينات الحقن";
            sc.Save();
        }
        catch { }
    }

    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var single = new Mutex(true, "Injection.Production.Desktop", out var first);
        if (!first)
        {
            MessageBox.Show("البرنامج يعمل بالفعل.", "إنتاج الحقن", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            return;
        }
        EnsureShortcut();
        try { Application.Run(new MainForm()); }
        catch (Exception e)
        {
            MessageBox.Show("تعذر تشغيل البرنامج:\n" + e.Message, "إنتاج الحقن", MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        }
    }
}

sealed class MainForm : Form
{
    readonly string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InjectionProduction", "ServerData");
    readonly WebView2 view = new() { Dock = DockStyle.Fill };
    WebApplication? server;

    public MainForm()
    {
        Text = "الغرباوي | إدارة إنتاج ماكينات الحقن";
        Width = 1280; Height = 850; MinimumSize = new Size(900, 600);
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Controls.Add(view);
        Shown += async (_, _) => await Start();
    }

    string? AskAdminPassword()
    {
        using var f = new Form { Text = "إعداد أول تشغيل", Width = 460, Height = 270, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen, RightToLeft = RightToLeft.Yes, RightToLeftLayout = true };
        var p1 = new TextBox { UseSystemPasswordChar = true, Left = 20, Top = 70, Width = 400 };
        var p2 = new TextBox { UseSystemPasswordChar = true, Left = 20, Top = 125, Width = 400 };
        var ok = new Button { Text = "إنشاء", Left = 20, Top = 170, Width = 120, DialogResult = DialogResult.None };
        f.Controls.Add(new Label { Text = "أنشئ كلمة مرور لحساب المدير (admin): 12 حرفاً على الأقل. احتفظ بها في مكان آمن.", Left = 20, Top = 15, Width = 400, Height = 45 });
        f.Controls.Add(p1); f.Controls.Add(new Label { Text = "أعد كتابتها", Left = 20, Top = 102, Width = 400 }); f.Controls.Add(p2); f.Controls.Add(ok);
        string? result = null;
        ok.Click += (_, _) =>
        {
            if (p1.Text.Length < 12) { MessageBox.Show(f, "كلمة المرور أقل من 12 حرفاً.", "", MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign); return; }
            if (p1.Text != p2.Text) { MessageBox.Show(f, "كلمتا المرور غير متطابقتين.", "", MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign); return; }
            result = p1.Text; f.Close();
        };
        f.ShowDialog();
        return result;
    }

    async Task Start()
    {
        try
        {
            string? password = null;
            if (ServerHost.NeedsAdminPassword(dataDir))
            {
                password = AskAdminPassword();
                if (password is null) { Close(); return; }
            }
            // Loopback only: nothing else on the network can reach this server.
            server = ServerHost.Create(new[] { "--urls", $"http://127.0.0.1:{Program.Port}" }, password, dataDir);
            await server.StartAsync();

            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Path.GetDirectoryName(dataDir)!, "WebView"));
            await view.EnsureCoreWebView2Async(env);
            var web = view.CoreWebView2;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.IsStatusBarEnabled = false;
            // Keep the window on our own server; anything else opens in the normal browser.
            web.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith($"http://127.0.0.1:{Program.Port}/") && !e.Uri.StartsWith($"http://localhost:{Program.Port}/") && !e.Uri.StartsWith("about:"))
                { e.Cancel = true; Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true }); }
            };
            web.NewWindowRequested += (_, e) => { e.Handled = true; if (e.Uri.StartsWith("http")) web.Navigate(e.Uri); };
            view.Source = new Uri($"http://127.0.0.1:{Program.Port}/");
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            MessageBox.Show(
                e.InnerException is System.Net.Sockets.SocketException || e.Message.Contains("address already in use", StringComparison.OrdinalIgnoreCase)
                    ? $"المنفذ {Program.Port} مستخدم من برنامج آخر. أغلقه ثم أعد التشغيل."
                    : "تعذر بدء الخادم:\n" + e.Message,
                "إنتاج الحقن", MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            Close();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("يلزم تثبيت Microsoft Edge WebView2 Runtime من موقع مايكروسوفت ثم إعادة التشغيل.", "إنتاج الحقن", MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            Close();
        }
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (server is null) return;
        var s = server; server = null;
        e.Cancel = true; Hide();
        try { await s.StopAsync(TimeSpan.FromSeconds(10)); await s.DisposeAsync(); } catch { }
        Application.Exit();
    }
}
