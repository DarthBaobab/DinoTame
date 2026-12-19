using DinoTame.Core;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

public sealed class ChatLeaseException() : Exception("Ein anderer Chat-Prozessor ist aktiv oder die eigene Kanal-Lease ist abgelaufen.");

public sealed partial class ChatCommandStore(DinoTameDatabase database, TimeProvider? clock = null, Random? dice = null)
{
    public const int LeaseSeconds = 30;
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    public bool TryAcquire(string channelId, Guid ownerId)
    {
        ValidateOwner(channelId, ownerId);
        using var db = database.Open();
        using var transaction = db.BeginTransaction();
        long now = time.GetUtcNow().ToUnixTimeMilliseconds();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO chat_leases VALUES ($channel, $owner, $expiry)
            ON CONFLICT(channel_id) DO UPDATE SET owner_id=excluded.owner_id, expires_ms=excluded.expires_ms
            WHERE chat_leases.owner_id=$owner OR chat_leases.expires_ms <= $now;
            """;
        command.Parameters.AddWithValue("$channel", channelId);
        command.Parameters.AddWithValue("$owner", ownerId.ToString("D"));
        command.Parameters.AddWithValue("$expiry", now + LeaseSeconds * 1000L);
        command.Parameters.AddWithValue("$now", now);
        bool acquired = command.ExecuteNonQuery() == 1;
        transaction.Commit();
        return acquired;
    }

    public void Release(string channelId, Guid ownerId)
    {
        ValidateOwner(channelId, ownerId);
        using var db = database.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM chat_leases WHERE channel_id=$channel AND owner_id=$owner";
        command.Parameters.AddWithValue("$channel", channelId);
        command.Parameters.AddWithValue("$owner", ownerId.ToString("D"));
        command.ExecuteNonQuery();
    }

    /// <summary>Called by the trusted Twitch transport. Role/channel/live metadata must be verified upstream.</summary>
    public ChatCommandResult Process(ChatMessage message, Guid ownerId)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.Validate();
        ValidateOwner(message.ChannelId, ownerId);
        using var db = database.Open();
        using var transaction = db.BeginTransaction();
        long now = time.GetUtcNow().ToUnixTimeMilliseconds();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT count(*) FROM chat_leases WHERE channel_id=$channel AND owner_id=$owner AND expires_ms>$now";
        command.Parameters.AddWithValue("$channel", message.ChannelId);
        command.Parameters.AddWithValue("$owner", ownerId.ToString("D"));
        command.Parameters.AddWithValue("$now", now);
        if ((long)command.ExecuteScalar()! != 1) throw new ChatLeaseException();
        var chat = ChatSettingsStore.Read(db, transaction).Rules;
        if (chat.ChannelId.Length == 0) return new("disabled", null);
        if (chat.ChannelId != message.ChannelId) return new("wrong-channel", null);
        if (!message.Text.TrimStart().StartsWith('!')) return new("ignored", null);

        command.Parameters.Clear();
        command.CommandText = "SELECT count(*) FROM chat_messages WHERE channel_id=$channel AND message_id=$message";
        command.Parameters.AddWithValue("$channel", message.ChannelId);
        command.Parameters.AddWithValue("$message", message.MessageId);
        if ((long)command.ExecuteScalar()! > 0) return new("duplicate", null);
        var current = PlayerStore.Read(db, transaction, message.TwitchUserId);
        var game = SettingsStore.Read(db, transaction).Rules;
        TamingResult? taming = null;
        WildDino? target = null;
        var gifts = new Gifts(db, transaction, chat, current, now, message);
        var duels = new DuelRequests(db, transaction, chat, game, message, current, now, dice ?? Random.Shared);
        var outcome = ChatCommandEngine.Evaluate(chat, message, current, game, (kind, words) =>
        {
            var active = ReadRound(db, transaction, message.ChannelId);
            target = active?.Target;
            if (active?.EndsMs <= now) return new("invalid", "Die Teilnahmezeit ist abgelaufen.");
            taming = Taming.Evaluate(kind, words, current, active, dice ?? Random.Shared, Kibble(db, transaction, message.TwitchUserId), chat);
            return taming.Outcome;
        }, gifts.Evaluate, duels.Evaluate, new ProgressLog(db, transaction, message.TwitchUserId).Show);
        string trigger = message.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
        var rule = chat.FindCommand(trigger);
        bool useCooldown = rule != null && outcome.Status is "applied" or "replied" or "invalid";
        if (useCooldown)
        {
            command.Parameters.Clear();
            command.CommandText = "SELECT last_run_ms FROM chat_cooldowns WHERE channel_id=$channel AND user_id=$user AND command=$command";
            command.Parameters.AddWithValue("$channel", message.ChannelId);
            command.Parameters.AddWithValue("$user", message.TwitchUserId);
            command.Parameters.AddWithValue("$command", rule!.Command.ToString());
            if (command.ExecuteScalar() is long previous && now - previous < rule.CooldownSeconds * 1000L)
            {
                outcome = new ChatEvaluation("cooldown", null);
                useCooldown = false;
            }
        }

        if (outcome.Kibble != null)
        {
            command.Parameters.Clear();
            command.CommandText = "INSERT OR REPLACE INTO kibble_preferences VALUES ($user,$choice)";
            command.Parameters.AddWithValue("$user", message.TwitchUserId);
            command.Parameters.AddWithValue("$choice", outcome.Kibble);
            command.ExecuteNonQuery();
        }
        long? revision = current?.Revision;
        if (taming != null && outcome.Status is "applied" or "replied")
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$channel", message.ChannelId);
            command.CommandText = "DELETE FROM taming WHERE channel=$channel";
            if (taming.Next != null)
            {
                command.CommandText = "INSERT OR REPLACE INTO taming VALUES ($channel,$round)";
                command.Parameters.AddWithValue("$round", JsonSerializer.Serialize(taming.Next));
            }
            command.ExecuteNonQuery();
            if (target != null) SaveScores(db, transaction, message.ChannelId, taming, target);
            if (taming.Scores?.GetValueOrDefault(message.TwitchUserId)?.Meat > 0) revision++;
            if (taming.Winners != null)
            {
                foreach (var (user, dino) in taming.Winners)
                {
                    long updated = Award(db, transaction, user, dino);
                    if (user == message.TwitchUserId) revision = updated;
                }
            }
        }
        if (outcome.ChangedPlayer is PlayerSnapshot changed)
        {
            changed.Validate();
            if (current == null)
            {
                if (!PlayerStore.TryCreate(db, transaction, changed.Player)) throw new InvalidOperationException("Registrierung fehlgeschlagen.");
                revision = 1;
            }
            else
            {
                if (!PlayerStore.TryUpdate(db, transaction, changed)) throw new InvalidOperationException("Spielerstand wurde während der Verarbeitung geändert.");
                revision = current.Revision + 1;
            }
        }
        if (useCooldown) gifts.Commit?.Invoke();
        if (useCooldown) duels.Commit?.Invoke();
        if (useCooldown && outcome.Reply != null && outcome.Status is "applied" or "replied")
        {
            string? category = rule!.Command switch
            {
                GameCommand.Spawn or GameCommand.Resolve => "Begegnung",
                GameCommand.Tame or GameCommand.Hunt or GameCommand.Arena => "Teilnahme",
                GameCommand.Feed => "Heilung",
                GameCommand.SetKibble => "Kibble",
                GameCommand.Favorite or GameCommand.Unfavorite or GameCommand.Rename => "Sammlung",
                GameCommand.Fight or GameCommand.Reject => "Duell",
                _ => null
            };
            if (category != null && (outcome.Status == "applied" || category is "Duell" or "Begegnung"))
            {
                var changedDino = category is "Sammlung" or "Heilung" && current != null
                    ? outcome.ChangedPlayer?.Dinos.Except(current.Dinos).FirstOrDefault() : null;
                EventLogStore.Record(db, transaction, category, outcome.Reply, message.TwitchUserId, changedDino);
            }
        }
        if (useCooldown)
        {
            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO chat_cooldowns VALUES ($channel, $user, $command, $now)
                ON CONFLICT(channel_id, user_id, command) DO UPDATE SET last_run_ms=excluded.last_run_ms;
                """;
            command.Parameters.AddWithValue("$channel", message.ChannelId);
            command.Parameters.AddWithValue("$user", message.TwitchUserId);
            command.Parameters.AddWithValue("$command", rule!.Command.ToString());
            command.Parameters.AddWithValue("$now", now);
            command.ExecuteNonQuery();
        }
        command.Parameters.Clear();
        command.CommandText = "INSERT INTO chat_messages VALUES ($channel, $message, $user, $status, $reply, $revision)";
        command.Parameters.AddWithValue("$channel", message.ChannelId);
        command.Parameters.AddWithValue("$message", message.MessageId);
        command.Parameters.AddWithValue("$user", message.TwitchUserId);
        command.Parameters.AddWithValue("$status", outcome.Status);
        command.Parameters.AddWithValue("$reply", (object?)outcome.Reply ?? DBNull.Value);
        command.Parameters.AddWithValue("$revision", (object?)revision ?? DBNull.Value);
        command.ExecuteNonQuery();
        transaction.Commit();
        return new ChatCommandResult(outcome.Status, outcome.Reply, revision);
    }

    /// <summary>Evaluates proposed rules against a consistent snapshot; never acquires leases, writes data or sends chat.</summary>
    public ChatPreviewResult Preview(ChatPreviewRequest input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Rules);
        ArgumentNullException.ThrowIfNull(input.Message);
        input.Rules.Validate();
        input.Message.Validate();
        using var db = database.Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var player = PlayerStore.Read(db, transaction, input.Message.TwitchUserId);
        var game = SettingsStore.Read(db, transaction).Rules;
        var active = ReadRound(db, transaction, input.Rules.ChannelId);
        var result = ChatCommandEngine.Evaluate(input.Rules, input.Message, player, game, (kind, words) =>
            active?.EndsMs <= time.GetUtcNow().ToUnixTimeMilliseconds() ? new("invalid", "Die Teilnahmezeit ist abgelaufen.")
            : Taming.Evaluate(kind, words, player, active, null, Kibble(db, transaction, input.Message.TwitchUserId), input.Rules).Outcome,
            new Gifts(db, transaction, input.Rules, player, time.GetUtcNow().ToUnixTimeMilliseconds(), input.Message).Evaluate,
            new DuelRequests(db, transaction, input.Rules, game, input.Message, player, time.GetUtcNow().ToUnixTimeMilliseconds(), null).Evaluate,
            new ProgressLog(db, transaction, input.Message.TwitchUserId).Show);
        transaction.Commit();
        return new ChatPreviewResult(result.Status, result.Reply, result.ChangedPlayer != null || result.Kibble != null);
    }

    private static string Kibble(SqliteConnection db, SqliteTransaction tx, string user)
    {
        using var query = db.CreateCommand();
        query.Transaction = tx;
        query.CommandText = "SELECT variety FROM kibble_preferences WHERE user_id=$user";
        query.Parameters.AddWithValue("$user", user);
        return query.ExecuteScalar() as string ?? "basic";
    }

    private static long Award(SqliteConnection db, SqliteTransaction tx, string user, Dino dino)
    {
        var winner = PlayerStore.Read(db, tx, user) ?? throw new InvalidDataException("Teilnehmer fehlt.");
        if (!PlayerStore.TryUpdate(db, tx, winner with { Dinos = [..winner.Dinos, dino] }))
            throw new InvalidOperationException("Zähmung konnte nicht gespeichert werden.");
        ProgressLog.Unlock(db, tx, user, "Zähmung");
        EventLogStore.Record(db,tx,"Zähmung","Erfolgreich gezähmt",user,dino);
        return winner.Revision + 1;
    }

    private static void SaveScores(SqliteConnection db, SqliteTransaction tx, string channel, TamingResult result, WildDino target)
    {
        if (result.Scores == null) return;
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.CommandText = "INSERT OR REPLACE INTO encounter_scores VALUES ($channel,$scores)";
        sql.Parameters.AddWithValue("$channel", channel);
        sql.Parameters.AddWithValue("$scores", JsonSerializer.Serialize(result.Scores));
        sql.ExecuteNonQuery();
        foreach (var (user, score) in result.Scores)
        {
            if (score.Meat == 0) continue;
            ProgressLog.Unlock(db, tx, user, "Jagd");
            var winner = PlayerStore.Read(db, tx, user) ?? throw new InvalidDataException("Teilnehmer fehlt.");
            long total = winner.Player.Meat + Math.Min(long.MaxValue - winner.Player.Meat, score.Meat);
            EventLogStore.Record(db,tx,"Jagd",$"{target.Name} Lv. {target.Level} · {total - winner.Player.Meat} Fleisch · {score.Damage:0.##} Schaden",user);
            if (!PlayerStore.TryUpdate(db, tx, winner with { Player = winner.Player with { Meat = total } }))
                throw new InvalidOperationException("Fleisch konnte nicht gespeichert werden.");
        }
    }

    public string? TickTaming(string channel, Guid owner, bool spawnLive, bool arenaLive = false)
    {
        ValidateOwner(channel, owner);
        using var db = database.Open();
        using var tx = db.BeginTransaction();
        long now = time.GetUtcNow().ToUnixTimeMilliseconds();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.Parameters.AddWithValue("$channel", channel);
        sql.Parameters.AddWithValue("$owner", owner.ToString("D"));
        sql.Parameters.AddWithValue("$now", now);
        sql.CommandText = "SELECT count(*) FROM chat_leases WHERE channel_id=$channel AND owner_id=$owner AND expires_ms>$now";
        if ((long)sql.ExecuteScalar()! != 1) throw new ChatLeaseException();
        var rules = ChatSettingsStore.Read(db, tx).Rules;
        if (rules.ChannelId != channel) return null;
        var active = ReadRound(db, tx, channel);
        var rng = dice ?? Random.Shared;
        var events = new Arena(db, tx, rules, now);
        var arena = events.Finish(rng) ?? (arenaLive ? events.Open(rng) : null);
        if (arena != null)
        {
            EventLogStore.Record(db,tx,"Kampfrunde",arena);
            tx.Commit();
            return arena;
        }
        string? text;
        if (active?.EndsMs is long deadline)
        {
            if (deadline > now) return null;
            text = FinishEncounter(db, tx, channel, active, rng);
            EventLogStore.Record(db,tx,"Begegnung",text);
            tx.Commit();
            return text;
        }
        else
        {
            if (rules.ManualTaming) return null;
            var options = rules.Commands.Where(c => c.Enabled && c.AllowLive && c.Command is GameCommand.Tame or GameCommand.Hunt).ToArray();
            if (active == null && (!spawnLive || options.Length == 0)) return null;
            active ??= new(Taming.Spawn(rng), [], null, rules.HuntCost, rules.HpPerMeat);
            sql.CommandText = "INSERT OR REPLACE INTO taming VALUES ($channel,$json)";
            sql.Parameters.AddWithValue("$json", JsonSerializer.Serialize(active with { EndsMs = now + 90000 }));
            var choices = options.Select(c => c.Command == GameCommand.Tame ? $"{c.Trigger} zum Zähmen" : $"{c.Trigger} zur Jagd ({active.HuntCost} Eierpaste)");
            text = $"{active.Target.Name} Level {active.Target.Level} · 90 Sekunden für deine Wahl! {string.Join(" oder ", choices)}";
            EventLogStore.Record(db,tx,"Begegnung",text);
        }
        sql.ExecuteNonQuery();
        tx.Commit();
        return text;
    }

    private static TamingRound? ReadRound(SqliteConnection db, SqliteTransaction tx, string channel)
    {
        using var query = db.CreateCommand();
        query.Transaction = tx;
        query.CommandText = "SELECT round_json FROM taming WHERE channel=$channel";
        query.Parameters.AddWithValue("$channel", channel);
        return query.ExecuteScalar() is string json ? JsonSerializer.Deserialize<TamingRound>(json) : null;
    }

    private static void ValidateOwner(string channelId, Guid ownerId)
    {
        Player.ValidateId(channelId);
        if (ownerId == Guid.Empty) throw new ArgumentException("Chat-Prozessor benötigt eine eigene ID.");
    }
}
