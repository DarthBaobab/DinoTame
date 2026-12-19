using DinoTame.Core;
using DinoTame.Storage;
using Microsoft.Data.Sqlite;

internal static class ChatCommandTests
{
    public static void Run()
    {
        string folder = Path.Combine(Path.GetTempPath(), "dinotame-chat-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string file = Path.Combine(folder, "chat.db");
            var database = new DinoTameDatabase(file);
            var settings = new ChatSettingsStore(database);
            var players = new PlayerStore(database);
            var clock = new TestClock();
            var store = new ChatCommandStore(database, clock);
            var owner = Guid.NewGuid();
            var competitor = Guid.NewGuid();
            Check(store.TryAcquire("999", owner), "Kanal-Lease erwerben");
            Check(store.Process(Message("disabled", "!dinostart"), owner).Status == "disabled", "Ohne konfigurierten Kanal keine Verarbeitung");
            var config = settings.Read();
            Check(settings.Update(config with { Rules = config.Rules with { ChannelId = "999" } }), "Chat-Kanal konfigurieren");
            Check(!settings.Update(config), "Veraltete Chat-Einstellungen abweisen");
            Check(!store.TryAcquire("999", competitor), "Zweiter Prozessor bleibt gesperrt");
            store.Release("999", competitor);
            Check(!store.TryAcquire("999", competitor), "Fremder Prozessor kann Lease nicht freigeben");
            Reject<ChatLeaseException>(() => store.Process(Message("wrong-owner", "!dinostart"), competitor));
            Check(store.Process(Message("normal", "Hallo zusammen"), owner).Status == "ignored", "Normaler Chat bleibt ohne Spielaktion");
            var registration = store.Process(Message("register", "!dinostart"), owner);
            Check(registration is { Status: "applied", PlayerRevision: 1 }, "Registrierung ohne alte Sammlung");
            Check(players.Read("12345") is { Dinos.Count: 0, Player.Meat: 0, Player.EggPaste: 1000 }, "Neue Sammlung beginnt leer");
            Check(store.Process(Message("register", "!dinostart"), owner) is { Status: "duplicate", Reply: null }, "Doppelte Zustellung antwortet und registriert nicht erneut");
            Check(store.Process(Message("register-again", "!dinostart"), owner).Status == "cooldown", "Pause pro Spieler und Befehl");
            clock.Advance(11);
            Check(store.Process(Message("register-later", "!dinostart"), owner).Status == "replied", "Bekannter Spieler wird nicht überschrieben");

            var rex = new Dino(Guid.Parse("10000000-0000-0000-0000-000000000001"), "Rex", 150, 50, EarnedLevels: 2, Xp: 31);
            var dead = new Dino(Guid.Parse("10000000-0000-0000-0000-000000000002"), "Dodo", 20, 0, DeadMinutes: 10);
            var snapshot = players.Read("12345")!;
            Check(players.TryUpdate(snapshot with
            {
                Player = snapshot.Player with { Meat = 5, EggPaste = 10, StreamerBotWatchMinutes = 123 }, Dinos = new[] { rex, dead }
            }), "Spielbestand vorbereiten");
            var foreignDino = new Dino(Guid.NewGuid(), "Trike", 100, 10);
            players.TryCreate(new Player("67890", "anderer", "Anderer", Meat: 100));
            players.TryUpdate(players.Read("67890")! with { Dinos = new[] { foreignDino } });
            var foreignPreview = store.Preview(new ChatPreviewRequest(settings.Read().Rules,
                Message("foreign", $"!fuettern {foreignDino.Id:D} 1")));
            Check(foreignPreview.Status == "invalid" && !foreignPreview.WouldChangePlayer
                && players.Read("67890")!.Dinos.Single() == foreignDino, "Fremde Dino-ID ermöglicht keine Fütterung");
            Check(store.Process(Message("meat", "!FLEISCH"), owner).Reply == "Fleisch: 5", "Befehle ohne Beachtung der Großschreibung");
            Check(store.Process(Message("time", "!watchtime"), owner).Reply!.Contains("123 Minuten"), "Streamer.bot-Zeit ist nur lesbar");
            var collection = store.Process(Message("collection", "!dinos"), owner);
            Check(collection.Reply!.Contains(rex.Id.ToString("N")) && collection.Reply.Contains(dead.Id.ToString("N")), "Mehrdeutige Kurz-IDs werden eindeutig erweitert");
            Check(store.Process(Message("ambiguous", "!dino 10000000"), owner).Status == "invalid", "Mehrdeutige ID abweisen");
            Check(store.Process(Message("unknown", "!unbekannt"), owner).Reply == null, "Unbekannter Befehl bleibt stumm");
            Check(store.Process(Message("unknown", "!dinostart"), owner).Status == "duplicate", "Bereits betrachtete Nachrichten werden später nicht als anderer Befehl ausgeführt");
            var before = players.Read("12345")!;
            string feed = $"!fuettern {rex.Id:D} 3";
            var preview = store.Preview(new ChatPreviewRequest(settings.Read().Rules, Message("preview", feed)));
            Check(preview is { Status: "applied", WouldChangePlayer: true }, "Vorschau erkennt mögliche Spieländerung");
            Check(Equal(players.Read("12345")!, before), "Vorschau verändert keine Sammlung oder Ressourcen");
            var feeding = store.Process(Message("feed", feed), owner);
            Check(feeding.Status == "applied", "Fütterung ausführen");
            var after = players.Read("12345")!;
            Check(after.Player.Meat == 2 && after.Player.EggPaste == 10 && after.Player.StreamerBotWatchMinutes == 123
                && after.Dinos.Single(d => d.Id == rex.Id).HpPercent == 65 && after.Dinos.Single(d => d.Id == dead.Id) == dead,
                "Nur benötigtes Fleisch und Zieldino ändern; andere Bestände bleiben erhalten");
            Check(store.Process(Message("feed", feed), owner).Status == "duplicate" && Equal(players.Read("12345")!, after), "Nachrichtenwiederholung verbraucht kein weiteres Fleisch");
            Check(store.Process(Message("feed-too-fast", feed), owner).Status == "cooldown", "Neuer Befehl innerhalb der Pause ändert nichts");
            clock.Advance(6);
            Check(store.Process(Message("feed-too-many", $"!fuettern {rex.Id:D} 99"), owner).Status == "invalid", "Zu wenig Fleisch führt zu keiner Änderung");
            Check(Equal(players.Read("12345")!, after), "Ungültige Fütterung verändert keinen Bestand");

            config = settings.Read();
            var restricted = config.Rules with
            {
                Commands = config.Rules.Commands.Select(c => c.Command == GameCommand.Feed ? c with { MinimumRole = ChatRole.Moderator } : c).ToArray()
            };
            Check(settings.Update(config with { Rules = restricted }), "Mindestrolle konfigurieren");
            Check(store.Preview(new ChatPreviewRequest(restricted, Message("denied-preview", $"!fuettern {rex.Id:D} 1"))).Status == "denied", "Vorschau berücksichtigt Zuschauerrolle");
            Check(store.Process(Message("denied", $"!fuettern {rex.Id:D} 1"), owner).Status == "denied", "Unberechtigter Zuschauer kann nicht füttern");
            Check(store.Process(Message("offline", $"!fuettern {rex.Id:D} 1") with { IsLive = false, Role = ChatRole.Moderator }, owner).Status == "denied", "Offline-Berechtigung unabhängig von der Rolle");
            clock.Advance(6);
            Check(store.Process(Message("denied-now", $"!fuettern {rex.Id:D} 1"), owner).Status == "denied", "Abgewiesener Zuschauer verbraucht keine neue Pause");
            Check(store.Process(Message("mod-feed", $"!fuettern {rex.Id:D} 1") with { Role = ChatRole.Moderator }, owner).Status == "applied", "Freigeschalteter Moderator darf live füttern");
            var offlineRules = restricted with { Commands = restricted.Commands.Select(c => c.Command == GameCommand.Feed ? c with { AllowOffline = true } : c).ToArray() };
            Check(store.Preview(new ChatPreviewRequest(offlineRules, Message("offline-preview", $"!fuettern {rex.Id:D} 1") with
                { IsLive = false, Role = ChatRole.Moderator })).WouldChangePlayer, "Ungespeicherte Regeln dürfen in der Vorschau geprüft werden");
            Check(!settings.Read().Rules.Commands.Single(c => c.Command == GameCommand.Feed).AllowOffline, "Vorschau speichert keine geänderten Berechtigungen");

            clock.Advance(8);
            Check(store.TryAcquire("999", competitor), "Abgelaufene Lease kann übernommen werden");
            Reject<ChatLeaseException>(() => store.Process(Message("expired", "!fleisch"), owner));
            store.Release("999", owner);
            Check(!store.TryAcquire("999", owner), "Alter Besitzer kann die neue Lease nicht freigeben");
            store.Release("999", competitor);
            Check(store.TryAcquire("999", owner), "Eigene Verarbeitung nach Freigabe wieder aufnehmen");
            Check(store.TryAcquire("998", competitor), "Unabhängige Kanal-Lease");
            Check(store.Process(Message("wrong-channel", "!dinostart") with { ChannelId = "998" }, competitor).Status == "wrong-channel", "Kanalbindung verhindert fremde Spielaktionen");
            var restarted = new ChatCommandStore(new DinoTameDatabase(file), clock);
            Check(restarted.Process(Message("feed", feed), owner).Status == "duplicate", "Neustart vergisst keine verarbeitete Nachricht");

            Rollback(database, file, store, owner, rex);
            ParallelFeeding(database, store, owner, rex);
            TamingCycle(database, clock, owner);
            GiftCycle(database, clock, owner, file);
            DuelCycle(database, clock, owner);
            ArenaCycle(database, clock, owner);
            BossCycle(database, clock, owner);
            CollectionCycle(database, clock, owner);
            DashboardCycle(database, clock, owner);
            var history = new EventLogStore(database);
            Check(history.Read("45678","Zähmung").Items.Single().Message.Contains("Rex"), "Einmalige Zähmung im Protokoll");
            Check(history.Read("45678","Jagd").Items.Length == 2 && history.Read("Rex Lv. 5","Jagd").Items.Length == 2,
                "Jagd mit Ziel aus Chat und Dashboard");
            Check(history.Read("930","Bosskampf").Items.Length == 3, "Bosskampf für jeden Dino");
            Check(history.Read("911","Tod").Items.Any(e => e.Message.Contains("Duell")), "Tod mit Ursache");
            Guid[] leaseOwners = { Guid.NewGuid(), Guid.NewGuid() };
            var races = Task.WhenAll(leaseOwners.Select(id => Task.Run(() => store.TryAcquire("777", id)))).GetAwaiter().GetResult();
            Check(races.Count(acquired => acquired) == 1, "Bei parallelem Start gewinnt genau ein Kanal-Prozessor");
            var invalid = settings.Read();
            Reject<ArgumentException>(() => settings.Update(invalid with { Rules = invalid.Rules with { Commands = Array.Empty<ChatCommandRule>() } }));
            Reject<ArgumentException>(() => settings.Update(invalid with { Rules = invalid.Rules with { ChannelId = "bad" } }));
            Reject<ArgumentException>(() => ChatCommandEngine.Evaluate(invalid.Rules, Message("bad-role", "!fleisch") with { Role = (ChatRole)99 }, null, new Rules()));
            Reject<ArgumentException>(() => store.TryAcquire("999", Guid.Empty));
            MigrationFromVersion2(Path.Combine(folder, "version2.db"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
        Console.WriteLine("Chat: Berechtigungen, Vorschau, Kanal-Lease, Pausen, Wiederholungen und atomare Fütterung erfolgreich.");
    }

    private static void Rollback(DinoTameDatabase database, string file, ChatCommandStore store, Guid owner, Dino rex)
    {
        var players = new PlayerStore(database);
        var before = players.Read("12345")!;
        Check(players.TryUpdate(before with { Player = before.Player with { Meat = 10 }, Dinos = new[] { rex with { HpPercent = 10 } } }), "Rollback-Spielstand");
        before = players.Read("12345")!;
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_chat_journal BEFORE INSERT ON chat_messages
            BEGIN SELECT RAISE(ABORT, 'test rollback'); END;
            """;
        command.ExecuteNonQuery();
        var message = Message("rollback", $"!fuettern {rex.Id:D} 1") with { Role = ChatRole.Moderator };
        var history = new EventLogStore(database);
        long last = history.Read().Items.First().Id;
        Reject<SqliteException>(() => store.Process(message, owner));
        Check(history.Read().Items.First().Id == last, "Rollback verwirft auch das Spielereignis");
        Check(Equal(players.Read("12345")!, before), "Fehler nach der Fütterung setzt Fleisch, Dino und Revision zurück");
        command.CommandText = "DROP TRIGGER reject_chat_journal";
        command.ExecuteNonQuery();
        Check(store.Process(message, owner).Status == "applied", "Fehlgeschlagene Nachricht bleibt erneut verarbeitbar; Pause wurde zurückgesetzt");
        Check(players.Read("12345")!.Player.Meat == 9, "Nach Wiederholung genau ein Fleischverbrauch");
    }

    private static void MigrationFromVersion2(string file)
    {
        var database = new DinoTameDatabase(file);
        var players = new PlayerStore(database);
        players.TryCreate(new Player("12345", "spieler", "Spieler", Meat: 123));
        var sample = new WatchTimeImport(Guid.NewGuid(), 1, "12345", "spieler", "Spieler", 3600, true);
        new WatchTimeStore(database).Import(sample);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE chat_settings; DROP TABLE chat_leases; DROP TABLE chat_messages; DROP TABLE chat_cooldowns; PRAGMA user_version = 2;";
            command.ExecuteNonQuery();
        }
        var migrated = new DinoTameDatabase(file);
        Check(new PlayerStore(migrated).Read("12345")!.Player.Meat == 123, "Schema-Upgrade erhält Ressourcen");
        Check(new WatchTimeStore(migrated).Import(sample).Status == "duplicate", "Schema-Upgrade erhält Watchtime-Empfangsstand");
        Check(new ChatSettingsStore(migrated).Read().Revision == 1, "Chat-Einstellungen werden einmalig ergänzt");
    }

    private static void GiftCycle(DinoTameDatabase db, TestClock clock, Guid owner, string file)
    {
        var players = new PlayerStore(db);
        players.TryCreate(new Player("901", "anna", "Anna", EggPaste: 20));
        players.TryCreate(new Player("902", "ben", "Ben", EggPaste: 1));
        var rex = new Dino(Guid.NewGuid(), "Rex", 80, 31.7m, EarnedLevels: 3, Xp: 9);
        players.TryUpdate(players.Read("901")! with { Dinos = [rex] });
        var store = new ChatCommandStore(db, clock);
        ChatMessage Msg(string text) => new(Guid.NewGuid().ToString(), "999", "901", "anna", "Anna", text, false);
        string Run(string text) => store.Process(Msg(text), owner).Status;
        const string paste = "!gift paste @BEN 8";
        Check(Run("!gift paste @anna 1") == "invalid" && Run("!gift paste @ben -1") == "invalid", "Kein Selbstgeschenk oder negative Menge");
        Check(Run(paste) == "replied" && Run("!cancel") == "replied" && Run("!confirm") == "invalid", "Abbruch");
        Check(Run(paste) == "replied", "Anfrage erneut möglich");
        clock.Advance(60);
        store.TryAcquire("999", owner);
        Check(Run("!confirm") == "invalid" && Run(paste) == "replied", "Abgelaufene Anfrage");
        var confirm = Msg("!confirm");
        Check(store.Preview(new(new ChatSettingsStore(db).Read().Rules, confirm)).WouldChangePlayer
            && players.Read("901")!.Player.EggPaste == 20, "Vorschau überträgt nichts");
        Check(store.Process(confirm, owner).Status == "applied" && store.Process(confirm, owner).Status == "duplicate"
            && players.Read("901")!.Player.EggPaste == 12 && players.Read("902")!.Player.EggPaste == 9, "Einmalige Übertragung");
        string offer = $"!gift dino @ben {rex.Id:N}";
        Check(Run(offer) == "replied" && Run("!confirm") == "applied" && Run(offer) == "invalid"
            && players.Read("902")!.Dinos.Single() == rex && players.Read("901")!.Dinos.Count == 0, "Dino vollständig übertragen");
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file }.ToString());
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT tamer FROM dino_origins WHERE id=$id";
        query.Parameters.AddWithValue("$id", rex.Id.ToString("D"));
        Check((string?)query.ExecuteScalar() == "901", "Zähmer bleibt erhalten");
        var gifts = new EventLogStore(db).Read("anna","Geschenk");
        Check(new EventLogStore(db).Read(rex.Id.ToString("N"), "Geschenk").Items.Length == 1, "Suche nach kompakter Dino-ID");
        Check(gifts.Items.Length == 2 && gifts.Items.Single(e => e.DinoId == rex.Id.ToString()).Message.Contains("ben"),
            "Geschenke mit Absender und Ziel, ohne Vorschau und Wiederholung");
    }

    private static void DashboardCycle(DinoTameDatabase db, TestClock clock, Guid owner)
    {
        clock.Advance(360);
        var commands = new ChatCommandStore(db, clock, new FixedRolls());
        Check(commands.TryAcquire("999", owner), "Dashboard mit Kanal-Lease");
        var empty = commands.Dashboard();
        Check(empty is { Channel: "999", Encounter: null, Arena: null, Dinos: > 0, Players: > 0, Species: > 0 }, "Übersicht");
        var spawn = new EventRequest("999", "spawn", empty.EncounterKey, "Rex", 5);
        Reject<ChatLeaseException>(() => commands.Control(spawn, Guid.NewGuid(), true));
        Check(!commands.Control(spawn, owner, false).Applied && !commands.Control(spawn with { Level = 3 },owner,true).Applied,
            "Kein Start offline oder mit ungültigem Level");
        Check(commands.Control(spawn,owner,true).Applied && !commands.Control(spawn,owner,true).Applied, "Einmaliger Start");
        var before = commands.Dashboard();
        var resolve = new EventRequest("999", "resolve", before.EncounterKey);
        Check(commands.Control(new("999","boss",before.ArenaKey,"Dragon Beta"),owner,true).Applied, "Paralleler Boss");
        Check(commands.Process(Message("dashboard-hunt","!kill") with { TwitchUserId = "45678" },owner).Status == "applied", "Jäger");
        Check(commands.Process(Message("dashboard-arena","!arena") with { TwitchUserId = "931" },owner).Status == "applied", "Kämpfer");
        var active = commands.Dashboard();
        Check(active.Encounter?.Participants.Single().Contains("Jagd") == true && active.Arena?.Title == "Dragon Beta"
            && active.Arena.Participants.Single().Contains("Rex"), "Beide Teilnehmerlisten");
        Check(!commands.Control(resolve,owner,true).Applied, "Geänderte Teilnehmer schützen");
        var finish = new EventRequest("999","finish",active.ArenaKey);
        Check(commands.Control(finish,owner,true).Applied && !commands.Control(finish,owner,true).Applied,
            "Einmalige Bossauswertung");
        Check(commands.Control(resolve with { Key = active.EncounterKey },owner,true).Applied, "Jagd auswerten");
        var closed = commands.Dashboard();
        var arena = new EventRequest("999","arena",closed.ArenaKey);
        Check(closed is { Encounter: null, Arena: null } && !commands.Control(arena,owner,true).Applied, "Pause bleibt aktiv");
        clock.Advance(301);
        commands.TryAcquire("999",owner);
        Check(commands.Control(arena,owner,true).Applied && commands.Dashboard().Arena?.Title == "PvP-Arena", "PvP öffnen");
        clock.Advance(120);
        commands.TryAcquire("999",owner);
        Check(commands.TickTaming("999",owner,false) != null && commands.Dashboard().Arena == null, "Automatischer Abschluss");
    }

    private static void CollectionCycle(DinoTameDatabase db, TestClock clock, Guid owner)
    {
        var players = new PlayerStore(db);
        var store = new ChatCommandStore(db, clock);
        store.TryAcquire("999", owner);
        ChatCommandResult Run(string text) => store.Process(Message(Guid.NewGuid().ToString(), text) with { TwitchUserId = "45678" }, owner);
        Check(Run("!erfolge").Reply!.Contains("✓ Zähmung") && Run("!erfolge").Reply!.Contains("✓ Jagd"), "Erfolge aus Spielaktionen");
        Check(Run("!rename Rex Ruby").Status == "applied" && Run("!fav ruby").Status == "applied", "Name und Favorit");
        var rex = players.Read("45678")!.Dinos.Single();
        var second = new Dino(Guid.NewGuid(), "Rex", 10);
        Check(rex.Favorite && rex.Nickname == "Ruby" && Duel.Select([second,rex],null,new Random(42)) == rex, "Favorit bevorzugt");
        Check(Duel.Select([second,rex with { HpPercent = 0 }],null,new Random(42)) == second, "Toter Favorit ausgeschlossen");
        Check(players.TryUpdate(players.Read("45678")! with { Dinos = [rex,second] }), "Zweiter Rex");
        Check(Run("!dino Rex").Status == "invalid" && Run("!favs").Reply!.Contains("Ruby"), "Mehrdeutige Spezies");
        Check(Run("!unfav Ruby").Status == "applied" && players.Read("45678")!.Dinos.All(d => !d.Favorite),
            "Favorit entfernen");
        Check(Run("!release Ruby Ruby").Status == "invalid" && Run("!confirm").Status == "invalid", "Doppelte Auswahl ablehnen");
        Check(Run("!release Ruby").Status == "replied", "Freigabe vorbereiten");
        clock.Advance(61);
        store.TryAcquire("999", owner);
        Check(Run("!confirm").Status == "invalid" && players.Read("45678")!.Dinos.Count == 2, "Bestätigung abgelaufen");
        Check(Run("!release Ruby").Status == "replied" && Run("!cancel").Status == "replied"
            && players.Read("45678")!.Dinos.Count == 2, "Freilassen abbrechen");
        Check(Run($"!release Ruby {second.Id}").Status == "replied" && Run("!confirm").Status == "applied"
            && players.Read("45678")!.Dinos.Count == 0, "Freilassen bestätigen");
        Check(Run("!dossier").Reply!.Contains("Rex") && Run("!dossier The Island").Reply!.Contains("Rex"), "Dossier bleibt erhalten");
    }

    private static void BossCycle(DinoTameDatabase db, TestClock clock, Guid owner)
    {
        var players = new PlayerStore(db);
        var settings = new ChatSettingsStore(db);
        var config = settings.Read();
        settings.Update(config with { Rules = config.Rules with { BossChance = 100 } });
        var store = new ChatCommandStore(db,clock,new Random(17));
        Check(Duel.Bosses["The Center Alpha"].Length == 2 && Duel.Bosses["Overseer Gamma"].Count(b => b.Name == "Attack Drone") > 1, "Bossgruppen vollständig");
        var strong = new Dino(Guid.NewGuid(),"Rex",1000000);
        var off = config.Rules with { Abilities = BossAbility.Defaults().Select(a => a with { Chance = 0 }).ToArray() };
        var testRex = strong with { TameLevel = 150 };
        BossResult Simulate(string group, string skill, int power = 100)
        {
            var enabled = off with { Abilities = off.Abilities.Select(a => a.Boss == skill
                ? a with { Chance = 100, Interval = 1, Duration = 2, Threshold = 100, Power = power } : a).ToArray() };
            return Duel.Raid(group,[("930",testRex)],enabled,new Rules(),new FixedRolls());
        }
        var plain = Simulate("Dragon Alpha","none");
        var fire = Simulate("Dragon Alpha","Dragon");
        Check(plain.Activations.Count == 0 && fire.Activations["Dragon"] > 0 && fire.Rounds < plain.Rounds, "Brand verkürzt Kampf");
        foreach (var a in BossAbility.Defaults().Where(a => a.Boss is not ("Hati" or "Sköll")))
        {
            string key = Duel.Bosses.First(g => g.Value.Any(b => b.Name == a.Boss)).Key;
            Check(Simulate(key,a.Boss,25).Activations.ContainsKey(a.Boss), "Auslösung " + a.Boss);
        }
        var wolves = Duel.Raid("Hati and Sköll",[("930",strong with { TameLevel = 10000 })],config.Rules,new Rules(),new FixedRolls());
        Check(wolves.Activations.Keys.Count(k => k is "Hati" or "Sköll") == 1, "Nur der überlebende Wolf wird verstärkt");
        foreach (var group in Duel.Bosses.Keys)
        {
            var result = Duel.Raid(group,[("930",strong)],config.Rules,new Rules(),new Random(17));
            int xp = BossRank.All[group].Rank switch
            {
                <= 15 => 150, <= 27 => 300, <= 34 => 600, <= 41 => 1200, _ => 2400
            };
            var expected = strong.GainXp(xp, new Rules());
            Check(result.Won && result.Reward == xp && result.Team.Single().Xp == expected.Xp
                && result.Team.Single().EarnedLevels == expected.EarnedLevels, "Bossstufe " + group);
        }
        var custom = config.Rules with { MiniXp = 1, GammaXp = 2, BetaXp = 3, AlphaXp = 4, LegendaryXp = 5 };
        foreach (var rank in BossRank.All.Values)
            Check(rank.RewardXp(custom) == rank.Tier, "Individuelle Belohnung " + rank.Name);
        var loss = Duel.Raid("Dragon Alpha",[("930",strong with { TameLevel = 1, HpPercent = 1 })],config.Rules,new Rules(),new FixedRolls());
        Check(!loss.Won && loss.Team.Single().HpPercent == 0 && loss.Reward == 0, "Niederlage ohne Belohnung");
        clock.Advance(300);
        store.TryAcquire("999",owner);
        var limits = new SettingsStore(db);
        var original = limits.Read();
        Check(original.Rules.BossDinoLimit == 20 && limits.Update(original with
            { Rules = original.Rules with { BossDinoLimit = 3 } }), "Gesamtlimit setzen");
        Check(BossRank.All.Count == Duel.Bosses.Count && Duel.Bosses.Keys.All(BossRank.All.ContainsKey)
            && BossRank.All["King Titan Alpha"].Tier == 5, "Rangliste vollständig");
        Check(store.TickTaming("999",owner,false,true)!.Contains("Bosskampf"), "Bossfenster öffnen");
        var forecast = new BossStatusStore(db, clock);
        BossStatus? Status() => forecast.GetAsync().GetAwaiter().GetResult();
        Check(Status() is { Registered: 0, Limit: 3, WinPercent: null, Trials: 0 }, "Leere Anmeldung");
        Check(limits.Update(limits.Read() with { Rules = original.Rules }), "Limit für nächste Runde zurücksetzen");
        players.TryCreate(new Player("930","bossfan","Bossfan",EggPaste:50));
        players.TryUpdate(players.Read("930")! with { Dinos = Enumerable.Range(0,4).Select(_ => strong with { Id = Guid.NewGuid() }).ToArray() });
        string Join() => store.Process(Message(Guid.NewGuid().ToString(),"!arena") with { TwitchUserId = "930" },owner).Status;
        Check(Join()=="applied" && Join()=="applied" && Join()=="applied" && Join()=="invalid", "Drei unterschiedliche Dinos");
        players.TryCreate(new Player("931","reserve","Reserve",EggPaste:50));
        players.TryUpdate(players.Read("931")! with { Dinos = [testRex] });
        var rejected = store.Process(Message("full-boss","!arena") with { TwitchUserId = "931" }, owner);
        Check(rejected.Status == "invalid" && players.Read("931")!.Player.EggPaste == 50, "Volles Team ohne Kosten");
        var before = players.Read("930")!;
        var estimate = Status();
        Check(estimate is { Registered: 3, Eligible: 3, Players: 1, Limit: 3, WinPercent: 100, Trials: 100 }
            && estimate.RewardXp == BossRank.All[estimate.Boss].RewardXp(config.Rules)
            && estimate == Status() && Equal(before,players.Read("930")!), "Stabile Prognose ohne Änderungen");
        clock.Advance(120);
        Check(Status() == null, "Keine Prognose nach Anmeldeschluss");
        store = new ChatCommandStore(db,clock,new Random(17));
        store.TryAcquire("999",owner);
        Check(store.TickTaming("999",owner,false)!.Contains("besiegt") && store.TickTaming("999",owner,false)==null, "Einmalige Bossauswertung");
        var after = players.Read("930")!;
        Check(after.Player.EggPaste == 20 && after.Dinos.Count(d => d.EarnedLevels > 0) == 3, "Alle Kämpfer desselben Besitzers gespeichert");
    }

    private static void ArenaCycle(DinoTameDatabase db, TestClock clock, Guid owner)
    {
        var players = new PlayerStore(db);
        var store = new ChatCommandStore(db, clock, new Random(42));
        string[] ids = ["921","922","923"];
        foreach (string id in ids)
        {
            players.TryCreate(new Player(id, "arena"+id, "Arena"+id, EggPaste: 20));
            players.TryUpdate(players.Read(id)! with { Dinos = [new Dino(Guid.NewGuid(),"Rex",50,Xp: 30)] });
        }
        ChatMessage Join(string id) => new(Guid.NewGuid().ToString(), "999", id, "arena"+id, "Arena"+id, "!arena", true);
        void Advance(int seconds) { clock.Advance(seconds); store.TryAcquire("999", owner); }
        var first = Join(ids[0]);
        Check(store.Preview(new(new ChatSettingsStore(db).Read().Rules, first)).WouldChangePlayer &&
            players.Read(ids[0])!.Player.EggPaste == 20, "Vorschau ohne Einsatz");
        Check(store.Process(first, owner).Status == "applied" && store.Process(Join(ids[0]), owner).Status == "invalid", "Nur eine Anmeldung");
        Advance(120);
        Check(store.Process(Join(ids[1]), owner).Status == "invalid", "Anmeldeschluss");
        Check(store.TickTaming("999",owner,false)!.Contains("zurückerstattet") && players.Read(ids[0])!.Player.EggPaste == 20, "Einzelanmeldung erstatten");
        Check(store.Process(Join(ids[0]),owner).Status == "invalid", "Arenapause");
        Advance(300);
        foreach (string id in ids)
        {
            var m = Join(id);
            if (id == ids[0]) m = m with { Text = $"!arena {players.Read(id)!.Dinos.Single().Id:D}" };
            Check(store.Process(m,owner).Status == "applied", "Arena beitreten");
        }
        store = new ChatCommandStore(db,clock,new Random(42));
        Advance(120);
        Check(store.TickTaming("999",owner,false)!.Contains("30 Eierpaste") && store.TickTaming("999",owner,false) == null, "Genau eine Auszahlung");
        var all = ids.Select(id => players.Read(id)!).ToArray();
        var winner = all.Single(s => s.Dinos.Single().HpPercent > 0);
        Check(winner.Player.EggPaste == 40 && winner.Dinos.Single() is { EarnedLevels: 1, Xp: 30 }
            && all.Where(s => s != winner).All(s => s.Player.EggPaste == 10 && s.Dinos.Single() is { HpPercent: 0, Xp: 10 }), "Einsätze, XP und Ausscheiden");
    }

    private static void DuelCycle(DinoTameDatabase db, TestClock clock, Guid owner)
    {
        var players = new PlayerStore(db);
        var rex = new Dino(Guid.NewGuid(), "Rex", 150);
        var weak = new Dino(Guid.NewGuid(), "Rex", 5, 1, Xp: 20);
        var dead = weak with { Id = Guid.NewGuid(), HpPercent = 0 };
        players.TryCreate(new Player("910", "alice", "Alice"));
        players.TryCreate(new Player("911", "bob", "Bob"));
        players.TryUpdate(players.Read("910")! with { Dinos = [rex] });
        players.TryUpdate(players.Read("911")! with { Dinos = [weak, dead] });
        var store = new ChatCommandStore(db, clock, new FixedRolls());
        ChatMessage Msg(string text, string id = "910") => new(Guid.NewGuid().ToString(), "999", id, "test", "Test", text, true);
        string Run(string text, string id = "910") => store.Process(Msg(text,id), owner).Status;
        Check(Run("!fight @bob") == "replied" && Run("!accept") == "invalid" && Run("!reject","911") == "replied", "Nur Ziel darf antworten");
        Check(Run("!fight bob") == "replied", "Duell ohne ID");
        Check(store.Dashboard().Challenge?.Contains("bob") == true, "Offene Herausforderung anzeigen");
        clock.Advance(30);
        store.TryAcquire("999", owner);
        Check(Run("!accept","911") == "invalid", "Duellfrist");
        Check(Run($"!fight @bob {rex.Id}") == "replied" && Run($"!accept {dead.Id}","911") == "invalid", "Tote ausschließen");
        var accept = Msg($"!accept {weak.Id}","911");
        Check(store.Preview(new(new ChatSettingsStore(db).Read().Rules, accept)).WouldChangePlayer
            && players.Read("910")!.Dinos.Single() == rex, "Vorschau ohne Kampf");
        Check(store.Process(accept, owner).Status == "applied" && store.Process(accept, owner).Status == "duplicate", "Duell nur einmal");
        Check(players.Read("910")!.Dinos.Single() is { Xp: 50, HpPercent: < 100 and > 0 }
            && players.Read("911")!.Dinos.Single(d => d.Id == weak.Id) is { Xp: 5, HpPercent: 0 }, "Gleichzeitige Treffer und XP");
    }

    private sealed class FixedRolls : Random
    {
        public override double NextDouble() => .5;
        public override int Next(int maxValue) => maxValue - 1;
    }

    private static void TamingCycle(DinoTameDatabase db, TestClock clock, Guid owner)
    {
        var players = new PlayerStore(db);
        players.TryCreate(new Player("45678", "test", "Test", EggPaste: 10));
        var settings = new ChatSettingsStore(db);
        var config = settings.Read();
        settings.Update(config with { Rules = config.Rules with { ManualTaming = true,
            Commands = config.Rules.Commands.Select(c => c with { CooldownSeconds = 0 }).ToArray() } });
        var store = new ChatCommandStore(db, clock, new FixedRolls());
        var start = Message("spawn", "!wild Rex 5");
        Check(store.Process(start with { MessageId = "viewer" }, owner).Status == "denied", "Start erfordert Moderation");
        Check(store.Process(start with { Role = ChatRole.Moderator }, owner).Status == "replied", "Rex aus Katalog starten");
        var join = Message("join", "!tame") with { TwitchUserId = "45678" };
        var choice = join with { MessageId = "choice", Text = "!setkibble SIMPLE", IsLive = false };
        Check(store.Process(choice, owner).Status == "applied", "Standard-Kibble auch offline setzen");
        store = new ChatCommandStore(db, clock, new FixedRolls());
        Check(store.Process(choice with { MessageId = "bad", Text = "!setkibble unknown" }, owner).Status == "invalid", "Falsche Sorte ablehnen");
        Check(store.Preview(new(settings.Read().Rules, choice with { Text = "!setkibble" })).WouldChangePlayer, "Reset simulieren");
        Check(store.Preview(new(settings.Read().Rules, join with { Text = "!tame basic" })).Reply!.Contains("Rest: 9"), "Einmalige Auswahl");
        Check(store.Preview(new(settings.Read().Rules, join)).Reply!.Contains("Rest: 0"), "Standard bleibt nach Vorschau erhalten");
        Check(store.Preview(new(settings.Read().Rules, join)).WouldChangePlayer && players.Read("45678")!.Player.EggPaste == 10, "Vorschau ohne Abbuchung");
        Check(store.Process(join, owner).Status == "applied" && players.Read("45678")!.Player.EggPaste == 0, "Kibble bezahlen");
        Check(store.Process(choice with { MessageId = "reset", Text = "!setkibble" }, owner).Reply!.Contains("basic"), "Standard zurücksetzen");
        store = new ChatCommandStore(db, clock, new FixedRolls());
        Check(store.Process(join with { MessageId = "again" }, owner).Status == "invalid", "Einmalige Teilnahme");
        var finish = Message("finish", "!auswerten") with { Role = ChatRole.Moderator };
        Check(store.Process(finish, owner).Status == "replied" && store.Process(finish, owner).Status == "duplicate"
            && players.Read("45678")!.Dinos.Single() is { Species: "Rex", TameLevel: 7 }, "Auswertung vergibt Rex einmal");
        Check(store.TickTaming("999", owner, true) == null, "Manuell kein automatischer Spawn");
        var hunter = join with { MessageId = "hunt", Text = "!kill" };
        var participant = players.Read("45678")!;
        players.TryUpdate(participant with { Player = participant.Player with { EggPaste = 3 } });
        store.Process(start with { MessageId = "hunt-start", Role = ChatRole.Moderator }, owner);
        Check(store.Preview(new(settings.Read().Rules, hunter)).WouldChangePlayer && players.Read("45678")!.Player.EggPaste == 3, "Jagd simulieren");
        Check(store.Process(hunter, owner).Status == "applied" && store.Process(join with { MessageId = "switch" }, owner).Status == "invalid"
            && players.Read("45678")!.Player.EggPaste == 2, "Nur eine Wahl und ein Einsatz");
        var end = finish with { MessageId = "hunt-end" };
        Check(store.Process(end, owner).Reply!.Contains("Letzter Treffer") && store.Process(end, owner).Status == "duplicate"
            && players.Read("45678")!.Player.Meat == 9 && players.Read("45678")!.Dinos.Count == 1, "Jagdertrag genau einmal");
        var hunters = new TamingRound(new("Test", 10, 4000, 100, 10),
            [new("1",0,6,100,true),new("2",0,6,100,true)]);
        Check(Taming.Resolve(hunters,new FixedRolls()).Scores!.Values.Sum(s => s.Meat) == 16 &&
            Taming.Resolve(hunters with { Entries = [hunters.Entries[0], hunters.Entries[1] with { Hunting = false }] },
                new FixedRolls()).Scores!.Values.Sum(s => s.Meat) == 0, "Volle Haltbarkeit nur bei reiner Jagd");
        var mixed = new TamingRound(new("Test", 5, 200, 300, 10),
            [new("1", 0, 8, 100, true, "alpha"), new("2", 0, 5, 100, false, "beta")], HpPerMeat: 20);
        var hit = Taming.Resolve(mixed, new FixedRolls());
        Check(hit.Scores!["1"] == new Contribution(175, 0, 9) && hit.Scores["2"] == new Contribution(25, 220, 1)
            && hit.Outcome.Reply!.Contains("Letzter Treffer: beta"), "Überzähliger Schaden und Rundung");
        var stun = Taming.Resolve(mixed with { Target = new("Test", 5, 300, 20, 10) }, new FixedRolls());
        Check(stun.Scores!["2"].Torpor == 20 && stun.Winners!.Keys.Single() == "2" && stun.Scores.Values.All(s => s.Meat == 0), "Betäubung statt Fleisch");
        var saved = settings.Read();
        settings.Update(saved with { Rules = saved.Rules with { ManualTaming = false } });
        Check(store.TickTaming("999", owner, false) == null, "Offline kein Spawn");
        Check(store.Process(start with { MessageId = "manual", Role = ChatRole.Moderator }, owner).Status == "disabled", "Automatik sperrt manuellen Start");
        Check(store.TickTaming("999", owner, true)!.Contains("90 Sekunden"), "Automatischer Spawn");
        Check(store.TickTaming("999", owner, true) == null, "Keine zweite Runde");
        players.TryCreate(new Player("45679", "auto", "Auto", EggPaste: 2));
        players.TryCreate(new Player("45680", "late", "Late", EggPaste: 2));
        clock.Advance(89);
        store = new ChatCommandStore(db, clock, new FixedRolls());
        store.TryAcquire("999", owner);
        Check(store.Process(join with { MessageId = "auto", TwitchUserId = "45679", Text = "!tame" }, owner).Status == "applied"
            && players.Read("45679")!.Player.EggPaste == 1, "Teilnahme nach 89 Sekunden mit Standard-Kibble");
        clock.Advance(1);
        Check(store.Process(join with { MessageId = "late", TwitchUserId = "45680", Text = "!tame basic" }, owner).Status == "invalid"
            && players.Read("45680")!.Player.EggPaste == 2, "Frist ohne verspätete Abbuchung");
        Check(store.TickTaming("999", owner, false) != null && store.TickTaming("999", owner, false) == null, "Einmalige Auswertung auch offline");
    }

    private static void ParallelFeeding(DinoTameDatabase database, ChatCommandStore store, Guid owner, Dino rex)
    {
        var players = new PlayerStore(database);
        var settings = new ChatSettingsStore(database);
        var rules = settings.Read();
        settings.Update(rules with { Rules = rules.Rules with
        {
            Commands = rules.Rules.Commands.Select(c => c.Command == GameCommand.Feed ? c with { CooldownSeconds = 0 } : c).ToArray()
        } });
        var snapshot = players.Read("12345")!;
        players.TryUpdate(snapshot with { Player = snapshot.Player with { Meat = 1 }, Dinos = new[] { rex with { HpPercent = 10 } } });
        var results = Task.WhenAll(new[] { "parallel-a", "parallel-b" }.Select(id => Task.Run(() =>
            store.Process(Message(id, $"!fuettern {rex.Id:D} 1") with { Role = ChatRole.Moderator }, owner)))).GetAwaiter().GetResult();
        Check(results.Count(result => result.Status == "applied") == 1 && results.Count(result => result.Status == "invalid") == 1,
            "Zwei gleichzeitige Fütterungen können einen Fleischbestand nicht doppelt ausgeben");
        var after = players.Read("12345")!;
        Check(after.Player.Meat == 0 && after.Dinos.Single().HpPercent == 15, "Genau ein Fleisch und eine Heilung bei parallelen Befehlen");
    }

    private static ChatMessage Message(string id, string text) => new(id, "999", "12345", "spieler", "Spieler", text, true);
    private static bool Equal(PlayerSnapshot left, PlayerSnapshot right) => left.Revision == right.Revision
        && left.Player == right.Player && left.Dinos.SequenceEqual(right.Dinos);
    private static void Check(bool success, string name) { if (!success) throw new Exception("Chat: " + name); }
    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception(typeof(T).Name + " erwartet");
    }
    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(int seconds) => now = now.AddSeconds(seconds);
    }
}
