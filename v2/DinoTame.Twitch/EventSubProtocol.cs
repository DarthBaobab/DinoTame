using System.Globalization;
using System.Text.Json;
using DinoTame.Core;

namespace DinoTame.Twitch;

public sealed record TwitchChatEvent(DateTimeOffset Timestamp, string MessageId, string ChannelId,
    string UserId, string Login, string DisplayName, string Text, ChatRole Role)
{
    public ChatMessage ToMessage(bool isLive) => new(MessageId, ChannelId, UserId, Login, DisplayName, Text, isLive, Role);
}

public static class EventSubProtocol
{
    public static string Kind(JsonElement root) => root.GetProperty("metadata").GetProperty("message_type").GetString()
        ?? throw new InvalidDataException("Twitch-Nachrichtentyp fehlt.");

    public static Uri ValidateEndpoint(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "wss"
            || !string.Equals(uri.Host, "eventsub.wss.twitch.tv", StringComparison.OrdinalIgnoreCase)
            || uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("Ungültiger Twitch-WebSocket-Endpunkt.");
        return uri;
    }

    public static TwitchChatEvent? ReadChat(JsonElement root, string channel, string bot, string subscriptionId)
    {
        var metadata = root.GetProperty("metadata");
        var subscription = root.GetProperty("payload").GetProperty("subscription");
        var condition = subscription.GetProperty("condition");
        if (Kind(root) != "notification" || metadata.GetProperty("subscription_type").GetString() != "channel.chat.message"
            || metadata.GetProperty("subscription_version").GetString() != "1"
            || subscription.GetProperty("id").GetString() != subscriptionId
            || subscription.GetProperty("type").GetString() != "channel.chat.message" || subscription.GetProperty("version").GetString() != "1"
            || subscription.GetProperty("status").GetString() != "enabled"
            || condition.GetProperty("broadcaster_user_id").GetString() != channel || condition.GetProperty("user_id").GetString() != bot
            || subscription.GetProperty("transport").GetProperty("method").GetString() != "websocket")
            throw new InvalidDataException("Twitch-Ereignis gehört nicht zum erwarteten Abonnement.");
        var item = root.GetProperty("payload").GetProperty("event");
        if (item.GetProperty("broadcaster_user_id").GetString() != channel) throw new InvalidDataException("Falscher Twitch-Kanal.");
        // Shared Chat can forward another channel's messages and badges. Never execute those as local commands.
        if (item.TryGetProperty("source_broadcaster_user_id", out var source) && source.ValueKind != JsonValueKind.Null
            && source.GetString() != channel) return null;
        string user = item.GetProperty("chatter_user_id").GetString() ?? "";
        if (user == bot) return null;
        string text = item.GetProperty("message").GetProperty("text").GetString() ?? "";
        if (!text.TrimStart().StartsWith('!')) return null;
        var badges = item.GetProperty("badges").EnumerateArray().Select(b => b.GetProperty("set_id").GetString()).ToHashSet(StringComparer.Ordinal);
        ChatRole role = user == channel ? ChatRole.Broadcaster : badges.Contains("moderator") ? ChatRole.Moderator
            : badges.Contains("subscriber") || badges.Contains("founder") ? ChatRole.Subscriber : ChatRole.Viewer;
        if (!DateTimeOffset.TryParse(metadata.GetProperty("message_timestamp").GetString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var timestamp)) throw new InvalidDataException("Twitch-Zeitstempel fehlt.");
        var result = new TwitchChatEvent(timestamp, item.GetProperty("message_id").GetString() ?? "", channel, user,
            item.GetProperty("chatter_user_login").GetString() ?? "", item.GetProperty("chatter_user_name").GetString() ?? "", text, role);
        result.ToMessage(false).Validate();
        return result;
    }
}
