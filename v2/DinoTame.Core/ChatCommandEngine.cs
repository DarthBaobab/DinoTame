using System.Globalization;

namespace DinoTame.Core;

public static class ChatCommandEngine
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static ChatEvaluation Evaluate(ChatRules chat, ChatMessage message, PlayerSnapshot? current, Rules game,
        Func<GameCommand,string[],ChatEvaluation>? tame = null, Func<GameCommand,string[],ChatEvaluation>? gift = null,
        Func<GameCommand,string[],ChatEvaluation>? duel = null, Func<GameCommand,string[],ChatEvaluation>? progress = null)
    {
        chat.Validate();
        message.Validate();
        game.Validate();
        current?.Validate();
        if (current != null && current.Player.TwitchUserId != message.TwitchUserId)
            throw new ArgumentException("Spielerstand passt nicht zum Absender.");
        string[] words = message.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].StartsWith('!')) return new("ignored", null);
        var rule = chat.FindCommand(words[0]);
        if (rule == null) return new("unknown", null);
        if (!rule.Enabled || !chat.Available(rule.Command)) return new("disabled", null);
        if (!rule.Permits(message)) return new("denied", "Dieser Befehl ist für deine Rolle oder den aktuellen Live-/Offline-Modus nicht freigeschaltet.");
        if (rule.Command is GameCommand.Fight or GameCommand.Accept or GameCommand.Reject or GameCommand.Arena)
            return duel?.Invoke(rule.Command, words) ?? new("invalid", "Duell nicht verfügbar.");
        if (rule.Command is GameCommand.Gift or GameCommand.Release or GameCommand.Confirm or GameCommand.Cancel)
        {
            if (rule.Command is GameCommand.Gift or GameCommand.Release &&
                !chat.Commands.Single(c => c.Command == GameCommand.Confirm).Permits(message))
                return new("denied", "Bestätigen ist nicht freigegeben.");
            return gift?.Invoke(rule.Command, words) ?? new("invalid", "Schenken nicht verfügbar.");
        }
        if (rule.Command == GameCommand.SetKibble) return Taming.SetKibble(words);
        if (rule.Command is GameCommand.Spawn or GameCommand.Tame or GameCommand.Resolve or GameCommand.Hunt)
            return tame?.Invoke(rule.Command, words) ?? new("invalid", "Zähmung nicht verfügbar.");
        if (rule.Command == GameCommand.Help)
        {
            string help = "DinoTame: ";
            foreach (var c in chat.Commands.Where(c => chat.Available(c.Command) && c.Permits(message)))
            {
                if (help.Length + c.Trigger.Length > 494) return new("replied", help + "…");
                help += c.Trigger + " ";
            }
            return new("replied", help.TrimEnd());
        }
        if (current != null && rule.Command is GameCommand.Dossier or GameCommand.Achievements)
            return progress?.Invoke(rule.Command, words) ?? new("invalid", "Fortschritt nicht verfügbar.");
        if (current != null && rule.Command is GameCommand.Collection or GameCommand.Favorites)
        {
            int page = 1;
            if (words.Length > 2 || words.Length == 2 && (!int.TryParse(words[1], out page) || page < 1))
                return new("invalid", $"Verwendung: {words[0]} [Seite]");
            var list = current.Dinos.Where(d => rule.Command == GameCommand.Collection || d.Favorite).ToArray();
            if (list.Length == 0) return new("replied", rule.Command == GameCommand.Collection ? "Deine Dino-Sammlung ist noch leer." : "Keine Favoriten.");
            int pages = (list.Length + 2) / 3;
            if (page > pages) return new("invalid", $"Es gibt nur {pages} Seiten.");
            var lines = list.Skip((page - 1) * 3).Take(3).Select(d => $"{Label(d)} Lv.{d.Level} [{Token(d.Id, current.Dinos)}]");
            return new("replied", $"Dinos ({list.Length}) · {page}/{pages}: " + string.Join(" · ", lines));
        }
        int expectedWords = rule.Command switch
        {
            GameCommand.Feed or GameCommand.Rename => 3,
            GameCommand.Details or GameCommand.Favorite or GameCommand.Unfavorite => 2,
            _ => 1
        };
        if (words.Length != expectedWords) return Usage(rule);
        if (rule.Command == GameCommand.Register)
        {
            if (current != null) return new("replied", "Du bist bereits bei DinoTame registriert.");
            var created = new PlayerSnapshot(1, new Player(message.TwitchUserId, message.Login, message.DisplayName, Player.StartingPaste), Array.Empty<Dino>());
            return new("applied", "Willkommen bei DinoTame! Du erhältst einmalig 1.000 Eierpaste.", created);
        }
        if (current == null)
        {
            string start = chat.Commands.Single(c => c.Command == GameCommand.Register).Trigger;
            return new("replied", $"Du bist noch nicht bei DinoTame registriert. Einstieg: {start}");
        }
        switch (rule.Command)
        {
            case GameCommand.Meat: return new("replied", $"Fleisch: {Number(current.Player.Meat)}");
            case GameCommand.EggPaste: return new("replied", $"Eierpaste: {Number(current.Player.EggPaste)}");
            case GameCommand.WatchTime: return new("replied", $"Streamer.bot-Watchtime: {Number(current.Player.StreamerBotWatchMinutes)} Minuten.");
            case GameCommand.Favorite:
            case GameCommand.Unfavorite:
            case GameCommand.Rename:
            case GameCommand.Details:
            case GameCommand.Feed:
                var matches = Resolve(current.Dinos, words[1]);
                if (matches.Length != 1) return new("invalid", matches.Length == 0
                    ? "Kein eigener Dino gefunden. Nutze eine ID, einen Namen oder die Spezies."
                    : "Die Auswahl ist mehrdeutig. Bitte die vollständige Dino-ID verwenden.");
                var dino = matches[0];
                if (rule.Command is GameCommand.Favorite or GameCommand.Unfavorite or GameCommand.Rename)
                {
                    var edited = dino with { Favorite = rule.Command == GameCommand.Favorite };
                    if (rule.Command == GameCommand.Rename)
                    {
                        string? name = words[2] == "-" ? null : words[2];
                        if (name != null && (!Dino.ValidName(name) || current.Dinos.Any(d =>
                            d.Id != dino.Id && string.Equals(d.Nickname, name, StringComparison.OrdinalIgnoreCase))))
                            return new("invalid", "Eindeutigen Namen mit 1–24 Buchstaben, Ziffern, - oder _ wählen.");
                        edited = dino with { Nickname = name };
                    }
                    return new("applied", $"{Label(edited)} · Favorit {(edited.Favorite ? "ja" : "nein")}.",
                        current with { Dinos = current.Dinos.Select(d => d.Id == edited.Id ? edited : d).ToArray() });
                }
                if (rule.Command == GameCommand.Details)
                    return new("replied", $"{Label(dino)} · Level {dino.Level} · Leben {dino.HpPercent.ToString("0.##", German)} % · XP {Number(dino.Xp)} · {Duel.Attributes(dino)} · ID {dino.Id:D}");
                if (!int.TryParse(words[2], out int requested) || requested < 1) return Usage(rule);
                if (requested > current.Player.Meat) return new("invalid", "Du hast nicht genügend Fleisch.");
                if (dino.HpPercent <= 0) return new("invalid", "Tote Dinos können nicht gefüttert werden.");
                if (dino.HpPercent >= 100) return new("invalid", "Dieser Dino ist bereits vollständig geheilt.");
                var meal = dino.Feed(requested, (int)Math.Min(int.MaxValue, current.Player.Meat), game);
                var updated = current with
                {
                    Player = current.Player with { Meat = current.Player.Meat - meal.Spent },
                    Dinos = current.Dinos.Select(d => d.Id == dino.Id ? meal.Healed : d).ToArray()
                };
                return new("applied", $"{ShortSpecies(dino.Species)} gefüttert: {meal.Spent} Fleisch verbraucht, Leben {meal.Healed.HpPercent.ToString("0.##", German)} %.", updated);
            default: throw new InvalidOperationException("Unbekannter Spielbefehl.");
        }
    }

    private static ChatEvaluation Usage(ChatCommandRule rule) => new("invalid", "Verwendung: " + rule.Trigger
        + (rule.Command switch { GameCommand.Feed => " <Dino> <Anzahl Fleisch>", GameCommand.Rename => " <Dino> <Name>",
            GameCommand.Favorite or GameCommand.Unfavorite or GameCommand.Details => " <Dino>", _ => "" }));
    private static string Label(Dino d) => (d.Favorite ? "★ " : "") + (d.Nickname == null ? "" : d.Nickname + " · ") + ShortSpecies(d.Species);
    private static string Number(long value) => value.ToString("N0", German);
    private static string ShortSpecies(string species) => new(species.Where(c => !char.IsControl(c)).Take(32).ToArray());
    public static Dino[] Resolve(IReadOnlyList<Dino> dinos, string token)
    {
        if (Guid.TryParse(token, out Guid full)) return dinos.Where(d => d.Id == full).ToArray();
        if (token.Length is < 8 or > 32 || token.Any(c => !char.IsAsciiHexDigit(c)))
            return dinos.Where(d => string.Equals(d.Nickname,token,StringComparison.OrdinalIgnoreCase) ||
                d.Species.Replace(" ","_").Equals(token,StringComparison.OrdinalIgnoreCase)).ToArray();
        return dinos.Where(d => d.Id.ToString("N").StartsWith(token, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    private static string Token(Guid id, IReadOnlyList<Dino> dinos)
    {
        string full = id.ToString("N");
        for (int length = 8; length < 32; length += 2)
        {
            string prefix = full[..length];
            if (dinos.Count(d => d.Id.ToString("N").StartsWith(prefix, StringComparison.Ordinal)) == 1) return prefix;
        }
        return full;
    }
}
