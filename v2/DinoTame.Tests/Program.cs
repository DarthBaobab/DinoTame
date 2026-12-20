using DinoTame.Core;

if (args is ["--https", var serverPath])
{
    HttpsTests.Run(serverPath).GetAwaiter().GetResult();
    return;
}

if (args is ["--viewer"]) { ViewerTests.Run().GetAwaiter().GetResult(); return; }

if (args is ["--hunt"])
{
    BalanceReport.Hunt();
    return;
}

if (args is ["--ranking"])
{
    BalanceReport.Rank();
    return;
}

if (args is ["--rosters"])
{
    BalanceReport.CompareRosters();
    return;
}

if (args is ["--balance"])
{
    BalanceReport.Run();
    return;
}

var rules = new Rules();
{
    const string boss = "Broodmother Gamma";
    var config = ChatRules.Defaults();
    var sample = new SimulationTeam("Rex", 5, 1, 150, 0, 100);
    RaidStatistics RunSample(SimulationTeam t) => Duel.Simulate(boss,t,config,rules,100,42);
    var small = RunSample(sample);
    var large = RunSample(sample with { PerPlayer = 3 });
    var repeat = RunSample(sample);
    Check(small.Wins == repeat.Wins && small.MeanRounds == repeat.MeanRounds &&
        small.MeanActivations.SequenceEqual(repeat.MeanActivations), "Simulation reproduzierbar");
    Check(small.BossHealth == large.BossHealth && RunSample(sample with { Players = 6 }).BossHealth > small.BossHealth,
        "Boss-HP nach Spielerzahl");
    Reject<ArgumentException>(() => RunSample(sample with { PerPlayer = 4 }));
    using var cancel = new CancellationTokenSource();
    Reject<OperationCanceledException>(() => Duel.Simulate(boss,sample,config,rules,100,42,cancel.Token,_ => cancel.Cancel()));
    Console.WriteLine($"Broodmother Gamma · 5 Rex {small.Wins}/100 · 15 Rex {large.Wins}/100");
}
var rex = new Dino(Guid.NewGuid(), "Rex", 150);
{
    var raptor = rex with { Species = "Raptor" };
    Check(Duel.DodgeChance(raptor) > Duel.DodgeChance(rex) &&
        Duel.DodgeChance(raptor with { EarnedLevels = 88 }) > Duel.DodgeChance(raptor),
        "Ausweichen nach Art und Zusatzlevel");
    Check(Duel.ExtraAttackChance(rex) - Duel.ExtraAttackChance(raptor) > .10 &&
        Duel.ExtraAttackChance(raptor) > Duel.ExtraAttackChance(raptor with { TameLevel = 75 }),
        "Ausdauer differenziert Arten und Level");
    var trained = rex with { TameLevel = 225, EarnedLevels = 88 };
    Check(Duel.DodgeChance(trained) is > 0 and < .25 && Duel.ExtraAttackChance(trained) is > 0 and < .35,
        "Obergrenzen der Kampfchancen");
}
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
RulesEditorTests.Run();
ProfileTests.Run();
PlayerEditorTests.Run();
StorageTests.Run();
WatchTimeTests.Run();
StreamerBotForwarderTests.Run();
ChatCommandTests.Run();
ChatEditorTests.Run();
TwitchTests.Run();
Console.WriteLine("Alle Regel-, Administrations- und Speichertests erfolgreich.");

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
