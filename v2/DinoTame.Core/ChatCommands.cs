using System.Text.Json.Serialization;

namespace DinoTame.Core;

[JsonConverter(typeof(JsonStringEnumConverter<ChatRole>))]
public enum ChatRole { Viewer, Subscriber, Moderator, Broadcaster }

[JsonConverter(typeof(JsonStringEnumConverter<GameCommand>))]
public enum GameCommand { Register, Collection, Details, Meat, EggPaste, WatchTime, Feed, Help, Spawn, Tame, Resolve, SetKibble, Hunt, Gift, Confirm, Cancel, Fight, Accept, Reject, Arena,
    Favorite, Unfavorite, Favorites, Rename, Release, Dossier, Achievements }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChatCommandRule([property: JsonRequired] GameCommand Command, [property: JsonRequired] string Trigger,
    [property: JsonRequired] bool Enabled = true, [property: JsonRequired] bool AllowLive = true,
    [property: JsonRequired] bool AllowOffline = true, [property: JsonRequired] ChatRole MinimumRole = ChatRole.Viewer,
    [property: JsonRequired] int CooldownSeconds = 3)
{
    public bool Permits(ChatMessage message) => Enabled && message.Role >= MinimumRole && (message.IsLive ? AllowLive : AllowOffline);
    public void Validate()
    {
        if (!Enum.IsDefined(Command) || !Enum.IsDefined(MinimumRole)) throw new ArgumentException("Unbekannter Befehl oder unbekannte Rolle.");
        if (string.IsNullOrEmpty(Trigger) || Trigger.Length is < 2 or > 32 || Trigger[0] != '!'
            || Trigger.Skip(1).Any(c => !char.IsLetterOrDigit(c) && c != '_'))
            throw new ArgumentException("Befehl benötigt ! und danach 1–31 Buchstaben, Ziffern oder Unterstriche.");
        if (CooldownSeconds is < 0 or > 3600) throw new ArgumentOutOfRangeException(nameof(CooldownSeconds));
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChatRules([property: JsonRequired] string ChannelId, [property: JsonRequired] IReadOnlyList<ChatCommandRule> Commands,
    bool ManualTaming = false, int HuntCost = 1, int HpPerMeat = 250,
    int CritPercent = 25, int CritMultiplier = 3, int WinXp = 50, int LossXp = 15,
    int ArenaCost = 10, int ArenaSeconds = 120, int ArenaPause = 300,
    int ArenaWin = 50, int ArenaBonus = 25, int ArenaLoss = 20,
    int BossChance = 25, int MiniXp = 150, int GammaXp = 300, int BetaXp = 600, int AlphaXp = 1200,
    int LegendaryXp = 2400)
{
    public IReadOnlyList<BossAbility> Abilities { get; init; } = BossAbility.Defaults();
    public bool Available(GameCommand command) => ManualTaming || command is not (GameCommand.Spawn or GameCommand.Resolve);
    public static ChatRules Defaults() => new("", new[]
    {
        new ChatCommandRule(GameCommand.Register, "!dinostart", CooldownSeconds: 10),
        new ChatCommandRule(GameCommand.Collection, "!dinos"),
        new ChatCommandRule(GameCommand.Details, "!dino"),
        new ChatCommandRule(GameCommand.Meat, "!fleisch"),
        new ChatCommandRule(GameCommand.EggPaste, "!eierpaste"),
        new ChatCommandRule(GameCommand.WatchTime, "!watchtime"),
        new ChatCommandRule(GameCommand.Feed, "!fuettern", AllowOffline: false, CooldownSeconds: 5),
        new ChatCommandRule(GameCommand.Help, "!dinohilfe"),
        new ChatCommandRule(GameCommand.Spawn, "!wild", AllowOffline: false, MinimumRole: ChatRole.Moderator),
        new ChatCommandRule(GameCommand.Tame, "!tame", AllowOffline: false),
        new ChatCommandRule(GameCommand.Resolve, "!auswerten", MinimumRole: ChatRole.Moderator),
        new ChatCommandRule(GameCommand.SetKibble, "!setkibble"),
        new ChatCommandRule(GameCommand.Hunt, "!kill", AllowOffline: false),
        new ChatCommandRule(GameCommand.Gift, "!gift"),
        new ChatCommandRule(GameCommand.Confirm, "!confirm", CooldownSeconds: 0),
        new ChatCommandRule(GameCommand.Cancel, "!cancel", CooldownSeconds: 0),
        new ChatCommandRule(GameCommand.Fight, "!fight", AllowOffline: false, CooldownSeconds: 30),
        new ChatCommandRule(GameCommand.Accept, "!accept", AllowOffline: false, CooldownSeconds: 0),
        new ChatCommandRule(GameCommand.Reject, "!reject", CooldownSeconds: 0),
        new ChatCommandRule(GameCommand.Arena, "!arena", AllowOffline: false),
        new ChatCommandRule(GameCommand.Favorite, "!favorite"),
        new ChatCommandRule(GameCommand.Unfavorite, "!unfav"),
        new ChatCommandRule(GameCommand.Favorites, "!favs"),
        new ChatCommandRule(GameCommand.Rename, "!rename"),
        new ChatCommandRule(GameCommand.Release, "!release"),
        new ChatCommandRule(GameCommand.Dossier, "!dossier"),
        new ChatCommandRule(GameCommand.Achievements, "!erfolge")
    });

    public ChatCommandRule? FindCommand(string trigger)
    {
        var direct = Commands.FirstOrDefault(c => c.Trigger.Equals(trigger, StringComparison.OrdinalIgnoreCase));
        if (direct != null) return direct;
        var alias = trigger.ToLowerInvariant() switch
        {
            "!fav" => GameCommand.Favorite, "!heal" => GameCommand.Feed,
            "!unfavorite" => GameCommand.Unfavorite, "!favorites" => GameCommand.Favorites,
            _ => (GameCommand?)null
        };
        return Commands.FirstOrDefault(c => c.Command == alias);
    }

    public void Validate()
    {
        BossAbility.Validate(Abilities);
        if (BossChance is < 0 or > 100 || new[] { MiniXp,GammaXp,BetaXp,AlphaXp,LegendaryXp }.Any(x => x is < 0 or > 10000))
            throw new ArgumentException("Ungültige Bosswerte.");
        if (ArenaCost is < 0 or > 10000 || ArenaSeconds is < 10 or > 3600 || ArenaPause is < 0 or > 3600
            || ArenaWin is < 0 or > 10000 || ArenaBonus is < 0 or > 10000 || ArenaLoss is < 0 or > 10000)
            throw new ArgumentException("Ungültige Arenawerte.");
        if (CritPercent is < 0 or > 100 || CritMultiplier is < 1 or > 10 || WinXp is < 0 or > 10000 || LossXp is < 0 or > 10000)
            throw new ArgumentException("Ungültige Duellwerte.");
        if (HuntCost is < 0 or > 10000 || HpPerMeat is < 1 or > 100000)
            throw new ArgumentException("Ungültige Jagdkosten oder Fleischmenge.");
        ArgumentNullException.ThrowIfNull(ChannelId);
        if (ChannelId.Length > 0) Player.ValidateId(ChannelId);
        ArgumentNullException.ThrowIfNull(Commands);
        if (Commands.Count != Enum.GetValues<GameCommand>().Length || Commands.Select(c => c?.Command).Distinct().Count() != Commands.Count)
            throw new ArgumentException("Jeder Spielbefehl muss genau einmal konfiguriert sein.");
        foreach (var command in Commands) { ArgumentNullException.ThrowIfNull(command); command.Validate(); }
        if (Commands.Select(c => c.Trigger).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Commands.Count)
            throw new ArgumentException("Befehlsnamen dürfen nicht doppelt vergeben sein.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChatSettingsSnapshot([property: JsonRequired] long Revision, [property: JsonRequired] ChatRules Rules);

/// <summary>Identity, channel, roles and live state must come from the trusted transport, never from chat arguments.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChatMessage([property: JsonRequired] string MessageId, [property: JsonRequired] string ChannelId,
    [property: JsonRequired] string TwitchUserId, [property: JsonRequired] string Login,
    [property: JsonRequired] string DisplayName, [property: JsonRequired] string Text,
    [property: JsonRequired] bool IsLive, [property: JsonRequired] ChatRole Role = ChatRole.Viewer)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(MessageId) || MessageId.Length > 128 || MessageId.Any(char.IsControl))
            throw new ArgumentException("Ungültige Nachrichten-ID.");
        Player.ValidateId(ChannelId);
        new Player(TwitchUserId, Login, DisplayName).Validate();
        if (Text == null || Text.Length > 2000) throw new ArgumentException("Nachricht fehlt oder ist zu lang.");
        if (!Enum.IsDefined(Role)) throw new ArgumentException("Ungültige Chatrolle.");
    }
}

public sealed record ChatCommandResult(string Status, string? Reply, long? PlayerRevision = null);
public sealed record ChatEvaluation(string Status, string? Reply, PlayerSnapshot? ChangedPlayer = null, string? Kibble = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChatPreviewRequest([property: JsonRequired] ChatRules Rules, [property: JsonRequired] ChatMessage Message);
public sealed record ChatPreviewResult(string Status, string? Reply, bool WouldChangePlayer);
public sealed record ChatConnectionStatus(bool Enabled, string State);
