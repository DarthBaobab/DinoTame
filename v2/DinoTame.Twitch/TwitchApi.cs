using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DinoTame.Core;

namespace DinoTame.Twitch;

public sealed class TwitchAuthorizationException() : Exception("Twitch-Anmeldung oder Berechtigungen prüfen.");
public sealed class TwitchApiException(int statusCode, TimeSpan? retryAfter = null) : Exception("Twitch-Anfrage fehlgeschlagen.")
{
    public int StatusCode { get; } = statusCode;
    public TimeSpan RetryAfter { get; } = retryAfter ?? TimeSpan.FromSeconds(5);
}
public sealed record TwitchIdentity(string UserId, DateTimeOffset ExpiresAt);
public enum TwitchDelivery { Sent, Dropped }

public interface ITwitchApi
{
    Task<TwitchIdentity> ValidateAsync(CancellationToken token);
    Task<string> SubscribeAsync(string sessionId, string channelId, string userId, CancellationToken token);
    Task<bool> IsLiveAsync(string channelId, CancellationToken token);
    Task<TwitchDelivery> SendAsync(string channelId, string senderId, string parentMessageId, string text, CancellationToken token);
}

/// <summary>Fixed HTTPS endpoints; production clients disable redirects. Tokens are never placed in URLs or exceptions.</summary>
public sealed class TwitchApi(HttpClient http, string clientId, string accessToken, TimeProvider? clock = null) : ITwitchApi
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim sending = new(1, 1);
    private long? lastAttempt;
    public async Task<TwitchIdentity> ValidateAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate");
        request.Headers.Authorization = new AuthenticationHeaderValue("OAuth", accessToken);
        using var data = await Exchange(request, token);
        var root = data.RootElement;
        if (!root.TryGetProperty("user_id", out var userValue) || userValue.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("client_id", out var appValue) || appValue.ValueKind != JsonValueKind.String
            || appValue.GetString() != clientId || !root.TryGetProperty("scopes", out var scopeValues) || scopeValues.ValueKind != JsonValueKind.Array
            || !root.TryGetProperty("expires_in", out var expiryValue) || !expiryValue.TryGetInt32(out int expiry))
            throw new TwitchAuthorizationException();
        string user = userValue.GetString() ?? "";
        try { Player.ValidateId(user); } catch (ArgumentException) { throw new TwitchAuthorizationException(); }
        var scopes = scopeValues.EnumerateArray().Select(s => s.GetString()).ToHashSet(StringComparer.Ordinal);
        if (!scopes.Contains("user:read:chat") || !scopes.Contains("user:write:chat") || expiry <= 0)
            throw new TwitchAuthorizationException();
        return new(user, time.GetUtcNow().AddSeconds(expiry));
    }

    public async Task<string> SubscribeAsync(string sessionId, string channelId, string userId, CancellationToken token)
    {
        Player.ValidateId(channelId);
        Player.ValidateId(userId);
        if (string.IsNullOrWhiteSpace(sessionId)) throw new ArgumentException("Sitzungs-ID fehlt.");
        using var request = Request(HttpMethod.Post, "eventsub/subscriptions", new
        {
            type = "channel.chat.message", version = "1",
            condition = new { broadcaster_user_id = channelId, user_id = userId },
            transport = new { method = "websocket", session_id = sessionId }
        });
        using var document = await Exchange(request, token);
        var item = document.RootElement.GetProperty("data").EnumerateArray().Single();
        var condition = item.GetProperty("condition");
        if (item.GetProperty("type").GetString() != "channel.chat.message" || item.GetProperty("version").GetString() != "1"
            || item.GetProperty("status").GetString() != "enabled"
            || condition.GetProperty("broadcaster_user_id").GetString() != channelId || condition.GetProperty("user_id").GetString() != userId
            || item.GetProperty("transport").GetProperty("method").GetString() != "websocket"
            || item.GetProperty("transport").GetProperty("session_id").GetString() != sessionId)
            throw new InvalidDataException("Unerwartetes Twitch-Abonnement.");
        return item.GetProperty("id").GetString() is { Length: > 0 } id ? id : throw new InvalidDataException("Abonnement-ID fehlt.");
    }

    public async Task<bool> IsLiveAsync(string channelId, CancellationToken token)
    {
        Player.ValidateId(channelId);
        using var request = Request(HttpMethod.Get, "streams?user_id=" + channelId);
        using var document = await Exchange(request, token);
        var streams = document.RootElement.GetProperty("data").EnumerateArray().ToArray();
        if (streams.Length == 0) return false;
        if (streams.Length != 1 || streams[0].GetProperty("user_id").GetString() != channelId
            || streams[0].GetProperty("type").GetString() != "live") throw new InvalidDataException("Unerwarteter Twitch-Livestatus.");
        return true;
    }

    public async Task<TwitchDelivery> SendAsync(string channelId, string senderId, string parentMessageId, string text, CancellationToken token)
    {
        Player.ValidateId(channelId);
        Player.ValidateId(senderId);
        if (string.IsNullOrWhiteSpace(text) || text.Length > 500)
            throw new ArgumentException("Ungültige Chatantwort.");
        await sending.WaitAsync(token);
        try
        {
            // Survives WebSocket reconnects and channel changes for this worker/account.
            if (lastAttempt is long previous)
            {
                TimeSpan wait = TimeSpan.FromMilliseconds(1700) - time.GetElapsedTime(previous);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, time, token);
            }
            lastAttempt = time.GetTimestamp();
            var body = new Dictionary<string,string> { ["broadcaster_id"] = channelId, ["sender_id"] = senderId, ["message"] = text };
            if (!string.IsNullOrEmpty(parentMessageId)) body["reply_parent_message_id"] = parentMessageId;
            using var request = Request(HttpMethod.Post, "chat/messages", body);
            // No automatic resend: a timeout can also mean Twitch accepted the message but the response was lost.
            using var document = await Exchange(request, token);
            return document.RootElement.GetProperty("data").EnumerateArray().Single().GetProperty("is_sent").GetBoolean()
                ? TwitchDelivery.Sent : TwitchDelivery.Dropped;
        }
        finally { sending.Release(); }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, "https://api.twitch.tv/helix/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("Client-Id", clientId);
        if (body != null) request.Content = JsonContent.Create(body);
        return request;
    }

    private async Task<JsonDocument> Exchange(HttpRequestMessage request, CancellationToken token)
    {
        using var response = await http.SendAsync(request, token);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new TwitchAuthorizationException();
        if (!response.IsSuccessStatusCode)
        {
            double wait = 5;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                wait = 30;
                if (response.Headers.TryGetValues("Ratelimit-Reset", out var reset)
                    && long.TryParse(reset.FirstOrDefault(), out long until))
                    wait = Math.Clamp(until - time.GetUtcNow().ToUnixTimeSeconds() + 1, 1, 3600);
            }
            throw new TwitchApiException((int)response.StatusCode, TimeSpan.FromSeconds(wait));
        }
        // Never include response bodies in logs or exceptions.
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
    }
}
