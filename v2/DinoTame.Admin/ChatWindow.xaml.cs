using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class ChatWindow : Window
{
    private readonly ChatEditor editor = new();
    private readonly ChatPreviewEditor preview = new();
    private readonly ChatApiClient api = ChatApiClient.CreateLocal();
    private readonly CancellationTokenSource lifetime = new();
    private bool busy, needsReload, hasPreview;

    private readonly Rules? game;
    private readonly RulesEditor? draft;
    public BalanceProfile? Edited { get; private set; }
    private readonly BalanceProfile? profile;
    public ChatWindow(Rules? game, BalanceProfile? profile = null)
    {
        this.game = game;
        this.profile = profile;
        InitializeComponent();
        DataContext = editor;
        PreviewInputs.DataContext = preview;
        if (profile != null)
        {
            draft = new RulesEditor();
            draft.Load(profile.Game);
            draft.PropertyChanged += (_, _) => RefreshActions();
            GamePanel.DataContext = draft;
            GamePanel.Visibility = Visibility.Visible;
            PreviewPanel.Visibility = ChannelInput.Visibility = TransportButton.Visibility =
                ReloadButton.Visibility = TransportStatus.Visibility = Visibility.Collapsed;
            Title = Heading.Text = $"Profil bearbeiten · {profile.Name}";
            Intro.Text = "Die Änderungen bleiben im Entwurf. Den Server änderst du erst mit „Profil übernehmen“.";
            ChannelHeading.Text = "Zähmung und Kampf";
            Connection.Text = "Lokaler Entwurf";
            SaveButton.Content = "Zum Vergleich";
            editor.Load(new(1, profile.Chat));
        }
        editor.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ChatEditor.Current)) InputsChanged(); };
        preview.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ChatPreviewEditor.IsValid)) InputsChanged(); };
        RefreshActions();
    }

    private void Simulate(object sender, RoutedEventArgs e)
    {
        var rules = draft == null ? game : draft.Current;
        if (rules == null || editor.Current is not ChatRules chat)
        {
            Status.Text = "Bitte zuerst die Eingaben unter Spielregeln und Chatbefehle korrigieren.";
            return;
        }
        new SimulationWindow(rules, chat, draft == null ? editor.Revision : 0) { Owner = this }.ShowDialog();
    }

    private void InputsChanged()
    {
        if (hasPreview)
        {
            hasPreview = false;
            PreviewHeading.Text = "Eingaben geändert · Vorschau erneut berechnen";
            PreviewReply.Text = PreviewEffect.Text = "";
        }
        RefreshActions();
    }

    private void RefreshActions()
    {
        if (draft != null)
        {
            SaveButton.IsEnabled = draft.IsValid && editor.IsValid && (draft.HasChanges || editor.HasChanges);
            Status.Text = draft.IsValid ? "Änderungen anschließend im Profilfenster speichern oder exportieren." : "Bitte die Spielregeln prüfen.";
            return;
        }
        SaveButton.IsEnabled = !busy && !needsReload && api.IsConfigured && editor.CanSave;
        PreviewButton.IsEnabled = !busy && api.IsConfigured && editor.IsValid && preview.IsValid;
    }

    private bool ConfirmDiscard() => Edited != null || (!editor.HasChanges && draft?.HasChanges != true) || MessageBox.Show(this,
        "Ungespeicherte Änderungen verwerfen?", "DinoTame", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void LoadSettings(object sender, RoutedEventArgs e)
    {
        if (profile != null) return;
        if (busy || !ConfirmDiscard()) return;
        await Execute(async () =>
        {
            var snapshot = await api.ReadAsync(lifetime.Token);
            var connection = await api.ReadConnectionAsync(lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            editor.Load(snapshot);
            ShowTransport(connection);
            needsReload = false;
            Status.Text = "Chat-Einstellungen geladen.";
        });
    }

    private async void RefreshTransport(object sender, RoutedEventArgs e)
    {
        new TwitchWindow { Owner = this }.ShowDialog();
        await Execute(async () =>
        {
            var connection = await api.ReadConnectionAsync(lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            ShowTransport(connection);
            Status.Text = "Twitch-Verbindungsstatus aktualisiert. Deine Einstellungen bleiben erhalten.";
        });
    }

    private void ShowTransport(ChatConnectionStatus connection)
    {
        string description = connection.State switch
        {
            "disabled" => "deaktiviert",
            "configuration-required" => "Client-ID oder Zugriffstoken fehlt/ist ungültig",
            "waiting-for-channel" => "wartet auf eine Kanal-ID",
            "another-processor" => "ein anderer Verarbeiter ist aktiv",
            "connecting" => "Verbindung wird aufgebaut",
            "connected" => "verbunden",
            "login-required" => "Bitte über Twitch-Konto neu anmelden",
            "retrying" => "Verbindung unterbrochen; erneuter Versuch folgt",
            _ => "Verarbeitung beendet"
        };
        TransportStatus.Text = $"Twitch: {description} · Stand {DateTime.Now:HH:mm:ss}";
    }

    private void Defaults(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        editor.ResetDefaults();
        Status.Text = "Standardbefehle eingesetzt. Die Kanal-ID bleibt erhalten. Zum Übernehmen speichern.";
    }

    private async void SaveSettings(object sender, RoutedEventArgs e)
    {
        if (profile != null)
        {
            if (draft?.Current is Rules gameRules && editor.Current is ChatRules chatRules)
            {
                Edited = profile with { Game = gameRules, Chat = chatRules };
                DialogResult = true;
            }
            return;
        }
        if (busy || needsReload || !editor.CanSave) return;
        var changes = editor.BuildUpdate();
        await Execute(async () =>
        {
            var snapshot = await api.SaveAsync(changes, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            editor.Load(snapshot);
            Status.Text = "Chat-Einstellungen gespeichert.";
        }, writing: true);
    }

    private async void PreviewCommand(object sender, RoutedEventArgs e)
    {
        if (busy || !editor.IsValid || !preview.IsValid) return;
        var request = preview.BuildRequest(editor.Current!);
        hasPreview = false;
        PreviewHeading.Text = "Vorschau wird berechnet …";
        PreviewReply.Text = PreviewEffect.Text = "";
        await Execute(async () =>
        {
            var result = await api.PreviewAsync(request, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            PreviewHeading.Text = ChatPreviewEditor.Describe(result);
            PreviewReply.Text = result.Reply ?? "Keine Chatantwort.";
            PreviewEffect.Text = result.WouldChangePlayer
                ? "Im echten Betrieb würde diese Aktion Spielerdaten ändern. In der Vorschau wurde nichts gespeichert."
                : "Keine Spieländerung. Es wurde nichts an Twitch gesendet.";
            hasPreview = true;
            Status.Text = "Vorschau berechnet. Ungespeicherte Befehlseinstellungen wurden berücksichtigt.";
        });
        if (!hasPreview) PreviewHeading.Text = "Vorschau konnte nicht berechnet werden";
    }

    private async Task Execute(Func<Task> action, bool writing = false)
    {
        if (busy || lifetime.IsCancellationRequested) return;
        busy = true;
        ContentArea.IsEnabled = Actions.IsEnabled = false;
        Status.Text = writing ? "Änderungen werden gespeichert …" : "Daten werden geladen …";
        RefreshActions();
        try
        {
            await action();
            if (!lifetime.IsCancellationRequested)
                Connection.Text = needsReload ? "Neuladen erforderlich" : $"Verbunden · {editor.RevisionText}";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (lifetime.IsCancellationRequested) { }
        catch (ChatApiException ex)
        {
            if (ex.StatusCode == HttpStatusCode.Conflict && writing)
            {
                needsReload = true;
                Connection.Text = "Konflikt · Neuladen erforderlich";
                Status.Text = "Die Chat-Einstellungen wurden inzwischen geändert. Deine Eingaben bleiben erhalten. Bitte neu laden.";
            }
            else if (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                needsReload = true;
                Connection.Text = "Zugriff abgelehnt";
                Status.Text = "Bitte im Hauptfenster unter „Einstellungen“ die Serververbindung prüfen.";
            }
            else
            {
                Connection.Text = "Anfrage prüfen";
                Status.Text = ex.Message;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            Connection.Text = api.IsConfigured ? "Verbindung prüfen" : "Lokale Vorschau";
            Status.Text = api.IsConfigured
                ? "Der Vorgang konnte nicht abgeschlossen werden. Deine Eingaben bleiben erhalten. Bitte die Serververbindung prüfen."
                : "Bitte im Hauptfenster unter „Einstellungen“ die Serververbindung prüfen.";
        }
        finally
        {
            busy = false;
            if (!lifetime.IsCancellationRequested)
            {
                ContentArea.IsEnabled = Actions.IsEnabled = true;
                RefreshActions();
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (busy)
        {
            e.Cancel = true;
            Status.Text = "Bitte warten, bis der laufende Vorgang abgeschlossen ist.";
        }
        else if (!ConfirmDiscard()) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        lifetime.Cancel();
        api.Dispose();
        base.OnClosed(e);
    }
}
