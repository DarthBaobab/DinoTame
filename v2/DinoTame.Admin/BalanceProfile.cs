using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DinoTame.Core;

namespace DinoTame.Admin;

public sealed record BalanceProfile(int Version, string Name, Rules Game, ChatRules Chat)
{
    private const int MaxBytes = 256 * 1024;
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { type =>
            {
                if (type.Kind == JsonTypeInfoKind.Object)
                    foreach (var property in type.Properties) property.IsRequired = true;
            } }
        }
    };

    public static BalanceProfile Capture(string name, SettingsBundle source) =>
        new(1, name, source.Game.Rules, source.Chat.Rules with { ChannelId = "" });

    public static BalanceProfile[] Templates()
    {
        var defaults = ChatRules.Defaults();
        return [
            new(1, "Normalbetrieb", new(), defaults),
            new(1, "Event · Doppelte Sieg-XP", new(), defaults with
            {
                WinXp = defaults.WinXp * 2, ArenaWin = defaults.ArenaWin * 2, ArenaBonus = defaults.ArenaBonus * 2,
                MiniXp = defaults.MiniXp * 2, GammaXp = defaults.GammaXp * 2, BetaXp = defaults.BetaXp * 2,
                AlphaXp = defaults.AlphaXp * 2, LegendaryXp = defaults.LegendaryXp * 2
            }),
            new(1, "Training · Kurze Arena", new(), defaults with
            {
                ArenaSeconds = 30, ArenaPause = 30, ArenaCost = 0, HuntCost = 0
            })
        ];
    }

    public void Validate()
    {
        if (Version != 1) throw new InvalidDataException("Unbekannte Profilversion.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 60 || Name.Any(char.IsControl) || Name != Name.Trim())
            throw new InvalidDataException("Bitte einen Profilnamen mit 1 bis 60 Zeichen wählen.");
        if (Game == null || Chat == null || Chat.ChannelId != "")
            throw new InvalidDataException("Spielregeln und Chatregeln ohne Kanalbindung erforderlich.");
        Game.Validate();
        Chat.Validate();
    }

    public SettingsBundle Prepare(SettingsBundle current, bool includeCommands)
    {
        Validate();
        var chat = Chat with { ChannelId = current.Chat.Rules.ChannelId };
        if (!includeCommands) chat = chat with
        {
            Commands = current.Chat.Rules.Commands, ManualTaming = current.Chat.Rules.ManualTaming
        };
        return new(current.Game with { Rules = Game }, current.Chat with { Rules = chat });
    }

    public static BalanceProfile Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw new InvalidDataException("Profile dürfen höchstens 256 KiB groß sein.");
        var profile = JsonSerializer.Deserialize<BalanceProfile>(stream, Format)
            ?? throw new InvalidDataException("Leere Profildatei.");
        profile.Validate();
        return profile;
    }

    public void Write(string path, bool replace)
    {
        Validate();
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, this, Format);
                stream.Flush(true);
            }
            File.Move(temporary, path, replace);
        }
        catch
        {
            if (created) File.Delete(temporary);
            throw;
        }
    }
}

public record ProfileChange(string Area, string Field, string Before, string After)
{
    public static List<ProfileChange> Compare(SettingsBundle current, SettingsBundle target)
    {
        var changes = new List<ProfileChange>();
        void Add(string group, string field, object before, object after)
        {
            if (!Equals(before, after)) changes.Add(new(group, field, before.ToString()!, after.ToString()!));
        }
        foreach (var group in new RulesEditor().Groups)
            foreach (var field in group.Fields)
                Add(group.Title, field.Label, field.Read(current.Game.Rules), field.Read(target.Game.Rules));

        var left = new ChatEditor();
        var right = new ChatEditor();
        left.Load(current.Chat);
        right.Load(target.Chat);
        void Fields(string area, PlayerInput[] oldFields, PlayerInput[] newFields)
        {
            for (int i = 0; i < oldFields.Length; i++)
                Add(area,oldFields[i].Label,oldFields[i].Value,newFields[i].Value);
        }
        Fields("Jagd", [left.HuntCost,left.HpPerMeat], [right.HuntCost,right.HpPerMeat]);
        Fields("Duell", left.DuelFields, right.DuelFields);
        Fields("Arena", left.ArenaFields, right.ArenaFields);
        Fields("Bosskampf", left.BossFields, right.BossFields);
        foreach (var a in current.Chat.Rules.Abilities)
        {
            var b = target.Chat.Rules.Abilities.Single(x => x.Boss == a.Boss);
            Add(a.Boss,"Chance (%)",a.Chance,b.Chance);
            Add(a.Boss,"Intervall",a.Interval,b.Interval);
            Add(a.Boss,"Dauer",a.Duration,b.Duration);
            Add(a.Boss,"Stärke (%)",a.Power,b.Power);
            Add(a.Boss,"Restleben (%)",a.Threshold,b.Threshold);
        }
        static string Yes(bool value) => value ? "Ja" : "Nein";
        Add("Zähmung","Manuelle Steuerung",Yes(left.ManualTaming),Yes(right.ManualTaming));
        foreach (var a in left.Commands)
        {
            var b = right.Commands.Single(x => x.Command == a.Command);
            Add(a.Label,"Befehl",a.Trigger.Value,b.Trigger.Value);
            Add(a.Label,"Aktiv",Yes(a.Enabled),Yes(b.Enabled));
            Add(a.Label,"Live erlaubt",Yes(a.AllowLive),Yes(b.AllowLive));
            Add(a.Label,"Offline erlaubt",Yes(a.AllowOffline),Yes(b.AllowOffline));
            Add(a.Label,"Mindestrolle",a.MinimumRole,b.MinimumRole);
            Add(a.Label,"Pause (s)",a.Cooldown.Value,b.Cooldown.Value);
        }
        return changes;
    }
}
