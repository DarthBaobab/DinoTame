using System.Globalization;
using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

public sealed class PlayerStore(DinoTameDatabase database)
{
    /// <summary>Finds literal substrings in IDs, logins and display names. Results have a stable order and bounded size.</summary>
    public PlayerSearchResult Search(string? query = null, int offset = 0, int limit = 50)
    {
        query = query?.Trim() ?? "";
        if (query.Length > 128) throw new ArgumentException("Die Suche darf höchstens 128 Zeichen enthalten.", nameof(query));
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit), "Erlaubt sind 1 bis 100 Treffer pro Seite.");
        using var db = database.Open();
        db.CreateFunction("search_fold", (string text) => text.ToUpperInvariant(), isDeterministic: true);
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT p.twitch_user_id, p.login, p.display_name, p.egg_paste, p.meat, p.streamerbot_watch_minutes,
                p.revision, (SELECT count(*) FROM dinos d WHERE d.owner_id=p.twitch_user_id)
            FROM players p
            WHERE $query='' OR instr(p.twitch_user_id, $query)>0
                OR instr(search_fold(p.login), $query)>0 OR instr(search_fold(p.display_name), $query)>0
            ORDER BY p.login COLLATE NOCASE, p.twitch_user_id
            LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$query", query.ToUpperInvariant());
        command.Parameters.AddWithValue("$offset", offset);
        command.Parameters.AddWithValue("$limit", limit + 1);
        using var rows = command.ExecuteReader();
        var matches = new List<PlayerSummary>();
        while (rows.Read())
            matches.Add(new PlayerSummary(rows.GetInt64(6), ReadPlayer(rows), rows.GetInt32(7)));
        return new PlayerSearchResult(matches.Take(limit).ToArray(), offset, limit, matches.Count > limit);
    }

    /// <summary>Creates a player with an empty collection. An existing Twitch ID is never overwritten.</summary>
    public bool TryCreate(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        player.Validate();
        using var db = database.Open();
        return TryCreate(db, null, player);
    }

    internal static bool TryCreate(SqliteConnection db, SqliteTransaction? transaction, Player player)
    {
        player.Validate();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO players (twitch_user_id, login, display_name, egg_paste, meat, streamerbot_watch_minutes)
            VALUES ($id, $login, $name, $paste, $meat, $watch)
            ON CONFLICT(twitch_user_id) DO NOTHING;
            """;
        AddPlayerParameters(command, player);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>Reads player and collection from the same database snapshot. Returns null for unknown IDs.</summary>
    public PlayerSnapshot? Read(string twitchUserId)
    {
        Player.ValidateId(twitchUserId);
        using var db = database.Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var snapshot = Read(db, transaction, twitchUserId);
        transaction.Commit();
        return snapshot;
    }

    internal static PlayerSnapshot? Read(SqliteConnection db, SqliteTransaction transaction, string twitchUserId)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT twitch_user_id, login, display_name, egg_paste, meat, streamerbot_watch_minutes, revision
            FROM players WHERE twitch_user_id = $id;
            """;
        command.Parameters.AddWithValue("$id", twitchUserId);
        Player player;
        long revision;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) return null;
            player = ReadPlayer(row);
            revision = row.GetInt64(6);
        }
        var dinos = ReadDinos(db, transaction, twitchUserId);
        var snapshot = new PlayerSnapshot(revision, player, dinos);
        snapshot.Validate();
        return snapshot;
    }

    /// <summary>
    /// Replaces inventory and the entire collection atomically, advancing the revision on success.
    /// False means the player is missing or the revision is stale; no changes were written.
    /// A Dino ID owned by another player causes a constraint error and rolls back the whole update.
    /// Watch minutes are an absolute value received from Streamer.bot, never a delta or local timer.
    /// </summary>
    public bool TryUpdate(PlayerSnapshot input)
    {
        ArgumentNullException.ThrowIfNull(input);
        input.Validate();
        if (input.Revision == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(input));
        using var db = database.Open();
        using var transaction = db.BeginTransaction();
        bool updated = TryUpdate(db, transaction, input);
        if (updated)
        {
            EventLogStore.Record(db,transaction,"Administration",
                $"Spielerstand gespeichert · {input.Dinos.Count} Dinos · {input.Player.EggPaste} Eierpaste · {input.Player.Meat} Fleisch",
                input.Player.TwitchUserId);
            transaction.Commit();
        }
        return updated;
    }

    internal static bool TryUpdate(SqliteConnection db, SqliteTransaction transaction, PlayerSnapshot input)
    {
        input.Validate();
        if (input.Revision == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(input));
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE players SET login=$login, display_name=$name, egg_paste=$paste, meat=$meat,
                streamerbot_watch_minutes=$watch, revision=revision+1
            WHERE twitch_user_id=$id AND revision=$revision;
            """;
        AddPlayerParameters(command, input.Player);
        command.Parameters.AddWithValue("$revision", input.Revision);
        if (command.ExecuteNonQuery() == 0) return false;

        command.Parameters.Clear();
        command.CommandText = "DELETE FROM dinos WHERE owner_id=$owner";
        command.Parameters.AddWithValue("$owner", input.Player.TwitchUserId);
        command.ExecuteNonQuery();

        command.CommandText = """
            INSERT INTO dinos (id, owner_id, species, tame_level, hp_percent, dead_minutes, earned_levels, xp)
            VALUES ($id, $owner, $species, $tame, $hp, $dead, $levels, $xp);
            """;
        foreach (var dino in input.Dinos)
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$id", dino.Id.ToString("D"));
            command.Parameters.AddWithValue("$owner", input.Player.TwitchUserId);
            command.Parameters.AddWithValue("$species", dino.Species);
            command.Parameters.AddWithValue("$tame", dino.TameLevel);
            // Text preserves all decimal digits across cultures and database round trips.
            command.Parameters.AddWithValue("$hp", dino.HpPercent.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$dead", dino.DeadMinutes);
            command.Parameters.AddWithValue("$levels", dino.EarnedLevels);
            command.Parameters.AddWithValue("$xp", dino.Xp);
            command.ExecuteNonQuery();
            if (dino.Nickname != null || dino.Favorite)
            {
                using var label = db.CreateCommand();
                label.Transaction = transaction;
                label.CommandText = "INSERT INTO dino_labels VALUES ($id,$name,$fav)";
                label.Parameters.AddWithValue("$id", dino.Id.ToString("D"));
                label.Parameters.AddWithValue("$name", (object?)dino.Nickname ?? DBNull.Value);
                label.Parameters.AddWithValue("$fav", dino.Favorite);
                label.ExecuteNonQuery();
            }
        }
        return true;
    }

    internal static Dino[] ReadDinos(SqliteConnection db, SqliteTransaction transaction, string twitchUserId)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, species, tame_level, hp_percent, dead_minutes, earned_levels, xp, nickname, coalesce(favorite,0)
            FROM dinos LEFT JOIN dino_labels ON dino=id WHERE owner_id=$id ORDER BY id;
            """;
        command.Parameters.AddWithValue("$id", twitchUserId);
        using var rows = command.ExecuteReader();
        var dinos = new List<Dino>();
        while (rows.Read())
            dinos.Add(new Dino(Guid.Parse(rows.GetString(0)), rows.GetString(1), rows.GetInt32(2),
                decimal.Parse(rows.GetString(3), CultureInfo.InvariantCulture), rows.GetInt32(4),
                rows.GetInt32(5), rows.GetInt32(6), rows.IsDBNull(7) ? null : rows.GetString(7), rows.GetBoolean(8)));
        return dinos.ToArray();
    }

    private static Player ReadPlayer(SqliteDataReader row) => new(row.GetString(0), row.GetString(1), row.GetString(2),
        row.GetInt64(3), row.GetInt64(4), row.GetInt64(5));

    private static void AddPlayerParameters(SqliteCommand command, Player player)
    {
        command.Parameters.AddWithValue("$id", player.TwitchUserId);
        command.Parameters.AddWithValue("$login", player.Login);
        command.Parameters.AddWithValue("$name", player.DisplayName);
        command.Parameters.AddWithValue("$paste", player.EggPaste);
        command.Parameters.AddWithValue("$meat", player.Meat);
        command.Parameters.AddWithValue("$watch", player.StreamerBotWatchMinutes);
    }
}
