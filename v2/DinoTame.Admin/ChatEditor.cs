using System.Globalization;
using DinoTame.Core;

namespace DinoTame.Admin;

public sealed record ChatRoleOption(ChatRole Value, string Label);

public sealed class ChatCommandEditor : Observable
{
    private bool enabled, allowLive, allowOffline;
    private ChatRole minimumRole;
    public GameCommand Command { get; }
    public string Label { get; }
    public string Description { get; }
    public PlayerInput Trigger { get; } = new("Befehlsname", "! und 1–31 Buchstaben, Ziffern oder Unterstriche.", value =>
        string.IsNullOrEmpty(value) || value.Length is < 2 or > 32 || value[0] != '!'
        || value.Skip(1).Any(c => !char.IsLetterOrDigit(c) && c != '_') ? "Mit ! beginnen; danach 1–31 Buchstaben, Ziffern oder Unterstriche." : "");
    public PlayerInput Cooldown { get; } = new("Pause je Spieler (Sekunden)", "0–3600 Sekunden; 0 deaktiviert die Pause.", value =>
        int.TryParse(value, out int seconds) && seconds is >= 0 and <= 3600 ? "" : "Eine ganze Zahl von 0 bis 3600 eingeben.");
    public bool Enabled { get => enabled; set { if (enabled == value) return; enabled = value; Notify(); } }
    public bool AllowLive { get => allowLive; set { if (allowLive == value) return; allowLive = value; Notify(); } }
    public bool AllowOffline { get => allowOffline; set { if (allowOffline == value) return; allowOffline = value; Notify(); } }
    public ChatRole MinimumRole { get => minimumRole; set { if (minimumRole == value) return; minimumRole = value; Notify(); } }
    public bool IsValid => !Trigger.HasError && !Cooldown.HasError && Enum.IsDefined(MinimumRole);

    public ChatCommandEditor(GameCommand command, string label, string description)
    {
        Command = command;
        Label = label;
        Description = description;
        foreach (var field in new[] { Trigger, Cooldown })
            field.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PlayerInput.Value)) Notify(nameof(IsValid)); };
    }

    public void Show(ChatCommandRule rule)
    {
        Trigger.Value = rule.Trigger;
        Cooldown.Value = rule.CooldownSeconds.ToString(CultureInfo.CurrentCulture);
        Enabled = rule.Enabled;
        AllowLive = rule.AllowLive;
        AllowOffline = rule.AllowOffline;
        MinimumRole = rule.MinimumRole;
    }

    public ChatCommandRule Build() => IsValid
        ? new(Command, Trigger.Value, Enabled, AllowLive, AllowOffline, MinimumRole, int.Parse(Cooldown.Value))
        : throw new InvalidOperationException("Bitte die Befehlseingaben prüfen.");
}

public sealed class ChatEditor : Observable
{
    private bool manualTaming;
    public bool ManualTaming
    {
        get => manualTaming;
        set { if (manualTaming == value) return; manualTaming = value; Notify(); if (!updating) Refresh(); }
    }
    private ChatRules baseline = ChatRules.Defaults();
    private bool updating;
    public long Revision { get; private set; }
    public static IReadOnlyList<ChatRoleOption> Roles { get; } = new[]
    {
        new ChatRoleOption(ChatRole.Viewer, "Alle Zuschauer"), new(ChatRole.Subscriber, "Abonnenten"),
        new(ChatRole.Moderator, "Moderatoren"), new(ChatRole.Broadcaster, "Kanalinhaber")
    };
    public PlayerInput ChannelId { get; } = new("Twitch-Kanal-ID", "Numerische Twitch-ID; leer lässt die Chat-Verarbeitung deaktiviert.", value =>
    {
        if (value.Length == 0) return "";
        try { Player.ValidateId(value); return ""; }
        catch (ArgumentException) { return "Die numerische Twitch-Kanal-ID eingeben oder das Feld leer lassen."; }
    });
    public IReadOnlyList<ChatCommandEditor> Commands { get; } = new[]
    {
        new ChatCommandEditor(GameCommand.Register, "Registrierung", "Neue Spieler erhalten einmalig 1.000 Eierpaste und eine leere Sammlung."),
        new(GameCommand.Collection, "Sammlung", "Zeigt eigene Dinos und ihre IDs."),
        new(GameCommand.Details, "Dino-Details", "Befehlsname <Dino-ID> · Level, Leben und XP."),
        new(GameCommand.Meat, "Fleisch", "Zeigt den eigenen Fleischbestand."),
        new(GameCommand.EggPaste, "Eierpaste", "Zeigt den eigenen Eierpastebestand."),
        new(GameCommand.WatchTime, "Zuschauerzeit", "Zeigt die aus Streamer.bot übernommenen Minuten."),
        new(GameCommand.Feed, "Füttern", "Befehlsname <Dino-ID> <Anzahl Fleisch> · heilt einen eigenen lebenden Dino."),
        new(GameCommand.Help, "Hilfe", "Listet die für Rolle und Phase freigegebenen Befehle auf."),
        new(GameCommand.Spawn, "Zähmung starten", "Befehlsname <Spezies> <Level> · 5 bis 150 in Fünferschritten, z. B. Rex 50."),
        new(GameCommand.Tame, "Zähmen", "Kibble und Kosten in Eierpaste · basic 1, simple 10, regular 25, superior 50, exceptional 100, extraordinary 220."),
        new(GameCommand.Resolve, "Zähmung auswerten", "Beendet die Runde für alle Teilnehmer. Auch nach Streamende möglich."),
        new(GameCommand.SetKibble, "Standard-Kibble", "Legt die persönliche Sorte für Zähmungen fest. Ohne Sorte auf basic zurücksetzen."),
        new(GameCommand.Hunt, "Jagd", "Einmal pro Begegnung jagen oder zähmen. Jagd mit 75 % Standardmunition und 25 % Betäubungsmunition."),
        new(GameCommand.Gift, "Verschenken", "Befehlsname dino @Login <Dino-ID> oder paste @Login <Anzahl>. Bestätigung innerhalb von 60 Sekunden."),
        new(GameCommand.Confirm, "Aktion bestätigen", "Schenken oder Freilassen nach erneuter Prüfung."),
        new(GameCommand.Cancel, "Aktion abbrechen", "Verwirft die eigene offene Aktion."),
        new(GameCommand.Fight, "Duell starten", "Befehlsname @Login [Dino-ID] · 30 Sekunden Antwortzeit."),
        new(GameCommand.Accept, "Duell annehmen", "Optional mit eigener Dino-ID. Tote Dinos sind ausgeschlossen."),
        new(GameCommand.Reject, "Duell ablehnen", "Nur die herausgeforderte Person kann ablehnen."),
        new(GameCommand.Arena, "Arena und Bosse", "Optional mit Dino-ID, Name oder eindeutiger Spezies."),
        new(GameCommand.Favorite, "Favorit setzen", "Dino-ID oder Name. Auch !fav."),
        new(GameCommand.Unfavorite, "Favorit entfernen", "Dino-ID oder Name. Auch !unfavorite."),
        new(GameCommand.Favorites, "Favoriten anzeigen", "Optionale Seitenzahl. Auch !favorites."),
        new(GameCommand.Rename, "Dino benennen", "Dino-ID und Name mit bis zu 24 Zeichen. Minus entfernt den Namen."),
        new(GameCommand.Release, "Freilassen", "Eine oder mehrere Dino-IDs. Bestätigung innerhalb von 60 Sekunden."),
        new(GameCommand.Dossier, "Dino-Dossier", "Sammlungsfortschritt, optional mit Kartenname und Seite."),
        new(GameCommand.Achievements, "Erfolge", "Dauerhafte Erfolge anzeigen.")
    };
    private static PlayerInput Number(string label, int min, int max) => new(label, $"{min}–{max}", s =>
        int.TryParse(s, out int n) && n >= min && n <= max ? "" : $"Ganze Zahl von {min} bis {max} eingeben.");
    public sealed class AbilityEditor(BossAbility initial)
    {
        public string Boss => initial.Boss;
        public string Title => Boss + " · " + (Boss switch
        {
            "Broodmother Lysrix" => "Spinne beschwören",
            "Dragon" => "Feueratem mit Brandschaden",
            "Beyla" => "Gift",
            "Steinbjörn" => "Rüstung",
            "Megapithecus" => "Betäubung",
            "Ice Titan" => "Einfrieren",
            "Forest Titan" => "Regeneration",
            "King Titan" => "Wutphase",
            "Attack Drone" => "Verletzte bevorzugen",
            "Overseer" => "Schild durch Defense Units",
            _ => "Verstärkung nach Tod des Partners"
        });
        private readonly PlayerInput chance = Number("Chance (%)",0,100);
        private readonly PlayerInput interval = Number("Intervall (Runden)",1,100);
        private readonly PlayerInput duration = Number("Dauer (Runden)",1,100);
        private readonly PlayerInput threshold = Number("Ab Restleben ≤ (%)",1,100);
        private readonly PlayerInput power = Number(initial.Boss switch
        {
            "Forest Titan" => "Max. Leben je Runde (%)",
            "Steinbjörn" or "Overseer" => "Schadensreduktion (%)",
            "King Titan" or "Hati" or "Sköll" => "Zusatzschaden (%)",
            _ => "Grundschaden je Runde (%)"
        },0,100);
        public PlayerInput[] Fields => Boss is "Megapithecus" or "Ice Titan" or "Attack Drone"
            ? [chance,interval,duration,threshold] : [chance,interval,duration,threshold,power];
        public void Show(BossAbility a)
        {
            chance.Value = a.Chance.ToString();
            interval.Value = a.Interval.ToString();
            duration.Value = a.Duration.ToString();
            power.Value = a.Power.ToString();
            threshold.Value = a.Threshold.ToString();
        }
        public BossAbility Build() => new(Boss,int.Parse(chance.Value),int.Parse(interval.Value),
            int.Parse(duration.Value),int.Parse(power.Value),int.Parse(threshold.Value));
    }

    public AbilityEditor[] Abilities { get; } = BossAbility.Defaults().Select(a => new AbilityEditor(a)).ToArray();
    public PlayerInput[] BossFields { get; } = [Number("Bosschance (%)",0,100),Number("I · Leicht (XP)",0,10000),
        Number("II · Normal (XP)",0,10000),Number("III · Schwer (XP)",0,10000),
        Number("IV · Extrem (XP)",0,10000),Number("V · Legendär (XP)",0,10000)];
    public PlayerInput[] ArenaFields { get; } = [Number("Einsatz (Eierpaste)",0,10000), Number("Anmeldung (Sekunden)",10,3600),
        Number("Pause (Sekunden)",0,3600), Number("Sieg-XP",0,10000), Number("XP je Gegner",0,10000), Number("XP-Abzug bei Niederlage",0,10000)];
    public PlayerInput[] DuelFields { get; } = [Number("Kritische Treffer (%)",0,100), Number("Kritischer Schaden (Faktor)",1,10),
        Number("XP bei Sieg",0,10000), Number("XP-Abzug bei Niederlage",0,10000)];
    public PlayerInput HuntCost { get; } = new("Jagdmunition (Eierpaste)", "0–10.000 pro Teilnahme", s =>
        int.TryParse(s, out int n) && n is >= 0 and <= 10000 ? "" : "0 bis 10000 eingeben.");
    public PlayerInput HpPerMeat { get; } = new("Wild-HP je Fleisch", "Auf ganze Fleischstücke aufgerundet", s =>
        int.TryParse(s, out int n) && n is >= 1 and <= 100000 ? "" : "1 bis 100000 eingeben.");
    public string ValidationError => ChannelId.HasError ? ChannelId.Error
        : Abilities.Any(a => a.Fields.Any(f => f.HasError)) ? "Bossfähigkeiten prüfen."
        : BossFields.Any(f => f.HasError) ? "Bosswerte prüfen."
        : ArenaFields.Any(f => f.HasError) ? "Arenawerte prüfen."
        : DuelFields.Any(f => f.HasError) ? "Duellwerte prüfen."
        : HuntCost.HasError || HpPerMeat.HasError ? "Jagdeinstellungen prüfen."
        : Commands.Any(c => !c.IsValid) ? "Bitte die markierten Befehlseingaben prüfen."
        : Commands.Select(c => c.Trigger.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Commands.Count
            ? "Jeder Befehlsname darf nur einmal vergeben sein (auch bei anderer Großschreibung)." : "";
    public bool IsValid => ValidationError.Length == 0;
    public ChatRules? Current => IsValid ? new(ChannelId.Value, Commands.Select(c => c.Build()).ToArray(), ManualTaming,
        int.Parse(HuntCost.Value), int.Parse(HpPerMeat.Value), int.Parse(DuelFields[0].Value), int.Parse(DuelFields[1].Value),
        int.Parse(DuelFields[2].Value), int.Parse(DuelFields[3].Value),
        int.Parse(ArenaFields[0].Value), int.Parse(ArenaFields[1].Value), int.Parse(ArenaFields[2].Value),
        int.Parse(ArenaFields[3].Value), int.Parse(ArenaFields[4].Value), int.Parse(ArenaFields[5].Value),
        int.Parse(BossFields[0].Value), int.Parse(BossFields[1].Value), int.Parse(BossFields[2].Value),
        int.Parse(BossFields[3].Value), int.Parse(BossFields[4].Value), int.Parse(BossFields[5].Value))
        { Abilities = Abilities.Select(a => a.Build()).ToArray() } : null;
    public bool HasChanges => Current is not ChatRules current || current.ChannelId != baseline.ChannelId
        || current.CritPercent != baseline.CritPercent || current.CritMultiplier != baseline.CritMultiplier
        || current.ArenaCost != baseline.ArenaCost || current.ArenaSeconds != baseline.ArenaSeconds || current.ArenaPause != baseline.ArenaPause
        || current.ArenaWin != baseline.ArenaWin || current.ArenaBonus != baseline.ArenaBonus || current.ArenaLoss != baseline.ArenaLoss
        || current.Abilities.Any(a => !baseline.Abilities.Contains(a))
        || current.BossChance != baseline.BossChance || current.MiniXp != baseline.MiniXp || current.GammaXp != baseline.GammaXp
        || current.BetaXp != baseline.BetaXp || current.AlphaXp != baseline.AlphaXp || current.LegendaryXp != baseline.LegendaryXp
        || current.WinXp != baseline.WinXp || current.LossXp != baseline.LossXp
        || ManualTaming != baseline.ManualTaming
        || current.HuntCost != baseline.HuntCost || current.HpPerMeat != baseline.HpPerMeat
        || current.Commands.Any(c => c != baseline.Commands.Single(b => b.Command == c.Command));
    public bool CanSave => Revision is > 0 and < long.MaxValue && IsValid && HasChanges;
    public string ChangeSummary => !IsValid ? ValidationError : HasChanges ? "Ungespeicherte Änderungen" : "Keine ungespeicherten Änderungen";
    public string RevisionText => Revision > 0 ? $"Revision {Revision}" : "Noch kein Serverstand geladen";
    public string ChannelSummary => ChannelId.HasError ? "Kanal-ID prüfen"
        : ChannelId.Value.Length == 0 ? "Kein Kanal gebunden · Chat-Verarbeitung deaktiviert"
        : $"Zugeordneter Twitch-Kanal · ID {ChannelId.Value}";

    public ChatEditor()
    {
        foreach (var field in new[] { ChannelId, HuntCost, HpPerMeat }.Concat(DuelFields).Concat(ArenaFields).Concat(BossFields)
            .Concat(Abilities.SelectMany(a => a.Fields)))
            field.PropertyChanged += (_, e) => { if (!updating && e.PropertyName == nameof(PlayerInput.Value)) Refresh(); };
        foreach (var command in Commands) command.PropertyChanged += (_, _) => { if (!updating) Refresh(); };
        Show(baseline);
    }

    public void Load(ChatSettingsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(snapshot.Rules);
        if (snapshot.Revision < 1) throw new ArgumentOutOfRangeException(nameof(snapshot));
        snapshot.Rules.Validate();
        baseline = snapshot.Rules with { Commands = snapshot.Rules.Commands.ToArray(), Abilities = snapshot.Rules.Abilities.ToArray() };
        Revision = snapshot.Revision;
        Show(baseline);
    }

    // Reset command defaults without silently changing the selected channel.
    public void ResetDefaults() => Show(ChatRules.Defaults() with { ChannelId = ChannelId.Value, ManualTaming = ManualTaming });
    public ChatSettingsSnapshot BuildUpdate() => CanSave ? new(Revision, Current!)
        : throw new InvalidOperationException("Zuerst einen Serverstand laden und gültige Änderungen eingeben.");

    private void Show(ChatRules rules)
    {
        updating = true;
        try
        {
            ChannelId.Value = rules.ChannelId;
            ManualTaming = rules.ManualTaming;
            HuntCost.Value = rules.HuntCost.ToString();
            HpPerMeat.Value = rules.HpPerMeat.ToString();
            foreach (var ability in Abilities) ability.Show(rules.Abilities.Single(a => a.Boss == ability.Boss));
            int[] boss = [rules.BossChance,rules.MiniXp,rules.GammaXp,rules.BetaXp,rules.AlphaXp,rules.LegendaryXp];
            for (int i = 0; i < boss.Length; i++) BossFields[i].Value = boss[i].ToString();
            int[] arena = [rules.ArenaCost, rules.ArenaSeconds, rules.ArenaPause, rules.ArenaWin, rules.ArenaBonus, rules.ArenaLoss];
            for (int i = 0; i < arena.Length; i++) ArenaFields[i].Value = arena[i].ToString();
            int[] values = [rules.CritPercent, rules.CritMultiplier, rules.WinXp, rules.LossXp];
            for (int i = 0; i < values.Length; i++) DuelFields[i].Value = values[i].ToString();
            foreach (var command in Commands) command.Show(rules.Commands.Single(c => c.Command == command.Command));
        }
        finally { updating = false; }
        Refresh();
    }

    private void Refresh()
    {
        Notify(nameof(Current));
        Notify(nameof(IsValid));
        Notify(nameof(CanSave));
        Notify(nameof(HasChanges));
        Notify(nameof(ChangeSummary));
        Notify(nameof(ValidationError));
        Notify(nameof(RevisionText));
        Notify(nameof(ChannelSummary));
    }
}

public sealed class ChatPreviewEditor : Observable
{
    private bool isLive = true;
    private ChatRole role = ChatRole.Viewer;
    public PlayerInput UserId { get; } = new("Twitch-Spieler-ID", "Vorhandene Spieler-ID für Ressourcen und Sammlung; unbekannte ID für Registrierung.", value =>
    {
        try { Player.ValidateId(value); return ""; }
        catch (ArgumentException) { return "Eine numerische Twitch-Spieler-ID eingeben."; }
    });
    public PlayerInput Text { get; } = new("Chatnachricht", "Befehl mit Argumenten, z. B. !fleisch oder !fuettern <Dino-ID> 1.", value =>
        string.IsNullOrWhiteSpace(value) || value.Length > 2000 ? "Eine Nachricht mit 1–2000 Zeichen eingeben." : "");
    public bool IsLive { get => isLive; set { if (isLive == value) return; isLive = value; Notify(); Notify(nameof(IsValid)); } }
    public ChatRole Role { get => role; set { if (role == value) return; role = value; Notify(); Notify(nameof(IsValid)); } }
    public bool IsValid => !UserId.HasError && !Text.HasError && Enum.IsDefined(Role);
    public IReadOnlyList<PlayerInput> Fields => new[] { UserId, Text };

    public ChatPreviewEditor()
    {
        Text.Value = "!dinohilfe";
        foreach (var field in Fields)
            field.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PlayerInput.Value)) Notify(nameof(IsValid)); };
    }

    public ChatPreviewRequest BuildRequest(ChatRules rules)
    {
        if (!IsValid) throw new InvalidOperationException("Bitte die Vorschau-Eingaben prüfen.");
        rules.Validate();
        // Preview ignores channel binding and never persists this synthetic identity or message.
        return new(rules, new(Guid.NewGuid().ToString("N"), rules.ChannelId.Length > 0 ? rules.ChannelId : "1",
            UserId.Value, "vorschau", "Vorschau", Text.Value, IsLive, Role));
    }

    public static string Describe(ChatPreviewResult result) => result.Status switch
    {
        "applied" => "Spielaktion wäre möglich",
        "replied" => "Antwort wäre möglich",
        "denied" => "Für diese Rolle oder Phase gesperrt",
        "invalid" => "Befehl oder Spielaktion prüfen",
        "disabled" => "Befehl ist deaktiviert · keine Antwort",
        "unknown" => "Unbekannter Befehl · keine Antwort",
        "ignored" => "Kein Spielbefehl · keine Antwort",
        _ => "Keine Vorschau verfügbar"
    };
}
