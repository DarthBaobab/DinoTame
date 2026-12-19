using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

internal sealed class DuelRequests(SqliteConnection db, SqliteTransaction tx, ChatRules rules, Rules game,
    ChatMessage message, PlayerSnapshot? player, long now, Random? dice)
{
    public Action? Commit { get; private set; }

    private SqliteCommand Query(string text)
    {
        var q = db.CreateCommand();
        q.Transaction = tx;
        q.CommandText = text;
        q.Parameters.AddWithValue("$channel", rules.ChannelId);
        return q;
    }

    private void Clear()
    {
        using var q = Query("DELETE FROM duels WHERE channel=$channel");
        q.ExecuteNonQuery();
    }

    public ChatEvaluation Evaluate(GameCommand kind, string[] words)
    {
        ChatEvaluation Invalid(string text) => new("invalid", text);
        ChatCommandRule Rule(GameCommand c) => rules.Commands.Single(r => r.Command == c);
        if (player == null) return Invalid("Bitte zuerst registrieren.");
        if (kind == GameCommand.Arena)
        {
            var join = new Arena(db, tx, rules, now).Join(player, words, dice, out var save);
            Commit = save;
            return join;
        }
        using var q = Query("SELECT challenger,target,fighter FROM duels WHERE channel=$channel AND expires>$now");
        q.Parameters.AddWithValue("$now", now);
        using var row = q.ExecuteReader();
        bool pending = row.Read();
        if (kind == GameCommand.Fight)
        {
            if (pending) return Invalid("Im Kanal ist bereits eine Herausforderung offen.");
            row.Close();
            if (words.Length is < 2 or > 3) return Invalid($"Verwendung: {words[0]} @Login [Dino-ID]");
            var accept = Rule(GameCommand.Accept);
            if (!accept.Enabled || !(message.IsLive ? accept.AllowLive : accept.AllowOffline))
                return Invalid("Die Duellannahme ist derzeit deaktiviert.");
            using var lookup = Query("SELECT min(twitch_user_id) FROM players WHERE login=$login HAVING count(*)=1");
            lookup.Parameters.AddWithValue("$login", words[1].TrimStart('@'));
            if (lookup.ExecuteScalar() is not string target || target == message.TwitchUserId)
                return Invalid("Bitte einen anderen Spieler mit eindeutigem Login angeben.");
            var opponent = PlayerStore.Read(db, tx, target)!;
            if (!opponent.Dinos.Any(Duel.Eligible)) return Invalid("Der Gegner hat keinen kampffähigen Dino.");
            var fighter = Duel.Select(player.Dinos, words.ElementAtOrDefault(2), dice);
            if (fighter == null) return Invalid("Kein kampffähiger eigener Dino oder mehrdeutige ID.");
            Commit = () =>
            {
                using var save = Query("INSERT OR REPLACE INTO duels VALUES ($channel,$user,$target,$dino,$expires)");
                save.Parameters.AddWithValue("$user", message.TwitchUserId);
                save.Parameters.AddWithValue("$target", target);
                save.Parameters.AddWithValue("$dino", fighter.Id.ToString("D"));
                save.Parameters.AddWithValue("$expires", now + 30000);
                save.ExecuteNonQuery();
            };
            string name = dice == null && words.Length == 2 ? "automatischer Auswahl" : $"{fighter.Species} Lv.{fighter.Level}";
            return new("replied", $"@{opponent.Player.Login}, @{player.Player.Login} fordert dich mit {name} heraus! 30 Sekunden für {accept.Trigger} [Dino-ID] oder {Rule(GameCommand.Reject).Trigger}.");
        }
        if (!pending || row.GetString(1) != message.TwitchUserId) return Invalid("Keine offene Herausforderung für dich.");
        string challenger = row.GetString(0);
        Guid id = Guid.Parse(row.GetString(2));
        row.Close();
        if (kind == GameCommand.Reject)
        {
            if (words.Length != 1) return Invalid($"Verwendung: {words[0]}");
            Commit = Clear;
            return new("replied", "Herausforderung abgelehnt.");
        }
        var fight = Rule(GameCommand.Fight);
        if (!fight.Enabled || !(message.IsLive ? fight.AllowLive : fight.AllowOffline)) return Invalid("Duell derzeit gesperrt.");
        if (words.Length > 2) return Invalid($"Verwendung: {words[0]} [Dino-ID]");
        var first = PlayerStore.Read(db, tx, challenger);
        var a = first?.Dinos.SingleOrDefault(d => d.Id == id);
        if (first == null || a == null || !Duel.Eligible(a)) return Invalid("Der herausfordernde Dino ist nicht mehr verfügbar.");
        var b = Duel.Select(player.Dinos, words.ElementAtOrDefault(1), dice);
        if (b == null) return Invalid("Kein kampffähiger eigener Dino oder mehrdeutige ID.");
        if (dice == null) return new("applied", "Duell möglich. Beide Dinos riskieren Verletzungen oder Tod.", player);
        var (left, right, rounds) = Duel.Fight(a, b, rules, game, dice);
        static PlayerSnapshot Update(PlayerSnapshot p, Dino d) => p with { Dinos = p.Dinos.Select(x => x.Id == d.Id ? d : x).ToArray() };
        Commit = () =>
        {
            if (!PlayerStore.TryUpdate(db, tx, Update(first, left))) throw new InvalidOperationException("Duellkonflikt.");
            string Outcome(Dino self, Dino other) => (self.HpPercent > 0) == (other.HpPercent > 0)
                ? "Unentschieden" : self.HpPercent > 0 ? "Sieg" : "Niederlage";
            EventLogStore.Fight(db,tx,"Duell",$"{Outcome(left,right)} gegen {player.Player.Login}",challenger,a,left);
            EventLogStore.Fight(db,tx,"Duell",$"{Outcome(right,left)} gegen {first.Player.Login}",player.Player.TwitchUserId,b,right);
            Clear();
        };
        string result = (left.HpPercent > 0) == (right.HpPercent > 0) ? "Unentschieden"
            : $"Sieg für @{(left.HpPercent > 0 ? first : player).Player.Login}";
        return new("applied", $"{result} nach {rounds} Runden · {left.Species} {left.HpPercent:0.##} % · {right.Species} {right.HpPercent:0.##} %", Update(player, right));
    }
}
