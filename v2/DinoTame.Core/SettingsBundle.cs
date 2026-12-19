namespace DinoTame.Core;

public sealed record SettingsBundle(SettingsSnapshot Game, ChatSettingsSnapshot Chat)
{
    public void Validate()
    {
        if (Game?.Rules == null || Chat?.Rules == null ||
            Game.Revision is < 1 or long.MaxValue || Chat.Revision is < 1 or long.MaxValue)
            throw new ArgumentException("Ungültiger Stand der Einstellungen.");
        Game.Rules.Validate();
        Chat.Rules.Validate();
    }
}
