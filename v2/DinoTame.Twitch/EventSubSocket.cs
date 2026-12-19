using System.Net.WebSockets;
using System.Text.Json;

namespace DinoTame.Twitch;

public interface IEventSubSocket : IDisposable
{
    Task<JsonDocument> ReadAsync(TimeSpan timeout, CancellationToken token);
}
public interface IEventSubSocketFactory
{
    Task<IEventSubSocket> OpenAsync(Uri uri, CancellationToken token);
}

public sealed class EventSubSocketFactory : IEventSubSocketFactory
{
    public async Task<IEventSubSocket> OpenAsync(Uri uri, CancellationToken token)
    {
        EventSubProtocol.ValidateEndpoint(uri.AbsoluteUri);
        var socket = new ClientWebSocket();
        try
        {
            await socket.ConnectAsync(uri, token);
            return new EventSubSocket(socket);
        }
        catch { socket.Dispose(); throw; }
    }
}

public sealed class EventSubSocket(ClientWebSocket socket) : IEventSubSocket
{
    public async Task<JsonDocument> ReadAsync(TimeSpan timeout, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        using var data = new MemoryStream();
        byte[] buffer = new byte[8192];
        while (true)
        {
            var chunk = await socket.ReceiveAsync(buffer.AsMemory(), deadline.Token);
            if (chunk.MessageType != WebSocketMessageType.Text) throw new IOException("Twitch-WebSocket geschlossen oder ungültiger Nachrichtentyp.");
            if (data.Length + chunk.Count > 262_144) throw new InvalidDataException("Twitch-Nachricht zu groß.");
            data.Write(buffer, 0, chunk.Count);
            if (chunk.EndOfMessage) return JsonDocument.Parse(data.ToArray());
        }
    }
    public void Dispose() => socket.Dispose();
}
