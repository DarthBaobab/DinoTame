using DinoTame.Core;

var rules = new Rules();
var rex = new Dino(Guid.NewGuid(), "Rex", 150);
var dead = rex with { HpPercent = 0 };
var team = Enumerable.Range(1, 5).SelectMany(n => new[] {
    new Entry(n.ToString(), Guid.NewGuid()), new Entry(n.ToString(), Guid.NewGuid())
}).ToArray();

Check(rules.BossHealth(1000, team) == 1000, "5 Spieler mit je zwei Dinos");
Check(rules.BossHealth(1000, team.Take(2)) == 1000, "Untergrenze");
Check(rules.BossHealth(1000, team.Append(new Entry("6", Guid.NewGuid()))) == 1120, "6 Spieler");
Check(rules.BossMultiplier(10) == 1.6m, "10 Spieler");
Check((rules with { ReferencePlayers = 10 }).BossMultiplier(10) == 1m, "Referenz anpassbar");
Reject<ArgumentException>(() => rules.BossHealth(1000, team.Append(team[0])));
Reject<ArgumentException>(() => rules.BossHealth(1000, team.Concat(new[] {
    new Entry("1", Guid.NewGuid()), new Entry("1", Guid.NewGuid()) })));
Reject<ArgumentOutOfRangeException>(() => (rules with { ReferencePlayers = 0 }).Validate());
Check(rex.GainXp(205, rules) is { Level: 152, Xp: 1 }, "XP-Übertrag");
Check(rex.GainXp(205, rules).GainXp(-20, rules) is { Level: 152, Xp: 0 }, "Levelschutz");
Check(rex.GainXp(int.MaxValue, rules).Level == 238, "Levelgrenze");
Check(dead.Watch(1439, rules).HpPercent == 0, "Wartezeit");
Check(dead.Watch(1439, rules).Watch(1, rules) is { HpPercent: 100, DeadMinutes: 0 }, "Wiederbelebung");
Check((rex with { HpPercent = 50 }).Watch(30, rules).HpPercent == 52.5m, "Heilung");
var meal = (rex with { HpPercent = 96 }).Feed(3, 3, rules);
Check(meal.Spent == 1 && meal.Healed.HpPercent == 100, "Kein Fleisch verschwenden");
Reject<InvalidOperationException>(() => dead.Feed(1, 1, rules));
Reject<InvalidOperationException>(() => (rex with { HpPercent = 10 }).Feed(2, 1, rules));
Console.WriteLine("Alle Regeltests erfolgreich.");

static void Check(bool success, string name)
{
    if (!success) throw new Exception(name);
}

static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception(typeof(T).Name + " erwartet");
}
