using System.Text.Json;

namespace DinoTame.Core;

public record WildDino(string Name, int Level, double Health, double Torpor, double Food);
public record Attempt(string User, int Tier, int Weapon, int Quality, bool Hunting = false, string? Login = null);
public record TamingRound(WildDino Target, Attempt[] Entries, long? EndsMs = null, int HuntCost = 1, int HpPerMeat = 250);
public record Contribution(decimal Damage = 0, decimal Torpor = 0, long Meat = 0);
public record TamingResult(ChatEvaluation Outcome, TamingRound? Next = null, Dictionary<string,Dino>? Winners = null,
    Dictionary<string,Contribution>? Scores = null);

public static class Taming
{
    private static readonly string[] Types = ["basic","simple","regular","superior","exceptional","extraordinary"];
    private static readonly int[] Costs = [1,10,25,50,100,220];
    private static readonly (string Name,int Damage,int Torpor,int Uses)[] Weapons =
    [
        ("Holzknüppel",5,20,40), ("Steinschleuder",14,19,40), ("Bogen",20,90,50),
        ("Armbrust",35,160,100), ("Compoundbogen",35,122,55), ("Flinte",26,220,70),
        ("Bogen",55,0,50), ("Armbrust",95,0,100), ("Compoundbogen",175,0,55), ("Flinte",62,0,70)
    ];

    public static ChatEvaluation SetKibble(string[] words)
    {
        string choice = words.Length == 1 ? "basic" : words[1].ToLowerInvariant();
        int tier = Array.IndexOf(Types, choice);
        if (words.Length > 2 || tier < 0) return new("invalid", $"Verwendung: {words[0]} <{string.Join('|', Types)}>");
        return new("applied", $"Dein Standard-Kibble ist {choice} ({Costs[tier]} Eierpaste pro Versuch).", Kibble: choice);
    }

    public static WildDino Spawn(Random dice)
    {
        int level = dice.Next(1,31) * 5;
        var choices = Catalog(level).ToArray();
        return choices[dice.Next(choices.Length)];
    }

    public static IEnumerable<WildDino> Catalog(int level)
    {
        using var stream = typeof(Taming).Assembly.GetManifestResourceStream("WildDinos.json")!;
        using var json = JsonDocument.Parse(stream);
        foreach (var row in json.RootElement.EnumerateArray())
        {
            string? species = row.GetProperty("Name").GetString();
            if (string.IsNullOrWhiteSpace(species) || row.GetProperty("Boss").ToString() != ""
                || !row.GetProperty("Maps").EnumerateArray().Any(m => !string.IsNullOrWhiteSpace(m.GetString()))) continue;
            var stats = row.GetProperty("Stats");
            double Value(string key)
            {
                if (!stats.TryGetProperty(key, out var stat) || !stat.TryGetProperty("Base", out var b)
                    || !stat.TryGetProperty("Wild", out var w) || b.ValueKind != JsonValueKind.Number || w.ValueKind != JsonValueKind.Number) return 0;
                return b.GetDouble() + level * w.GetDouble();
            }
            var target = new WildDino(species!, level, Value("Health"), Value("Torpor"), Value("Food"));
            if (target is { Health: > 0, Torpor: > 0, Food: > 0 }) yield return target;
        }
    }

    // Called after the common permission checks. Preview never draws a weapon or rolls the result.
    public static TamingResult Evaluate(GameCommand command, string[] words, PlayerSnapshot? player,
        TamingRound? round, Random? dice, string defaultKibble, ChatRules rules)
    {
        TamingResult Invalid(string reason) => new(new("invalid", reason));
        if (command == GameCommand.Spawn)
        {
            if (round != null) return Invalid($"Bereits aktiv · {round.Target.Name} Level {round.Target.Level}.");
            if (words.Length < 3 || !int.TryParse(words[^1], out int level) || level is < 5 or > 150 || level % 5 != 0)
                return Invalid($"Verwendung: {words[0]} <Spezies> <Level 5–150 in Fünferschritten>");
            string name = string.Join(' ', words[1..^1]);
            var target = Catalog(level).FirstOrDefault(d => name.Equals(d.Name, StringComparison.OrdinalIgnoreCase));
            return target == null ? Invalid("Unbekannte oder nicht zähmbare Spezies.")
                : new(new("replied", $"Begegnung startet · {target.Name} Level {level}."), new(target, [], null, rules.HuntCost, rules.HpPerMeat));
        }
        if (round == null) return Invalid("Keine Zähmung aktiv.");
        var d = round.Target;
        if (command == GameCommand.Resolve)
        {
            if (words.Length != 1) return Invalid($"Verwendung: {words[0]}");
            if (dice == null) return new(new("replied", $"Runde für {d.Name} mit {round.Entries.Length} Teilnehmern beenden. Ergebnis offen."));
            return Resolve(round, dice);
        }
        if (player == null) return Invalid("Bitte zuerst bei DinoTame registrieren.");
        var p = player.Player;
        if (round.Entries.Any(e => e.User == p.TwitchUserId)) return Invalid("Du nimmst bereits teil.");
        int tier = words.Length == 1 ? Array.IndexOf(Types, defaultKibble) : words.Length == 2 ? Array.FindIndex(Types, t => t.Equals(words[1], StringComparison.OrdinalIgnoreCase)) : -1;
        bool hunt = command == GameCommand.Hunt;
        if (hunt && words.Length != 1) return Invalid($"Verwendung: {words[0]}");
        if (!hunt && tier < 0) return Invalid($"Verwendung: {words[0]} <{string.Join('|', Types)}>");
        int cost = hunt ? round.HuntCost : Costs[tier];
        if (p.EggPaste < cost) return Invalid($"Du benötigst {cost} Eierpaste.");
        var changed = player with { Player = p with { EggPaste = p.EggPaste - cost } };
        string reply = $"{d.Name} · {(hunt ? "Jagd" : Types[tier])} kostet {cost} Eierpaste. Rest: {changed.Player.EggPaste}.";
        if (dice == null) return new(new("applied", reply, changed));
        int weapon = dice.NextDouble() < (hunt ? .75 : .25) ? dice.Next(6,10) : dice.Next(6);
        int quality = (int)Math.Round(100 + Math.Pow(dice.NextDouble(), 5) * 250);
        var entry = new Attempt(p.TwitchUserId, tier, weapon, quality, hunt, p.Login);
        return new(new("applied", $"{reply} {Weapons[weapon].Name} {quality} %.", changed),
            round with { Entries = [..round.Entries, entry] });
    }

    public static TamingResult Resolve(TamingRound round, Random dice)
    {
        var d = round.Target;
        if (round.Entries.Length == 0) return new(new("replied", $"Niemand hat versucht, {d.Name} zu zähmen."));
        var scores = round.Entries.ToDictionary(e => e.User, _ => new Contribution());
        decimal hp = (decimal)d.Health, torpor = (decimal)d.Torpor;
        // Keep v1's shared durability whenever at least one player is taming.
        int wear = round.Entries.All(e => e.Hunting) ? 1 : round.Entries.Length;
        for (int turn = 0; turn < 100 && torpor > 0; turn++)
        {
            foreach (var e in round.Entries)
            {
                var w = Weapons[e.Weapon];
                if (turn * (long)wear >= w.Uses) continue;
                decimal damage = Math.Min(hp, w.Damage * e.Quality / 100m);
                decimal stun = Math.Min(torpor, w.Torpor * e.Quality / 100m);
                hp -= damage;
                torpor -= stun;
                var prior = scores[e.User];
                scores[e.User] = new(prior.Damage + damage, prior.Torpor + stun);
                if (hp <= 0) return Kill(round, scores, e);
                if (torpor <= 0) break;
            }
        }
        if (torpor > 0) return new(new("replied", $"{d.Name} ist entkommen."), Scores: scores);
        var winners = new Dictionary<string,Dino>();
        var tamers = round.Entries.Where(e => !e.Hunting).ToArray();
        foreach (var e in tamers)
        {
            double safety = .8;
            int effectiveness = 100;
            for (int i = 0; i < d.Food / (1000 * (e.Tier + 1)) && effectiveness > 0; i++)
            {
                if (dice.NextDouble() > safety) effectiveness -= dice.Next(1,16);
                safety = Math.Max(.01, safety * .9);
            }
            if (dice.NextDouble() < .05)
            {
                if (dice.Next(3) != 0) continue;
                effectiveness -= dice.Next(5,16);
            }
            int level = d.Level + d.Level * Math.Max(1, effectiveness) / 200;
            winners.Add(e.User, new(Guid.NewGuid(), d.Name, level));
        }
        return new(new("replied", $"{d.Name} betäubt · {winners.Count} von {tamers.Length} Zähmungen erfolgreich."), null, winners, scores);
    }

    private static TamingResult Kill(TamingRound round, Dictionary<string,Contribution> scores, Attempt last)
    {
        decimal health = (decimal)round.Target.Health;
        long pool = (long)Math.Ceiling(health / round.HpPerMeat);
        var top = round.Entries.MaxBy(e => scores[e.User].Damage)!;
        // Largest remainders preserve the total. Equal fractions retain participation order.
        var shares = round.Entries.Select(e => (e.User, Exact: pool * scores[e.User].Damage / health)).ToArray();
        long left = pool - shares.Sum(s => (long)s.Exact);
        foreach (var s in shares.OrderByDescending(s => s.Exact % 1))
        {
            long meat = (long)s.Exact + (left-- > 0 ? 1 : 0);
            scores[s.User] = scores[s.User] with { Meat = meat };
        }
        return new(new("replied", $"{round.Target.Name} erlegt · {pool} Fleisch verteilt. Meiste Schäden: {top.Login ?? top.User} ({scores[top.User].Damage:0.##}). Letzter Treffer: {last.Login ?? last.User}."), Scores: scores);
    }
}
