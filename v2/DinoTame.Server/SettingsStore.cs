using System.Text.Json;
using Microsoft.Data.Sqlite;
using DinoTame.Core;

internal sealed class SettingsStore
{
    private readonly string connectionString;

    public SettingsStore(string file)
    {
        connectionString = new SqliteConnectionStringBuilder { DataSource = file }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS settings (
                id INTEGER PRIMARY KEY CHECK(id=1), revision INTEGER NOT NULL, rules TEXT NOT NULL
            );
            INSERT OR IGNORE INTO settings VALUES (1, 1, $initial);
            """;
        cmd.Parameters.AddWithValue("$initial", JsonSerializer.Serialize(new Rules()));
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        db.Open();
        return db;
    }

    public SettingsSnapshot Read()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT revision, rules FROM settings WHERE id=1";
        using var row = cmd.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("Einstellungen fehlen.");
        var rules = JsonSerializer.Deserialize<Rules>(row.GetString(1)) ?? throw new InvalidDataException();
        rules.Validate();
        return new SettingsSnapshot(row.GetInt64(0), rules);
    }

    public bool Update(SettingsSnapshot input)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE settings SET rules=$rules, revision=revision+1 WHERE id=1 AND revision=$version";
        cmd.Parameters.AddWithValue("$rules", JsonSerializer.Serialize(input.Rules));
        cmd.Parameters.AddWithValue("$version", input.Revision);
        return cmd.ExecuteNonQuery() == 1;
    }
}
