using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DinoTame.Admin;
using DinoTame.Core;

internal static class PlayerEditorTests
{
    public static void Run()
    {
        var editor = new PlayerEditor();
        Check(!editor.HasPlayer && !editor.HasChanges && !editor.CanSave, "Kein Speichern ohne Spielerstand");
        Reject<InvalidOperationException>(() => editor.BuildUpdate());
        var dino = new Dino(Guid.NewGuid(), "Rex", 150, 52.512345678901234567890123456m, EarnedLevels: 2, Xp: 31);
        Dino[] collection = { dino };
        var snapshot = new PlayerSnapshot(7, new Player("12345", "spieler", "Spieler", 5_000_000_000, 12, 4321), collection);
        editor.Load(snapshot);
        collection[0] = dino with { HpPercent = 0 };
        Check(editor.HasPlayer && editor.IsValid && !editor.HasChanges && !editor.CanSave, "Geladener Spieler unverändert");
        Check(editor.Dinos.Single() == dino, "Eingabesammlung wird beim Laden kopiert");
        editor.Meat.Value = "42";
        editor.DisplayName.Value = "Räx";
        Check(editor.HasChanges && editor.CanSave, "Gültige Änderungen speicherbar");
        var update = editor.BuildUpdate();
        Check(update.Revision == 7 && update.Meat == 42 && update.EggPaste == 5_000_000_000
            && update.DisplayName == "Räx" && update.Dinos.Single() == dino, "Änderung enthält Revision und vollständige unveränderte Sammlung");
        string json = JsonSerializer.Serialize(update, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Check(!json.Contains("streamerBotWatchMinutes") && !json.Contains("twitchUserId"), "Übertragung enthält keine bearbeitbare Zuschauerzeit oder Identität");

        foreach (var input in new[] { editor.EggPaste, editor.Meat })
        {
            string before = input.Value;
            foreach (string invalid in new[] { "", "-1", "1,5", "1.5", "abc", "9223372036854775808" })
            {
                input.Value = invalid;
                Check(input.HasError && !editor.IsValid && editor.HasChanges && !editor.CanSave, "Ungültige Ressource wird markiert");
                Reject<InvalidOperationException>(() => editor.BuildUpdate());
            }
            input.Value = long.MaxValue.ToString();
            Check(editor.IsValid, "Große Ressourcenzahl wird korrekt unterstützt");
            input.Value = before;
        }
        editor.Login.Value = "a b";
        Check(editor.Login.HasError && !editor.CanSave, "Ungültiger Login");
        editor.Login.Value = "spieler";
        editor.DisplayName.Value = "\0Name";
        Check(editor.DisplayName.HasError, "Nullzeichen im Anzeigenamen");
        editor.DisplayName.Value = new string('x', 129);
        Check(editor.DisplayName.HasError, "Zu langer Anzeigename");
        editor.Load(snapshot with { Dinos = new[] { dino } });
        Check(!editor.HasChanges && !editor.CanSave && editor.Meat.Value == "12", "Neuladen verwirft Änderungen bewusst");
        editor.Meat.Value = "0012";
        Check(!editor.HasChanges, "Gleichwertige Zahlenformatierung erzeugt keine Änderung");
        editor.Meat.Value = "42";
        editor.Load(snapshot with { Revision = 8, Player = snapshot.Player with { Meat = 42 }, Dinos = new[] { dino } });
        Check(!editor.HasChanges && editor.RevisionText == "Revision 8", "Speichern setzt Änderungsstand zurück");
        editor.Load(new PlayerSnapshot(1, new Player("67890", "anderer", "Anderer"), Array.Empty<Dino>()));
        Check(!editor.HasDinos && editor.Dinos.Count == 0 && !editor.HasChanges && editor.WatchTime == "0 Minuten", "Spielerwechsel übernimmt keine alte Sammlung oder Zuschauerzeit");
        Reject<ArgumentException>(() => editor.Load(snapshot with { Player = snapshot.Player with { Meat = -1 } }));
        Check(editor.TwitchUserId == "67890", "Ungültige Serverdaten ersetzen keinen gültigen Spielerstand");
        ApiClient().GetAwaiter().GetResult();
    }

    private static async Task ApiClient()
    {
        var snapshot = new PlayerSnapshot(2, new Player("12345", "spieler", "Spieler", 2, 3, 4321),
            new[] { new Dino(Guid.NewGuid(), "Rex", 150) });
        string? uri = null;
        JsonElement body = default;
        HttpMethod? method = null;
        HttpStatusCode status = HttpStatusCode.OK;
        bool invalidJson = false;
        using var http = new HttpClient(new Stub(async (request, token) =>
        {
            uri = request.RequestUri!.AbsoluteUri;
            method = request.Method;
            if (request.Content != null) body = JsonSerializer.Deserialize<JsonElement>(await request.Content.ReadAsStringAsync(token));
            if (invalidJson) return new HttpResponseMessage(status) { Content = new StringContent("not json") };
            if (status != HttpStatusCode.OK) return new HttpResponseMessage(status) { Content = new StringContent("") };
            if (request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/players")
                return new(HttpStatusCode.Created)
                {
                    Content = JsonContent.Create(new PlayerSnapshot(1, new Player("12345", "spieler", "Spieler", 1000), Array.Empty<Dino>()))
                };
            return new HttpResponseMessage(status)
            {
                Content = request.RequestUri.AbsolutePath == "/players"
                    ? JsonContent.Create(new PlayerSearchResult(new[] { new PlayerSummary(2, snapshot.Player, 1) }, 50, 50, false))
                    : JsonContent.Create(snapshot)
            };
        })) { BaseAddress = new Uri("http://127.0.0.1:5178/") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new string('x', 32));
        using var api = new PlayerApiClient(http);
        var create = new CreatePlayerRequest("12345", "spieler", "Spieler");
        var created = await api.CreateAsync(create, CancellationToken.None);
        Check(created.Revision == 1 && body.EnumerateObject().Count() == 3
            && body.Deserialize<CreatePlayerRequest>(JsonSerializerOptions.Web) == create, "Anlegen sendet nur die Identität");
        await RejectAsync<InvalidDataException>(() => api.CreateAsync(create with { TwitchUserId = "999" }, CancellationToken.None));
        status = HttpStatusCode.Conflict;
        try { await api.CreateAsync(create, CancellationToken.None); throw new Exception("Konflikt erwartet"); }
        catch (PlayerApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict) { }
        status = HttpStatusCode.OK;
        var page = await api.SearchAsync("Räx &%", 50, CancellationToken.None);
        Check(page.Items.Single().DinoCount == 1 && uri!.Contains("q=R%C3%A4x%20%26%25") && uri.Contains("offset=50&limit=50"),
            "Suchtext wird URL-kodiert und Seitengröße übertragen");
        Check((await api.ReadAsync("12345", CancellationToken.None)).Player.StreamerBotWatchMinutes == 4321, "Lesen erhält externen Minutenwert");
        var changes = new UpdatePlayerRequest(1, "spieler", "Spieler", 2, 3, snapshot.Dinos);
        await api.SaveAsync("12345", changes, CancellationToken.None);
        Check(method == HttpMethod.Put && uri!.EndsWith("/players/12345") && body.GetProperty("revision").GetInt64() == 1
            && body.GetProperty("dinos").GetArrayLength() == 1 && !body.TryGetProperty("streamerBotWatchMinutes", out _),
            "Client sendet das Bearbeitungsformat einschließlich Sammlung");
        foreach (var error in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.NotFound, HttpStatusCode.Conflict })
        {
            status = error;
            try { await api.ReadAsync("12345", CancellationToken.None); throw new Exception("API-Fehler erwartet"); }
            catch (PlayerApiException ex) { Check(ex.StatusCode == error, "Leere Fehlerantwort erhält den HTTP-Status"); }
        }
        status = HttpStatusCode.OK;
        invalidJson = true;
        await RejectAsync<JsonException>(() => api.ReadAsync("12345", CancellationToken.None));
        invalidJson = false;
        await RejectAsync<InvalidDataException>(() => api.ReadAsync("67890", CancellationToken.None));
        await RejectAsync<InvalidDataException>(() => api.SaveAsync("12345", changes with { Revision = 5 }, CancellationToken.None));
        http.DefaultRequestHeaders.Authorization = null;
        await RejectAsync<InvalidOperationException>(() => api.ReadAsync("12345", CancellationToken.None));
    }

    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception("Spieleransicht: " + name);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception(typeof(T).Name + " erwartet");
    }

    private static async Task RejectAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new Exception(typeof(T).Name + " erwartet");
    }
}
