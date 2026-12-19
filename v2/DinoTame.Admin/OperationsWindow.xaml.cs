using System.Windows;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class OperationsWindow : Window
{
    private readonly ChatApiClient api = ChatApiClient.CreateLocal(90);
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<long?> cursors = [null];
    private long? next;
    private string query = "", category = "";

    public OperationsWindow()
    {
        InitializeComponent();
        Newer.IsEnabled = Older.IsEnabled = false;
    }

    private async void LoadLog(object sender, RoutedEventArgs e) => await ShowPage(0, null);
    private async void NextPage(object sender, RoutedEventArgs e) => await ShowPage(cursors.Count, next);
    private async void PriorPage(object sender, RoutedEventArgs e) => await ShowPage(cursors.Count - 2, cursors[^2]);

    private async Task ShowPage(int index, long? before)
    {
        Heading.Text = "Spielereignisse";
        LogPanel.Visibility = Visibility.Visible;
        BackupPanel.Visibility = Visibility.Collapsed;
        var term = Query.Text.Trim();
        var type = Category.SelectedIndex > 0 ? (string)Category.SelectedItem : "";
        if (term != query || type != category) { index = 0; before = null; }
        await Execute(async () =>
        {
            var page = await api.EventsAsync(term, type, before, lifetime.Token);
            query = term;
            category = type;
            cursors.RemoveRange(index, cursors.Count - index);
            cursors.Add(before);
            next = page.HasMore ? page.Items[^1].Id : null;
            Category.ItemsSource = page.Categories.Prepend("Alle Ereignisse").ToArray();
            Category.SelectedItem = type == "" ? "Alle Ereignisse" : type;
            LogTable.ItemsSource = page.Items.Select(item => new
            {
                Time = item.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss"),
                item.Category,
                Player = item.UserId == null ? "–" : $"{item.Login}\n{item.UserId}",
                Details = item.Message + (item.DinoId == null ? "" : $"\n{item.DinoId}")
            }).ToArray();
            if (page.Items.Length > 0) LogTable.ScrollIntoView(LogTable.Items[0]);
            Newer.IsEnabled = index > 0;
            Older.IsEnabled = page.HasMore;
            Status.Text = page.Items.Length == 0 ? "Keine passenden Ereignisse." :
                $"Seite {index+1} · {page.Items.Length} Einträge · neueste zuerst";
        });
    }

    private async void LoadBackups(object sender, RoutedEventArgs e) => await ShowBackups(false);
    private async void CreateBackup(object sender, RoutedEventArgs e) => await ShowBackups(true);

    private async Task ShowBackups(bool create)
    {
        Heading.Text = "Datenbank-Backups";
        LogPanel.Visibility = Visibility.Collapsed;
        BackupPanel.Visibility = Visibility.Visible;
        await Execute(async () =>
        {
            var status = await api.BackupsAsync(create, lifetime.Token);
            Schedule.Text = $"Alle {status.IntervalMinutes} Minuten · letzte {status.Keep} automatische Sicherungen";
            Folder.Text = status.Folder;
            BackupTable.ItemsSource = status.Files.Select(file => new
            {
                Time = file.Created.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss"),
                Kind = file.Kind switch { "manual" => "Manuell", "upgrade" => "Vor Upgrade", _ => "Automatisch" },
                Size = $"{file.Bytes / 1048576d:N2} MiB",
                file.Name
            }).ToArray();
            if (status.Files.Length > 0) BackupTable.ScrollIntoView(BackupTable.Items[0]);
            Status.Text = (create ? "Manuelle Sicherung erstellt und geprüft. " : "") +
                (status.Error ?? $"{status.Files.Length} Sicherungen verfügbar.");
        });
    }

    private async Task Execute(Func<Task> action)
    {
        ContentArea.IsEnabled = false;
        Status.Text = "Anfrage läuft …";
        try { await action(); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException) { Status.Text = "Zeitüberschreitung. Vor einem erneuten Versuch bitte aktualisieren."; }
        catch (Exception ex) { Status.Text = $"Kein aktueller Stand. {ex.Message}"; }
        finally { ContentArea.IsEnabled = true; }
    }

    protected override void OnClosed(EventArgs e)
    {
        lifetime.Cancel();
        api.Dispose();
        base.OnClosed(e);
    }
}
