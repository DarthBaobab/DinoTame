using System.ComponentModel;
using System.Net;
using System.Net.Http;
using System.Windows;

namespace DinoTame.Admin;

public partial class ConnectionWindow : Window
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly ServerLogin? current = AdminConnection.Current;

    public ConnectionWindow(string? warning = null)
    {
        InitializeComponent();
        Server.Text = current?.Server ?? "";
        Pin.Text = current?.Fingerprint ?? "";
        Remember.IsChecked = App.Saved;
        Forget.IsEnabled = App.Saved || warning != null;
        if (current != null) KeyLabel.Text = "Admin-Schlüssel · bei gleichem Server für bisherigen Schlüssel leer lassen";
        Info.Text = warning ?? (current == null ? "Beim ersten Verbinden die Angaben aus der Servereinrichtung eintragen."
            : $"Aktuelle Sitzung mit {current.Server} · HTTPS");
        Closed += (_, _) => { lifetime.Cancel(); Secret.Clear(); };
    }

    private void OpenPreview(object sender, RoutedEventArgs e) => DialogResult = true;
    private async void Test(object sender, RoutedEventArgs e) => await Verify(false);
    private async void Apply(object sender, RoutedEventArgs e) => await Verify(true);

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Gespeicherte Anmeldung aus Windows löschen? Die laufende Sitzung bleibt erhalten.",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            App.Store.Delete();
            Remember.IsChecked = App.Saved = Forget.IsEnabled = false;
            Info.Text = "Anmeldung entfernt. Beim nächsten Start fragt DinoTame wieder nach den Zugangsdaten.";
        }
        catch (Win32Exception) { Info.Text = "Windows konnte die Anmeldung nicht löschen."; }
    }

    private async Task Verify(bool apply)
    {
        string server = Server.Text.Trim();
        string pin = Pin.Text.Trim().Replace(":", "").ToUpperInvariant();
        string key = Secret.Password.Trim();
        if (key.Length == 0 && current != null && current.Server == server &&
            string.Equals(current.Fingerprint, pin, StringComparison.OrdinalIgnoreCase)) key = current.Key;
        var login = new ServerLogin(server, pin, key);
        Fields.IsEnabled = Preview.IsEnabled = Connect.IsEnabled = false;
        Info.Text = "Zertifikat und Zugriff werden geprüft …";
        try
        {
            await login.Test(lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            Info.Text = "HTTPS-Verbindung erfolgreich. Der Admin-Schlüssel wurde akzeptiert.";
            if (!apply) return;
            bool save = Remember.IsChecked == true;
            if (save) App.Store.Save(login);
            else if (App.Saved) App.Store.Delete();
            App.Saved = save;
            AdminConnection.Current = login;
            AdminConnection.LocalKey = null;
            DialogResult = true;
        }
        catch (Win32Exception) { Info.Text = "Windows konnte die gespeicherte Anmeldung nicht ändern. Speicheroption prüfen."; }
        catch (InvalidOperationException) { Info.Text = "IPv4-Adresse, Fingerabdruck und 64-stelligen Admin-Schlüssel prüfen."; }
        catch (OperationCanceledException) { Info.Text = "Zeitüberschreitung. Server und Firewall prüfen."; }
        catch (HttpRequestException ex)
        {
            Info.Text = ex.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Der Admin-Schlüssel wurde abgelehnt.",
                HttpStatusCode.Forbidden => "Die IP dieses PCs ist auf dem Server nicht freigegeben.",
                _ when ex.HttpRequestError == HttpRequestError.SecureConnectionError =>
                    "Zertifikat abgelehnt. Fingerabdruck, Server-IP und Gültigkeit an der VM prüfen.",
                _ => "Server nicht erreichbar. Adresse, Dienst und Firewall prüfen."
            };
        }
        catch { Info.Text = "Der Server hat keine gültigen DinoTame-Einstellungen geliefert."; }
        finally { Fields.IsEnabled = Preview.IsEnabled = Connect.IsEnabled = true; }
    }
}
