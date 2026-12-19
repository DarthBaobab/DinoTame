using DinoTame.Core;
using DinoTame.Storage;

namespace DinoTame.Server;

internal static class WatchTimeEndpoints
{
    public static void MapWatchTimeEndpoints(this WebApplication app) => app.MapPost("/integrations/streamerbot/watch-time",
        (WatchTimeImport input, WatchTimeStore store) =>
        {
            try { return Results.Ok(store.Import(input)); }
            catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Ungültige Zuschauerzeit", detail: ex.Message); }
            catch (WatchTimeConflictException ex) { return Results.Problem(statusCode: 409, title: "Übertragungskonflikt", detail: ex.Message); }
        });
}
