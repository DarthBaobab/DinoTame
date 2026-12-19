using DinoTame.Core;

internal static class BalanceReport
{
    public static void Hunt()
    {
        var chat = ChatRules.Defaults();
        var targets = Enumerable.Range(1,30).Select(i => Taming.Catalog(i*5).ToArray()).ToArray();
        foreach (int count in new[] { 1, 3, 5, 10 })
        {
            var random = new Random(42);
            var dice = new Random(43);
            var hunters = Enumerable.Range(1,count).Select(i => new PlayerSnapshot(1,
                new Player(i.ToString(),"user"+i,"User",Player.StartingPaste), [])).ToArray();
            int kills = 0;
            long meat = 0;
            const int trials = 5000;
            for (int i = 0; i < trials; i++)
            {
                var options = targets[random.Next(targets.Length)];
                var round = new TamingRound(options[random.Next(options.Length)],[],null,chat.HuntCost,chat.HpPerMeat);
                foreach (var hunter in hunters)
                    round = Taming.Evaluate(GameCommand.Hunt,["!kill"],hunter,round,dice,"basic",chat).Next!;
                long loot = Taming.Resolve(round,dice).Scores!.Values.Sum(s => s.Meat);
                if (loot > 0) kills++;
                meat += loot;
            }
            Console.WriteLine($"{count} Jäger · {kills}/{trials} erlegt · {meat} Fleisch · {meat/(double)(trials*count):F2} je Teilnahme");
        }
    }
    private static (string User, Dino Dino)[] Roster(int index, int count)
    {
        string[] species = ["Allosaurus", "Baryonyx", "Carnotaurus", "Direwolf", "Raptor",
            "Rex", "Spino", "Therizinosaur", "Triceratops"];
        var selection = new Random(42000 + index);
        return Enumerable.Range(0, count).Select(i =>
            ((i % 5 + 1).ToString(), new Dino(Guid.NewGuid(), species[selection.Next(species.Length)],
                selection.Next(75, 226)))).ToArray();
    }

    public static void Rank()
    {
        var chat = ChatRules.Defaults();
        var game = new Rules();
        var teams = Enumerable.Range(0, 100).Select(i => Roster(i, 15)).ToArray();
        var results = Duel.Bosses.Keys.AsParallel().WithDegreeOfParallelism(Math.Min(8, Environment.ProcessorCount))
            .Select(group =>
            {
                var wins = new int[3];
                decimal remaining = 0;
                for (int size = 0; size < wins.Length; size++)
                for (int i = 0; i < teams.Length; i++)
                {
                    var team = teams[i][..(5 * (size + 1))];
                    var seeds = new Random(10000 + i);
                    for (int trial = 0; trial < 10; trial++)
                    {
                        var result = Duel.Raid(group, team, chat, game, new Random(seeds.Next()));
                        if (result.Won) wins[size]++;
                        remaining += result.Team.Average(d => d.HpPercent);
                    }
                }
                return (group, wins, hp: Math.Round(remaining / 3000, 2));
            }).ToArray();
        Console.WriteLine("Boss;Siege5;Siege10;Siege15;RestHPProzent");
        foreach (var row in results.OrderByDescending(r => r.wins.Sum()).ThenByDescending(r => r.hp)
            .ThenBy(r => r.group, StringComparer.Ordinal))
            Console.WriteLine(FormattableString.Invariant($"{row.group};{row.wins[0]};{row.wins[1]};{row.wins[2]};{row.hp:F2}"));
    }

    public static void CompareRosters()
    {
        var chat = ChatRules.Defaults();
        var rules = new Rules();
        Console.WriteLine("| Boss | Dinos | Siege gesamt | 0 | 1–9 | 10–40 | 41–49 | 50 |");
        Console.WriteLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (int count in new[] { 10, 15 })
        foreach (string group in new[] { "Broodmother Alpha", "Dragon Beta", "Dragon Alpha" })
        {
            var totals = new int[5];
            int wins = 0;
            for (int index = 0; index < 100; index++)
            {
                // Dieselben Besetzungen für alle Bosse. Bei 15 Dinos kommen fünf weitere hinzu.
                var team = Roster(index, count);
                var seeds = new Random(10000 + index);
                int won = Enumerable.Range(0, 50).Count(_ =>
                    Duel.Raid(group, team, chat, rules, new Random(seeds.Next())).Won);
                totals[won switch { 0 => 0, < 10 => 1, <= 40 => 2, < 50 => 3, _ => 4 }]++;
                wins += won;
            }
            Console.WriteLine($"| {group} | {count} | {wins}/5000 | {string.Join(" | ", totals)} |");
        }
    }

    public static void Run()
    {
        var chat = ChatRules.Defaults();
        var rules = new Rules();
        string[] groups = ["Broodmother Gamma", "Broodmother Beta", "Broodmother Alpha",
            "Dragon Gamma", "Dragon Beta", "Dragon Alpha"];
        Console.WriteLine("Siege je 100 Kämpfe, Startwert 42, volle HP, keine Zusatzlevel");
        Console.WriteLine("| Spieler × Dinos | " + string.Join(" | ", groups) + " |");
        Console.WriteLine("|---|" + string.Concat(groups.Select(_ => "---:|")));
        foreach (var species in new[] { "Rex", "Raptor" })
        foreach (int level in new[] { 50, 100, 150, 225 })
        foreach (int count in new[] { 1, 2, 3 })
        {
            var input = new SimulationTeam(species, 5, count, level, 0, 100);
            var wins = groups.Select(g => Duel.Simulate(g, input, chat, rules, 100, 42).Wins);
            Console.WriteLine($"| 5 × {count} {species} L{level} | " + string.Join(" | ", wins) + " |");
        }

        // Je fünf Spieler bringen zwei Rex und drei Raptoren pro Belegungsrunde mit.
        string[] roster = ["Rex", "Raptor", "Rex", "Raptor", "Raptor"];
        foreach (int players in new[] { 5, 10 })
        foreach (int count in new[] { 1, 2, 3 })
        {
            var team = Enumerable.Range(0, players * count).Select(i =>
                ((i % players + 1).ToString(), new Dino(Guid.NewGuid(), roster[(i + i / players) % roster.Length], 150))).ToArray();
            int Wins(string group)
            {
                var seeds = new Random(42);
                return Enumerable.Range(0, 100).Count(_ =>
                    Duel.Raid(group, team, chat, rules, new Random(seeds.Next())).Won);
            }
            Console.WriteLine($"| {players} × {count} Mix L150 | " + string.Join(" | ", groups.Select(Wins)) + " |");
        }
    }
}
