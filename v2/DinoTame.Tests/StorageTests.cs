using System.Globalization;
using System.Text.Json;
using DinoTame.Core;
using DinoTame.Storage;
using Microsoft.Data.Sqlite;

internal static class StorageTests
{
    public static void Run()
    {
        string folder = Path.Combine(Path.GetTempPath(), "dinotame-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            RoundTrip(Path.Combine(folder, "players.db"));
            SearchPlayers(Path.Combine(folder, "search.db"));
            InvalidChanges(Path.Combine(folder, "invalid.db"));
            Rollback(Path.Combine(folder, "rollback.db"));
            ConcurrentChanges(Path.Combine(folder, "concurrent.db"));
            MigrateSettings(Path.Combine(folder, "legacy.db"));
            RejectNewerDatabase(Path.Combine(folder, "future.db"));
            Backups(folder);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
        Console.WriteLine("SQLite: Persistenz, Migration, Eingabeprüfung, Rollback und Revisionskonflikte erfolgreich.");
    }

    private sealed class BackupClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static void Backups(string folder)
    {
        string file = Path.Combine(folder,"live.db");
        string destination = Path.Combine(folder,"backups");
        var clock = new BackupClock();
        var backups = new DatabaseBackups(file,destination,60,2,clock);
        backups.BeforeMigration();
        var db = new DinoTameDatabase(file);
        var players = new PlayerStore(db);
        players.TryCreate(new Player("812","rex_owner","Rex",1000));
        var rex = new Dino(Guid.NewGuid(),"Rex",125,Nickname:"Ruby",Favorite:true);
        players.TryUpdate(players.Read("812")! with { Dinos = [rex] });
        var log = new EventLogStore(db);
        var first = log.Read("REX_OWNER",limit:1);
        Check(first.HasMore && log.Read(before:first.Items.Single().Id,limit:1).Items.Single().Category == "Registrierung",
            "Ereignisse seitenweise ohne Überschneidung");
        Reject<ArgumentException>(() => log.Read(limit:101));
        backups.RunIfDue();
        backups.RunIfDue();
        var original = backups.Status().Files.Single();
        Check(original.Kind == "auto" && original.Bytes > 0, "Startbackup nur einmal");
        var manual = backups.Manual().Files.Single(f => f.Kind == "manual");
        players.TryUpdate(players.Read("812")! with { Dinos = [] });
        string restored = Path.Combine(folder,"restored.db");
        File.Copy(Path.Combine(destination,manual.Name),restored);
        var copy = new DinoTameDatabase(restored);
        Check(new PlayerStore(copy).Read("812")!.Dinos.Single() == rex && new EventLogStore(copy).Read().Items.Length == 2,
            "Sicherung enthält Sammlung, Markierungen und Protokoll zum Sicherungszeitpunkt");
        var unrelated = Path.Combine(destination,"dinotame-auto-fremd.db");
        File.WriteAllText(unrelated,"unverändert");
        clock.Now = clock.Now.AddMinutes(59);
        backups.RunIfDue();
        Check(backups.Status().Files.Length == 2, "Intervall einhalten");
        clock.Now = clock.Now.AddMinutes(1);
        Parallel.Invoke(backups.RunIfDue,backups.RunIfDue);
        Check(backups.Status().Files.Length == 3, "Zeitgleiche Auslösung erzeugt nur eine Kopie");
        clock.Now = clock.Now.AddHours(1);
        new DatabaseBackups(file,destination,60,2,clock).RunIfDue();
        var files = backups.Status().Files;
        Check(files.Count(f => f.Kind == "auto") == 2 && files.Contains(manual) &&
            !File.Exists(Path.Combine(destination,original.Name)) && File.Exists(unrelated), "Nur eigene automatische Kopien rotieren");
        var noSource = new DatabaseBackups(Path.Combine(folder,"missing.db"),destination,60,1,clock);
        clock.Now = clock.Now.AddHours(1);
        Reject<SqliteException>(noSource.RunIfDue);
        Check(noSource.Status().Error != null && noSource.Status().Files.SequenceEqual(files)
            && !Directory.EnumerateFiles(destination,"*.partial").Any(), "Fehlschlag erhält die vorhandenen Sicherungen");
        using (var sql = Open(file))
        using (var cmd = sql.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version=10";
            cmd.ExecuteNonQuery();
        }
        backups.BeforeMigration();
        _ = new DinoTameDatabase(file);
        string upgrade = backups.Status().Files.Single(f => f.Kind == "upgrade").Name;
        using var prior = Open(Path.Combine(destination,upgrade));
        using var version = prior.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        Check((long)version.ExecuteScalar()! == 10, "Upgrade-Sicherung vor Migration");
        Console.WriteLine("Backups: Zeitplan, Aufbewahrung, Wiederherstellung und Protokoll erfolgreich.");
    }

    private static void RoundTrip(string file)
    {
        var database = new DinoTameDatabase(file);
        var store = new PlayerStore(database);
        Check(new SettingsStore(database).Read() == new SettingsSnapshot(1, new Rules()), "Frische Einstellungen");
        var player = new Player("12345", "test_spieler", "TestSpieler", 5_000_000_000, 12, 4321);
        Check(store.TryCreate(player), "Spieler anlegen");
        Check(!store.TryCreate(player with { Meat = 999 }), "Twitch-ID ist eindeutig");
        var initial = store.Read(player.TwitchUserId)!;
        Check(initial is { Revision: 1, Dinos.Count: 0 } && initial.Player == player, "Leere Sammlung und Startwerte");
        Check(store.Read("99999") == null, "Unbekannter Spieler");

        var dinos = Enumerable.Range(1, 5).Select(n => new Dino(Guid.NewGuid(), "Rex", 150 + n)).ToArray();
        dinos[0] = dinos[0] with { HpPercent = 52.512345678901234567890123456m, EarnedLevels = 2, Xp = 31 };
        dinos[1] = dinos[1] with { HpPercent = 0, DeadMinutes = 1439 };
        // A collection is not limited by the boss team's DinosPerPlayer or the current XP level limit.
        dinos[2] = dinos[2] with { TameLevel = int.MaxValue - 101, EarnedLevels = 101, Xp = int.MaxValue };
        var renamed = player with { Login = "neuer_name", DisplayName = "Räx'); DROP TABLE players; --" };
        var edited = initial with { Player = renamed, Dinos = dinos };
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Check(store.TryUpdate(edited), "Sammlung und Namensänderung speichern");
            SqliteConnection.ClearAllPools();
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            store = new PlayerStore(new DinoTameDatabase(file));
            var loaded = store.Read(player.TwitchUserId)!;
            Check(loaded.Revision == 2 && loaded.Player == renamed, "Spieler nach erneutem Öffnen");
            Check(loaded.Dinos.Count == 5 && dinos.All(d => loaded.Dinos.Single(x => x.Id == d.Id) == d),
                "Alle Dino-Felder einschließlich Dezimalstellen bleiben erhalten");
            Check(!store.TryUpdate(edited), "Veraltete Revision wird abgewiesen");
            Check(!store.TryUpdate(loaded with { Player = renamed with { TwitchUserId = "99999" } }), "Unbekannten Spieler nicht überschreiben");

            var survivor = dinos[1] with { DeadMinutes = 1440 };
            Check(store.TryUpdate(loaded with { Dinos = new[] { survivor } }), "Sammlung bewusst ersetzen");
            var reduced = store.Read(player.TwitchUserId)!;
            Check(reduced.Dinos.Count == 1 && reduced.Dinos[0] == survivor, "Entfernen und Aktualisieren von Dinos");

            Check(store.TryUpdate(reduced with { Player = reduced.Player with { StreamerBotWatchMinutes = 50 } }),
                "Externen Streamer.bot-Wert übernehmen");
            var imported = store.Read(player.TwitchUserId)!;
            Check(imported.Player.StreamerBotWatchMinutes == 50 && imported.Dinos[0] == survivor,
                "Minutenwert wird ersetzt; keine automatische Regeneration durch Datenbankspeicherung");
            Check(store.TryUpdate(imported), "Denselben externen Wert erneut speichern");
            Check(store.Read(player.TwitchUserId)!.Player.StreamerBotWatchMinutes == 50,
                "Wiederholte Übernahme addiert keine Zuschauerzeit");

            Check(store.TryCreate(new Player("67890", "zweiter", "Zweiter")), "Zweiten Spieler anlegen");
            Check(store.Read("67890") is { Player.EggPaste: 0, Player.Meat: 0, Player.StreamerBotWatchMinutes: 0, Dinos.Count: 0 },
                "Spielerbestände sind getrennt");
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
    }

    private static void SearchPlayers(string file)
    {
        var store = new PlayerStore(new DinoTameDatabase(file));
        Check(store.Search() is { Items.Count: 0, HasMore: false, Limit: 50, Offset: 0 }, "Leere Spielersuche");
        Check(store.TryCreate(new Player("30", "beta", "Räx_100%", Meat: 7)), "Suchdatensatz beta");
        Check(store.TryCreate(new Player("20", "Alpha", "Zweiter")), "Suchdatensatz Alpha");
        Check(store.TryCreate(new Player("10", "alpha", "Erster")), "Suchdatensatz alpha");
        var first = store.Read("10")!;
        Check(store.TryUpdate(first with { Dinos = new[] { new Dino(Guid.NewGuid(), "Rex", 150) } }), "Dino für Suchübersicht");
        var page = store.Search(limit: 2);
        Check(page.Items.Select(x => x.Player.TwitchUserId).SequenceEqual(new[] { "10", "20" }) && page.HasMore,
            "Sortierung nach Login, bei gleichem Login nach Twitch-ID");
        Check(page.Items[0] is { Revision: 2, DinoCount: 1 }, "Revision und Sammlung in Suchübersicht");
        Check(store.Search(offset: 2, limit: 2) is { Items.Count: 1, HasMore: false, Offset: 2 }, "Letzte Ergebnisseite");
        Check(store.Search(offset: int.MaxValue) is { Items.Count: 0, HasMore: false }, "Leere Seite außerhalb der Treffer");
        Check(store.Search("  ALPHA  ").Items.Count == 2, "Suche ohne Beachtung der Großschreibung und äußerer Leerzeichen");
        Check(store.Search("RÄX").Items.Single().Player.Meat == 7, "Anzeigename mit Umlauten");
        Check(store.Search("%").Items.Single().Player.TwitchUserId == "30", "Prozentzeichen ist kein Platzhalter");
        Check(store.Search("_").Items.Count == 1, "Unterstrich ist kein Platzhalter");
        Check(store.Search("3").Items.Single().Player.TwitchUserId == "30", "Suche nach Twitch-ID");
        Check(store.Search("' OR 1=1 --").Items.Count == 0, "SQL-Zeichen werden als Suchtext behandelt");
        Reject<ArgumentException>(() => store.Search(new string('x', 129)));
        Reject<ArgumentException>(() => store.Search(offset: -1));
        Reject<ArgumentException>(() => store.Search(limit: 0));
        Reject<ArgumentException>(() => store.Search(limit: 101));
    }

    private static void InvalidChanges(string file)
    {
        var store = new PlayerStore(new DinoTameDatabase(file));
        var player = new Player("12345", "spieler", "Spieler");
        Check(store.TryCreate(player), "Spieler für Eingabeprüfung");
        var dino = new Dino(Guid.NewGuid(), "Rex", 150);
        var snapshot = store.Read(player.TwitchUserId)!;
        foreach (var invalid in new[]
        {
            player with { TwitchUserId = "" }, player with { TwitchUserId = "0" },
            player with { TwitchUserId = "012345" }, player with { TwitchUserId = "１２３" },
            player with { TwitchUserId = "123' OR 1=1" }, player with { TwitchUserId = new string('1', 33) },
            player with { Login = "" }, player with { Login = "a b" }, player with { Login = new string('a', 65) },
            player with { DisplayName = "  " }, player with { DisplayName = new string('a', 129) },
            player with { DisplayName = "\0Name" },
            player with { EggPaste = -1 }, player with { Meat = -1 }, player with { StreamerBotWatchMinutes = -1 }
        })
        {
            Reject<ArgumentException>(() => store.TryCreate(invalid));
            Reject<ArgumentException>(() => store.TryUpdate(snapshot with { Player = invalid }));
        }
        foreach (var invalid in new[]
        {
            dino with { Id = Guid.Empty }, dino with { Species = " " }, dino with { Species = new string('x', 129) },
            dino with { Species = "\0Rex" },
            dino with { TameLevel = 0 }, dino with { EarnedLevels = -1 },
            dino with { TameLevel = int.MaxValue, EarnedLevels = 1 },
            dino with { HpPercent = -0.1m }, dino with { HpPercent = 100.1m },
            dino with { DeadMinutes = -1 }, dino with { Xp = -1 }
        })
            Reject<ArgumentException>(() => store.TryUpdate(snapshot with { Dinos = new[] { invalid } }));
        Reject<ArgumentException>(() => store.TryUpdate(snapshot with { Dinos = new[] { dino, dino } }));
        Reject<ArgumentException>(() => store.TryUpdate(snapshot with { Revision = 0 }));
        Reject<ArgumentException>(() => store.TryUpdate(snapshot with { Revision = long.MaxValue }));
        Reject<ArgumentException>(() => store.TryUpdate(snapshot with { Player = null! }));
        Reject<ArgumentException>(() => store.TryUpdate(snapshot with { Dinos = null! }));
        Reject<ArgumentException>(() => store.TryUpdate(snapshot with { Dinos = new Dino[] { null! } }));
        Reject<ArgumentException>(() => store.TryCreate(null!));
        Reject<ArgumentException>(() => store.TryUpdate(null!));
        Reject<ArgumentException>(() => store.Read(""));
        var unchanged = store.Read(player.TwitchUserId)!;
        Check(unchanged.Revision == 1 && unchanged.Player == player && unchanged.Dinos.Count == 0,
            "Ungültige Eingaben verändern weder Bestand noch Revision");

        using var db = Open(file);
        using var command = db.CreateCommand();
        command.CommandText = "UPDATE players SET meat=-1 WHERE twitch_user_id='12345'";
        Reject<SqliteException>(() => command.ExecuteNonQuery());
        command.CommandText = """
            INSERT INTO dinos VALUES ('test-id', '99999', 'Rex', 150, '100', 0, 0, 0);
            """;
        Reject<SqliteException>(() => command.ExecuteNonQuery());
    }

    private static void Rollback(string file)
    {
        var store = new PlayerStore(new DinoTameDatabase(file));
        var first = new Player("12345", "erster", "Erster", Meat: 10);
        var second = new Player("67890", "zweiter", "Zweiter");
        Check(store.TryCreate(first) && store.TryCreate(second), "Spieler für Transaktionsprüfung");
        var original = new Dino(Guid.NewGuid(), "Rex", 150, 42);
        var other = new Dino(Guid.NewGuid(), "Rex", 100);
        Check(store.TryUpdate(store.Read(first.TwitchUserId)! with { Dinos = new[] { original } }), "Erste Sammlung");
        Check(store.TryUpdate(store.Read(second.TwitchUserId)! with { Dinos = new[] { other } }), "Zweite Sammlung");
        var before = store.Read(first.TwitchUserId)!;
        var freshDino = new Dino(Guid.NewGuid(), "Dodo", 20);
        Reject<SqliteException>(() => store.TryUpdate(before with
        {
            Player = first with { Meat = 999 }, Dinos = new[] { freshDino, other }
        }));
        var after = store.Read(first.TwitchUserId)!;
        Check(after.Revision == before.Revision && after.Player == before.Player
            && after.Dinos.Count == 1 && after.Dinos[0] == original,
            "Fehler nach dem ersten Dino-Insert rollt Bestand, Sammlung und Revision zurück");
        Check(store.Read(second.TwitchUserId)!.Dinos.Single() == other, "Fremde Dino-Zuordnung bleibt erhalten");
        Check(store.TryUpdate(before with { Dinos = new[] { original, freshDino } }), "Speicherung nach Rollback möglich");
        Check(store.Read(first.TwitchUserId)!.Revision == before.Revision + 1, "Genau eine neue Revision");
    }

    private static void ConcurrentChanges(string file)
    {
        var first = new PlayerStore(new DinoTameDatabase(file));
        var second = new PlayerStore(new DinoTameDatabase(file));
        Check(first.TryCreate(new Player("12345", "spieler", "Spieler")), "Spieler für Parallelprüfung");
        var before = first.Read("12345")!;
        bool[] results = Task.WhenAll(
            Task.Run(() => first.TryUpdate(before with { Player = before.Player with { Meat = 10 } })),
            Task.Run(() => second.TryUpdate(before with { Player = before.Player with { Meat = 20 } }))
        ).GetAwaiter().GetResult();
        Check(results.Count(x => x) == 1, "Nur eine konkurrierende Änderung wird gespeichert");
        var after = first.Read("12345")!;
        Check(after.Revision == 2 && after.Player.Meat == (results[0] ? 10 : 20), "Gewinnerstand bleibt erhalten");
    }

    private static void MigrateSettings(string file)
    {
        var rules = new Rules(ReferencePlayers: 10, MeatHealing: 8);
        using (var db = Open(file))
        using (var command = db.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE settings (id INTEGER PRIMARY KEY CHECK(id=1), revision INTEGER NOT NULL, rules TEXT NOT NULL);
                INSERT INTO settings VALUES (1, 7, $rules);
                """;
            command.Parameters.AddWithValue("$rules", JsonSerializer.Serialize(rules));
            command.ExecuteNonQuery();
        }
        var database = new DinoTameDatabase(file);
        var settings = new SettingsStore(database);
        Check(settings.Read() == new SettingsSnapshot(7, rules), "Migration erhält vorhandene Spielregeln und Revision");
        var players = new PlayerStore(database);
        Check(players.Read("12345") == null, "Keine automatische Übernahme alter Sammlungen");
        Check(players.TryCreate(new Player("12345", "spieler", "Spieler")), "Migrierte Spielertabelle ist nutzbar");
        Check(settings.Update(new SettingsSnapshot(7, rules with { ReferencePlayers = 6 })), "Regeln weiterhin speicherbar");
        database = new DinoTameDatabase(file);
        Check(new SettingsStore(database).Read() == new SettingsSnapshot(8, rules with { ReferencePlayers = 6 }),
            "Wiederholte Initialisierung verändert vorhandene Einstellungen nicht");
        Check(new PlayerStore(database).Read("12345") != null, "Wiederholte Initialisierung erhält Spieler");
        using var connection = Open(file);
        using var query = connection.CreateCommand();
        query.CommandText = "PRAGMA user_version";
        Check((long)query.ExecuteScalar()! == DinoTameDatabase.CurrentVersion, "Migration markiert Schema-Version");
    }

    private static void RejectNewerDatabase(string file)
    {
        using (var db = Open(file))
        using (var command = db.CreateCommand())
        {
            command.CommandText = $"PRAGMA user_version = {DinoTameDatabase.CurrentVersion + 1}";
            command.ExecuteNonQuery();
        }
        Reject<InvalidDataException>(() => new DinoTameDatabase(file));
        using var connection = Open(file);
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table'";
        Check((long)query.ExecuteScalar()! == 0, "Neuere Datenbank wird nicht verändert");
    }

    private static SqliteConnection Open(string file)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true }.ToString());
        connection.Open();
        return connection;
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception("SQLite: " + name);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("SQLite: " + typeof(T).Name + " erwartet");
    }
}
