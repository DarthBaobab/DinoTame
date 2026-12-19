using DinoTame.Core;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace DinoTame.Storage;

internal sealed class ProgressLog(SqliteConnection db, SqliteTransaction tx, string user)
{
    private static readonly string[] Goals = ["Zähmung", "Jagd", "Arena", "Boss", "Level", "Schenkung"];
    private static readonly Lazy<Dictionary<string,HashSet<string>>> Maps = new(LoadMaps);

    private static Dictionary<string,HashSet<string>> LoadMaps()
    {
        var result = new Dictionary<string,HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var all = Taming.Catalog(150).Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        result["Alle"] = all;
        using var stream = typeof(Taming).Assembly.GetManifestResourceStream("WildDinos.json")!;
        using var data = JsonDocument.Parse(stream);
        foreach (var row in data.RootElement.EnumerateArray())
        {
            string? name = row.GetProperty("Name").GetString();
            if (name == null || !all.Contains(name) || row.GetProperty("Boss").ToString() != "") continue;
            foreach (var item in row.GetProperty("Maps").EnumerateArray())
            {
                string? map = item.GetString()?.Trim();
                if (string.IsNullOrEmpty(map)) continue;
                if (!result.TryGetValue(map, out var set)) result.Add(map, set = new(StringComparer.OrdinalIgnoreCase));
                set.Add(name);
            }
        }
        return result;
    }

    public static void Unlock(SqliteConnection db, SqliteTransaction tx, string user, string goal)
    {
        using var q = db.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "INSERT OR IGNORE INTO achievements VALUES ($user,$goal)";
        q.Parameters.AddWithValue("$user", user);
        q.Parameters.AddWithValue("$goal", goal);
        q.ExecuteNonQuery();
    }

    public ChatEvaluation Show(GameCommand kind, string[] words)
    {
        bool goals = kind == GameCommand.Achievements;
        using var q = db.CreateCommand();
        q.Transaction = tx;
        q.CommandText = goals ? "SELECT category FROM achievements WHERE owner=$user" : "SELECT species FROM dossier WHERE owner=$user";
        q.Parameters.AddWithValue("$user", user);
        using var rows = q.ExecuteReader();
        var unlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (rows.Read()) unlocked.Add(rows.GetString(0));
        if (goals)
            return new("replied", $"Erfolge {Goals.Count(unlocked.Contains)}/{Goals.Length} · " +
                string.Join(" · ", Goals.Select(g => (unlocked.Contains(g) ? "✓ " : "○ ") + g)));
        int page = 1, end = words.Length;
        if (end > 1 && int.TryParse(words[^1], out int requested))
        {
            page = requested;
            end--;
        }
        string map = end == 1 ? "Alle" : string.Join(' ', words[1..end]);
        if (end > 1 && Maps.Value.ContainsKey(string.Join(' ', words.Skip(1))))
        {
            map = string.Join(' ', words.Skip(1));
            page = 1;
        }
        if (!Maps.Value.TryGetValue(map, out var species))
            return new("invalid", "Verfügbare Karten: " + string.Join(", ", Maps.Value.Keys.Order()));
        var found = species.Where(unlocked.Contains).Order().ToArray();
        int pages = Math.Max(1, (found.Length + 9) / 10);
        if (page < 1 || page > pages) return new("invalid", $"Seite 1 bis {pages} wählen.");
        return new("replied", $"Dossier · {map} · {found.Length}/{species.Count} Arten · Seite {page}/{pages} · " +
            string.Join(", ", found.Skip(10 * (page - 1)).Take(10)));
    }
}
