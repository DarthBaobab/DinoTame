using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class DashboardPanel : UserControl, IDisposable
{
    private readonly ChatApiClient api = ChatApiClient.CreateLocal(16);
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DashboardView? view;
    private long received;
    private bool loading, acting, started;
    private int generation;
    private record Choice(string? Name, string Label);

    public DashboardPanel()
    {
        InitializeComponent();
        Level.ItemsSource = Enumerable.Range(1,30).Select(i => i * 5);
        Level.SelectedItem = 50;
        Species.ItemsSource = Taming.Catalog(150).Select(d => d.Name).Distinct().Order().Prepend("Zufälliger Dino und Level").ToArray();
        Species.SelectedIndex = 0;
        Group.ItemsSource = BossRank.All.Values.OrderBy(r => r.Rank)
            .Select(r => new Choice(r.Name, $"{r.Name} · {r.Difficulty}")).Prepend(new(null,"PvP-Arena")).ToArray();
        Group.SelectedIndex = 0;
        timer.Tick += Tick;
        IsVisibleChanged += async (_, _) => { if (started && IsVisible) await Read(); };
    }

    private async void Start(object sender, RoutedEventArgs e)
    {
        if (started) return;
        started = true;
        timer.Start();
        await Read();
    }

    private void SpeciesChanged(object sender, SelectionChangedEventArgs e) => Level.IsEnabled = Species.SelectedIndex > 0;
    private async void Refresh(object sender, RoutedEventArgs e) => await Read();

    private async void Tick(object? sender, EventArgs e)
    {
        if (!IsVisible || acting) return;
        Times();
        if (Environment.TickCount64 - received >= 3000) await Read();
    }

    private void Times()
    {
        if (view?.Data is not { } d) return;
        long now = d.ServerTime + Environment.TickCount64 - received;
        string Left(long end) => end <= now ? "Anmeldung beendet" :
            TimeSpan.FromSeconds((end - now + 999) / 1000).ToString(end - now >= 3600000 ? @"hh\:mm\:ss" : @"mm\:ss");
        WildTime.Text = d.Encounter == null ? "Bereit" : d.Encounter.Deadline is long end ? Left(end) : "Manuelle Auswertung";
        BattleTime.Text = d.Arena?.Deadline is long finish ? Left(finish) :
            d.PauseUntil > now ? "Pause · " + Left(d.PauseUntil) : "Bereit";
        Challenge.Text = d.ChallengeUntil > now ? $"{d.Challenge} · {Left(d.ChallengeUntil)}" : "";
        bool enabled = !acting && view.Twitch.State == "connected" && d.Channel.Length > 0;
        WildAction.IsEnabled = enabled && (d.Encounter?.Deadline == null || d.Encounter.Deadline > now);
        BattleAction.IsEnabled = enabled && d.PauseUntil <= now && (d.Arena == null || d.Arena.Deadline > now);
    }

    private async Task Read()
    {
        if (loading || acting || lifetime.IsCancellationRequested) return;
        loading = true;
        int readGeneration = generation;
        try
        {
            var next = await api.DashboardAsync(lifetime.Token);
            if (acting || lifetime.IsCancellationRequested || readGeneration != generation) return;
            var d = next.Data;
            var state = next.Twitch.State switch
            {
                "connected" => "verbunden", "disabled" => "deaktiviert", "connecting" => "verbindet …",
                "waiting-for-channel" => "Kanal fehlt", "login-required" => "Anmeldung erforderlich",
                "configuration-required" => "Zugangsdaten fehlen", "another-processor" => "anderer Prozessor aktiv",
                "retrying" => "erneuter Verbindungsversuch", _ => "gestoppt"
            };
            Transport.Text = $"Twitch · {state}" + (d.Channel.Length == 0 ? "" : $"    /    Kanal {d.Channel}");
            Stamp.Text = $"Stand {DateTime.Now:HH:mm:ss} · Aktualisierung alle 3 Sekunden";
            Stats.DataContext = d;
            WildTitle.Text = d.Encounter?.Title ?? "Keine Begegnung";
            WildInfo.Text = d.Encounter?.Details ?? "90 Sekunden Teilnahmezeit";
            BattleTitle.Text = d.Arena?.Title ?? "Keine Anmeldung";
            BattleInfo.Text = d.Arena?.Details ?? "Gemeinsamer Timer für Arena und Boss";
            if (next.WinPercent is int percent) BattleInfo.Text += $"\nGeschätzte Siegchance · {percent} % aus 100 Kämpfen";
            if (view?.Data.EncounterKey != d.EncounterKey) Hunters.ItemsSource = d.Encounter?.Participants;
            if (view?.Data.ArenaKey != d.ArenaKey || d.Arena != null &&
                !d.Arena.Participants.SequenceEqual(view?.Data.Arena?.Participants ?? []))
                Fighters.ItemsSource = d.Arena?.Participants;
            WildSetup.Visibility = d.Encounter == null ? Visibility.Visible : Visibility.Collapsed;
            BattleSetup.Visibility = d.Arena == null ? Visibility.Visible : Visibility.Collapsed;
            WildAction.Content = d.Encounter == null ? "Begegnung starten" : "Jetzt auswerten";
            BattleAction.Content = d.Arena == null ? "Anmeldung starten" : "Jetzt auswerten";
            view = next;
            received = Environment.TickCount64;
            Times();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (acting || readGeneration != generation) return;
            view = null;
            received = Environment.TickCount64;
            Transport.Text = "Keine aktuellen Daten · Steuerung gesperrt";
            Stamp.Text = api.IsConfigured ? "Server und Adminzugriff prüfen." : ex.Message;
            Stats.DataContext = null;
            Hunters.ItemsSource = Fighters.ItemsSource = null;
            WildTitle.Text = BattleTitle.Text = "Stand unbekannt";
            WildInfo.Text = BattleInfo.Text = WildTime.Text = BattleTime.Text = Challenge.Text = "";
            WildAction.IsEnabled = BattleAction.IsEnabled = false;
        }
        finally
        {
            loading = false;
            if (readGeneration != generation && !acting) await Read();
        }
    }

    private async void Act(object sender, RoutedEventArgs e)
    {
        if (acting || view?.Data is not { } d) return;
        bool wild = sender == WildAction;
        var current = wild ? d.Encounter : d.Arena;
        string? target = wild ? Species.SelectedIndex == 0 ? null : Species.SelectedItem as string : ((Choice)Group.SelectedItem).Name;
        string action = current != null ? wild ? "resolve" : "finish" : wild ? "spawn" : target == null ? "arena" : "boss";
        var request = new EventRequest(d.Channel, action, wild ? d.EncounterKey : d.ArenaKey, target, (int)Level.SelectedItem);
        acting = true;
        generation++;
        Times();
        try
        {
            string start = wild ? target == null ? "Zufällige Begegnung" : $"{target} Lv. {request.Level}" : target ?? "PvP-Arena";
            string question = current == null ? $"{start} starten und im Chat ankündigen?" :
                $"{current.Title} mit {current.Participants.Length} Anmeldungen jetzt auswerten? Die Teilnahme endet sofort. Das Ergebnis wird gespeichert und im Chat angekündigt.";
            if (MessageBox.Show(Window.GetWindow(this), question, "DinoTame · Kanal " + d.Channel,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Notice.Text = "Aktion wird geprüft …";
            var reply = await api.EventAsync(request, lifetime.Token);
            Notice.Text = (reply.Applied ? "Ausgeführt · " : "Hinweis · ") + reply.Message;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Notice.Text = "Keine Bestätigung. Vor einem erneuten Versuch den aktuellen Stand prüfen."; }
        finally
        {
            acting = false;
            await Read();
        }
    }

    public void Dispose()
    {
        timer.Stop();
        lifetime.Cancel();
        api.Dispose();
    }
}
