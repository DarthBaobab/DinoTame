using System.Security.Cryptography;
using System.Text.Json;
using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

public sealed partial class ChatCommandStore
{
    private static string VersionKey(long revision, object? state, long deadline = 0) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { revision, state, deadline })));

    public DashboardData Dashboard()
    {
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        var chat = ChatSettingsStore.Read(db, tx);
        var channel = chat.Rules.ChannelId;
        long now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var wild = ReadRound(db, tx, channel);
        var (deadline, arena) = new Arena(db, tx, chat.Rules, now).Read();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.CommandText = """
            SELECT (SELECT count(*) FROM players), count(*), count(DISTINCT species COLLATE NOCASE),
                count(*) FILTER(WHERE CAST(hp_percent AS REAL)=0) FROM dinos
            """;
        int players, dinos, species, dead;
        using (var row = sql.ExecuteReader())
        {
            row.Read();
            players = row.GetInt32(0);
            dinos = row.GetInt32(1);
            species = row.GetInt32(2);
            dead = row.GetInt32(3);
        }
        DashboardRound? encounter = wild == null ? null : new($"{wild.Target.Name} · Lv. {wild.Target.Level}",
            wild.EndsMs, wild.Entries.Select(e => $"{e.Login ?? e.User} · {(e.Hunting ? "Jagd" : "Zähmung")}").ToArray(),
            $"{wild.Entries.Count(e => !e.Hunting)} Zähmung · {wild.Entries.Count(e => e.Hunting)} Jagd");
        DashboardRound? battle = null;
        if (arena != null)
        {
            var owners = arena.Entries.Select(e => e.User).Distinct().ToDictionary(u => u, u => PlayerStore.Read(db, tx, u));
            var names = arena.Entries.Select(entry =>
            {
                var owner = owners[entry.User];
                var d = owner?.Dinos.FirstOrDefault(d => d.Id == entry.DinoId);
                var label = d == null || !Duel.Eligible(d) ? "nicht verfügbar" : $"{d.Nickname ?? d.Species} Lv. {d.Level}";
                return $"{owner?.Player.Login ?? entry.User} · {label}";
            }).ToArray();
            var details = arena.Boss == null ? $"{names.Length} Teilnehmer · {arena.Cost} Eierpaste Einsatz"
                : $"{BossRank.All[arena.Boss].Difficulty} · {names.Length}/{arena.Game!.BossDinoLimit} Dinos · {owners.Count} Spieler · {BossRank.All[arena.Boss].RewardXp(chat.Rules)} XP";
            battle = new(arena.Boss ?? "PvP-Arena", deadline, names, details);
        }
        sql.CommandText = """
            SELECT a.login,b.login,d.expires FROM duels d
            JOIN players a ON a.twitch_user_id=d.challenger JOIN players b ON b.twitch_user_id=d.target
            WHERE d.channel=$channel AND d.expires>$now
            """;
        sql.Parameters.AddWithValue("$channel", channel);
        sql.Parameters.AddWithValue("$now", now);
        using var duel = sql.ExecuteReader();
        bool pending = duel.Read();
        return new(channel, now, players, dinos, species, dead, encounter, battle, arena == null ? deadline : 0,
            VersionKey(chat.Revision, wild), VersionKey(chat.Revision, arena, deadline),
            pending ? $"Duell · {duel.GetString(0)} gegen {duel.GetString(1)}" : null, pending ? duel.GetInt64(2) : 0);
    }

    private static string FinishEncounter(SqliteConnection db, SqliteTransaction tx, string channel, TamingRound round, Random rng)
    {
        var result = Taming.Resolve(round, rng);
        SaveScores(db, tx, channel, result, round.Target);
        if (result.Winners != null)
            foreach (var (user, dino) in result.Winners) Award(db, tx, user, dino);
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.CommandText = "DELETE FROM taming WHERE channel=$channel";
        sql.Parameters.AddWithValue("$channel", channel);
        sql.ExecuteNonQuery();
        return result.Outcome.Reply!;
    }

    public EventReply Control(EventRequest request, Guid owner, bool live)
    {
        ValidateOwner(request.Channel, owner);
        using var db = database.Open();
        using var tx = db.BeginTransaction();
        long now = time.GetUtcNow().ToUnixTimeMilliseconds();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.Parameters.AddWithValue("$channel", request.Channel);
        sql.Parameters.AddWithValue("$owner", owner.ToString("D"));
        sql.Parameters.AddWithValue("$now", now);
        sql.CommandText = "SELECT 1 FROM chat_leases WHERE channel_id=$channel AND owner_id=$owner AND expires_ms>$now";
        if (sql.ExecuteScalar() == null) throw new ChatLeaseException();
        var chat = ChatSettingsStore.Read(db, tx);
        var rules = chat.Rules;
        if (rules.ChannelId != request.Channel) return new(false, "Kanal gewechselt.");
        if (!live && request.Action is not ("resolve" or "finish")) return new(false, "Starts sind nur im Livestream möglich.");
        var rng = dice ?? Random.Shared;
        string? text;
        if (request.Action is "spawn" or "resolve")
        {
            var wild = ReadRound(db, tx, request.Channel);
            if (request.Key != VersionKey(chat.Revision, wild)) return new(false, "Begegnung geändert. Bitte erneut prüfen.");
            if (request.Action == "resolve" && wild != null)
                text = FinishEncounter(db, tx, request.Channel, wild, rng);
            else if (request.Action == "spawn" && wild == null)
            {
                var options = rules.Commands.Where(c => c.Enabled && c.AllowLive && c.Command is GameCommand.Tame or GameCommand.Hunt).ToArray();
                if (options.Length == 0) return new(false, "Jagd und Zähmung sind deaktiviert.");
                var target = request.Target == null ? Taming.Spawn(rng) :
                    request.Level is >= 5 and <= 150 && request.Level % 5 == 0
                        ? Taming.Catalog(request.Level).FirstOrDefault(d => d.Name == request.Target) : null;
                if (target == null) return new(false, "Ungültige Spezies oder Stufe.");
                var round = new TamingRound(target, [], now + 90000, rules.HuntCost, rules.HpPerMeat);
                sql.CommandText = "INSERT INTO taming VALUES ($channel,$json)";
                sql.Parameters.AddWithValue("$json", JsonSerializer.Serialize(round));
                sql.ExecuteNonQuery();
                text = $"{target.Name} Level {target.Level} · 90 Sekunden für {string.Join(" oder ", options.Select(c => c.Trigger))}.";
            }
            else return new(false, "Begegnung bereits gestartet oder beendet.");
        }
        else
        {
            var events = new Arena(db, tx, rules, now);
            var (deadline, state) = events.Read();
            if (request.Key != VersionKey(chat.Revision, state, deadline)) return new(false, "Anmeldung geändert. Bitte erneut prüfen.");
            text = request.Action switch
            {
                "arena" => events.Open(rng, ""),
                "boss" when request.Target != null && Duel.Bosses.ContainsKey(request.Target) => events.Open(rng, request.Target),
                "finish" => events.Finish(rng, early: true),
                _ => null
            };
            if (text == null) return new(false, "Aktion nicht verfügbar. Anmeldung, Pause und Freigabe prüfen.");
        }
        EventLogStore.Record(db,tx,request.Action is "spawn" or "resolve" ? "Begegnung" : "Kampfrunde","Dashboard · " + text);
        tx.Commit();
        return new(true, text);
    }
}
