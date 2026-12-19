using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DinoTame.Admin;
using DinoTame.Core;

internal static class ChatEditorTests
{
    public static void Run()
    {
        var editor = new ChatEditor();
        Check(editor.IsValid && !editor.HasChanges && !editor.CanSave && editor.Current!.ChannelId == "", "Kein Speichern ohne geladenen Serverstand");
        Reject<InvalidOperationException>(() => editor.BuildUpdate());
        var commands = ChatRules.Defaults().Commands.Reverse().ToArray();
        var snapshot = new ChatSettingsSnapshot(7, new("999", commands));
        editor.Load(snapshot);
        Check(!editor.ManualTaming, "Automatischer Standard");
        editor.BossFields[5].Value = "10001";
        Check(!editor.CanSave && !editor.IsValid, "XP-Obergrenze für Legendär");
        editor.BossFields[5].Value = "3333";
        Check(editor.BuildUpdate().Rules.LegendaryXp == 3333, "Legendäre Belohnung speichern");
        editor.ResetDefaults();
        Check(!editor.HasChanges && editor.Current!.LegendaryXp == 2400, "Boss-XP zurücksetzen");
        var fire = editor.Abilities.Single(a => a.Boss == "Dragon");
        fire.Fields[0].Value = "101";
        Check(!editor.IsValid && !editor.CanSave, "Ungültige Auslösechance");
        fire.Fields[0].Value = "0";
        Check(editor.BuildUpdate().Rules.Abilities.Single(a => a.Boss == "Dragon").Chance == 0, "Feueratem deaktivieren");
        editor.ResetDefaults();
        Check(!editor.HasChanges, "Fähigkeiten zurücksetzen");
        editor.ManualTaming = true;
        Check(editor.BuildUpdate().Rules.ManualTaming, "Manuellen Modus speichern");
        editor.ManualTaming = false;
        commands[0] = commands[0] with { Trigger = "!extern" };
        Check(!editor.HasChanges && editor.Current!.Commands.Single(c => c.Command == GameCommand.Help).Trigger == "!dinohilfe",
            "Laden kopiert die Liste und ordnet Befehle nach ihrer ID zu");
        var feed = editor.Commands.Single(c => c.Command == GameCommand.Feed);
        feed.Trigger.Value = "!heilen";
        feed.AllowOffline = true;
        feed.MinimumRole = ChatRole.Moderator;
        feed.Cooldown.Value = "12";
        var update = editor.BuildUpdate();
        Check(update.Revision == 7 && update.Rules.ChannelId == "999"
            && update.Rules.Commands.Single(c => c.Command == GameCommand.Feed) is
                { Trigger: "!heilen", AllowOffline: true, MinimumRole: ChatRole.Moderator, CooldownSeconds: 12 }, "Alle Änderungen mit geladener Revision übertragen");
        feed.Trigger.Value = "!DINOS";
        Check(!editor.IsValid && !editor.CanSave && editor.HasChanges && editor.ValidationError.Contains("einmal"), "Namenskonflikte ohne Beachtung der Großschreibung erkennen");
        Reject<InvalidOperationException>(() => editor.BuildUpdate());
        foreach (string invalid in new[] { "", "ohne_ausrufezeichen", "!", "!mit leerzeichen", "!" + new string('a', 32) })
        {
            feed.Trigger.Value = invalid;
            Check(feed.Trigger.HasError && !editor.IsValid && !editor.CanSave, "Ungültige Auslöser sperren Speichern");
        }
        feed.Trigger.Value = "!heilen";
        foreach (string invalid in new[] { "", "-1", "3601", "1,5", "2147483648" })
        {
            feed.Cooldown.Value = invalid;
            Check(feed.Cooldown.HasError && !editor.IsValid, "Ungültige Pausen sperren Speichern");
        }
        feed.Cooldown.Value = "0005";
        Check(editor.IsValid, "Gültige Zahlenformatierung akzeptieren");
        feed.MinimumRole = (ChatRole)999;
        Check(!editor.IsValid, "Unbekannte Rolle sperrt Speichern");
        feed.MinimumRole = ChatRole.Viewer;
        editor.ChannelId.Value = "kanalname";
        Check(editor.ChannelId.HasError && !editor.CanSave, "Kanalname ersetzt keine numerische ID");
        editor.ChannelId.Value = "12345";
        editor.ResetDefaults();
        Check(editor.ChannelId.Value == "12345" && editor.Current!.Commands.SequenceEqual(ChatRules.Defaults().Commands)
            && editor.HasChanges && editor.Revision == 7, "Zurücksetzen erhält Kanal und Serverrevision");
        editor.Load(new(8, editor.Current!));
        Check(!editor.HasChanges && !editor.CanSave, "Speichern setzt Änderungsstand zurück");
        Reject<ArgumentException>(() => editor.Load(new(9, new("invalid", ChatRules.Defaults().Commands))));
        Check(editor.Revision == 8 && editor.ChannelId.Value == "12345", "Ungültige Serverdaten ersetzen keine Eingaben");
        editor.ChannelId.Value = "";
        Check(editor.IsValid && editor.CanSave && editor.BuildUpdate().Rules.ChannelId == "", "Leere Kanalbindung darf gespeichert werden");

        var preview = new ChatPreviewEditor();
        Check(!preview.IsValid, "Vorschau benötigt ausdrücklich eine Spieler-ID");
        Reject<InvalidOperationException>(() => preview.BuildRequest(editor.Current!));
        preview.UserId.Value = "888";
        preview.Text.Value = "!heilen 12345678 1";
        preview.Role = ChatRole.Moderator;
        preview.IsLive = false;
        var request = preview.BuildRequest(editor.Current!);
        request.Message.Validate();
        Check(request.Rules.ChannelId == "" && request.Message is { TwitchUserId: "888", IsLive: false, Role: ChatRole.Moderator }
            && request.Message.MessageId != preview.BuildRequest(editor.Current!).Message.MessageId, "Vorschau ohne Kanalbindung mit eigenständiger Nachrichten-ID");
        preview.Text.Value = " ";
        Check(!preview.IsValid, "Leere Vorschau-Nachricht abweisen");
        ApiClient(request).GetAwaiter().GetResult();
        Console.WriteLine("Chat-Administration: Eingabeprüfung, Revisionen, Zurücksetzen und Vorschau-Client erfolgreich.");
    }

    private static async Task ApiClient(ChatPreviewRequest preview)
    {
        var state = new ChatSettingsSnapshot(3, ChatRules.Defaults() with { ChannelId = "999" });
        HttpStatusCode status = HttpStatusCode.OK;
        bool badData = false;
        int reads = 0, writes = 0, previews = 0;
        using var http = new HttpClient(new Stub(async (request, token) =>
        {
            if (status != HttpStatusCode.OK) return new(status) { Content = new StringContent("") };
            if (request.RequestUri!.AbsolutePath == "/chat/connection")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new ChatConnectionStatus(false, badData ? "unknown" : "disabled")) };
            if (request.RequestUri!.AbsolutePath == "/chat/preview")
            {
                Check(request.Method == HttpMethod.Post, "Vorschau verwendet ausschließlich ihren eigenen Endpunkt");
                previews++;
                var body = await request.Content!.ReadFromJsonAsync<ChatPreviewRequest>(token);
                Check(body!.Message == preview.Message && body.Rules.ChannelId == preview.Rules.ChannelId
                    && body.Rules.Commands.SequenceEqual(preview.Rules.Commands), "Ungespeicherte Regeln samt Vorschau-Nachricht senden");
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new ChatPreviewResult("applied", "Nur Vorschau", !badData)) };
            }
            Check(request.RequestUri.AbsolutePath == "/chat/settings", "Einstellungs-Endpunkt verwenden");
            if (request.Method == HttpMethod.Put)
            {
                writes++;
                var input = await request.Content!.ReadFromJsonAsync<ChatSettingsSnapshot>(token);
                Check(input!.Revision == state.Revision, "Speichern überträgt Revision");
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(input with { Revision = input.Revision + (badData ? 2 : 1) }) };
            }
            reads++;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(state) };
        })) { BaseAddress = new Uri("http://127.0.0.1:5178/") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new string('x', 32));
        using var api = new ChatApiClient(http);
        Check((await api.ReadAsync(CancellationToken.None)).Revision == 3, "Serverstand lesen");
        Check((await api.ReadConnectionAsync(CancellationToken.None)) is { Enabled: false, State: "disabled" }, "Transportstatus getrennt vom Serverzugriff lesen");
        Check((await api.PreviewAsync(preview, CancellationToken.None)).WouldChangePlayer && writes == 0, "Vorschau speichert keine Einstellungen");
        Check((await api.SaveAsync(state, CancellationToken.None)).Revision == 4 && reads == 1 && writes == 1 && previews == 1,
            "Erfolgreiches Speichern bestätigt nächste Revision");
        foreach (var error in new[] { HttpStatusCode.Conflict, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden })
        {
            status = error;
            try { await api.SaveAsync(state, CancellationToken.None); throw new Exception("API-Fehler erwartet"); }
            catch (ChatApiException ex) { Check(ex.StatusCode == error, "Fehlerstatus für Konflikt- und Zugriffsschutz erhalten"); }
        }
        status = HttpStatusCode.OK;
        badData = true;
        await RejectAsync<InvalidDataException>(() => api.ReadConnectionAsync(CancellationToken.None));
        await RejectAsync<InvalidDataException>(() => api.SaveAsync(state, CancellationToken.None));
        await RejectAsync<InvalidDataException>(() => api.PreviewAsync(preview, CancellationToken.None));
        http.DefaultRequestHeaders.Authorization = null;
        await RejectAsync<InvalidOperationException>(() => api.ReadAsync(CancellationToken.None));
    }

    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }
    private static void Check(bool success, string name) { if (!success) throw new Exception("Chat-Administration: " + name); }
    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception(typeof(T).Name + " erwartet");
    }
    private static async Task RejectAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception(typeof(T).Name + " erwartet");
    }
}
