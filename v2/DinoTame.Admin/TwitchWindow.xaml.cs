using System.Diagnostics;
using System.Windows;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class TwitchWindow : Window
{
    private readonly ChatApiClient api = ChatApiClient.CreateLocal(20);
    private readonly CancellationTokenSource lifetime = new();

    public TwitchWindow()
    {
        InitializeComponent();
        Closed += (_, _) => { lifetime.Cancel(); api.Dispose(); };
        Loaded += async (_, _) => await Execute(new("status"));
    }

    private async void SignIn(object sender, RoutedEventArgs e) => await Execute(new("start", Client.Text.Trim()));

    private async void SignOut(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Chat trennen und lokale Anmeldung löschen? Die Freigabe bei Twitch bleibt bestehen.",
            Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes) await Execute(new("forget"));
    }

    private async Task Execute(LoginRequest request)
    {
        Start.IsEnabled = Forget.IsEnabled = Client.IsEnabled = false;
        var token = lifetime.Token;
        bool enabled = true;
        try
        {
            var view = await api.LoginAsync(request, token);
            token.ThrowIfCancellationRequested();
            if (request.Action == "status") Client.Text = view.ClientId;
            if (view.State == "pending")
            {
                Code.Text = view.Code;
                Info.Text = "Code auf www.twitch.tv/activate bestätigen. Lass dieses Fenster bis zur Bestätigung offen.";
                try { Process.Start(new ProcessStartInfo("https://www.twitch.tv/activate?public=true&device-code=" +
                    Uri.EscapeDataString(view.Code)) { UseShellExecute = true }); }
                catch { Info.Text = "Öffne www.twitch.tv/activate und gib den Code ein."; }
                while (view.State == "pending")
                {
                    await Task.Delay(TimeSpan.FromSeconds(view.Interval), token);
                    view = await api.LoginAsync(new("poll", Attempt: view.Attempt), token);
                }
            }
            enabled = view.State != "disabled";
            Info.Text = view.State switch
            {
                "disabled" => "Twitch ist deaktiviert. Starte DinoTame mit -EnableTwitch.",
                "idle" => "Kein Konto angemeldet.",
                "saved" => $"Anmeldung für Twitch-ID {view.UserId} gespeichert. Token werden automatisch erneuert.",
                "manual" => "Manuelles Token aktiv. Melde dich für die automatische Erneuerung an.",
                "invalid" => "Client-ID prüfen und Anmeldung neu starten.",
                "rejected" => "Freigabe abgelaufen oder abgelehnt. Bitte Client-ID und Berechtigungen prüfen.",
                _ => "Twitch-Verbindung oder lokale Speicherung fehlgeschlagen. Bitte erneut versuchen."
            };
            if (view.State is "saved" or "manual" && (await api.ReadConnectionAsync(token)).State == "login-required")
                Info.Text += " Der Chat benötigt eine neue Anmeldung.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch { Info.Text = "Server nicht erreichbar oder Zugriff verweigert."; }
        finally
        {
            Code.Text = "";
            Start.IsEnabled = Forget.IsEnabled = Client.IsEnabled = enabled;
        }
    }
}
