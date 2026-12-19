using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class PlayersWindow : Window
{
    private readonly PlayerEditor editor = new();
    private readonly PlayerApiClient api = PlayerApiClient.CreateLocal();
    private readonly ObservableCollection<PlayerSummary> results = new();
    private readonly CancellationTokenSource lifetime = new();
    private PlayerSummary? selected;
    private string activeQuery = "";
    private int offset;
    private bool hasMore;
    private bool busy;
    private bool changingSelection;
    private bool needsReload;

    public PlayersWindow()
    {
        InitializeComponent();
        DataContext = editor;
        PlayerList.ItemsSource = results;
        editor.PropertyChanged += (_, _) => RefreshActions();
    }

    private void RefreshActions()
    {
        SaveButton.IsEnabled = !busy && !needsReload && api.IsConfigured && editor.CanSave;
        ReloadButton.IsEnabled = !busy && api.IsConfigured && editor.HasPlayer;
        PreviousButton.IsEnabled = !busy && offset > 0;
        NextButton.IsEnabled = !busy && hasMore;
    }

    private void NewPlayer(object sender, RoutedEventArgs e)
    {
        if (busy || !ConfirmDiscard()) return;
        var dialog = new CreatePlayerWindow(api) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Created is not PlayerSnapshot snapshot) return;
        editor.Load(snapshot);
        needsReload = false;
        selected = null;
        PlayerList.SelectedItem = null;
        Query.Text = snapshot.Player.TwitchUserId;
        results.Clear();
        offset = 0;
        hasMore = false;
        selected = new PlayerSummary(snapshot.Revision, snapshot.Player, 0);
        results.Add(selected);
        PlayerList.SelectedItem = selected;
        PageInfo.Text = "Neu angelegter Spieler";
        Connection.Text = "Verbunden · Lokaler Server";
        Status.Text = "Spieler angelegt. Du kannst jetzt Ressourcen bearbeiten.";
        RefreshActions();
    }

    private async void LoadPlayers(object sender, RoutedEventArgs e) => await SearchPage("", 0);
    private async void SearchPlayers(object sender, RoutedEventArgs e) => await SearchPage(Query.Text.Trim(), 0);
    private async void PreviousPage(object sender, RoutedEventArgs e) => await SearchPage(activeQuery, Math.Max(0, offset - PlayerApiClient.PageSize));
    private async void NextPage(object sender, RoutedEventArgs e) => await SearchPage(activeQuery, offset + PlayerApiClient.PageSize);

    private async void SearchOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await SearchPage(Query.Text.Trim(), 0);
    }

    private async Task SearchPage(string query, int requestedOffset)
    {
        if (query.Length > 128)
        {
            Status.Text = "Die Suche darf höchstens 128 Zeichen enthalten.";
            return;
        }
        await Execute(async () =>
        {
            var page = await api.SearchAsync(query, requestedOffset, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            changingSelection = true;
            try
            {
                results.Clear();
                foreach (var item in page.Items) results.Add(item);
                selected = results.SingleOrDefault(item => item.Player.TwitchUserId == editor.TwitchUserId);
                PlayerList.SelectedItem = selected;
            }
            finally { changingSelection = false; }
            activeQuery = query;
            offset = page.Offset;
            hasMore = page.HasMore;
            PageInfo.Text = page.Items.Count == 0 ? "Keine Treffer" : $"Treffer {offset + 1}–{offset + page.Items.Count}";
            Status.Text = page.Items.Count == 0 ? "Keine Spieler gefunden. Bitte den Suchtext prüfen."
                : "Trefferliste geladen. Einen Spieler für Details auswählen.";
            if (needsReload && editor.HasPlayer) Status.Text += " Für den bearbeiteten Spieler ist Neuladen erforderlich.";
        });
    }

    private async void SelectPlayer(object sender, SelectionChangedEventArgs e)
    {
        if (changingSelection || busy || PlayerList.SelectedItem is not PlayerSummary target) return;
        if (target.Player.TwitchUserId == editor.TwitchUserId) { selected = target; return; }
        if (!ConfirmDiscard()) { RestoreSelection(); return; }
        bool success = await Execute(async () =>
        {
            var snapshot = await api.ReadAsync(target.Player.TwitchUserId, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            editor.Load(snapshot);
            selected = target;
            needsReload = false;
            Status.Text = "Spieler und Dino-Sammlung geladen.";
        });
        if (!success && !lifetime.IsCancellationRequested) RestoreSelection();
    }

    private void RestoreSelection()
    {
        changingSelection = true;
        try { PlayerList.SelectedItem = selected; }
        finally { changingSelection = false; }
    }

    private bool ConfirmDiscard() => !editor.HasChanges || MessageBox.Show(this,
        "Ungespeicherte Spieleränderungen verwerfen?", "DinoTame", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void ReloadPlayer(object sender, RoutedEventArgs e)
    {
        if (busy || !editor.HasPlayer || !ConfirmDiscard()) return;
        await Execute(async () =>
        {
            var snapshot = await api.ReadAsync(editor.TwitchUserId, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            editor.Load(snapshot);
            UpdateSummary(snapshot);
            needsReload = false;
            Status.Text = "Aktueller Spielerstand geladen.";
        });
    }

    private async void SavePlayer(object sender, RoutedEventArgs e)
    {
        if (busy || needsReload || !editor.CanSave) return;
        var changes = editor.BuildUpdate();
        await Execute(async () =>
        {
            var snapshot = await api.SaveAsync(editor.TwitchUserId, changes, lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            editor.Load(snapshot);
            UpdateSummary(snapshot);
            needsReload = false;
            Status.Text = "Änderungen gespeichert. Die Sammlung und die Zuschauerzeit bleiben erhalten.";
        }, writing: true);
    }

    private void UpdateSummary(PlayerSnapshot snapshot)
    {
        int index = results.ToList().FindIndex(item => item.Player.TwitchUserId == snapshot.Player.TwitchUserId);
        if (index < 0) return;
        changingSelection = true;
        try
        {
            selected = new PlayerSummary(snapshot.Revision, snapshot.Player, snapshot.Dinos.Count);
            results[index] = selected;
            PlayerList.SelectedItem = selected;
        }
        finally { changingSelection = false; }
    }

    private async Task<bool> Execute(Func<Task> action, bool writing = false)
    {
        if (busy || lifetime.IsCancellationRequested) return false;
        busy = true;
        Browser.IsEnabled = Actions.IsEnabled = false;
        Status.Text = writing ? "Änderungen werden gespeichert …" : "Daten werden geladen …";
        RefreshActions();
        try
        {
            await action();
            Connection.Text = needsReload ? "Spieler neu laden erforderlich" : "Verbunden · Lokaler Server";
            return true;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return false; }
        catch (ObjectDisposedException) when (lifetime.IsCancellationRequested) { return false; }
        catch (PlayerApiException ex)
        {
            if (ex.StatusCode == HttpStatusCode.Conflict && writing)
            {
                needsReload = true;
                Connection.Text = "Konflikt · Neuladen erforderlich";
                Status.Text = "Der Spielerstand wurde inzwischen geändert. Deine Eingaben bleiben erhalten. Bitte den Spieler neu laden.";
            }
            else if (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                needsReload = true;
                Connection.Text = "Zugriff abgelehnt";
                Status.Text = "Bitte im Hauptfenster unter „Einstellungen“ die Serververbindung prüfen.";
            }
            else
            {
                if (ex.StatusCode == HttpStatusCode.NotFound && writing) needsReload = true;
                Connection.Text = "Anfrage prüfen";
                Status.Text = ex.Message;
            }
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            Connection.Text = api.IsConfigured ? "Verbindung prüfen" : "Lokale Vorschau";
            Status.Text = api.IsConfigured
                ? "Die Daten konnten nicht übertragen werden. Deine Eingaben bleiben erhalten. Bitte die Serververbindung prüfen und erneut versuchen."
                : "Bitte im Hauptfenster unter „Einstellungen“ die Serververbindung prüfen.";
            return false;
        }
        finally
        {
            busy = false;
            if (!lifetime.IsCancellationRequested)
            {
                Browser.IsEnabled = Actions.IsEnabled = true;
                RefreshActions();
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!ConfirmDiscard()) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        lifetime.Cancel();
        api.Dispose();
        base.OnClosed(e);
    }
}
