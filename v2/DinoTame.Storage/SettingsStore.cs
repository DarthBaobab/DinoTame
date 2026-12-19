using System.Text.Json;
using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

public sealed class SettingsStore(DinoTameDatabase database)
{
    public SettingsSnapshot Read()
    {
        using var db = database.Open();
        return Read(db);
    }

    internal static SettingsSnapshot Read(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT revision, rules FROM settings WHERE id=1";
        using var row = cmd.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("Einstellungen fehlen.");
        var rules = JsonSerializer.Deserialize<Rules>(row.GetString(1)) ?? throw new InvalidDataException();
        rules.Validate();
        return new SettingsSnapshot(row.GetInt64(0), rules);
    }

    public bool Update(SettingsSnapshot input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Rules);
        input.Rules.Validate();
        if (input.Revision < 1 || input.Revision == long.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(input));
        using var db = database.Open();
        return Update(db, null, input);
    }

    private static bool Update(SqliteConnection db, SqliteTransaction? tx, SettingsSnapshot input)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE settings SET rules=$rules, revision=revision+1 WHERE id=1 AND revision=$version";
        cmd.Parameters.AddWithValue("$rules", JsonSerializer.Serialize(input.Rules));
        cmd.Parameters.AddWithValue("$version", input.Revision);
        return cmd.ExecuteNonQuery() == 1;
    }

    public SettingsBundle ReadBundle()
    {
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        return new(Read(db, tx), ChatSettingsStore.Read(db, tx));
    }

    public SettingsBundle? ApplyBundle(SettingsBundle input)
    {
        input.Validate();
        using var db = database.Open();
        using var tx = db.BeginTransaction();
        var channel = ChatSettingsStore.Read(db, tx).Rules.ChannelId;
        if (input.Chat.Rules.ChannelId != channel || !Update(db, tx, input.Game) ||
            !ChatSettingsStore.Update(db, tx, input.Chat)) return null;
        var saved = new SettingsBundle(Read(db, tx), ChatSettingsStore.Read(db, tx));
        tx.Commit();
        return saved;
    }
}
