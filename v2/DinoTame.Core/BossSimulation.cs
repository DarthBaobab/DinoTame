namespace DinoTame.Core;

public record SimulationTeam(string Species, int Players, int PerPlayer, int TameLevel, int Levels, int Health);
public record RaidStatistics(int Trials, int Wins, long BossHealth, double MeanRounds, double MeanSurvivors,
    double TeamHealth, double TeamDamage, long BossDamage, IReadOnlyDictionary<string,double> MeanActivations)
{
    public double WinRate => (double)Wins / Trials;
}

public static partial class Duel
{
    public static IReadOnlyList<string> SimulationSpecies() => Species.Keys
        .Where(name => Eligible(new Dino(Guid.NewGuid(), name, 150))).Order().ToArray();

    public static RaidStatistics Simulate(string group, SimulationTeam input, ChatRules chat, Rules game,
        int trials, int seed, CancellationToken token = default, Action<int>? progress = null)
    {
        game.Validate();
        chat.Validate();
        if (!Bosses.ContainsKey(group) || trials is < 1 or > 1000)
            throw new ArgumentException("Bossgruppe und 1–1.000 Durchläufe wählen.");
        if (input.Players is < 1 or > 100 || input.PerPlayer < 1 || input.PerPlayer > game.DinosPerPlayer
            || input.Players * input.PerPlayer > 250)
            throw new ArgumentException($"1–100 Spieler, 1–{game.DinosPerPlayer} Dinos pro Spieler und höchstens 250 Dinos pro Team wählen.");
        if (input.TameLevel is < 1 or > 225 || input.Levels < 0 || input.Levels > game.LevelLimit || input.Health is < 1 or > 100)
            throw new ArgumentException($"Zähmlevel 1–225, Zusatzlevel 0–{game.LevelLimit} und Leben 1–100 % wählen.");
        var team = Enumerable.Range(0,input.Players * input.PerPlayer).Select(i =>
            (User: (1 + i/input.PerPlayer).ToString(), Dino: new Dino(Guid.NewGuid(),input.Species,input.TameLevel,
                input.Health,EarnedLevels:input.Levels))).ToArray();
        if (!Eligible(team[0].Dino)) throw new ArgumentException("Diese Spezies hat keine gültigen Kampfwerte.");
        var entries = team.Select(t => new Entry(t.User,t.Dino.Id)).ToArray();
        long hp = Bosses[group].Sum(b => (long)game.BossHealth(b.Health,entries));
        int wins = 0, rounds = 0, survivors = 0;
        var counts = new Dictionary<string,long>();
        var seeds = new Random(seed);
        for (int i = 0; i < trials; i++)
        {
            token.ThrowIfCancellationRequested();
            var result = Raid(group,team,chat,game,new Random(seeds.Next()),token);
            if (result.Won) wins++;
            rounds += result.Rounds;
            survivors += result.Team.Count(d => d.HpPercent > 0);
            foreach (var (name,total) in result.Activations) counts[name] = counts.GetValueOrDefault(name) + total;
            progress?.Invoke(i+1);
        }
        return new(trials,wins,hp,(double)rounds/trials,(double)survivors/trials,
            team.Sum(t => Stat(t.Dino,"Health") * input.Health / 100), team.Sum(t => Stat(t.Dino,"Damage")),
            Bosses[group].Sum(b => (long)b.Damage), counts.ToDictionary(p => p.Key,p => (double)p.Value/trials));
    }
}
