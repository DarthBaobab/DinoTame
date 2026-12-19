namespace DinoTame.Core;

/// <summary>
/// Player identity and inventory. Watch time is the last absolute value supplied by Streamer.bot,
/// converted to whole minutes by the adapter. It is not a delta to pass to Dino.Watch.
/// </summary>
public sealed record Player(string TwitchUserId, string Login, string DisplayName,
    long EggPaste = 0, long Meat = 0, long StreamerBotWatchMinutes = 0)
{
    public const int StartingPaste = 1000;

    public static void ValidateId(string twitchUserId)
    {
        if (string.IsNullOrEmpty(twitchUserId) || twitchUserId.Length > 32 || twitchUserId[0] == '0'
            || twitchUserId.Any(c => !char.IsAsciiDigit(c)))
            throw new ArgumentException("Die Twitch-ID muss eine positive Zahl ohne führende Nullen sein.", nameof(twitchUserId));
    }

    public void Validate()
    {
        ValidateId(TwitchUserId);
        if (string.IsNullOrWhiteSpace(Login) || Login.Length > 64
            || Login.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new ArgumentException("Ungültiger Spieler-Login.", nameof(Login));
        if (string.IsNullOrWhiteSpace(DisplayName) || DisplayName.Length > 128 || DisplayName.Contains('\0'))
            throw new ArgumentException("Ungültiger Anzeigename.", nameof(DisplayName));
        ArgumentOutOfRangeException.ThrowIfNegative(EggPaste);
        ArgumentOutOfRangeException.ThrowIfNegative(Meat);
        ArgumentOutOfRangeException.ThrowIfNegative(StreamerBotWatchMinutes);
    }
}

/// <summary>A complete player and collection, protected against concurrent edits by its revision.</summary>
public sealed record PlayerSnapshot(long Revision, Player Player, IReadOnlyList<Dino> Dinos)
{
    public void Validate()
    {
        if (Revision < 1)
            throw new ArgumentOutOfRangeException(nameof(Revision));
        ArgumentNullException.ThrowIfNull(Player);
        ArgumentNullException.ThrowIfNull(Dinos);
        Player.Validate();
        foreach (var dino in Dinos)
        {
            ArgumentNullException.ThrowIfNull(dino);
            dino.Validate();
        }
        if (Dinos.Select(d => d.Id).Distinct().Count() != Dinos.Count)
            throw new ArgumentException("Ein Dino darf nur einmal in der Sammlung vorkommen.", nameof(Dinos));
    }
}
