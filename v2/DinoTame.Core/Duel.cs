using System.Text.Json;

namespace DinoTame.Core;

public static partial class Duel
{
    private static readonly Dictionary<string,JsonElement> Species = Load();
    private static Dictionary<string,JsonElement> Load()
    {
        using var stream = typeof(Duel).Assembly.GetManifestResourceStream("WildDinos.json")!;
        using var data = JsonDocument.Parse(stream);
        var catalog = new Dictionary<string,JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in data.RootElement.EnumerateArray())
            if (row.GetProperty("Name").GetString() is { Length: > 0 } name && row.GetProperty("Boss").ToString() == "")
                catalog.TryAdd(name, row.GetProperty("Stats").Clone());
        return catalog;
    }

    private static double Stat(Dino d, string key) => Stat(d, key, out _);

    private static double Stat(Dino d, string key, out double tameGrowth)
    {
        tameGrowth = 0;
        if (!Species.TryGetValue(d.Species, out var stats) || !stats.TryGetProperty(key, out var stat)) return 0;
        double Value(string k) => stat.TryGetProperty(k, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetDouble() : 0;
        tameGrowth = Value("Tame");
        return Math.Max(0, Value("Base") + Value("Wild") * d.TameLevel + tameGrowth * d.EarnedLevels);
    }

    public static double DodgeChance(Dino d)
    {
        // Most species share base speed 100. Use their speed growth as an agility modifier.
        double speed = Stat(d, "Speed", out double growth);
        double agility = speed * (1 + Math.Max(0, growth) / 2);
        return .25 * agility / (agility + 200);
    }

    public static double ExtraAttackChance(Dino d)
    {
        // Half of the 35% cap at 2500 stamina, near a level 150 Raptor.
        double ratio = Stat(d, "Stamina") / 2500;
        return .35 * ratio * ratio / (1 + ratio * ratio);
    }

    public static bool Eligible(Dino d) => d.HpPercent > 0 && Stat(d,"Health") > 0 && Stat(d,"Damage") > 0;

    public static Dino? Select(IReadOnlyList<Dino> dinos, string? id, Random? dice)
    {
        if (id != null)
        {
            var matches = ChatCommandEngine.Resolve(dinos, id);
            return matches.Length == 1 && Eligible(matches[0]) ? matches[0] : null;
        }
        var candidates = dinos.Where(Eligible).ToArray();
        if (candidates.Any(d => d.Favorite && d.HpPercent == 100))
            candidates = candidates.Where(d => d.Favorite && d.HpPercent == 100).ToArray();
        if (dice == null || candidates.Length == 0) return candidates.FirstOrDefault();
        static int Weight(Dino d) => d.HpPercent == 100 ? 10 : 1;
        int roll = dice.Next(candidates.Sum(Weight));
        return candidates.First(d => (roll -= Weight(d)) < 0);
    }

    public static string Attributes(Dino d) => $"HP {Stat(d,"Health"):0.##} · Schaden {Stat(d,"Damage"):0.##} · Tempo {Stat(d,"Speed"):0.##} · Ausdauer {Stat(d,"Stamina"):0.##} · Gewicht {Stat(d,"Weight"):0.##} · Nahrung {Stat(d,"Food"):0.##} · Sauerstoff {Stat(d,"Oxygen"):0.##} · Torpor {Stat(d,"Torpor"):0.##}";

    public static (Dino First, Dino Second, int Rounds) Fight(Dino a, Dino b, ChatRules rules, Rules game, Random dice)
    {
        if (!Eligible(a) || !Eligible(b) || a.Id == b.Id) throw new ArgumentException("Ungültige Kämpfer.");
        rules.Validate();
        double maxA = Stat(a,"Health"), maxB = Stat(b,"Health");
        double hpA = maxA * (double)a.HpPercent / 100, hpB = maxB * (double)b.HpPercent / 100;
        int rounds = 0;
        double Attack(Dino attacker, Dino defender) => Strike(attacker, defender, rules, dice);
        while (hpA > 0 && hpB > 0 && rounds < 10000)
        {
            hpB -= Attack(a,b);
            hpA -= Attack(b,a);
            rounds++;
        }
        bool draw = (hpA > 0) == (hpB > 0);
        Dino Result(Dino d, double hp, double max) => Finish(d, hp, max, draw ? 0 : hp > 0 ? rules.WinXp : -rules.LossXp, game);
        return (Result(a,hpA,maxA), Result(b,hpB,maxB), rounds);
    }

    private static double Strike(Dino attacker, Dino defender, ChatRules rules, Random dice)
        {
            double dodge = DodgeChance(defender), extra = ExtraAttackChance(attacker);
            double damage = Stat(attacker,"Damage");
            double Hit() => dice.NextDouble() < dodge ? 0 :
                damage * (dice.NextDouble() * 100 < rules.CritPercent ? rules.CritMultiplier : 1);
            return Hit() + (dice.NextDouble() < extra ? Hit() : 0);
        }
        private static Dino Finish(Dino d, double hp, double max, int xp, Rules game)
        {
            decimal percent = hp <= 0 ? 0 : Math.Min(d.HpPercent, Math.Max(0.000001m, (decimal)(100 * hp / max)));
            var changed = d with { HpPercent = percent, DeadMinutes = 0 };
            if (xp == 0) return changed;
            var leveled = changed.GainXp(xp, game);
            return (long)leveled.TameLevel + leveled.EarnedLevels <= int.MaxValue ? leveled : changed;
        }
    public static (int Winner, Dino[] Fighters) Arena(Dino[] dinos, ChatRules rules, Rules game, Random dice)
    {
        rules.Validate();
        if (dinos.Length < 2 || dinos.Any(d => !Eligible(d)) || dinos.DistinctBy(d => d.Id).Count() != dinos.Length)
            throw new ArgumentException("Ungültige Arenateilnehmer.");
        var max = dinos.Select(d => Stat(d, "Health")).ToArray();
        var hp = dinos.Select((d,i) => max[i] * (double)d.HpPercent / 100).ToArray();
        var alive = Enumerable.Range(0, dinos.Length).ToList();
        for (int round = 0; round < 10000 && alive.Count > 1; round++)
        {
            var order = alive.ToArray();
            dice.Shuffle(order);
            foreach (int attacker in order)
            {
                if (alive.Count == 1) break;
                if (hp[attacker] <= 0) continue;
                int index = dice.Next(alive.Count - 1);
                int target = alive[index] == attacker ? alive[^1] : alive[index];
                hp[target] -= Strike(dinos[attacker], dinos[target], rules, dice);
                if (hp[target] <= 0) alive.Remove(target);
            }
        }
        if (alive.Count != 1) return (-1, dinos);
        int reward = (int)Math.Min(int.MaxValue, rules.ArenaWin + (long)rules.ArenaBonus * (dinos.Length - 1));
        return (alive[0], dinos.Select((d,i) => Finish(d,hp[i],max[i],i == alive[0] ? reward : -rules.ArenaLoss,game)).ToArray());
    }
}
