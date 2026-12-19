using System.Text.Json;
using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

public sealed class DinoTameDatabase
{
    public const int CurrentVersion = 11;
    private readonly string connectionString;

    public DinoTameDatabase(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        connectionString = new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true }.ToString();
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version";
        long version = (long)command.ExecuteScalar()!;
        if (version > CurrentVersion) throw new InvalidDataException("Die Datenbank stammt aus einer neueren DinoTame-Version.");
        if (version == 0)
        {
            // Version 0 includes the original v2 database containing only settings.
            // The migration is additive and preserves its rules and revision.
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS settings (
                    id INTEGER PRIMARY KEY CHECK(id=1), revision INTEGER NOT NULL, rules TEXT NOT NULL
                );
                INSERT OR IGNORE INTO settings VALUES (1, 1, $initial);
                CREATE TABLE players (
                    twitch_user_id TEXT PRIMARY KEY NOT NULL
                        CHECK(length(twitch_user_id) BETWEEN 1 AND 32
                            AND twitch_user_id NOT GLOB '*[^0-9]*' AND substr(twitch_user_id, 1, 1) <> '0'),
                    login TEXT NOT NULL COLLATE NOCASE
                        CHECK(length(login) BETWEEN 1 AND 64 AND login NOT GLOB '*[^a-zA-Z0-9_]*'),
                    display_name TEXT NOT NULL CHECK(length(trim(display_name)) BETWEEN 1 AND 128),
                    egg_paste INTEGER NOT NULL DEFAULT 0 CHECK(egg_paste >= 0),
                    meat INTEGER NOT NULL DEFAULT 0 CHECK(meat >= 0),
                    streamerbot_watch_minutes INTEGER NOT NULL DEFAULT 0 CHECK(streamerbot_watch_minutes >= 0),
                    revision INTEGER NOT NULL DEFAULT 1 CHECK(revision >= 1)
                ) STRICT;
                CREATE TABLE dinos (
                    id TEXT PRIMARY KEY NOT NULL,
                    owner_id TEXT NOT NULL REFERENCES players(twitch_user_id),
                    species TEXT NOT NULL CHECK(length(trim(species)) BETWEEN 1 AND 128),
                    tame_level INTEGER NOT NULL CHECK(tame_level BETWEEN 1 AND 2147483647),
                    hp_percent TEXT NOT NULL CHECK(CAST(hp_percent AS REAL) BETWEEN 0 AND 100),
                    dead_minutes INTEGER NOT NULL CHECK(dead_minutes BETWEEN 0 AND 2147483647),
                    earned_levels INTEGER NOT NULL CHECK(earned_levels >= 0 AND tame_level + earned_levels <= 2147483647),
                    xp INTEGER NOT NULL CHECK(xp BETWEEN 0 AND 2147483647)
                ) STRICT;
                CREATE INDEX ix_players_login ON players(login);
                CREATE INDEX ix_dinos_owner ON dinos(owner_id);
                PRAGMA user_version = 1;
                """;
            command.Parameters.AddWithValue("$initial", JsonSerializer.Serialize(new Rules()));
            command.ExecuteNonQuery();
        }
        if (version < 2)
        {
            command.Parameters.Clear();
            command.CommandText = """
                CREATE TABLE streamerbot_source (
                    id INTEGER PRIMARY KEY CHECK(id=1), source_id TEXT NOT NULL
                ) STRICT;
                CREATE TABLE streamerbot_watch (
                    twitch_user_id TEXT PRIMARY KEY NOT NULL REFERENCES players(twitch_user_id),
                    sequence INTEGER NOT NULL CHECK(sequence > 0),
                    counter_seconds INTEGER NOT NULL CHECK(counter_seconds >= 0),
                    was_live INTEGER NOT NULL CHECK(was_live IN (0, 1)),
                    remainder_seconds INTEGER NOT NULL CHECK(remainder_seconds BETWEEN 0 AND 59),
                    credited_minutes INTEGER NOT NULL CHECK(credited_minutes >= 0),
                    source_login TEXT NOT NULL, source_display_name TEXT NOT NULL
                ) STRICT;
                PRAGMA user_version = 2;
                """;
            command.ExecuteNonQuery();
        }
        if (version < 3)
        {
            command.Parameters.Clear();
            command.CommandText = """
                CREATE TABLE chat_settings (
                    id INTEGER PRIMARY KEY CHECK(id=1), revision INTEGER NOT NULL CHECK(revision > 0), rules TEXT NOT NULL
                ) STRICT;
                INSERT INTO chat_settings VALUES (1, 1, $chat);
                CREATE TABLE chat_leases (
                    channel_id TEXT PRIMARY KEY NOT NULL, owner_id TEXT NOT NULL, expires_ms INTEGER NOT NULL
                ) STRICT;
                CREATE TABLE chat_messages (
                    channel_id TEXT NOT NULL, message_id TEXT NOT NULL, user_id TEXT NOT NULL,
                    result_status TEXT NOT NULL, reply TEXT, player_revision INTEGER,
                    PRIMARY KEY(channel_id, message_id)
                ) STRICT;
                CREATE TABLE chat_cooldowns (
                    channel_id TEXT NOT NULL, user_id TEXT NOT NULL, command TEXT NOT NULL, last_run_ms INTEGER NOT NULL,
                    PRIMARY KEY(channel_id, user_id, command)
                ) STRICT;
                PRAGMA user_version = 3;
                """;
            command.Parameters.AddWithValue("$chat", JsonSerializer.Serialize(ChatRules.Defaults()));
            command.ExecuteNonQuery();
        }
        if (version < 4)
        {
            command.CommandText = "CREATE TABLE IF NOT EXISTS taming(channel TEXT PRIMARY KEY, round_json TEXT NOT NULL) STRICT; PRAGMA user_version=4;";
            command.ExecuteNonQuery();
        }
        if (version < 5)
        {
            command.CommandText = "CREATE TABLE IF NOT EXISTS kibble_preferences(user_id TEXT PRIMARY KEY, variety TEXT NOT NULL) STRICT; PRAGMA user_version=5;";
            command.ExecuteNonQuery();
        }
        if (version < 10)
        {
            if (version >= 3)
            {
                command.CommandText = "SELECT rules FROM chat_settings WHERE id=1";
                var previous = JsonSerializer.Deserialize<ChatRules>((string)command.ExecuteScalar()!)!;
                var combined = previous.Commands.ToList();
                foreach (var addition in ChatRules.Defaults().Commands.Where(c => c.Command >= GameCommand.Spawn && !combined.Any(old => old.Command == c.Command)))
                {
                    string trigger = addition.Trigger;
                    while (combined.Any(c => c.Trigger.Equals(trigger, StringComparison.OrdinalIgnoreCase))) trigger += "_";
                    combined.Add(addition with { Trigger = trigger });
                }
                var upgraded = previous with { Commands = combined };
                upgraded.Validate();
                command.CommandText = "UPDATE chat_settings SET rules=$new, revision=revision+1 WHERE id=1";
                command.Parameters.AddWithValue("$new", JsonSerializer.Serialize(upgraded));
                command.ExecuteNonQuery();
            }
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS encounter_scores(channel TEXT PRIMARY KEY, scores TEXT NOT NULL) STRICT;
                CREATE TABLE IF NOT EXISTS pending_gifts(channel TEXT, sender TEXT, expires INTEGER NOT NULL,
                    payload TEXT NOT NULL, PRIMARY KEY(channel,sender)) STRICT;
                CREATE TABLE IF NOT EXISTS dino_origins(id TEXT PRIMARY KEY, tamer TEXT NOT NULL) STRICT;
                INSERT OR IGNORE INTO dino_origins SELECT id,owner_id FROM dinos;
                CREATE TRIGGER IF NOT EXISTS remember_tamer AFTER INSERT ON dinos BEGIN
                    INSERT OR IGNORE INTO dino_origins VALUES(NEW.id, NEW.owner_id);
                END;
                CREATE TABLE IF NOT EXISTS duels(channel TEXT PRIMARY KEY, challenger TEXT NOT NULL, target TEXT NOT NULL,
                    fighter TEXT NOT NULL, expires INTEGER NOT NULL) STRICT;
                CREATE TABLE IF NOT EXISTS arena(channel TEXT PRIMARY KEY, deadline INTEGER NOT NULL, state TEXT) STRICT;
                CREATE TABLE IF NOT EXISTS dino_labels(dino TEXT PRIMARY KEY REFERENCES dinos(id) ON DELETE CASCADE,
                    nickname TEXT, favorite INTEGER NOT NULL) STRICT;
                CREATE TABLE IF NOT EXISTS dossier(owner TEXT, species TEXT COLLATE NOCASE, PRIMARY KEY(owner,species)) STRICT;
                INSERT OR IGNORE INTO dossier SELECT owner_id,species FROM dinos;
                CREATE TABLE IF NOT EXISTS achievements(owner TEXT, category TEXT, PRIMARY KEY(owner,category)) STRICT;
                INSERT OR IGNORE INTO achievements SELECT owner_id,'Level' FROM dinos WHERE earned_levels>0;
                CREATE TRIGGER IF NOT EXISTS discover_species AFTER INSERT ON dinos BEGIN
                    INSERT OR IGNORE INTO dossier VALUES(NEW.owner_id,NEW.species);
                    INSERT OR IGNORE INTO achievements SELECT NEW.owner_id,'Level' WHERE NEW.earned_levels>0;
                END;
                PRAGMA user_version=10;
                """;
            command.ExecuteNonQuery();
        }
        if (version < 11)
        {
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS game_events(
                    id INTEGER PRIMARY KEY, at_ms INTEGER NOT NULL, category TEXT NOT NULL,
                    user_id TEXT, login TEXT, dino_id TEXT, message TEXT NOT NULL
                ) STRICT;
                CREATE INDEX IF NOT EXISTS ix_events_category ON game_events(category,id);
                CREATE TRIGGER IF NOT EXISTS log_registration AFTER INSERT ON players BEGIN
                    INSERT INTO game_events(at_ms,category,user_id,login,message)
                    VALUES(CAST(unixepoch('subsec')*1000 AS INTEGER),'Registrierung',NEW.twitch_user_id,NEW.login,
                           'Konto angelegt · ' || NEW.egg_paste || ' Eierpaste');
                END;
                PRAGMA user_version=11;
                """;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    internal SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }
}
