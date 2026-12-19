// Streamer.bot 1.0.7: add as Execute C# Code AFTER "Auto Add Watchtime" in the same non-concurrent action.
// Reads the existing persisted "watchtime" counter in seconds; never increments or resets it.
// Persisted globals: dinotame_v2_watch_key; optional dinotame_v2_server_url for another PC. See README.md.
#nullable disable
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json;

public partial class CPHInline
{
    private const string SourceVariable = "watchtime";
    private const string StateVariable = "dinotame_v2_watch_delivery";
    private const string SourceIdVariable = "dinotame_v2_watch_source_id";
    private const string SequenceVariable = "dinotame_v2_watch_sequence";
    private static readonly object DeliveryLock = new object();

    public bool Execute()
    {
        lock (DeliveryLock)
        {
            bool test;
            if (CPH.TryGetArg("isTest", out test) && test) return true;
            bool live;
            if (!CPH.TryGetArg("isLive", out live))
            {
                CPH.LogWarn("[DinoTame v2] Watchtime: isLive fehlt. Nach der vorhandenen Watchtime-Aktion ausführen.");
                return false;
            }
            string key = CPH.GetGlobalVar<string>("dinotame_v2_watch_key", true);
            if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
            {
                CPH.LogWarn("[DinoTame v2] Watchtime: dinotame_v2_watch_key fehlt oder ist zu kurz.");
                return false;
            }
            try
            {
                Uri endpoint = ResolveEndpoint();
                string sourceText = CPH.GetGlobalVar<string>(SourceIdVariable, true);
                Guid sourceId;
                if (string.IsNullOrEmpty(sourceText))
                {
                    sourceId = Guid.NewGuid();
                    CPH.SetGlobalVar(SourceIdVariable, sourceId.ToString("D"), true);
                }
                else if (!Guid.TryParse(sourceText, out sourceId) || sourceId == Guid.Empty)
                    throw new InvalidDataException("Ungültige Quell-ID.");

                using (var client = CreateClient())
                {
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
                    foreach (var user in CPH.GetTwitchUsersVar<long>(SourceVariable, true))
                    {
                        if (user.Value < 0) throw new InvalidDataException("Negativer Watchtime-Wert.");
                        string stored = CPH.GetTwitchUserVarById<string>(user.UserId, StateVariable, true);
                        var state = string.IsNullOrEmpty(stored) ? new DeliveryState { SourceId = sourceId }
                            : JsonConvert.DeserializeObject<DeliveryState>(stored);
                        if (state == null || state.SourceId != sourceId)
                            throw new InvalidDataException("Gespeicherte Quell-ID passt nicht zur Quelle. Persistente Globals prüfen.");
                        // Retry the exact saved body first, even if a newer source value is already available.
                        if (state.Pending != null && !Send(client, endpoint, state, user.UserId)) return false;
                        if (state.Acknowledged && state.LastSeconds == user.Value && state.LastLive == live
                            && state.LastLogin == user.UserLogin && state.LastName == user.UserName) continue;

                        for (int attempt = 0; attempt < 2; attempt++)
                        {
                            long sequence = checked(Math.Max(CPH.GetGlobalVar<long>(SequenceVariable, true), state.LastSequence) + 1);
                            CPH.SetGlobalVar(SequenceVariable, sequence, true);
                            state.Pending = new Delivery
                            {
                                sourceId = sourceId, sequence = sequence, twitchUserId = user.UserId,
                                login = user.UserLogin, displayName = user.UserName, counterSeconds = user.Value, isLive = live
                            };
                            Save(user.UserId, state); // Persist the outbox before the first network attempt.
                            if (!Send(client, endpoint, state, user.UserId)) return false;
                            if (state.Acknowledged) break;
                        }
                        if (!state.Acknowledged) return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                // Never log headers, key, raw server bodies or serialized user state.
                CPH.LogWarn("[DinoTame v2] Watchtime-Übertragung angehalten (" + ex.GetType().Name
                    + "). Ausstehende Lieferungen bleiben gespeichert; Konfiguration und lokalen Server prüfen.");
                return false;
            }
        }
    }

    protected virtual HttpClient CreateClient()
    {
        return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(3)
        };
    }

    private Uri ResolveEndpoint()
    {
        string configured = CPH.GetGlobalVar<string>("dinotame_v2_server_url", true);
        if (string.IsNullOrWhiteSpace(configured)) configured = "http://127.0.0.1:5178/";
        Uri server;
        if (!Uri.TryCreate(configured.Trim(), UriKind.Absolute, out server) || string.IsNullOrEmpty(server.Host)
            || !string.IsNullOrEmpty(server.UserInfo) || !string.IsNullOrEmpty(server.Query) || !string.IsNullOrEmpty(server.Fragment)
            || !(server.Scheme == Uri.UriSchemeHttps || server.Scheme == Uri.UriSchemeHttp && server.IsLoopback))
            throw new InvalidDataException("Serveradresse benötigt HTTPS; lokales HTTP ist nur für Loopback erlaubt.");
        if (!server.AbsoluteUri.EndsWith("/", StringComparison.Ordinal)) server = new Uri(server.AbsoluteUri + "/");
        return new Uri(server, "integrations/streamerbot/watch-time");
    }

    private bool Send(HttpClient client, Uri endpoint, DeliveryState state, string userId)
    {
        var pending = state.Pending;
        if (pending == null || pending.twitchUserId != userId || pending.sourceId != state.SourceId || pending.sequence < 1)
            throw new InvalidDataException("Ungültiger gespeicherter Übertragungsstand.");
        using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
        {
            request.Content = new StringContent(JsonConvert.SerializeObject(pending), Encoding.UTF8, "application/json");
            using (var response = client.SendAsync(request).GetAwaiter().GetResult())
            {
                if (!response.IsSuccessStatusCode)
                {
                    CPH.LogWarn("[DinoTame v2] Watchtime: HTTP " + (int)response.StatusCode
                        + ". Die ausstehende Lieferung wird beim nächsten Aufruf erneut versucht.");
                    return false;
                }
                var ack = JsonConvert.DeserializeObject<Acknowledgement>(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                if (ack == null || ack.acceptedSequence < pending.sequence || Array.IndexOf(new[]
                    { "initialized", "applied", "reset", "offline", "resumed", "duplicate", "stale" }, ack.status) < 0)
                    throw new InvalidDataException("Ungültige Empfangsbestätigung.");
                if (ack.status != "stale" && ack.acceptedSequence != pending.sequence)
                    throw new InvalidDataException("Empfangsbestätigung passt nicht zur Lieferung.");
                long sequence = CPH.GetGlobalVar<long>(SequenceVariable, true);
                if (ack.acceptedSequence > sequence) CPH.SetGlobalVar(SequenceVariable, ack.acceptedSequence, true);
                state.LastSequence = ack.acceptedSequence;
                if (ack.status == "stale")
                {
                    // A restored sender backup may have an old sequence. Catch up and send the current value again.
                    state.Acknowledged = false;
                    state.Pending = null;
                    Save(userId, state);
                    return true;
                }
                state.Acknowledged = true;
                state.LastSeconds = pending.counterSeconds;
                state.LastLive = pending.isLive;
                state.LastLogin = pending.login;
                state.LastName = pending.displayName;
                state.Pending = null;
                Save(userId, state);
                return true;
            }
        }
    }

    private void Save(string userId, DeliveryState state) =>
        CPH.SetTwitchUserVarById(userId, StateVariable, JsonConvert.SerializeObject(state), true);

    private sealed class DeliveryState
    {
        public Guid SourceId { get; set; }
        public bool Acknowledged { get; set; }
        public long LastSeconds { get; set; }
        public long LastSequence { get; set; }
        public bool LastLive { get; set; }
        public string LastLogin { get; set; }
        public string LastName { get; set; }
        public Delivery Pending { get; set; }
    }

    private sealed class Delivery
    {
        public Guid sourceId { get; set; }
        public long sequence { get; set; }
        public string twitchUserId { get; set; }
        public string login { get; set; }
        public string displayName { get; set; }
        public long counterSeconds { get; set; }
        public bool isLive { get; set; }
    }

    private sealed class Acknowledgement
    {
        public string status { get; set; }
        public long acceptedSequence { get; set; }
    }
}
