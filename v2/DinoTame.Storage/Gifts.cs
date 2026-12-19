using System.Text.Json;
using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

internal sealed class Gifts(SqliteConnection db, SqliteTransaction tx, ChatRules rules, PlayerSnapshot? sender, long now, ChatMessage message)
{
    private record Offer(string Recipient, string Login, Guid? DinoId, long Paste, Guid[]? Release = null);
    public Action? Commit { get; private set; }

    private SqliteCommand Query(string sql)
    {
        var q = db.CreateCommand();
        q.Transaction = tx;
        q.CommandText = sql;
        q.Parameters.AddWithValue("$channel", rules.ChannelId);
        q.Parameters.AddWithValue("$sender", sender!.Player.TwitchUserId);
        return q;
    }

    private string? Lookup(string login)
    {
        using var q = Query("SELECT min(twitch_user_id) FROM players WHERE login=$login HAVING count(*)=1");
        q.Parameters.AddWithValue("$login", login);
        return q.ExecuteScalar() as string;
    }

    private void Clear()
    {
        using var q = Query("DELETE FROM pending_gifts WHERE channel=$channel AND sender=$sender");
        q.ExecuteNonQuery();
    }

    public ChatEvaluation Evaluate(GameCommand kind, string[] words)
    {
        ChatEvaluation Invalid(string reason) => new("invalid", reason);
        string Trigger(GameCommand c) => rules.Commands.Single(r => r.Command == c).Trigger;
        if (sender == null) return Invalid("Bitte zuerst registrieren.");
        using var read = Query("SELECT payload FROM pending_gifts WHERE channel=$channel AND sender=$sender AND expires>$now");
        read.Parameters.AddWithValue("$now", now);
        var pending = read.ExecuteScalar() is string json ? JsonSerializer.Deserialize<Offer>(json) : null;
        if (kind is GameCommand.Cancel or GameCommand.Confirm && words.Length != 1) return Invalid($"Verwendung: {words[0]}");
        if (kind == GameCommand.Cancel)
        {
            if (pending == null) return Invalid("Keine offene Aktion.");
            Commit = Clear;
            return new("replied", "Aktion abgebrochen.");
        }
        if (kind == GameCommand.Confirm && pending != null)
        {
            var required = pending.Release == null ? GameCommand.Gift : GameCommand.Release;
            if (!rules.Commands.Single(c => c.Command == required).Permits(message))
                return new("denied", "Diese Aktion ist nicht mehr freigegeben.");
            if (pending.Release is { } ids)
            {
                var kept = sender.Dinos.Where(d => !ids.Contains(d.Id)).ToArray();
                if (sender.Dinos.Count - kept.Length != ids.Length) return Invalid("Besitz geändert. Bitte abbrechen.");
                Commit = () =>
                {
                    foreach (var released in sender.Dinos.Where(d => ids.Contains(d.Id)))
                        EventLogStore.Record(db,tx,"Freilassen","Freigelassen",sender.Player.TwitchUserId,released);
                    Clear();
                };
                return new("applied", $"{ids.Length} Dinos freigelassen.", sender with { Dinos = kept });
            }
        }
        if (kind == GameCommand.Release)
        {
            if (pending != null) return Invalid($"Aktion offen. Abbrechen mit {Trigger(GameCommand.Cancel)}.");
            if (words.Length is < 2 or > 6) return Invalid($"Verwendung: {words[0]} <1 bis 5 Dino-IDs>");
            var selected = new List<Dino>();
            foreach (var token in words.Skip(1))
            {
                var matches = ChatCommandEngine.Resolve(sender.Dinos, token);
                if (matches.Length != 1 || selected.Contains(matches[0])) return Invalid("Eindeutige eigene Dinos ohne Wiederholung wählen.");
                selected.Add(matches[0]);
            }
            Commit = () => Save(new("", "", null, 0, selected.Select(d => d.Id).ToArray()));
            string names = string.Join(", ", selected.Select(d => $"{d.Nickname ?? new string(d.Species.Take(24).ToArray())} Lv.{d.Level} [{d.Id:N}]"));
            return new("replied", $"{names} endgültig freilassen? 60 Sekunden für {Trigger(GameCommand.Confirm)} oder {Trigger(GameCommand.Cancel)}.");
        }
        Offer offer;
        if (kind == GameCommand.Gift)
        {
            if (pending != null) return Invalid($"Aktion offen. Abbrechen mit {Trigger(GameCommand.Cancel)}.");
            if (words.Length != 4 || !words[2].StartsWith('@'))
                return Invalid($"Verwendung: {words[0]} dino @Login <Dino-ID> oder {words[0]} paste @Login <Anzahl>");
            string login = words[2][1..];
            string? id = Lookup(login);
            if (id == null) return Invalid("Kein eindeutiger registrierter Empfänger mit diesem Login.");
            if (id == sender.Player.TwitchUserId) return Invalid("Du kannst dir selbst nichts schenken.");
            if (words[1].Equals("dino", StringComparison.OrdinalIgnoreCase))
            {
                var matches = ChatCommandEngine.Resolve(sender.Dinos, words[3]);
                if (matches.Length != 1) return Invalid("Bitte eine eindeutige eigene Dino-ID angeben.");
                offer = new(id, login, matches[0].Id, 0);
            }
            else if (words[1].Equals("paste", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(words[3], out long amount) && amount > 0)
                offer = new(id, login, null, amount);
            else return Invalid("Bitte dino mit eigener ID oder paste mit positiver Anzahl angeben.");
        }
        else
        {
            if (pending == null) return Invalid("Keine offene Aktion oder die 60 Sekunden sind abgelaufen.");
            offer = pending;
            if (Lookup(offer.Login) != offer.Recipient) return Invalid("Empfänger hat sich geändert. Bitte neu anfragen.");
        }
        var recipient = PlayerStore.Read(db, tx, offer.Recipient)!;
        if (sender.Player.EggPaste < offer.Paste) return Invalid("Nicht genügend Eierpaste.");
        if (recipient.Player.EggPaste > long.MaxValue - offer.Paste) return Invalid("Der Empfänger kann diese Menge nicht aufnehmen.");
        var dino = sender.Dinos.SingleOrDefault(d => d.Id == offer.DinoId);
        if (offer.DinoId != null && dino == null) return Invalid("Dieser Dino gehört dir nicht mehr.");
        string item = dino == null ? $"{offer.Paste} Eierpaste" : $"{dino.Species} Level {dino.Level} [{dino.Id:D}]";
        string description = $"{item} an @{recipient.Player.Login} (ID {offer.Recipient})";
        if (kind == GameCommand.Gift)
        {
            Commit = () => Save(offer);
            return new("replied", $"{description} verschenken? Innerhalb von 60 Sekunden {Trigger(GameCommand.Confirm)} oder {Trigger(GameCommand.Cancel)}.");
        }
        var debit = sender with { Player = sender.Player with { EggPaste = sender.Player.EggPaste - offer.Paste },
            Dinos = sender.Dinos.Where(d => d.Id != offer.DinoId).ToArray() };
        var credit = recipient with { Player = recipient.Player with { EggPaste = recipient.Player.EggPaste + offer.Paste },
            Dinos = dino == null ? recipient.Dinos : [..recipient.Dinos, dino with { Favorite = false }] };
        // The processor saves the sender first, releasing the unique Dino ID within this transaction.
        Commit = () =>
        {
            if (!PlayerStore.TryUpdate(db, tx, credit)) throw new InvalidOperationException("Empfänger wurde geändert.");
            ProgressLog.Unlock(db, tx, sender.Player.TwitchUserId, "Schenkung");
            EventLogStore.Record(db,tx,"Geschenk",description,sender.Player.TwitchUserId,dino);
            Clear();
        };
        return new("applied", $"{description} verschenkt.", debit);
    }

    private void Save(Offer offer)
    {
        using var save = Query("INSERT OR REPLACE INTO pending_gifts VALUES ($channel,$sender,$expiry,$offer)");
        save.Parameters.AddWithValue("$expiry", now + 60000);
        save.Parameters.AddWithValue("$offer", JsonSerializer.Serialize(offer));
        save.ExecuteNonQuery();
    }
}
