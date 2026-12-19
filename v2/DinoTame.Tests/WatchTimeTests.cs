using DinoTame.Core;
using DinoTame.Storage;
using Microsoft.Data.Sqlite;

internal static class WatchTimeTests
{
    public static void Run()
    {
        string folder = Path.Combine(Path.GetTempPath(), "dinotame-watch-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string file = Path.Combine(folder, "watch.db");
            var database = new DinoTameDatabase(file);
            var players = new PlayerStore(database);
            var watch = new WatchTimeStore(database);
            var rules = new SettingsStore(database);
            var setting = rules.Read();
            Check(rules.Update(setting with { Rules = setting.Rules with { HourlyHealing = 60, ReviveHours = 1 } }), "Testregeln");
            var player = new Player("12345", "spieler", "Admin-Name", 10, 20);
            Check(players.TryCreate(player), "Spieler anlegen");
            var alive = new Dino(Guid.NewGuid(), "Rex", 150, 50, EarnedLevels: 2, Xp: 31);
            var dead = new Dino(Guid.NewGuid(), "Dodo", 20, 0, DeadMinutes: 59);
            Check(players.TryUpdate(players.Read("12345")! with { Dinos = new[] { alive, dead } }), "Sammlung anlegen");
            var sample = new WatchTimeImport(Guid.NewGuid(), 1, "12345", "twitch_name", "TwitchName", 360_059, true);
            var first = watch.Import(sample);
            Check(first is { Status: "initialized", CreditedMinutes: 0, TotalCreditedMinutes: 0 }, "Historische Sekunden sind nur Ausgangsstand");
            Check(players.Read("12345")!.Dinos.Contains(alive) && players.Read("12345")!.Dinos.Contains(dead), "Keine rückwirkende Regeneration");
            Check(players.Read("12345")!.Player is { StreamerBotWatchMinutes: 6000, EggPaste: 10, Meat: 20, DisplayName: "Admin-Name" }, "Sekunden werden in Minuten angezeigt; Namen und Ressourcen bleiben erhalten");
            var duplicate = watch.Import(sample);
            Check(duplicate is { Status: "duplicate", CreditedMinutes: 0 } && duplicate.PlayerRevision == first.PlayerRevision, "Wiederholung ändert keinen Stand");
            Reject<WatchTimeConflictException>(() => watch.Import(sample with { CounterSeconds = sample.CounterSeconds + 1 }));
            Reject<WatchTimeConflictException>(() => watch.Import(sample with { DisplayName = "Andere Nutzdaten" }));
            Reject<WatchTimeConflictException>(() => watch.Import(sample with { SourceId = Guid.NewGuid(), TwitchUserId = "99999" }));
            Check(players.Read("99999") == null, "Fremde Quelle legt keine Spieler an");
            var before = players.Read("12345")!;
            var partial = watch.Import(sample with { Sequence = 2, CounterSeconds = sample.CounterSeconds + 1 });
            Check(partial.CreditedMinutes == 0 && players.Read("12345")!.Dinos.Contains(alive), "Eine neue Sekunde ist noch keine Minute");
            sample = sample with { Sequence = 3, CounterSeconds = sample.CounterSeconds + 60 };
            var applied = watch.Import(sample);
            Check(applied is { Status: "applied", CreditedMinutes: 1, TotalCreditedMinutes: 1 }, "Sekundenreste ergeben genau eine neue Minute");
            var saved = players.Read("12345")!;
            Check(saved.Dinos.Single(d => d.Id == alive.Id) == alive with { HpPercent = 51 }, "Lebender Dino heilt mit aktuellen Regeln");
            Check(saved.Dinos.Single(d => d.Id == dead.Id) == dead with { HpPercent = 100, DeadMinutes = 0 }, "Toter Dino wird nach verdienter Minute wiederbelebt");
            Check(saved.Player.Meat == 20 && saved.Player.EggPaste == 10, "Keine automatische Eierpaste oder Fleischänderung");
            Check(!players.TryUpdate(before with { Player = before.Player with { Meat = 999 } }), "Veraltete Admin-Änderung überschreibt keine Regeneration");
            Check(watch.Import(sample with { Sequence = 2, CounterSeconds = 999999 }) is { Status: "stale", CreditedMinutes: 0 }, "Verspätetes Paket wird ignoriert");
            Check(players.Read("12345")!.Revision == saved.Revision, "Veraltetes Paket erhöht keine Revision");

            var offline = sample with { Sequence = 4, CounterSeconds = sample.CounterSeconds + 3600, IsLive = false };
            Check(watch.Import(offline).CreditedMinutes == 0, "Offline keine Gutschrift");
            var resumed = offline with { Sequence = 5, CounterSeconds = offline.CounterSeconds + 120, IsLive = true };
            Check(watch.Import(resumed) is { Status: "resumed", CreditedMinutes: 2 }, "Neue Sekunden aus dem Live-Zähler werden auch beim Streamstart berücksichtigt");
            sample = resumed with { Sequence = 6, CounterSeconds = resumed.CounterSeconds + 30 };
            Check(watch.Import(sample).CreditedMinutes == 0, "Halbe neue Live-Minute");
            sample = sample with { Sequence = 7, CounterSeconds = 0 };
            Check(watch.Import(sample) is { Status: "reset", CreditedMinutes: 0 }, "Rücksetzung erzeugt keine Gutschrift");
            sample = sample with { Sequence = 8, CounterSeconds = 30 };
            Check(watch.Import(sample) is { CreditedMinutes: 1, TotalCreditedMinutes: 4 }, "Verdiente Sekundenreste bleiben über Rücksetzungen erhalten");

            SqliteConnection.ClearAllPools();
            database = new DinoTameDatabase(file);
            watch = new WatchTimeStore(database);
            Check(watch.Import(sample) is { Status: "duplicate", CreditedMinutes: 0, TotalCreditedMinutes: 4 }, "Neustart vergisst keine Gutschrift");
            var parallel = sample with { Sequence = 9, CounterSeconds = 90 };
            var otherStore = new WatchTimeStore(new DinoTameDatabase(file));
            var parallelResults = Task.WhenAll(Task.Run(() => watch.Import(parallel)), Task.Run(() => otherStore.Import(parallel))).GetAwaiter().GetResult();
            Check(parallelResults.Sum(x => x.CreditedMinutes) == 1 && parallelResults.Count(x => x.Status == "duplicate") == 1,
                "Parallele Zustellung schreibt nur einmal gut");

            var newUser = parallel with { TwitchUserId = "67890", Sequence = 10, CounterSeconds = 120 };
            Check(watch.Import(newUser) is { Status: "initialized", PlayerRevision: 1, CreditedMinutes: 0 }, "Unbekannter Zuschauer beginnt ohne historische Belohnung");
            Check(new PlayerStore(database).Read("67890") is { Dinos.Count: 0, Player.EggPaste: 1000, Player.Meat: 0, Player.StreamerBotWatchMinutes: 2 },
                "Neues Konto erhält nur Startguthaben");
            var twoHours = newUser with { Sequence = 11, CounterSeconds = 120 + 7200 };
            watch.Import(twoHours);
            watch.Import(twoHours);
            Check(players.Read("67890")!.Player.EggPaste == 1040, "Zwei volle Live-Stunden genau einmal");
            watch.Import(twoHours with { Sequence = 12, CounterSeconds = 0 });
            Check(players.Read("67890")!.Player.EggPaste == 1040, "Reset zahlt keinen Startbonus aus");
            var budget = rules.Read();
            Check(rules.Update(budget with { Rules = budget.Rules with { HourlyPaste = 0 } }), "Bonus deaktivieren");
            watch.Import(twoHours with { Sequence = 13, CounterSeconds = 3600 });
            Check(players.Read("67890")!.Player.EggPaste == 1040, "Keine Auszahlung bei deaktiviertem Bonus");
            Check(rules.Update(rules.Read() with { Rules = budget.Rules }), "Bonus wieder aktivieren");
            Reject<ArgumentException>(() => watch.Import(parallel with { Sequence = 0 }));
            Reject<ArgumentException>(() => watch.Import(parallel with { CounterSeconds = -1 }));
            Reject<ArgumentException>(() => watch.Import(parallel with { SourceId = Guid.Empty }));

            Rollback(database, parallel, file);
            MigrationFromVersion1(Path.Combine(folder, "version1.db"));
            Check((alive with { HpPercent = 1 }).Watch(long.MaxValue, new Rules()).HpPercent == 100, "Große Gutschrift ohne Überlauf");
            Check((dead with { DeadMinutes = 1 }).Watch(long.MaxValue, new Rules()).HpPercent == 100, "Große Wiederbelebung ohne Überlauf");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
        Console.WriteLine("Streamer.bot: Sekunden, Wiederholungen, Rücksetzungen, Live-Gutschriften und Regeneration erfolgreich.");
    }

    private static void Rollback(DinoTameDatabase database, WatchTimeImport sample, string file)
    {
        var players = new PlayerStore(database);
        var before = players.Read(sample.TwitchUserId)!;
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_watch_update BEFORE UPDATE OF streamerbot_watch_minutes ON players
            BEGIN SELECT RAISE(ABORT, 'test rollback'); END;
            """;
        command.ExecuteNonQuery();
        var next = sample with { Sequence = 10, CounterSeconds = sample.CounterSeconds + 60 };
        var watch = new WatchTimeStore(database);
        Reject<SqliteException>(() => watch.Import(next));
        var after = players.Read(sample.TwitchUserId)!;
        Check(after.Revision == before.Revision && after.Player == before.Player && after.Dinos.SequenceEqual(before.Dinos),
            "Fehler nach der Regeneration rollt Spieler, Dinos und Empfangsstand vollständig zurück");
        command.CommandText = "DROP TRIGGER reject_watch_update";
        command.ExecuteNonQuery();
        Check(watch.Import(next).CreditedMinutes == 1, "Fehlgeschlagene Übertragung kann vollständig erneut angewendet werden");
    }

    private static void MigrationFromVersion1(string file)
    {
        var db = new DinoTameDatabase(file);
        var players = new PlayerStore(db);
        Check(players.TryCreate(new Player("12345", "spieler", "Spieler", Meat: 123)), "Altdaten für Version 1");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                DROP TABLE streamerbot_watch; DROP TABLE streamerbot_source;
                DROP TABLE chat_settings; DROP TABLE chat_leases; DROP TABLE chat_messages; DROP TABLE chat_cooldowns;
                PRAGMA user_version = 1;
                """;
            command.ExecuteNonQuery();
        }
        var migrated = new DinoTameDatabase(file);
        Check(new PlayerStore(migrated).Read("12345")!.Player.Meat == 123, "Migration von Version 1 erhält Spielerbestände");
        Check(new WatchTimeStore(migrated).Import(new WatchTimeImport(Guid.NewGuid(), 1, "12345", "spieler", "Spieler", 60, true)).Status == "initialized",
            "Migration von Version 1 ergänzt nutzbare Übertragungstabellen");
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception("Streamer.bot: " + name);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception(typeof(T).Name + " erwartet");
    }
}
