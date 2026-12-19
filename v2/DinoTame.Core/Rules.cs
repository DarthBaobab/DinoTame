namespace DinoTame.Core;

public sealed record Rules(
    int ReferencePlayers = 5, int DinosPerPlayer = 3, int ExtraHpPercent = 60,
    int HourlyHealing = 5, int MeatHealing = 5, int ReviveHours = 24,
    int FirstLevelXp = 100, int GrowthPercent = 4, int LevelLimit = 88, int BossDinoLimit = 20, int HourlyPaste = 20)
{
    public void Validate()
    {
        if (ReferencePlayers is < 1 or > 1000 || DinosPerPlayer is < 1 or > 50 ||
            ExtraHpPercent is < 0 or > 100 || HourlyHealing is < 0 or > 100 ||
            MeatHealing is < 1 or > 100 || ReviveHours is < 1 or > 720 ||
            FirstLevelXp is < 1 or > 10000 || GrowthPercent is < 0 or > 10 ||
            LevelLimit is < 1 or > 100 || BossDinoLimit is < 1 or > 250 || HourlyPaste is < 0 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(Rules), "Einstellung außerhalb des erlaubten Bereichs.");
    }

    public int RequiredXp(int earnedLevels)
    {
        Validate();
        if (earnedLevels < 0 || earnedLevels >= LevelLimit)
            throw new ArgumentOutOfRangeException(nameof(earnedLevels));
        return checked((int)Math.Round(FirstLevelXp * Math.Pow(1 + GrowthPercent / 100d, earnedLevels)));
    }

    public decimal BossMultiplier(int players)
    {
        Validate();
        if (players <= 0) throw new ArgumentOutOfRangeException(nameof(players));
        return 1m + Math.Max(0, players - ReferencePlayers) * (decimal)ExtraHpPercent / (100m * ReferencePlayers);
    }

    public int BossHealth(int baseHp, IEnumerable<Entry> team)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baseHp);
        var entries = team.ToArray();
        if (entries.Any(x => string.IsNullOrWhiteSpace(x.Owner) || x.DinoId == Guid.Empty)
            || entries.Select(x => x.DinoId).Distinct().Count() != entries.Length)
            throw new ArgumentException("Ungültige oder doppelte Anmeldung.");
        var owners = entries.GroupBy(x => x.Owner).ToArray();
        if (owners.Any(g => g.Count() > DinosPerPlayer))
            throw new ArgumentException("Zu viele Dinos pro Spieler.");
        return checked((int)Math.Ceiling(baseHp * BossMultiplier(owners.Length)));
    }
}

public sealed record Entry(string Owner, Guid DinoId);
public sealed record SettingsSnapshot(long Revision, Rules Rules);

public sealed record Dino(Guid Id, string Species, int TameLevel, decimal HpPercent = 100,
    int DeadMinutes = 0, int EarnedLevels = 0, int Xp = 0, string? Nickname = null, bool Favorite = false)
{
    public int Level => TameLevel + EarnedLevels;

    public void Validate()
    {
        if (Id == Guid.Empty) throw new ArgumentException("Eine eindeutige Dino-ID wird benötigt.", nameof(Id));
        if (string.IsNullOrWhiteSpace(Species) || Species.Length > 128 || Species.Contains('\0'))
            throw new ArgumentException("Eine Dino-Spezies wird benötigt (höchstens 128 Zeichen).", nameof(Species));
        if (TameLevel < 1 || EarnedLevels < 0 || (long)TameLevel + EarnedLevels > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(TameLevel));
        if (HpPercent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(HpPercent));
        ArgumentOutOfRangeException.ThrowIfNegative(DeadMinutes);
        ArgumentOutOfRangeException.ThrowIfNegative(Xp);
        if (Nickname != null && !ValidName(Nickname)) throw new ArgumentException("Ungültiger Dino-Name.");
    }

    public static bool ValidName(string name) => name.Length is >= 1 and <= 24 &&
        name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_') && name.Any(char.IsLetter) &&
        !(name.Length >= 8 && name.All(char.IsAsciiHexDigit));

    public Dino GainXp(int delta, Rules rules)
    {
        rules.Validate();
        if (EarnedLevels >= rules.LevelLimit) return this;
        long remaining = Math.Max(0L, (long)Xp + delta);
        int level = EarnedLevels;
        while (level < rules.LevelLimit && remaining >= rules.RequiredXp(level))
        {
            remaining -= rules.RequiredXp(level);
            level++;
        }
        return this with { EarnedLevels = level, Xp = level == rules.LevelLimit ? 0 : (int)remaining };
    }

    // The Streamer.bot adapter must supply credited live minutes; DinoTame does not count attendance itself.
    public Dino Watch(long minutes, Rules rules)
    {
        rules.Validate();
        ArgumentOutOfRangeException.ThrowIfNegative(minutes);
        if (HpPercent > 0)
            return this with { HpPercent = Math.Min(100m, HpPercent + minutes * (decimal)rules.HourlyHealing / 60) };
        if (minutes >= Math.Max(0L, rules.ReviveHours * 60L - DeadMinutes))
            return this with { HpPercent = 100, DeadMinutes = 0 };
        return this with { DeadMinutes = checked(DeadMinutes + (int)minutes) };
    }

    public (Dino Healed, int Spent) Feed(int requested, int available, Rules rules)
    {
        rules.Validate();
        if (requested < 1 || requested > available || HpPercent <= 0 || HpPercent >= 100)
            throw new InvalidOperationException("Fütterung nicht möglich.");
        int spent = Math.Min(requested, (int)Math.Ceiling((100 - HpPercent) / rules.MeatHealing));
        return (this with { HpPercent = Math.Min(100, HpPercent + spent * rules.MeatHealing) }, spent);
    }
}
