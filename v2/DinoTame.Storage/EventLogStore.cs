using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

public sealed class EventLogStore(DinoTameDatabase database)
{
    internal static void Record(SqliteConnection db, SqliteTransaction tx, string category,
        string message, string? user = null, Dino? dino = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO game_events(at_ms,category,user_id,login,dino_id,message)
            VALUES($time,$category,$user,(SELECT login FROM players WHERE twitch_user_id=$user),$dino,$message)
            """;
        cmd.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$category", category);
        cmd.Parameters.AddWithValue("$user", (object?)user ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$dino", (object?)dino?.Id.ToString("D") ?? DBNull.Value);
        string label = dino == null ? "" : $"{dino.Species} {dino.Nickname}".TrimEnd() + $" · Lv. {dino.Level} · ";
        cmd.Parameters.AddWithValue("$message", label + message);
        cmd.ExecuteNonQuery();
    }

    internal static void Fight(SqliteConnection db, SqliteTransaction tx, string category,
        string result, string user, Dino before, Dino after)
    {
        Record(db,tx,category,$"{result} · Leben {before.HpPercent:0.##} → {after.HpPercent:0.##} % · XP {before.Xp} → {after.Xp}",user,after);
        if (after.HpPercent == 0 && before.HpPercent > 0) Record(db,tx,"Tod",$"{category} · {result}",user,after);
        if (after.Level > before.Level) Record(db,tx,"Levelaufstieg",$"{category} · Level {before.Level} → {after.Level}",user,after);
    }

    public EventPage Read(string? query = null, string? category = null, long? before = null, int limit = 50)
    {
        if (limit is < 1 or > 100 || before is <= 0 || query?.Length > 128 || category?.Length > 64)
            throw new ArgumentException("Ungültige Filter.");
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred:true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT DISTINCT category FROM game_events ORDER BY category";
        var types = new List<string>();
        using (var rows = cmd.ExecuteReader()) while (rows.Read()) types.Add(rows.GetString(0));
        cmd.CommandText = """
            SELECT id,at_ms,category,user_id,login,dino_id,message FROM game_events
            WHERE id < $before AND ($category='' OR category=$category)
                AND ($q='' OR contains_text(coalesce(login,'') || ' ' || coalesce(user_id,'') || ' ' ||
                    coalesce(dino_id,'') || ' ' || replace(coalesce(dino_id,''),'-','') || ' ' || category || ' ' || message,$q))
            ORDER BY id DESC LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$before",before ?? long.MaxValue);
        db.CreateFunction<string,string,bool>("contains_text", (text, term) =>
            text.Contains(term, StringComparison.OrdinalIgnoreCase), isDeterministic:true);
        cmd.Parameters.AddWithValue("$category",category ?? "");
        cmd.Parameters.AddWithValue("$q",query?.Trim() ?? "");
        cmd.Parameters.AddWithValue("$limit",limit+1);
        var events = new List<GameEvent>();
        using var row = cmd.ExecuteReader();
        string? Optional(int i) => row.IsDBNull(i) ? null : row.GetString(i);
        while (row.Read())
            events.Add(new(row.GetInt64(0),DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(1)),
                row.GetString(2),Optional(3),Optional(4),Optional(5),row.GetString(6)));
        return new(events.Take(limit).ToArray(),events.Count > limit,types.ToArray());
    }
}
