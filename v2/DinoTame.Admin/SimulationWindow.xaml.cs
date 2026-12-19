using System.Windows;
using System.Windows.Controls.Primitives;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class SimulationWindow : Window
{
    private readonly Rules game;
    private readonly ChatRules chat;
    private CancellationTokenSource? active;

    public SimulationWindow(Rules game, ChatRules chat, long revision)
    {
        InitializeComponent();
        this.game = game;
        this.chat = chat;
        Info.Text = (revision == 0 ? "Lokale Chatwerte. " : $"Chatstand {revision}. ") +
            "Aktuelle Eingaben einschließlich ungespeicherter Änderungen gelten für beide Teams. Spielstände bleiben unverändert.";
        ShowGroups(false);
        var species = Duel.SimulationSpecies();
        LeftTeam.Content = new TeamInput("Team A", species, 1);
        RightTeam.Content = new TeamInput("Team B", species, Math.Min(2, game.DinosPerPlayer));
        Inputs.AddHandler(TextBoxBase.TextChangedEvent, new RoutedEventHandler(Clear));
        Inputs.AddHandler(Selector.SelectionChangedEvent, new RoutedEventHandler(Clear));
        Closed += (_, _) => active?.Cancel();
    }

    private record GroupOption(string Name, string Label);

    private void ToggleRanking(object sender, RoutedEventArgs e) =>
        ShowGroups(((ToggleButton)sender).IsChecked == true);

    private void ShowGroups(bool ranked)
    {
        string selected = Boss.SelectedValue as string ?? "Broodmother Alpha";
        var remaining = Duel.Bosses.Keys.ToHashSet();
        var options = new List<GroupOption>();
        if (ranked)
        {
            foreach (var rank in BossRank.All.Values.OrderBy(r => r.Rank))
            {
                if (!remaining.Remove(rank.Name)) continue;
                options.Add(new(rank.Name, $"{rank.Rank}. {rank.Name} · {rank.Difficulty} · {rank.Wins / 3000d:P1} Siege (Standard)"));
            }
        }
        options.AddRange(remaining.Order().Select(name => new GroupOption(name, name)));
        Boss.ItemsSource = options;
        Boss.SelectedValue = selected;
        if (Boss.SelectedIndex < 0) Boss.SelectedIndex = 0;
    }

    private void Clear(object sender, RoutedEventArgs e)
    {
        LeftResult.Text = RightResult.Text = Status.Text = "";
        Bar.Value = 0;
    }

    private static int Number(string value, string label) => int.TryParse(value, out var n)
        ? n : throw new ArgumentException($"Bitte für {label} eine ganze Zahl eingeben.");

    public sealed class TeamInput(string heading, IReadOnlyList<string> options, int count)
    {
        public string Heading => heading;
        public IReadOnlyList<string> Options => options;
        public string Species { get; set; } = "Rex";
        public string Players { get; set; } = "5";
        public string Count { get; set; } = count.ToString();
        public string Level { get; set; } = "150";
        public string Extra { get; set; } = "0";
        public string Health { get; set; } = "100";
        public SimulationTeam Read() => new(Species, Number(Players, Heading + " Spieler"),
            Number(Count, Heading + " Dinos"), Number(Level, Heading + " Zähmlevel"),
            Number(Extra, Heading + " Zusatzlevel"), Number(Health, Heading + " Leben"));
    }

    private static string Format(RaidStatistics s) =>
        $"{s.WinRate:P1} Siege ({s.Wins}/{s.Trials})\n" +
        $"Start-HP · Team {s.TeamHealth:N0} / Boss {s.BossHealth:N0}\n" +
        $"Basisschaden · Team {s.TeamDamage:N0} / Boss {s.BossDamage:N0}\n" +
        $"Ø {s.MeanRounds:N1} Runden · Ø {s.MeanSurvivors:N1} Überlebende\n" +
        string.Join("\n", s.MeanActivations.Select(a => $"{a.Key} · Ø {a.Value:N2} pro Kampf"));

    private void Stop(object sender, RoutedEventArgs e) => active?.Cancel();

    private async void Run(object sender, RoutedEventArgs e)
    {
        Clear(sender, e);
        using var source = new CancellationTokenSource();
        active = source;
        Inputs.IsEnabled = RunButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        try
        {
            var group = (string)Boss.SelectedValue;
            var trials = Number(Trials.Text, "Kämpfe");
            var seed = Number(Seed.Text, "Zufallsstartwert");
            var a = ((TeamInput)LeftTeam.Content).Read();
            var b = ((TeamInput)RightTeam.Content).Read();
            Status.Text = "Kämpfe laufen …";
            IProgress<double> progress = new Progress<double>(p => { if (active == source) Bar.Value = p; });
            RaidStatistics Compare(SimulationTeam team, int offset) =>
                Duel.Simulate(group, team, chat, game, trials, seed, source.Token,
                    i => progress.Report(offset + 50d * i / trials));
            var result = await Task.Run(() => (Compare(a, 0), Compare(b, 50)));
            source.Token.ThrowIfCancellationRequested();
            LeftResult.Text = Format(result.Item1);
            RightResult.Text = Format(result.Item2);
            Bar.Value = 100;
            Status.Text = $"Je {trials} Kämpfe · Siege sind Schätzwerte.";
        }
        catch (OperationCanceledException) { Status.Text = "Simulation abgebrochen."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            active = null;
            Inputs.IsEnabled = RunButton.IsEnabled = true;
            StopButton.IsEnabled = false;
        }
    }
}
