using System.Windows;

namespace DinoTame.Admin;

public partial class App : Application
{
    internal static readonly WindowsLoginStore Store = new();
    internal static bool Saved { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var ip = Environment.GetEnvironmentVariable("DINOTAME_SERVER_IP");
        var pin = Environment.GetEnvironmentVariable("DINOTAME_SERVER_SHA256");
        var key = Environment.GetEnvironmentVariable("DINOTAME_ADMIN_KEY");
        Environment.SetEnvironmentVariable("DINOTAME_ADMIN_KEY", null);
        string? warning = null;
        try
        {
            if (ip != null || pin != null)
            {
                var login = new ServerLogin(ip ?? "", pin ?? "", key ?? "");
                using var check = login.Open(5);
                AdminConnection.Current = login;
            }
            else if (!string.IsNullOrWhiteSpace(key) && key.Length >= 32) AdminConnection.LocalKey = key;
            else
            {
                AdminConnection.Current = Store.Read();
                Saved = AdminConnection.Current != null;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FormatException or InvalidOperationException)
        {
            warning = "Anmeldedaten konnten nicht geladen werden. Bitte erneut eingeben.";
        }
        if (AdminConnection.Current == null && AdminConnection.LocalKey == null)
        {
            var dialog = new ConnectionWindow(warning);
            if (dialog.ShowDialog() != true) { Shutdown(); return; }
        }
        ShowDashboard();
    }

    internal void ShowDashboard()
    {
        MainWindow = new MainWindow();
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow.Show();
    }
}
