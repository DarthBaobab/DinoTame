using System.ComponentModel;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class MainWindow : Window
{
    private readonly HttpClient client = AdminConnection.Create();
    private readonly RulesEditor editor = new();
    private readonly CancellationTokenSource lifetime = new();
    private long revision;
    private bool busy;
    private bool switching;

    private void ConfigureServer(object sender, RoutedEventArgs e)
    {
        if (busy || !ConfirmDiscard()) return;
        var dialog = new ConnectionWindow { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        dialog.Preview.Visibility = Visibility.Collapsed;
        if (dialog.ShowDialog() != true) return;
        switching = true;
        ((App)Application.Current).ShowDashboard();
        Close();
    }

    public MainWindow()
    {
        InitializeComponent();
        if (client.BaseAddress?.Scheme == "https") Title += $" · HTTPS · {client.BaseAddress.Host}";
        DataContext = editor;
        editor.PropertyChanged += (_, _) => RefreshSave();
    }

    private void RefreshSave() => SaveButton.IsEnabled = !busy && revision > 0 && editor.IsValid && editor.HasChanges;

    private void Page(object sender, RoutedEventArgs e)
    {
        bool home = ((FrameworkElement)sender).Tag as string == "home";
        Home.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        RulesPage.Visibility = RuleFooter.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        PageTitle.Text = home ? "Dashboard" : "Spielregeln";
    }

    private void OpenPlayers(object sender, RoutedEventArgs e) => new PlayersWindow { Owner = this }.ShowDialog();

    private void OpenOperations(object sender, RoutedEventArgs e) => new OperationsWindow { Owner = this }.ShowDialog();

    private void OpenChat(object sender, RoutedEventArgs e) => new ChatWindow(editor.Current) { Owner = this }.ShowDialog();

    private void OpenProfiles(object sender, RoutedEventArgs e)
    {
        var profiles = new ProfilesWindow(editor.HasChanges, editor.Current) { Owner = this };
        profiles.ShowDialog();
        if (profiles.Applied is not { } saved) return;
        revision = saved.Revision;
        editor.Load(saved.Rules);
        Connection.Text = $"Verbunden · Revision {revision}";
        Status.Text = "Profil übernommen.";
        RefreshSave();
    }

    private void Defaults(object sender, RoutedEventArgs e)
    {
        editor.ResetDefaults();
        Status.Text = "Standardwerte eingesetzt. Zum Übernehmen speichern.";
    }

    private bool ConfirmDiscard() => !editor.HasChanges || MessageBox.Show(this,
        "Ungespeicherte Änderungen verwerfen?", "DinoTame", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void LoadSettings(object sender, RoutedEventArgs e)
    {
        if (!busy && ConfirmDiscard()) await Exchange(null);
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (!busy && editor.HasChanges && editor.Current is Rules rules && revision > 0)
            await Exchange(new SettingsSnapshot(revision, rules));
    }

    private async Task Exchange(SettingsSnapshot? changes)
    {
        if (client.DefaultRequestHeaders.Authorization == null)
        {
            revision = 0;
            Connection.Text = "Lokale Vorschau";
            Status.Text = "Bitte im Hauptfenster unter „Einstellungen“ die Serververbindung prüfen.";
            RefreshSave();
            return;
        }
        busy = true;
        ServerButton.IsEnabled = ProfileButton.IsEnabled = Actions.IsEnabled = SettingsContent.IsEnabled = false;
        Status.Text = changes == null ? "Einstellungen werden geladen …" : "Änderungen werden gespeichert …";
        RefreshSave();
        try
        {
            using var response = changes == null ? await client.GetAsync("settings", lifetime.Token)
                : await client.PutAsJsonAsync("settings", changes, lifetime.Token);
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                revision = 0;
                Connection.Text = "Konflikt · Neuladen erforderlich";
                Status.Text = "Der Serverstand wurde inzwischen geändert. Deine Eingaben bleiben zur Ansicht erhalten. Bitte neu laden.";
                return;
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                revision = 0;
                Connection.Text = "Zugriff abgelehnt";
                Status.Text = "Bitte Serververbindung und Berechtigungen prüfen.";
                return;
            }
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<SettingsSnapshot>(lifetime.Token);
            if (data is not { Revision: > 0, Rules: not null })
                throw new InvalidOperationException("Der Server hat keinen gültigen Einstellungsstand geliefert.");
            data.Rules.Validate();
            revision = data.Revision;
            editor.Load(data.Rules);
            Connection.Text = $"Verbunden · Revision {revision}";
            Status.Text = changes == null ? "Einstellungen vom Server geladen." : "Änderungen gespeichert.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException
            or InvalidOperationException or ArgumentOutOfRangeException)
        {
            Connection.Text = "Verbindung prüfen";
            Status.Text = "Deine Eingaben bleiben erhalten. Bitte Server, Verbindung und ggf. Zertifikat prüfen.";
        }
        finally
        {
            busy = false;
            if (!lifetime.IsCancellationRequested)
            {
                ServerButton.IsEnabled = ProfileButton.IsEnabled = Actions.IsEnabled = SettingsContent.IsEnabled = true;
                RefreshSave();
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!switching && !ConfirmDiscard()) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        lifetime.Cancel();
        Home.Dispose();
        client.Dispose();
        base.OnClosed(e);
    }
}
