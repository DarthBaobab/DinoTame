using System.Text.Json;
using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

public sealed class ChatSettingsStore(DinoTameDatabase database)
{
    public ChatSettingsSnapshot Read()
    {
        using var db = database.Open();
        return Read(db);
    }

    internal static ChatSettingsSnapshot Read(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT revision, rules FROM chat_settings WHERE id=1";
        using var row = command.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("Chat-Einstellungen fehlen.");
        var rules = JsonSerializer.Deserialize<ChatRules>(row.GetString(1)) ?? throw new InvalidDataException("Chat-Einstellungen sind ungültig.");
        rules.Validate();
        return new ChatSettingsSnapshot(row.GetInt64(0), rules);
    }

    public bool Update(ChatSettingsSnapshot input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Rules);
        if (input.Revision < 1 || input.Revision == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(input));
        input.Rules.Validate();
        using var db = database.Open();
        return Update(db, null, input);
    }

    internal static bool Update(SqliteConnection db, SqliteTransaction? tx, ChatSettingsSnapshot input)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "UPDATE chat_settings SET rules=$rules, revision=revision+1 WHERE id=1 AND revision=$revision";
        command.Parameters.AddWithValue("$rules", JsonSerializer.Serialize(input.Rules));
        command.Parameters.AddWithValue("$revision", input.Revision);
        return command.ExecuteNonQuery() == 1;
    }
}
