using DinoTame.Core;
using DinoTame.Storage;

namespace DinoTame.Server;

internal static class ViewerEndpoint
{
    public static IResult Read(string id, PlayerStore players, ChatSettingsStore chat, HttpContext context)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        try { Player.ValidateId(id); }
        catch (ArgumentException) { return Results.BadRequest(); }
        var snapshot = players.Read(id);
        var rules = chat.Read().Rules;
        var commands = rules.Commands.Where(c => c.Enabled && (c.AllowLive || c.AllowOffline)
            && c.MinimumRole == ChatRole.Viewer && c.Command is GameCommand.Register or GameCommand.Details
                or GameCommand.Arena or GameCommand.Feed or GameCommand.Favorite or GameCommand.Unfavorite
                or GameCommand.Release or GameCommand.Confirm)
            .ToDictionary(c => c.Command.ToString().ToLowerInvariant(), c =>
                c.Command == GameCommand.Favorite && c.Trigger == "!favorite" &&
                rules.FindCommand("!fav") == c ? "!fav" : c.Trigger);
        if (snapshot == null) return Results.Ok(new { commands });
        var p = snapshot.Player;
        return Results.Ok(new {
            commands, player = new { p.DisplayName, p.EggPaste, p.Meat },
            dinos = snapshot.Dinos.Select(d => new {
                d.Id, d.Species, d.Nickname, d.Favorite, d.Level, d.TameLevel,
                d.EarnedLevels, d.Xp, d.HpPercent, d.DeadMinutes
            })
        });
    }
}
