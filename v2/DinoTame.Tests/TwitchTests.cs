using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using DinoTame.Core;
using DinoTame.Storage;
using DinoTame.Twitch;
using Microsoft.Data.Sqlite;
using DinoTame.Server;
using Microsoft.AspNetCore.DataProtection;

internal static class TwitchTests
{
    public static void Run()
    {
        Protocol();
        OAuth().GetAwaiter().GetResult();
        SavedLogin().GetAwaiter().GetResult();
        Api().GetAwaiter().GetResult();
        Session().GetAwaiter().GetResult();
        DispatchAndWorker().GetAwaiter().GetResult();
        Console.WriteLine("Twitch: simulierte API, Identitäten/Rollen, Kanalwechsel, Wiederverbindung und Antwortverlust erfolgreich.");
    }

    private static async Task OAuth()
    {
        int polls = 0;
        using var http = new HttpClient(new HttpStub(async (request, token) =>
        {
            var uri = request.RequestUri!;
            Check(uri.GetLeftPart(UriPartial.Authority) == "https://id.twitch.tv" && uri.Query == "", "OAuth-Ziel");
            if (uri.AbsolutePath == "/oauth2/validate")
                return Json(new { user_id = "888", client_id = "app", expires_in = 3600,
                    scopes = new[] { "user:read:chat", "user:write:chat" } });
            string form = await request.Content!.ReadAsStringAsync(token);
            Check(form.Contains("client_id=app") && !form.Contains("client_secret"), "Public Client");
            if (uri.AbsolutePath == "/oauth2/device")
                return Json(new { device_code = "device", user_code = "ABC123", interval = 5, expires_in = 300 });
            if (form.Contains("device_code=device"))
            {
                if (++polls == 1) return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    { Content = JsonContent.Create(new { message = "authorization_pending" }) };
                return Json(new { access_token = "first", refresh_token = "a+b&c" });
            }
            if (form.Contains("refresh_token=a%2Bb%26c"))
                return Json(new { access_token = "second", refresh_token = "rotated" });
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }));
        var api = new TwitchOAuth(http);
        var challenge = await api.Start("app", default);
        Check(await api.Poll("app", challenge, default) == null, "Freigabe steht aus");
        var grant = await api.Poll("app", challenge, default);
        var rotated = await api.Refresh(grant!, default);
        Check(rotated == new TwitchGrant("app", "second", "rotated", "888"), "Tokenrotation und Identität");
        await Reject<TwitchAuthorizationException>(() => api.Refresh(rotated, default));
        await Reject<TwitchAuthorizationException>(() => api.Poll("app", challenge with { Deadline = default }, default));
    }

    private static async Task SavedLogin()
    {
        string path = Path.GetTempFileName();
        var protector = new EphemeralDataProtectionProvider().CreateProtector("test");
        int renewals = 0;
        HttpStub Transport() => new(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth2/device")
                return Json(new { device_code = "hidden", user_code = "LOGIN", interval = 1, expires_in = 300 });
            if (request.RequestUri.AbsolutePath == "/oauth2/validate")
                return Json(new { user_id = "888", client_id = "app", expires_in = 3600,
                    scopes = new[] { "user:read:chat", "user:write:chat" } });
            if ((await request.Content!.ReadAsStringAsync(token)).Contains("grant_type=refresh_token")) renewals++;
            return Json(new { access_token = "privateAccess", refresh_token = "privateRefresh" + renewals });
        });
        try
        {
            using (var login = new TwitchLogin(path, protector, Transport(), true))
            {
                var start = await login.Handle(new("start", "app"), default);
                Check(start.Code == "LOGIN" && !JsonSerializer.Serialize(start).Contains("hidden"), "Nur Benutzer-Code sichtbar");
                await Task.Delay(1050);
                var saved = await login.Handle(new("poll", Attempt: start.Attempt), default);
                Check(saved.State == "saved" && !JsonSerializer.Serialize(saved).Contains("private"), "Anmeldung ohne Token-Ausgabe");
                var previous = login.Current!;
                await Task.WhenAll(login.Renew(previous, default), login.Renew(previous, default));
                Check(renewals == 1 && !File.ReadAllText(path).Contains("private"), "Einmalige verschlüsselte Rotation");
            }
            using var restarted = new TwitchLogin(path, protector, Transport(), true);
            await restarted.Load(default);
            Check(restarted.Current?.Refresh == "privateRefresh1", "Neustart lädt neuestes Token");
            await restarted.Handle(new("forget"), default);
            using var signedOut = new TwitchLogin(path, protector, Transport(), true);
            await signedOut.Load(default);
            Check(signedOut.Current == null, "Abmeldung bleibt erhalten");
        }
        finally { File.Delete(path); }
    }

    private static void Protocol()
    {
        Check(Parse(Notification()) is { UserId: "12345", Role: ChatRole.Viewer, MessageId: "chat-1" }, "Chat-ID und Identität aus Ereignis übernehmen");
        Check(Parse(Notification(badge: "subscriber"))!.Role == ChatRole.Subscriber, "Abonnenten-Badge");
        Check(Parse(Notification(badge: "founder"))!.Role == ChatRole.Subscriber, "Founder-Badge");
        Check(Parse(Notification(badge: "moderator"))!.Role == ChatRole.Moderator, "Moderator-Badge");
        Check(Parse(Notification(badge: "broadcaster"))!.Role == ChatRole.Viewer, "Broadcaster-Rolle erfordert passende Benutzer-ID");
        Check(Parse(Notification(user: "999"))!.Role == ChatRole.Broadcaster, "Kanalinhaber über stabile ID erkennen");
        Check(Parse(Notification(badge: "vip"))!.Role == ChatRole.Viewer, "VIP erhält keine Moderatorrechte");
        Check(Parse(Notification(user: "888")) == null, "Eigene Bot-Nachrichten ignorieren");
        Check(Parse(Notification(source: "777")) == null, "Shared Chat aus fremdem Kanal ignorieren");
        var plain = Notification();
        plain["payload"]!["event"]!["message"]!["text"] = "Hallo";
        Check(Parse(plain) == null, "Gewöhnlichen Chat früh aussortieren");
        foreach (Action<JsonObject> corrupt in new Action<JsonObject>[]
        {
            n => n["payload"]!["subscription"]!["condition"]!["broadcaster_user_id"] = "777",
            n => n["payload"]!["subscription"]!["condition"]!["user_id"] = "777",
            n => n["payload"]!["subscription"]!["id"] = "other-subscription",
            n => n["payload"]!["event"]!["broadcaster_user_id"] = "777",
            n => n["metadata"]!["subscription_version"] = "2",
            n => n["metadata"]!["message_timestamp"] = "invalid"
        })
        {
            var invalid = Notification();
            corrupt(invalid);
            awaitRejectSync<InvalidDataException>(() => Parse(invalid));
        }
        foreach (string address in new[] { "ws://eventsub.wss.twitch.tv/ws", "wss://evil.test/ws", "wss://eventsub.wss.twitch.tv.evil.test/ws",
            "wss://user@eventsub.wss.twitch.tv/ws", "wss://eventsub.wss.twitch.tv:8443/ws", "wss://eventsub.wss.twitch.tv/ws#fragment" })
            awaitRejectSync<InvalidDataException>(() => EventSubProtocol.ValidateEndpoint(address));
        Check(EventSubProtocol.ValidateEndpoint("wss://eventsub.wss.twitch.tv/ws?reconnect=opaque").Query == "?reconnect=opaque", "Reconnect-URL unverändert erhalten");
    }

    private static async Task Api()
    {
        string client = "client123", secret = "never-log-this-token";
        string[] scopes = { "user:read:chat", "user:write:chat" };
        string validatedClient = client;
        int expiry = 3600, calls = 0;
        bool live = true, send = true, loseSend = false;
        HttpStatusCode responseCode = HttpStatusCode.OK;
        using var http = new HttpClient(new HttpStub(async (request, token) =>
        {
            calls++;
            Check(request.RequestUri!.Scheme == "https" && !request.RequestUri.AbsoluteUri.Contains(secret), "Token nicht in URL übertragen");
            Check(request.Headers.Authorization?.Parameter == secret, "Token im Authorization-Header");
            if (responseCode != HttpStatusCode.OK)
            {
                var error = new HttpResponseMessage(responseCode) { Content = new StringContent("untrusted body " + secret) };
                error.Headers.Add("Ratelimit-Reset", DateTimeOffset.UtcNow.AddSeconds(40).ToUnixTimeSeconds().ToString());
                return error;
            }
            if (request.RequestUri.Host == "id.twitch.tv")
            {
                Check(request.RequestUri.AbsolutePath == "/oauth2/validate" && request.Headers.Authorization!.Scheme == "OAuth", "Validierungs-Endpunkt");
                return Json(new { client_id = validatedClient, user_id = "888", scopes, expires_in = expiry });
            }
            Check(request.RequestUri.Host == "api.twitch.tv" && request.Headers.GetValues("Client-Id").Single() == client, "Helix-App-Zuordnung");
            if (request.RequestUri.AbsolutePath == "/helix/streams")
            {
                Check(request.RequestUri.Query == "?user_id=999", "Live-Abfrage gehört genau zum Kanal");
                return Json(new { data = live ? new[] { new { user_id = "999", type = "live" } } : Array.Empty<object>() });
            }
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            if (request.RequestUri.AbsolutePath == "/helix/eventsub/subscriptions")
            {
                Check(request.Method == HttpMethod.Post && body.GetProperty("type").GetString() == "channel.chat.message"
                    && body.GetProperty("condition").GetProperty("user_id").GetString() == "888"
                    && body.GetProperty("transport").GetProperty("session_id").GetString() == "session", "Abonnement bindet bestätigte Bot-ID und Sitzung");
                return Json(new { data = new[] { new { id = "sub", status = "enabled", type = "channel.chat.message", version = "1",
                    condition = new { broadcaster_user_id = "999", user_id = "888" }, transport = new { method = "websocket", session_id = "session" } } } });
            }
            Check(request.RequestUri.AbsolutePath == "/helix/chat/messages" && body.GetProperty("sender_id").GetString() == "888"
                && body.GetProperty("reply_parent_message_id").GetString() == "chat-1" && !body.TryGetProperty("for_source_only", out _), "Antwort-API mit User-Token-Format");
            if (loseSend) throw new HttpRequestException("Lost response");
            return Json(new { data = new[] { new { is_sent = send } } });
        }));
        var api = new TwitchApi(http, client, secret);
        Check((await api.ValidateAsync(CancellationToken.None)).UserId == "888", "Bestätigte Twitch-Identität");
        validatedClient = "wrong";
        await Reject<TwitchAuthorizationException>(() => api.ValidateAsync(CancellationToken.None));
        validatedClient = client;
        scopes = new[] { "user:read:chat" };
        await Reject<TwitchAuthorizationException>(() => api.ValidateAsync(CancellationToken.None));
        scopes = new[] { "user:read:chat", "user:write:chat" };
        expiry = 0;
        await Reject<TwitchAuthorizationException>(() => api.ValidateAsync(CancellationToken.None));
        expiry = 3600;
        Check(await api.SubscribeAsync("session", "999", "888", CancellationToken.None) == "sub", "Abonnement prüfen");
        Check(await api.IsLiveAsync("999", CancellationToken.None), "Online-Status");
        live = false;
        Check(!await api.IsLiveAsync("999", CancellationToken.None), "Offline-Status");
        Check(await api.SendAsync("999", "888", "chat-1", "Antwort", CancellationToken.None) == TwitchDelivery.Sent, "Versandbestätigung");
        send = false;
        Check(await api.SendAsync("999", "888", "chat-1", "Antwort", CancellationToken.None) == TwitchDelivery.Dropped, "Twitch-Verwerfen nicht als Versand bestätigen");
        loseSend = true;
        int before = calls;
        await Reject<HttpRequestException>(() => api.SendAsync("999", "888", "chat-1", "Antwort", CancellationToken.None));
        Check(calls == before + 1, "Bei unklarer Zustellung nicht automatisch erneut senden");
        foreach (var code in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden })
        {
            responseCode = code;
            await Reject<TwitchAuthorizationException>(() => api.IsLiveAsync("999", CancellationToken.None));
        }
        responseCode = HttpStatusCode.TooManyRequests;
        try { await api.IsLiveAsync("999", CancellationToken.None); throw new Exception("429 erwartet"); }
        catch (TwitchApiException ex) { Check(ex.StatusCode == 429 && ex.RetryAfter.TotalSeconds is > 30 and < 60 && !ex.ToString().Contains(secret), "Rate-Limit und vertrauliche Fehlerantwort behandeln"); }
    }

    private static async Task Session()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var api = new FakeApi();
        var old = new FakeSocket();
        var replacement = new FakeSocket();
        old.Push(Welcome("old", 30));
        var factory = new FakeFactory(old, replacement);
        var received = new List<string>();
        var firstTwo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var third = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task running = new EventSubSession(api, factory).RunAsync("999", "888", item =>
        {
            received.Add(item.MessageId);
            if (received.Count == 2) firstTwo.TrySetResult();
            if (received.Count == 3) third.TrySetResult();
        }, () => { }, timeout.Token);
        old.Push(Notification(id: "first").ToJsonString());
        old.Push(JsonSerializer.Serialize(new { metadata = new { message_type = "session_reconnect" }, payload = new { session = new { reconnect_url = "wss://eventsub.wss.twitch.tv/ws?reconnect=unchanged" } } }));
        old.Push(Notification(id: "second").ToJsonString());
        await firstTwo.Task.WaitAsync(timeout.Token);
        Check(!old.Disposed && factory.Addresses.Count == 2, "Alten Socket bis zur neuen Begrüßung weiter lesen");
        replacement.Push(Welcome("new", null));
        replacement.Push(Notification(id: "third").ToJsonString());
        await third.Task.WaitAsync(timeout.Token);
        Check(old.Disposed && api.Subscriptions == 1 && factory.Addresses[1].Query == "?reconnect=unchanged"
            && received.SequenceEqual(new[] { "first", "second", "third" }), "Sitzungswechsel ohne erneutes Abonnement oder verlorene Zwischen-Nachricht");
        replacement.Push("{\"metadata\":{\"message_type\":\"revocation\"},\"payload\":{}}");
        await Reject<TwitchAuthorizationException>(() => running);
        Check(replacement.Disposed, "Widerruf schließt die Verbindung");
    }

    private static async Task DispatchAndWorker()
    {
        string folder = Path.Combine(Path.GetTempPath(), "dinotame-twitch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var db = new DinoTameDatabase(Path.Combine(folder, "test.db"));
            var settings = new ChatSettingsStore(db);
            var original = settings.Read();
            settings.Update(original with { Rules = original.Rules with { ChannelId = "999",
                Commands = original.Rules.Commands.Select(c => c with { CooldownSeconds = 0 }).ToArray() } });
            var clock = new TestClock();
            var commands = new ChatCommandStore(db, clock);
            var players = new PlayerStore(db);
            players.TryCreate(new Player("12345", "spieler", "Spieler", Meat: 5));
            var dino = new Dino(Guid.NewGuid(), "Rex", 150, 10);
            players.TryUpdate(players.Read("12345")! with { Dinos = new[] { dino } });
            var api = new FakeApi();
            var dispatcher = new TwitchCommandDispatcher(settings, commands, api, clock);
            Guid owner = Guid.NewGuid();
            var identity = new TwitchIdentity("888", clock.GetUtcNow().AddHours(1));
            var item = new TwitchChatEvent(clock.GetUtcNow(), "feeding", "999", "12345", "spieler", "Spieler", $"!fuettern {dino.Id:D} 1", ChatRole.Viewer);
            Check(await dispatcher.HandleAsync(item with { ChannelId = "777" }, "999", identity, owner, default) == "ignored" && api.LiveReads == 0, "Fremden Kanal nicht verarbeiten");
            Check(await dispatcher.HandleAsync(item with { Timestamp = item.Timestamp.AddSeconds(-16) }, "999", identity, owner, default) == "expired-message", "Veraltete Spielaktionen aus Warteschlange verwerfen");
            api.LiveError = true;
            var before = players.Read("12345")!;
            await Reject<IOException>(() => dispatcher.HandleAsync(item, "999", identity, owner, default));
            Check(players.Read("12345")!.Revision == before.Revision, "Unbekannter Live-Status führt zu keiner Spieländerung");
            api.LiveError = false;
            api.Live = false;
            Check(await dispatcher.HandleAsync(item with { MessageId = "offline" }, "999", identity, owner, default) == "sent"
                && players.Read("12345")!.Revision == before.Revision, "Offline-Fütterung verweigern und Antwort senden");
            api.Live = true;
            api.LoseReply = true;
            await Reject<HttpRequestException>(() => dispatcher.HandleAsync(item, "999", identity, owner, default));
            Check(players.Read("12345")!.Player.Meat == 4 && players.Read("12345")!.Dinos.Single().HpPercent == 15, "Spielaktion bleibt bei Antwortverlust genau einmal gespeichert");
            int sendCount = api.Sends;
            api.LoseReply = false;
            Check(await dispatcher.HandleAsync(item, "999", identity, owner, default) == "duplicate" && api.Sends == sendCount
                && players.Read("12345")!.Player.Meat == 4, "Wiederholte Zustellung weder erneut ausführen noch erneut beantworten");
            await Reject<TwitchAuthorizationException>(() => dispatcher.HandleAsync(item with { MessageId = "expired-token" }, "999",
                identity with { ExpiresAt = clock.GetUtcNow() }, owner, default));
            commands.Release("999", owner);
            Guid competitor = Guid.NewGuid();
            commands.TryAcquire("999", competitor);
            await Reject<ChatLeaseException>(() => dispatcher.HandleAsync(item with { MessageId = "wrong-owner" }, "999", identity, owner, default));
            commands.Release("999", competitor);
            var changed = settings.Read();
            settings.Update(changed with { Rules = changed.Rules with { ChannelId = "777" } });
            await Reject<TwitchChannelChangedException>(() => dispatcher.HandleAsync(item, "999", identity, owner, default));

            // Full worker uses only injected sockets/API for chat and dashboard events.
            var realCommands = new ChatCommandStore(db);
            var workerApi = new FakeApi();
            var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            workerApi.OnSend = () => sent.TrySetResult();
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var source = new FakeEvents(item with { ChannelId = "777", MessageId = "worker", Timestamp = DateTimeOffset.UtcNow, Text = "!fleisch" });
            var states = new List<string>();
            var control = new EventControl();
            var worker = new TwitchWorker(settings, realCommands, workerApi, source, states.Add, _ => { }, control);
            Task running = worker.RunAsync(stop.Token);
            await sent.Task.WaitAsync(stop.Token);
            Check(states.Contains("connected") && workerApi.Validations == 1
                && !realCommands.TryAcquire("777", competitor), "Worker benötigt bestätigte Anmeldung und exklusive Lease");
            var manual = new EventRequest("777", "spawn", realCommands.Dashboard().EncounterKey, "Rex", 10);
            workerApi.Live = false;
            Check(!(await control.SubmitAsync(manual,stop.Token)).Applied && workerApi.Sends == 1, "Dashboard prüft Livestatus");
            workerApi.Live = true;
            Check((await control.SubmitAsync(manual,stop.Token)).Applied && workerApi.Sends == 2 &&
                realCommands.Dashboard().Encounter?.Title.Contains("Rex") == true, "Dashboard kündigt Start genau einmal an");
            stop.Cancel();
            try { await running; } catch (OperationCanceledException) { }
            Check(realCommands.TryAcquire("777", competitor), "Beenden gibt die eigene Lease frei");
            realCommands.Release("777", competitor);
            workerApi.AuthError = true;
            await new TwitchWorker(settings, realCommands, workerApi, source, states.Add, _ => { }).RunAsync(default);
            Check(states.Last() == "login-required" && realCommands.TryAcquire("777", competitor), "Widerruf stoppt Worker und gibt Lease frei");
            realCommands.Release("777", competitor);
            var unbound = settings.Read();
            settings.Update(unbound with { Rules = unbound.Rules with { ChannelId = "" } });
            int validations = workerApi.Validations;
            using var noChannelStop = new CancellationTokenSource(30);
            try { await new TwitchWorker(settings, realCommands, workerApi, source, states.Add, _ => { }).RunAsync(noChannelStop.Token); }
            catch (OperationCanceledException) { }
            Check(workerApi.Validations == validations && states.Last() == "waiting-for-channel", "Ohne Kanal keine Twitch-Anfrage");
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
    }

    private static JsonObject Notification(string user = "12345", string? badge = null, string? source = null, string id = "chat-1") =>
        JsonSerializer.SerializeToNode(new
        {
            metadata = new { message_type = "notification", message_timestamp = "2026-12-19T12:00:00.123456789Z", subscription_type = "channel.chat.message", subscription_version = "1" },
            payload = new
            {
                subscription = new { id = "sub", type = "channel.chat.message", version = "1", status = "enabled",
                    condition = new { broadcaster_user_id = "999", user_id = "888" }, transport = new { method = "websocket" } },
                @event = new { broadcaster_user_id = "999", chatter_user_id = user, chatter_user_login = "spieler", chatter_user_name = "Spieler",
                    message_id = id, message = new { text = "!fleisch" }, source_broadcaster_user_id = source,
                    badges = badge == null ? Array.Empty<object>() : new[] { new { set_id = badge, id = "1", info = "" } } }
            }
        })!.AsObject();
    private static TwitchChatEvent? Parse(JsonObject input) { using var data = JsonDocument.Parse(input.ToJsonString()); return EventSubProtocol.ReadChat(data.RootElement, "999", "888", "sub"); }
    private static string Welcome(string id, int? keepalive) => JsonSerializer.Serialize(new { metadata = new { message_type = "session_welcome" }, payload = new { session = new { id, status = "connected", keepalive_timeout_seconds = keepalive } } });
    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    private static void Check(bool success, string name) { if (!success) throw new Exception("Twitch: " + name); }
    private static void awaitRejectSync<T>(Action action) where T : Exception { try { action(); } catch (T) { return; } throw new Exception(typeof(T).Name + " erwartet"); }
    private static async Task Reject<T>(Func<Task> action) where T : Exception { try { await action(); } catch (T) { return; } throw new Exception(typeof(T).Name + " erwartet"); }

    private sealed class HttpStub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token); }
    private sealed class TestClock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero); }
    private sealed class FakeApi : ITwitchApi
    {
        public int Subscriptions, LiveReads, Sends, Validations;
        public bool Live = true, LiveError, LoseReply, AuthError;
        public Action? OnSend;
        public Task<TwitchIdentity> ValidateAsync(CancellationToken token)
        { Validations++; if (AuthError) throw new TwitchAuthorizationException(); return Task.FromResult(new TwitchIdentity("888", DateTimeOffset.UtcNow.AddHours(1))); }
        public Task<string> SubscribeAsync(string sessionId, string channelId, string userId, CancellationToken token)
        { Subscriptions++; return Task.FromResult("sub"); }
        public Task<bool> IsLiveAsync(string channelId, CancellationToken token)
        { LiveReads++; if (LiveError) throw new IOException("Unavailable"); return Task.FromResult(Live); }
        public Task<TwitchDelivery> SendAsync(string channelId, string senderId, string parentMessageId, string text, CancellationToken token)
        { Sends++; if (LoseReply) throw new HttpRequestException("Lost response"); OnSend?.Invoke(); return Task.FromResult(TwitchDelivery.Sent); }
    }
    private sealed class FakeEvents(TwitchChatEvent item) : ITwitchEvents
    {
        public async Task RunAsync(string channel, string bot, Action<TwitchChatEvent> receive, Action connected, CancellationToken token)
        { connected(); receive(item); await Task.Delay(Timeout.Infinite, token); }
    }
    private sealed class FakeSocket : IEventSubSocket
    {
        private readonly Channel<string> frames = Channel.CreateUnbounded<string>();
        private readonly CancellationTokenSource disposed = new();
        public bool Disposed { get; private set; }
        public void Push(string frame) => frames.Writer.TryWrite(frame);
        public async Task<JsonDocument> ReadAsync(TimeSpan timeout, CancellationToken token)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token, disposed.Token);
            deadline.CancelAfter(timeout);
            return JsonDocument.Parse(await frames.Reader.ReadAsync(deadline.Token));
        }
        public void Dispose() { Disposed = true; disposed.Cancel(); }
    }
    private sealed class FakeFactory(params FakeSocket[] sockets) : IEventSubSocketFactory
    {
        public List<Uri> Addresses { get; } = new();
        public Task<IEventSubSocket> OpenAsync(Uri uri, CancellationToken token)
        { Addresses.Add(uri); return Task.FromResult<IEventSubSocket>(sockets[Addresses.Count - 1]); }
    }
}
