using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class MainWindow : Window
{
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:5178/"), Timeout = TimeSpan.FromSeconds(5)
    };
    private readonly List<TextBox> inputs = new();
    private long revision;

    public MainWindow()
    {
        InitializeComponent();
        string[] labels = {
            "Bosskampf · Referenzspieler", "Dinos pro Spieler", "Zusätzliche Boss-HP je Referenzgruppe (%)",
            "Heilung pro Zuschauerstunde (%)", "Heilung pro Fleisch (%)", "Wiederbelebung nach Zuschauerstunden",
            "XP für das erste Level", "XP-Anstieg pro Level (%)", "Maximale Erfahrungslevel"
        };
        foreach (var label in labels)
        {
            int i = inputs.Count;
            Fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var caption = new TextBlock { Text = label };
            var box = new TextBox { MaxLength = 6 };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            Grid.SetRow(caption, i);
            Grid.SetRow(box, i);
            Grid.SetColumn(box, 1);
            Fields.Children.Add(caption);
            Fields.Children.Add(box);
            inputs.Add(box);
            box.TextChanged += (_, _) => RefreshPreview();
        }
        ShowRules(new Rules());
    }

    private void ShowRules(Rules r)
    {
        int[] values = { r.ReferencePlayers, r.DinosPerPlayer, r.ExtraHpPercent,
            r.HourlyHealing, r.MeatHealing, r.ReviveHours, r.FirstLevelXp, r.GrowthPercent, r.LevelLimit };
        for (int i = 0; i < inputs.Count; i++) inputs[i].Text = values[i].ToString();
    }

    private Rules? ReadRules()
    {
        int[] v = inputs.Select(b => int.TryParse(b.Text, out int n) ? n : -1).ToArray();
        var r = new Rules(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8]);
        try { r.Validate(); return r; }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private void RefreshPreview()
    {
        var r = ReadRules();
        SaveButton.IsEnabled = r != null && revision > 0;
        Preview.Text = r == null ? "Bitte die Zahlenwerte prüfen." :
            $"Bossleben bei 5 Spielern: {r.BossMultiplier(5):P0}   ·   bei 10: {r.BossMultiplier(10):P0}   ·   bei 20: {r.BossMultiplier(20):P0}";
    }

    private void Defaults(object sender, RoutedEventArgs e)
    {
        ShowRules(new Rules());
        Status.Text = "Standardwerte geladen. Zum Übernehmen speichern.";
    }

    private async void LoadSettings(object sender, RoutedEventArgs e) => await Exchange(null);

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (ReadRules() is Rules r && revision > 0) await Exchange(new SettingsSnapshot(revision, r));
    }

    private async Task Exchange(SettingsSnapshot? changes)
    {
        string? key = Environment.GetEnvironmentVariable("DINOTAME_ADMIN_KEY");
        if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
        {
            Status.Text = "Lokale Vorschau · DINOTAME_ADMIN_KEY fehlt oder ist zu kurz.";
            return;
        }
        Actions.IsEnabled = Fields.IsEnabled = false;
        try
        {
            client.DefaultRequestHeaders.Authorization = new("Bearer", key);
            using var response = changes == null ? await client.GetAsync("settings")
                : await client.PutAsJsonAsync("settings", changes);
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                revision = 0;
                Status.Text = "Die Einstellungen wurden bereits geändert. Bitte neu laden.";
                return;
            }
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<SettingsSnapshot>() ?? throw new InvalidOperationException();
            revision = data.Revision;
            ShowRules(data.Rules);
            Status.Text = $"Serverstand {revision} · " + (changes == null ? "Geladen" : "Gespeichert");
        }
        catch (Exception ex)
        {
            Status.Text = "Verbindung prüfen · " + ex.Message;
        }
        finally
        {
            Actions.IsEnabled = Fields.IsEnabled = true;
            RefreshPreview();
        }
    }
}
