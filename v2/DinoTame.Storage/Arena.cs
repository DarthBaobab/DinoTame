using System.Text.Json;
using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

internal sealed record ArenaEntry(string User, Guid DinoId);
internal sealed record ArenaState(int Cost, int Pause, int Win, int Bonus, int Loss, ArenaEntry[] Entries,
    string? Boss = null, Rules? Game = null);

internal sealed class Arena(SqliteConnection db, SqliteTransaction tx, ChatRules rules, long now)
{
    private SqliteCommand Query(string sql)
    {
        var q = db.CreateCommand();
        q.Transaction = tx;
        q.CommandText = sql;
        q.Parameters.AddWithValue("$channel", rules.ChannelId);
        return q;
    }

    internal (long Deadline, ArenaState? State) Read()
    {
        using var q = Query("SELECT deadline,state FROM arena WHERE channel=$channel");
        using var row = q.ExecuteReader();
        if (!row.Read()) return (0,null);
        return (row.GetInt64(0), row.IsDBNull(1) ? null : JsonSerializer.Deserialize<ArenaState>(row.GetString(1)));
    }

    private void Save(long deadline, ArenaState? state)
    {
        using var q = Query("INSERT OR REPLACE INTO arena VALUES ($channel,$deadline,$state)");
        q.Parameters.AddWithValue("$deadline", deadline);
        q.Parameters.AddWithValue("$state", state == null ? DBNull.Value : JsonSerializer.Serialize(state));
        q.ExecuteNonQuery();
    }

    public string? Open(Random dice, string? selected = null)
    {
        var (deadline, state) = Read();
        var rule = rules.Commands.Single(c => c.Command == GameCommand.Arena);
        if (state != null || deadline > now || !rule.Enabled || !rule.AllowLive) return null;
        if (selected == "")
        {
            Save(now + rules.ArenaSeconds * 1000L, new(rules.ArenaCost, rules.ArenaPause, rules.ArenaWin, rules.ArenaBonus, rules.ArenaLoss, []));
            return $"PvP-Arena · {rules.ArenaSeconds} Sekunden für {rule.Trigger} [Dino-ID] · {rules.ArenaCost} Eierpaste.";
        }
        if (selected == null && dice.Next(100) >= rules.BossChance) return $"PvP-Arena bereit · {rule.Trigger} startet die Anmeldung.";
        string group = selected ?? Duel.Bosses.Keys.ElementAt(dice.Next(Duel.Bosses.Count));
        var game = SettingsStore.Read(db, tx).Rules;
        Save(now + rules.ArenaSeconds * 1000L, new(rules.ArenaCost,rules.ArenaPause,0,0,0,[],group,game));
        return $"Bosskampf · {group} ({BossRank.All[group].Difficulty})! {rules.ArenaSeconds} Sekunden für {rule.Trigger} [Dino-ID] · bis zu {game.DinosPerPlayer} Dinos pro Spieler, insgesamt {game.BossDinoLimit} · {rules.ArenaCost} Eierpaste je Dino.";
    }

    public ChatEvaluation Join(PlayerSnapshot player, string[] words, Random? dice, out Action? commit)
    {
        commit = null;
        if (words.Length > 2) return new("invalid", $"Verwendung: {words[0]} [Dino-ID]");
        var (deadline, state) = Read();
        if (state == null)
        {
            if (deadline > now) return new("invalid", $"Arenapause · noch {(deadline-now+999)/1000} Sekunden.");
            deadline = now + rules.ArenaSeconds * 1000L;
            state = new(rules.ArenaCost, rules.ArenaPause, rules.ArenaWin, rules.ArenaBonus, rules.ArenaLoss, []);
        }
        if (deadline <= now) return new("invalid", "Anmeldung geschlossen.");
        if (state.Game is { } game && state.Entries.Length >= game.BossDinoLimit)
            return new("invalid", $"Bosskampf voll · alle {game.BossDinoLimit} Plätze belegt.");
        var p = player.Player;
        if (state.Entries.Count(e => e.User == p.TwitchUserId) >= (state.Game?.DinosPerPlayer ?? 1))
            return new("invalid", "Dein Anmeldelimit ist erreicht.");
        if (p.EggPaste < state.Cost) return new("invalid", $"Du benötigst {state.Cost} Eierpaste.");
        var choices = words.Length == 1 ? player.Dinos.Where(d => !state.Entries.Any(e => e.DinoId == d.Id)).ToArray() : player.Dinos;
        var dino = Duel.Select(choices, words.ElementAtOrDefault(1), dice);
        if (dino == null) return new("invalid", "Kein kampffähiger eigener Dino oder mehrdeutige ID.");
        if (state.Entries.Any(e => e.DinoId == dino.Id)) return new("invalid", "Dieser Dino ist bereits gemeldet.");
        var next = state with { Entries = [..state.Entries, new ArenaEntry(p.TwitchUserId, dino.Id)] };
        commit = () => Save(deadline, next);
        string fighter = dice == null && words.Length == 1 ? "automatische Auswahl" : $"{dino.Species} Lv.{dino.Level}";
        string capacity = state.Game == null ? "" : $"/{state.Game.BossDinoLimit}";
        return new("applied", $"{state.Boss ?? "Arena"} · {fighter} für {state.Cost} Eierpaste angemeldet. {next.Entries.Length}{capacity} Dinos · noch {(deadline-now+999)/1000} Sekunden für {words[0]}.",
            player with { Player = p with { EggPaste = p.EggPaste - state.Cost } });
    }

    public string? Finish(Random dice, bool early = false)
    {
        var (deadline, state) = Read();
        if (state == null || (!early && deadline > now)) return null;
        var eligible = new List<(PlayerSnapshot Owner, Dino Fighter)>();
        void Pay(PlayerSnapshot owner, long amount, Dino? fighter = null)
        {
            var updated = owner with {
                Player = owner.Player with { EggPaste = owner.Player.EggPaste + Math.Min(amount, long.MaxValue - owner.Player.EggPaste) },
                Dinos = fighter == null ? owner.Dinos : owner.Dinos.Select(d => d.Id == fighter.Id ? fighter : d).ToArray()
            };
            if (!PlayerStore.TryUpdate(db, tx, updated)) throw new InvalidOperationException("Arenakonflikt.");
        }
        foreach (var e in state.Entries)
        {
            var owner = PlayerStore.Read(db, tx, e.User) ?? throw new InvalidDataException("Arenateilnehmer fehlt.");
            var dino = owner.Dinos.SingleOrDefault(d => d.Id == e.DinoId);
            if (dino == null || !Duel.Eligible(dino)) Pay(owner, state.Cost);
            else eligible.Add((owner, dino));
        }
        Save(now + state.Pause * 1000L, null);
        if (state.Boss != null)
        {
            if (eligible.Count == 0) return $"Bosskampf gegen {state.Boss} entfällt. Keine kampffähigen Dinos.";
            var team = eligible.Select(e => (e.Owner.Player.TwitchUserId,e.Fighter)).ToArray();
            var result = Duel.Raid(state.Boss,team,rules,state.Game!,dice);
            var changed = result.Team.ToDictionary(d => d.Id);
            foreach (var (user, fighter) in team)
                EventLogStore.Fight(db,tx,"Bosskampf",$"{state.Boss} · {(result.Won ? "Sieg" : "Niederlage")} · {result.Reward} XP",
                    user,fighter,changed[fighter.Id]);
            foreach (var user in team.Select(t => t.TwitchUserId).Distinct())
            {
                if (result.Won) ProgressLog.Unlock(db, tx, user, "Boss");
                var owner = PlayerStore.Read(db,tx,user)!;
                var updated = owner.Dinos.Select(d => changed.GetValueOrDefault(d.Id,d)).ToArray();
                if (!PlayerStore.TryUpdate(db,tx,owner with { Dinos = updated })) throw new InvalidOperationException("Bosskampfkonflikt.");
            }
            return result.Won ? $"{state.Boss} besiegt! {result.Reward} XP je teilnehmendem Dino nach {result.Rounds} Runden."
                : $"{state.Boss} hat nach {result.Rounds} Runden gewonnen.";
        }
        if (eligible.Count >= 2)
        {
            var game = SettingsStore.Read(db, tx).Rules;
            var config = rules with { ArenaWin = state.Win, ArenaBonus = state.Bonus, ArenaLoss = state.Loss };
            var (winner, results) = Duel.Arena(eligible.Select(e => e.Fighter).ToArray(), config, game, dice);
            long pot = (long)eligible.Count * state.Cost;
            if (winner >= 0 && eligible[winner].Owner.Player.EggPaste <= long.MaxValue - pot)
            {
                ProgressLog.Unlock(db, tx, eligible[winner].Owner.Player.TwitchUserId, "Arena");
                for (int i = 0; i < results.Length; i++)
                {
                    Pay(eligible[i].Owner, i == winner ? pot : 0, results[i]);
                    EventLogStore.Fight(db,tx,"Arena",i == winner ? $"Sieg · {pot} Eierpaste" : "Niederlage",
                        eligible[i].Owner.Player.TwitchUserId,eligible[i].Fighter,results[i]);
                }
                return $"Arena · @{eligible[winner].Owner.Player.Login} gewinnt mit {results[winner].Species} gegen {results.Length - 1} Gegner und erhält {pot} Eierpaste!";
            }
        }
        foreach (var e in eligible) Pay(e.Owner, state.Cost);
        return "Arena ohne Sieger · alle Einsätze zurückerstattet.";
    }
}
