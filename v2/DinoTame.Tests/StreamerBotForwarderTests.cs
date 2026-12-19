using System.Net;
using System.Text;
using System.Text.Json;
using DinoTame.Core;
using DinoTame.Storage;
using Microsoft.Data.Sqlite;

internal static class StreamerBotForwarderTests
{
    public static void Run()
    {
        string folder = Path.Combine(Path.GetTempPath(), "dinotame-forwarder-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var database = new DinoTameDatabase(Path.Combine(folder, "watch.db"));
            var store = new WatchTimeStore(database);
            var players = new PlayerStore(database);
            players.TryCreate(new Player("12345", "spieler", "Spieler", 10, 20));
            var dino = new Dino(Guid.NewGuid(), "Rex", 150, 50);
            players.TryUpdate(players.Read("12345")! with { Dinos = new[] { dino } });
            var bot = new FakeStreamerBot();
            bot.Globals["dinotame_v2_watch_key"] = new string('x', 32);
            var bodies = new List<string>();
            bool loseResponse = true;
            bool failBeforeCommit = false;
            bool unauthorized = false;
            string expectedEndpoint = "http://127.0.0.1:5178/integrations/streamerbot/watch-time";
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            Func<HttpClient> factory = () => new HttpClient(new Handler(async request =>
            {
                Check(request.RequestUri!.AbsoluteUri == expectedEndpoint, "Konfigurierte Zieladresse mit erhaltenem Basispfad");
                Check(request.Headers.Authorization?.Parameter == new string('x', 32), "Separater Importschlüssel");
                string json = await request.Content!.ReadAsStringAsync();
                bodies.Add(json);
                if (unauthorized) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                if (failBeforeCommit) { failBeforeCommit = false; throw new HttpRequestException("Simulierter Verbindungsabbruch"); }
                var input = JsonSerializer.Deserialize<WatchTimeImport>(json, options)!;
                var result = store.Import(input);
                if (loseResponse) { loseResponse = false; throw new HttpRequestException("Antwort nach Commit verloren"); }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(result, options), Encoding.UTF8, "application/json")
                };
            }));
            var sender = new Forwarder(bot, factory);
            Check(!sender.Execute(), "Verlorene erste Antwort wird als ausstehend behalten");
            string firstBody = bodies.Single();
            string firstState = bot.UserVariables["12345:dinotame_v2_watch_delivery"];
            Check(bot.UserVariables["12345:dinotame_v2_watch_delivery"].Contains("\"Pending\":{"), "Lieferung vor dem Senden dauerhaft gespeichert");
            Check(players.Read("12345")!.Dinos.Single() == dino, "Initialwert heilt nicht rückwirkend");

            bot.Seconds += 60;
            sender = new Forwarder(bot, factory); // New script instance, same persisted globals.
            Check(sender.Execute(), "Neustart setzt ausstehende Lieferung fort");
            Check(bodies[1] == firstBody && bodies.Count == 3, "Exakte Wiederholung vor der Übernahme eines neueren Zählerstands");
            Check(players.Read("12345")!.Dinos.Single() == dino.Watch(1, new Rules()), "Verlorene Antwort erzeugt keine doppelte Heilung");
            int count = bodies.Count;
            Check(sender.Execute() && bodies.Count == count, "Unveränderter Quellstand wird nicht erneut versendet");
            Check(bot.ReadVariables.All(v => v == "watchtime:True"), "Nur vorhandene persistierte Watchtime wird gelesen");
            Check(bot.Seconds == 360060, "Adapter verändert den Quellzähler nicht");

            bot.Seconds += 30;
            Check(sender.Execute(), "Halbe Minute wird übertragen");
            bot.Seconds += 30;
            failBeforeCommit = true;
            Check(!sender.Execute(), "Verbindungsfehler erhält Lieferung");
            string pendingBody = bodies.Last();
            Check(sender.Execute() && bodies.Last() == pendingBody, "Fehlgeschlagene Lieferung mit gleicher Nummer wiederholen");
            Check(players.Read("12345")!.Dinos.Single() == dino.Watch(1, new Rules()).Watch(1, new Rules()), "Zwei halbe Minuten ergeben genau eine weitere Minute");
            bot.Seconds += 60;
            unauthorized = true;
            Check(!sender.Execute(), "HTTP-Fehler verwirft keine Lieferung");
            unauthorized = false;
            Check(sender.Execute(), "Lieferung nach HTTP-Fehler erneut zustellen");

            count = bodies.Count;
            var beforeRestore = players.Read("12345")!.Dinos.Single();
            bot.Globals["dinotame_v2_watch_sequence"] = 0L;
            bot.UserVariables["12345:dinotame_v2_watch_delivery"] = firstState;
            bot.Seconds += 60;
            Check(sender.Execute() && bodies.Count == count + 2, "Alte Sendernummer wird aufgeholt und der aktuelle Stand sofort erneut gesendet");
            Check(players.Read("12345")!.Dinos.Single() == beforeRestore.Watch(1, new Rules()), "Wiederhergestellte Sendernummer verliert keine aktuelle Live-Minute");

            bot.Globals["dinotame_v2_server_url"] = "https://dinotame.example.test/api";
            expectedEndpoint = "https://dinotame.example.test/api/integrations/streamerbot/watch-time";
            bot.Seconds += 60;
            Check(sender.Execute(), "HTTPS-Adresse für einen getrennten Server-PC wird unterstützt");
            count = bodies.Count;
            foreach (string invalidAddress in new[] { "http://192.0.2.10:5178", "ftp://dinotame.example.test",
                "https://user:password@dinotame.example.test", "https://dinotame.example.test/api?key=value" })
            {
                bot.Globals["dinotame_v2_server_url"] = invalidAddress;
                bot.Seconds += 1;
                Check(!sender.Execute() && bodies.Count == count, "Ungültige Adresse sendet weder Schlüssel noch Nutzdaten");
            }
            bot.Globals["dinotame_v2_server_url"] = "https://dinotame.example.test/api/";
            bot.IsTest = true;
            bot.Seconds += 60;
            Check(sender.Execute() && bodies.Count == count, "Testereignisse liefern keine Zeit");
            bot.IsTest = false;
            bot.HasLiveArgument = false;
            Check(!sender.Execute() && bodies.Count == count, "Ohne Live-Information keine Übertragung");
            Check(bot.Logs.All(line => !line.Contains(new string('x', 32))), "Schlüssel werden nicht protokolliert");
            Check(players.Read("12345")!.Player is { EggPaste: 10, Meat: 20 }, "Keine Änderung an Belohnungsressourcen");
            var unconfigured = new FakeStreamerBot();
            Check(!new Forwarder(unconfigured, factory).Execute() && unconfigured.Globals.Count == 0, "Ohne Schlüssel werden keine Quellzustände angelegt");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
        Console.WriteLine("Streamer.bot-Skript: persistente Lieferung, Wiederholung nach Antwortverlust und unveränderter Quellzähler erfolgreich.");
    }

    private sealed class Forwarder : CPHInline
    {
        private readonly Func<HttpClient> factory;
        public Forwarder(FakeStreamerBot bot, Func<HttpClient> factory) { CPH = bot; this.factory = factory; }
        protected override HttpClient CreateClient() => factory();
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request);
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception("Streamer.bot-Skript: " + name);
    }
}

// Test-only injection matching the documented Streamer.bot CPH methods used by the unmodified script.
public partial class CPHInline
{
    public FakeStreamerBot CPH { get; set; } = null!;
}

public sealed class FakeStreamerBot
{
    public Dictionary<string, object> Globals { get; } = new();
    public Dictionary<string, string> UserVariables { get; } = new();
    public List<string> Logs { get; } = new();
    public List<string> ReadVariables { get; } = new();
    public long Seconds { get; set; } = 360000;
    public bool IsTest { get; set; }
    public bool IsLive { get; set; } = true;
    public bool HasLiveArgument { get; set; } = true;
    public bool TryGetArg<T>(string name, out T value)
    {
        bool available = name == "isTest" || name == "isLive" && HasLiveArgument;
        value = available ? (T)(object)(name == "isTest" ? IsTest : IsLive) : default!;
        return available;
    }
    public T GetGlobalVar<T>(string name, bool persisted) => Globals.TryGetValue(name, out var value) ? (T)value : default!;
    public void SetGlobalVar(string name, object value, bool persisted) => Globals[name] = value;
    public List<UserVariable<T>> GetTwitchUsersVar<T>(string name, bool persisted)
    {
        ReadVariables.Add(name + ":" + persisted);
        return new List<UserVariable<T>> { new("12345", "spieler", "Spieler", (T)(object)Seconds) };
    }
    public T GetTwitchUserVarById<T>(string id, string name, bool persisted) =>
        UserVariables.TryGetValue(id + ":" + name, out string? value) ? (T)(object)value : default!;
    public void SetTwitchUserVarById(string id, string name, object value, bool persisted) =>
        UserVariables[id + ":" + name] = (string)value;
    public void LogWarn(string message) => Logs.Add(message);
    public sealed record UserVariable<T>(string UserId, string UserLogin, string UserName, T Value);
}
