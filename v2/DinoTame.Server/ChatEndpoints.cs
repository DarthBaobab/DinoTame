using DinoTame.Core;
using DinoTame.Storage;

namespace DinoTame.Server;

internal static class ChatEndpoints
{
    public static void MapChatEndpoints(this WebApplication app)
    {
        var chat = app.MapGroup("/chat");
        chat.MapGet("/settings", (ChatSettingsStore store) => store.Read());
        chat.MapPut("/settings", (ChatSettingsSnapshot input, ChatSettingsStore store) =>
        {
            try
            {
                if (!store.Update(input)) return Results.Problem(statusCode: 409, title: "Chat-Einstellungen inzwischen geändert",
                    detail: "Bitte den aktuellen Stand neu laden.");
                return Results.Ok(input with { Revision = input.Revision + 1 });
            }
            catch (ArgumentException ex) { return InvalidInput(ex); }
        });
        chat.MapPost("/preview", (ChatPreviewRequest input, ChatCommandStore store) =>
        {
            try { return Results.Ok(store.Preview(input)); }
            catch (ArgumentException ex) { return InvalidInput(ex); }
        });
    }

    private static IResult InvalidInput(ArgumentException ex) => Results.Problem(statusCode: 400,
        title: "Ungültige Chat-Einstellungen oder Nachricht", detail: ex.Message);
}
