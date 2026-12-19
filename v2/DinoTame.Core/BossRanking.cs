namespace DinoTame.Core;

public sealed record BossRank(int Rank, string Name, int Wins)
{
    public int Tier => Rank switch { <= 15 => 1, <= 27 => 2, <= 34 => 3, <= 41 => 4, _ => 5 };
    public string Difficulty => Tier switch
    {
        1 => "Leicht", 2 => "Normal", 3 => "Schwer", 4 => "Extrem", _ => "Legendär"
    };

    // Keep the first four JSON keys compatible with existing server settings.
    public int RewardXp(ChatRules rules) => Tier switch
    {
        1 => rules.MiniXp,
        2 => rules.GammaXp,
        3 => rules.BetaXp,
        4 => rules.AlphaXp,
        5 => rules.LegendaryXp,
        _ => throw new InvalidOperationException("Unbekannte Bossstufe.")
    };

    public static IReadOnlyDictionary<string, BossRank> All { get; } = Load();

    private static Dictionary<string, BossRank> Load()
    {
        using var reader = new StreamReader(typeof(BossRank).Assembly.GetManifestResourceStream("Bossranking.csv")!);
        reader.ReadLine();
        var ranks = new Dictionary<string, BossRank>();
        while (reader.ReadLine() is string line)
        {
            var fields = line.Split(';');
            int wins = int.Parse(fields[1]) + int.Parse(fields[2]) + int.Parse(fields[3]);
            ranks.Add(fields[0], new(ranks.Count + 1, fields[0], wins));
        }
        return ranks;
    }
}
