using System.Text.Json;

namespace DinoTame.Twitch;

public interface ITwitchEvents
{
    Task RunAsync(string channel, string bot, Action<TwitchChatEvent> receive, Action connected, CancellationToken token);
}

public sealed class EventSubSession(ITwitchApi api, IEventSubSocketFactory factory) : ITwitchEvents
{
    public async Task RunAsync(string channel, string bot, Action<TwitchChatEvent> receive, Action connected, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        Connection? current = null;
        Task<Connection>? moving = null;
        Task<JsonDocument>? pending = null;
        string subscriptionId = "";
        try
        {
            current = await Open("wss://eventsub.wss.twitch.tv/ws?keepalive_timeout_seconds=30", 30, lifetime.Token);
            using (var subscribeDeadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                subscribeDeadline.CancelAfter(TimeSpan.FromSeconds(8));
                subscriptionId = await api.SubscribeAsync(current.Id, channel, bot, subscribeDeadline.Token);
            }
            connected();
            pending = current.Socket.ReadAsync(current.Timeout, lifetime.Token);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (moving != null && (moving.IsCompleted || await Task.WhenAny(pending, moving) == moving))
                {
                    var replacement = await moving;
                    moving = null;
                    current.Socket.Dispose();
                    current = replacement;
                    // Finish any final frame already read from the previous socket before switching.
                    try { using var final = await pending; Notify(final.RootElement); }
                    catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or System.Net.WebSockets.WebSocketException) { }
                    pending = current.Socket.ReadAsync(current.Timeout, lifetime.Token);
                    continue;
                }
                using var document = await pending;
                var root = document.RootElement;
                switch (EventSubProtocol.Kind(root))
                {
                    case "session_keepalive": break;
                    case "notification": Notify(root); break;
                    case "revocation": throw new TwitchAuthorizationException();
                    case "session_reconnect":
                        if (moving != null) throw new InvalidDataException("Überlappende Twitch-Verbindungswechsel.");
                        string address = root.GetProperty("payload").GetProperty("session").GetProperty("reconnect_url").GetString()
                            ?? throw new InvalidDataException("Twitch-Verbindungsadresse fehlt.");
                        moving = Open(address, current.Keepalive, lifetime.Token);
                        break;
                    default: throw new InvalidDataException("Unerwartete Twitch-Sitzungsnachricht.");
                }
                pending = current.Socket.ReadAsync(current.Timeout, lifetime.Token);
            }
        }
        finally
        {
            lifetime.Cancel();
            current?.Socket.Dispose();
            if (pending != null)
            {
                try { (await pending).Dispose(); } catch { /* Observe pending receive while shutting down. */ }
            }
            if (moving != null)
            {
                try { (await moving).Socket.Dispose(); } catch { /* Open disposes failed sockets itself. */ }
            }
        }

        void Notify(JsonElement root)
        {
            if (EventSubProtocol.Kind(root) == "revocation") throw new TwitchAuthorizationException();
            if (EventSubProtocol.Kind(root) != "notification") return;
            var message = EventSubProtocol.ReadChat(root, channel, bot, subscriptionId);
            if (message != null) receive(message);
        }
    }

    private async Task<Connection> Open(string address, int previousKeepalive, CancellationToken token)
    {
        var uri = EventSubProtocol.ValidateEndpoint(address);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var socket = await factory.OpenAsync(uri, timeout.Token);
        try
        {
            using var welcome = await socket.ReadAsync(TimeSpan.FromSeconds(10), timeout.Token);
            if (EventSubProtocol.Kind(welcome.RootElement) != "session_welcome") throw new InvalidDataException("Twitch-Begrüßung fehlt.");
            var session = welcome.RootElement.GetProperty("payload").GetProperty("session");
            string id = session.GetProperty("id").GetString() ?? "";
            if (id.Length == 0 || session.GetProperty("status").GetString() != "connected") throw new InvalidDataException("Ungültige Twitch-Sitzung.");
            int keepalive = session.GetProperty("keepalive_timeout_seconds").ValueKind == JsonValueKind.Null
                ? previousKeepalive : session.GetProperty("keepalive_timeout_seconds").GetInt32();
            if (keepalive is < 10 or > 600) throw new InvalidDataException("Ungültiger Twitch-Keepalive.");
            return new(socket, id, keepalive);
        }
        catch { socket.Dispose(); throw; }
    }

    private sealed record Connection(IEventSubSocket Socket, string Id, int Keepalive)
    {
        public TimeSpan Timeout => TimeSpan.FromSeconds(Keepalive + 2);
    }
}
