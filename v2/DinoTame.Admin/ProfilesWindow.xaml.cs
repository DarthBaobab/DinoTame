using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DinoTame.Core;
using Microsoft.Win32;

namespace DinoTame.Admin;

public partial class ProfilesWindow : Window
{
    private sealed record Entry(string Kind, BalanceProfile Profile, string? FileName = null);
    private readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DinoTame", "Profiles");
    private readonly ChatApiClient api = ChatApiClient.CreateLocal();
    private readonly CancellationTokenSource lifetime = new();
    private readonly bool hasDraft;
    private readonly Rules? draft;
    private SettingsBundle? current, proposed;
    private Entry? imported;
    private Entry? edited;
    private Entry? previous;
    private string PreviousPath => Path.Combine(folder, "previous.json");
    private bool applying;
    public SettingsSnapshot? Applied { get; private set; }
    private Entry? Selected => Choices.SelectedItem as Entry;

    public ProfilesWindow(bool hasDraft, Rules? draft)
    {
        InitializeComponent();
        this.hasDraft = hasDraft;
        this.draft = draft;
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, "DinoTame · Profile",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void Reload(object sender, RoutedEventArgs e)
    {
        Panel.IsEnabled = false;
        var old = Selected;
        current = null;
        try
        {
            current = await api.ReadBundleAsync(lifetime.Token);
            Status.Text = hasDraft && draft == null ? "Ungültige Eingaben im Hauptfenster können nicht gespeichert werden."
                : "Serverstand geladen. Import und Speichern ändern den Server nicht.";
        }
        catch (Exception ex) { Status.Text = $"Nur lokale Profile verfügbar. {ex.Message}"; }
        finally { Panel.IsEnabled = true; }
        if (!lifetime.IsCancellationRequested) Fill(old);
    }

    private void Fill(Entry? select = null)
    {
        var items = new List<Entry>();
        if (current != null)
        {
            items.Add(new("Server", BalanceProfile.Capture("Aktuelle Einstellungen", current)));
            if (hasDraft && draft != null && Applied == null)
                items.Add(new("Ungespeicherte Spielregeln", BalanceProfile.Capture("Entwurf", current) with { Game = draft }));
        }
        if (imported != null) items.Add(imported);
        if (edited != null) items.Add(edited);
        items.AddRange(BalanceProfile.Templates().Select(p => new Entry("Vorlage",p)));
        int skipped = 0;
        try
        {
            if (previous == null && File.Exists(PreviousPath))
            {
                try { previous = new("Wiederherstellung", BalanceProfile.Read(PreviousPath)); }
                catch (Exception) { skipped++; }
            }
            if (previous != null) items.Add(previous);
            if (Directory.Exists(folder))
                foreach (string file in Directory.EnumerateFiles(folder, "*.json").Order())
                {
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out _)) continue;
                    try { items.Add(new("Lokal", BalanceProfile.Read(file), file)); }
                    catch (Exception) { skipped++; }
                }
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        if (skipped > 0) Status.Text += $" · {skipped} ungültige oder nicht lesbare Profile übersprungen.";
        Choices.ItemsSource = items;
        Choices.SelectedItem = items.FirstOrDefault(x => select != null && (select.FileName != null
            ? x.FileName == select.FileName : x.Kind == select.Kind && x.Profile.Name == select.Profile.Name)) ?? items[0];
        Choices.ScrollIntoView(Choices.SelectedItem);
    }

    private void SelectProfile(object sender, SelectionChangedEventArgs e)
    {
        if (Selected == null) return;
        ProfileName.Text = Selected.Kind == "Server" ? "" : Selected.Profile.Name;
        IncludeCommands.IsChecked = false;
        Preview();
    }

    private void OptionsChanged(object sender, RoutedEventArgs e) => Preview();

    private void Preview()
    {
        if (Selected is not { } entry) return;
        Heading.Text = entry.Profile.Name;
        DeleteButton.IsEnabled = entry.FileName != null;
        ApplyButton.IsEnabled = false;
        Changes.ItemsSource = null;
        proposed = null;
        if (current == null)
        {
            Revisions.Text = "Kein Serververgleich verfügbar";
            Count.Text = "Zum Übernehmen den Server verbinden und neu laden.";
            return;
        }
        Revisions.Text = $"Serverstand · Spielregeln {current.Game.Revision} · Chat {current.Chat.Revision}";
        proposed = entry.Profile.Prepare(current, IncludeCommands.IsChecked == true);
        var changes = ProfileChange.Compare(current, proposed);
        Changes.ItemsSource = changes;
        Count.Text = changes.Count == 0 ? "Keine Unterschiede zum Server" : $"{changes.Count} Änderungen gegenüber dem Server";
        ApplyButton.IsEnabled = changes.Count > 0;
    }

    private void Edit(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry) return;
        if (edited != null && entry != edited && !Confirm("Den bisherigen lokalen Entwurf ersetzen?")) return;
        var dialog = new ChatWindow(entry.Profile.Game, entry.Profile) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Edited == null) return;
        edited = new("Entwurf · noch nicht gespeichert", dialog.Edited);
        Fill(edited);
        Status.Text = "Entwurf bereit. Befehle und Zähmmodus bei Bedarf separat zur Übernahme auswählen.";
    }

    private void Import(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "DinoTame-Profil (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var profile = BalanceProfile.Read(dialog.FileName);
            imported = new("Import · noch nicht gespeichert", profile);
            Fill(imported);
            Status.Text = "Import geprüft. Zum Behalten lokal speichern oder nach Vergleich übernehmen.";
        }
        catch (Exception ex) { Status.Text = $"Import abgelehnt. {ex.Message}"; }
    }

    private void Export(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry) return;
        var dialog = new SaveFileDialog { Filter = "DinoTame-Profil (*.json)|*.json", DefaultExt = ".json",
            FileName = "DinoTame-Profil.json", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            entry.Profile.Write(dialog.FileName, true);
            Status.Text = "Auswahl einschließlich Chatbefehlen und Rechten exportiert. Keine Kanalbindung oder Zugangsdaten.";
        }
        catch (Exception ex) { Status.Text = $"Export fehlgeschlagen. {ex.Message}"; }
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry) return;
        try
        {
            var profile = entry.Profile with { Name = ProfileName.Text.Trim() };
            profile.Validate();
            var existing = Choices.Items.Cast<Entry>().FirstOrDefault(x => x.FileName != null &&
                x.Profile.Name.Equals(profile.Name, StringComparison.OrdinalIgnoreCase));
            if (existing != null && !Confirm($"Lokales Profil „{existing.Profile.Name}“ ersetzen?")) return;
            Directory.CreateDirectory(folder);
            string path = existing?.FileName ?? Path.Combine(folder, $"{Guid.NewGuid():N}.json");
            profile.Write(path, existing != null);
            if (entry == imported) imported = null;
            if (entry == edited) edited = null;
            Status.Text = $"„{profile.Name}“ lokal gespeichert.";
            Fill(new("Lokal",profile,path));
        }
        catch (Exception ex) { Status.Text = $"Speichern fehlgeschlagen. {ex.Message}"; }
    }

    private void Delete(object sender, RoutedEventArgs e)
    {
        if (Selected is not { FileName: not null } entry ||
            !Confirm($"Lokales Profil „{entry.Profile.Name}“ löschen? Der Server bleibt unverändert.")) return;
        try
        {
            File.Delete(entry.FileName);
            Status.Text = "Lokales Profil gelöscht.";
            Fill();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async void Apply(object sender, RoutedEventArgs e)
    {
        if (current == null || proposed == null || Selected == null || !ApplyButton.IsEnabled || applying) return;
        string warning = hasDraft && Applied == null ? "\nUngespeicherte Spielregeln im Hauptfenster werden ersetzt." : "";
        if (IncludeCommands.IsChecked == true) warning += "\nAuch Befehle, Berechtigungen und Zähmmodus werden übernommen.";
        if (!Confirm($"„{Selected.Profile.Name}“ mit {Changes.Items.Count} Änderungen auf dem Server aktivieren?{warning}")) return;
        applying = true;
        Panel.IsEnabled = false;
        try
        {
            var backup = BalanceProfile.Capture("Vorheriger Serverstand", current);
            var saved = await api.ApplyBundleAsync(proposed, lifetime.Token);
            Applied = saved.Game;
            previous = new("Wiederherstellung", backup);
            try
            {
                Directory.CreateDirectory(folder);
                backup.Write(PreviousPath, true);
                Status.Text = "Profil aktiviert. Der vorherige Serverstand ist lokal zur Wiederherstellung verfügbar.";
            }
            catch (Exception)
            {
                Status.Text = "Profil aktiviert. Vorheriger Stand nur in diesem Fenster verfügbar. Bitte bei Bedarf exportieren.";
            }
            current = saved;
            Fill();
        }
        catch (Exception ex)
        {
            current = null;
            Preview();
            Status.Text = $"Serverstand neu laden. {ex.Message}";
        }
        finally { applying = false; Panel.IsEnabled = true; }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (applying) e.Cancel = true;
        else if (edited != null && !Confirm("Den noch nicht lokal gespeicherten Profilentwurf verwerfen?")) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        lifetime.Cancel();
        api.Dispose();
        base.OnClosed(e);
    }
}
