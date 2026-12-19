using System.Text.Json.Serialization;

namespace DinoTame.Core;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BossAbility([property: JsonRequired] string Boss, [property: JsonRequired] int Chance,
    [property: JsonRequired] int Interval, [property: JsonRequired] int Duration, [property: JsonRequired] int Power,
    [property: JsonRequired] int Threshold = 100)
{
    public static BossAbility[] Defaults() =>
    [
        new("Broodmother Lysrix", 50, 4, 3, 25),
        new("Dragon", 40, 3, 3, 20),
        new("Megapithecus", 25, 3, 1, 0),
        new("Overseer", 100, 1, 1, 50),
        new("Attack Drone", 100, 1, 1, 0),
        new("Hati", 100, 1, 1, 50),
        new("Sköll", 100, 1, 1, 50),
        new("Steinbjörn", 100, 1, 1, 25),
        new("Beyla", 40, 3, 4, 15),
        new("Forest Titan", 50, 5, 1, 1, 60),
        new("Ice Titan", 30, 4, 2, 0),
        new("King Titan", 100, 1, 1, 50, 30)
    ];

    public static void Validate(IReadOnlyList<BossAbility> abilities)
    {
        var defaults = Defaults();
        if (abilities == null || abilities.Count != defaults.Length || abilities.Any(a => a == null)
            || defaults.Any(d => abilities.Count(a => a.Boss == d.Boss) != 1))
            throw new ArgumentException("Jede Bossfähigkeit muss genau einmal vorkommen.");
        foreach (var a in abilities)
            if (a.Chance is < 0 or > 100 || a.Interval is < 1 or > 100 || a.Duration is < 1 or > 100
                || a.Power is < 0 or > 100 || a.Threshold is < 1 or > 100)
                throw new ArgumentException("Ungültige Werte für Bossfähigkeiten.");
    }
}
