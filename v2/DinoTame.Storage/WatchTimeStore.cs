using System.Globalization;
using DinoTame.Core;

namespace DinoTame.Storage;

public sealed class WatchTimeConflictException(string message) : Exception(message);

public sealed class WatchTimeStore(DinoTameDatabase database)
{
    /// <summary>Atomically stores the source checkpoint, player revision and regeneration. Historical totals are only a baseline.</summary>
    public WatchTimeImportResult Import(WatchTimeImport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        input.Validate();
        using var db = database.Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT source_id FROM streamerbot_source WHERE id=1";
        string? boundSource = command.ExecuteScalar() as string;
        if (boundSource != null && boundSource != input.SourceId.ToString("D"))
            throw new WatchTimeConflictException("Die Datenbank ist bereits an eine andere Streamer.bot-Quelle gebunden.");
        if (boundSource == null)
        {
            command.CommandText = "INSERT INTO streamerbot_source VALUES (1, $source)";
            command.Parameters.AddWithValue("$source", input.SourceId.ToString("D"));
            command.ExecuteNonQuery();
        }
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO players (twitch_user_id, login, display_name, streamerbot_watch_minutes, egg_paste)
            VALUES ($id, $login, $name, $minutes, $start) ON CONFLICT(twitch_user_id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", input.TwitchUserId);
        command.Parameters.AddWithValue("$login", input.Login);
        command.Parameters.AddWithValue("$name", input.DisplayName);
        command.Parameters.AddWithValue("$minutes", input.CounterSeconds / 60);
        command.Parameters.AddWithValue("$start", Player.StartingPaste);
        bool created = command.ExecuteNonQuery() == 1;

        command.Parameters.Clear();
        command.Parameters.AddWithValue("$id", input.TwitchUserId);
        command.CommandText = "SELECT revision,egg_paste FROM players WHERE twitch_user_id=$id";
        long revision, balance;
        using (var player = command.ExecuteReader())
        {
            if (!player.Read()) throw new InvalidDataException("Spieler fehlt.");
            revision = player.GetInt64(0);
            balance = player.GetInt64(1);
        }
        command.CommandText = """
            SELECT sequence, counter_seconds, was_live, remainder_seconds, credited_minutes, source_login, source_display_name
            FROM streamerbot_watch WHERE twitch_user_id=$id;
            """;
        Checkpoint? previous = null;
        using (var row = command.ExecuteReader())
        {
            if (row.Read()) previous = new Checkpoint(row.GetInt64(0), row.GetInt64(1), row.GetBoolean(2),
                row.GetInt64(3), row.GetInt64(4), row.GetString(5), row.GetString(6));
        }
        if (previous != null && input.Sequence <= previous.Sequence)
        {
            if (input.Sequence == previous.Sequence && (input.CounterSeconds != previous.CounterSeconds
                || input.IsLive != previous.IsLive || input.Login != previous.Login || input.DisplayName != previous.DisplayName))
                throw new WatchTimeConflictException("Dieselbe Übertragungsnummer wurde mit anderen Daten erneut verwendet.");
            transaction.Commit();
            return new WatchTimeImportResult(input.Sequence == previous.Sequence ? "duplicate" : "stale",
                previous.Sequence, previous.CounterSeconds, 0, previous.CreditedMinutes, revision);
        }

        long remainder = previous?.RemainderSeconds ?? 0;
        long credited = 0;
        string status;
        if (previous == null) status = "initialized";
        else if (input.CounterSeconds < previous.CounterSeconds) status = "reset";
        else if (!input.IsLive) status = "offline";
        else
        {
            // The configured Streamer.bot action only increases its counter while live.
            // A known offline baseline therefore does not discard the first new live minute.
            status = previous.IsLive ? "applied" : "resumed";
            long delta = input.CounterSeconds - previous.CounterSeconds;
            long partial = delta % 60 + remainder;
            credited = delta / 60 + partial / 60;
            remainder = partial % 60;
        }
        long total = previous?.CreditedMinutes ?? 0;
        if (total > long.MaxValue - credited) throw new ArgumentOutOfRangeException(nameof(input), "Die gutgeschriebene Zuschauerzeit ist zu groß.");
        total += credited;

        long reward = 0;
        if (credited > 0)
        {
            var rules = SettingsStore.Read(db, transaction).Rules;
            long hours = total / 60 - (total - credited) / 60;
            reward = (long)Math.Min(long.MaxValue - balance, (decimal)hours * rules.HourlyPaste);
            if (reward > 0) EventLogStore.Record(db,transaction,"Zuschauerzeit",$"+{reward} Eierpaste · {hours} Live-Stunden",input.TwitchUserId);
            foreach (var dino in PlayerStore.ReadDinos(db, transaction, input.TwitchUserId))
            {
                dino.Validate();
                var healed = dino.Watch(credited, rules);
                if (dino.HpPercent == 0 && healed.HpPercent > 0)
                    EventLogStore.Record(db,transaction,"Wiederbelebung","Durch Zuschauerzeit wiederbelebt",input.TwitchUserId,healed);
                command.Parameters.Clear();
                command.CommandText = "UPDATE dinos SET hp_percent=$hp, dead_minutes=$dead WHERE id=$dino AND owner_id=$id";
                command.Parameters.AddWithValue("$hp", healed.HpPercent.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("$dead", healed.DeadMinutes);
                command.Parameters.AddWithValue("$dino", healed.Id.ToString("D"));
                command.Parameters.AddWithValue("$id", input.TwitchUserId);
                command.ExecuteNonQuery();
            }
        }
        if (!created)
        {
            if (revision == long.MaxValue) throw new WatchTimeConflictException("Die Spielerrevision kann nicht weiter erhöht werden.");
            command.Parameters.Clear();
            command.CommandText = "UPDATE players SET egg_paste=egg_paste+min($reward,9223372036854775807-egg_paste), streamerbot_watch_minutes=$minutes, revision=revision+1 WHERE twitch_user_id=$id";
            command.Parameters.AddWithValue("$reward", reward);
            command.Parameters.AddWithValue("$minutes", input.CounterSeconds / 60);
            command.Parameters.AddWithValue("$id", input.TwitchUserId);
            command.ExecuteNonQuery();
            revision++;
        }
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO streamerbot_watch (twitch_user_id, sequence, counter_seconds, was_live, remainder_seconds,
                credited_minutes, source_login, source_display_name)
            VALUES ($id, $sequence, $seconds, $live, $remainder, $credited, $login, $name)
            ON CONFLICT(twitch_user_id) DO UPDATE SET sequence=excluded.sequence, counter_seconds=excluded.counter_seconds,
                was_live=excluded.was_live, remainder_seconds=excluded.remainder_seconds, credited_minutes=excluded.credited_minutes,
                source_login=excluded.source_login, source_display_name=excluded.source_display_name;
            """;
        command.Parameters.AddWithValue("$id", input.TwitchUserId);
        command.Parameters.AddWithValue("$sequence", input.Sequence);
        command.Parameters.AddWithValue("$seconds", input.CounterSeconds);
        command.Parameters.AddWithValue("$live", input.IsLive);
        command.Parameters.AddWithValue("$remainder", remainder);
        command.Parameters.AddWithValue("$credited", total);
        command.Parameters.AddWithValue("$login", input.Login);
        command.Parameters.AddWithValue("$name", input.DisplayName);
        command.ExecuteNonQuery();
        transaction.Commit();
        return new WatchTimeImportResult(status, input.Sequence, input.CounterSeconds, credited, total, revision);
    }

    private sealed record Checkpoint(long Sequence, long CounterSeconds, bool IsLive, long RemainderSeconds,
        long CreditedMinutes, string Login, string DisplayName);
}
