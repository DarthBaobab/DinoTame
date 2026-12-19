using DinoTame.Core;
using DinoTame.Storage;
using Microsoft.Data.Sqlite;

namespace DinoTame.Server;

internal static class PlayerEndpoints
{
    public static void MapPlayerEndpoints(this WebApplication app)
    {
        var players = app.MapGroup("/players");
        players.MapGet("/", Search);
        players.MapGet("/{twitchUserId}", Read);
        players.MapPost("/", Create);
        players.MapPut("/{twitchUserId}", Update);
    }

    private static IResult Search(string? q, int? offset, int? limit, PlayerStore store)
    {
        try { return Results.Ok(store.Search(q, offset ?? 0, limit ?? 50)); }
        catch (ArgumentException ex) { return InvalidInput(ex); }
    }

    private static IResult Read(string twitchUserId, PlayerStore store)
    {
        try
        {
            var snapshot = store.Read(twitchUserId);
            return snapshot == null ? MissingPlayer() : Results.Ok(snapshot);
        }
        catch (ArgumentException ex) { return InvalidInput(ex); }
    }

    private static IResult Create(CreatePlayerRequest input, PlayerStore store)
    {
        try
        {
            var player = new Player(input.TwitchUserId, input.Login, input.DisplayName, Player.StartingPaste);
            if (!store.TryCreate(player))
                return Results.Problem(statusCode: 409, title: "Spieler bereits vorhanden",
                    detail: "Diese Twitch-ID ist bereits angelegt. Bitte den vorhandenen Spieler laden.");
            return Results.Created($"/players/{player.TwitchUserId}", new PlayerSnapshot(1, player, Array.Empty<Dino>()));
        }
        catch (ArgumentException ex) { return InvalidInput(ex); }
    }

    private static IResult Update(string twitchUserId, UpdatePlayerRequest input, PlayerStore store)
    {
        try
        {
            var current = store.Read(twitchUserId);
            if (current == null) return MissingPlayer();
            var player = new Player(twitchUserId, input.Login, input.DisplayName, input.EggPaste, input.Meat,
                current.Player.StreamerBotWatchMinutes);
            var updated = new PlayerSnapshot(input.Revision, player, input.Dinos);
            if (!store.TryUpdate(updated))
                return Results.Problem(statusCode: 409, title: "Spielerstand inzwischen geändert",
                    detail: "Die Änderung wurde nicht gespeichert. Bitte den aktuellen Spielerstand neu laden.");
            return Results.Ok(updated with { Revision = updated.Revision + 1 });
        }
        catch (ArgumentException ex) { return InvalidInput(ex); }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            return Results.Problem(statusCode: 409, title: "Sammlungskonflikt",
                detail: "Eine Dino-ID ist bereits einem anderen Spieler zugeordnet. Die Änderung wurde vollständig verworfen.");
        }
    }

    private static IResult InvalidInput(ArgumentException ex) => Results.Problem(statusCode: 400,
        title: "Ungültige Eingabe", detail: ex.Message);

    private static IResult MissingPlayer() => Results.Problem(statusCode: 404,
        title: "Spieler nicht gefunden", detail: "Für diese Twitch-ID ist noch kein Spieler angelegt.");
}
