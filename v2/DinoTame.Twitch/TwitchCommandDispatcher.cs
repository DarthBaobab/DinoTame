using DinoTame.Core;
using DinoTame.Storage;

namespace DinoTame.Twitch;

public sealed class TwitchChannelChangedException() : Exception("Twitch-Kanalbindung geändert.");

/// <summary>Receives only messages verified by EventSubProtocol; never accepts chat-authored identity or role overrides.</summary>
public sealed class TwitchCommandDispatcher(ChatSettingsStore settings, ChatCommandStore commands, ITwitchApi api,
    TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    public async Task<string> HandleAsync(TwitchChatEvent item, string channel, TwitchIdentity identity, Guid owner, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (settings.Read().Rules.ChannelId != channel) throw new TwitchChannelChangedException();
        if (item.ChannelId != channel || item.UserId == identity.UserId) return "ignored";
        DateTimeOffset now = time.GetUtcNow();
        if (item.Timestamp < now.AddSeconds(-15) || item.Timestamp > now.AddSeconds(5)) return "expired-message";
        if (identity.ExpiresAt <= now) throw new TwitchAuthorizationException();
        if (!commands.TryAcquire(channel, owner)) throw new ChatLeaseException();
        bool live = await api.IsLiveAsync(channel, token);
        // Live state is not inferred from a missing response, a local timer or the chat text.
        token.ThrowIfCancellationRequested();
        if (identity.ExpiresAt <= time.GetUtcNow()) throw new TwitchAuthorizationException();
        if (item.Timestamp < time.GetUtcNow().AddSeconds(-15)) return "expired-message";
        var result = commands.Process(item.ToMessage(live), owner);
        if (result.Reply == null) return result.Status;
        token.ThrowIfCancellationRequested();
        if (settings.Read().Rules.ChannelId != channel) throw new TwitchChannelChangedException();
        if (!commands.TryAcquire(channel, owner)) throw new ChatLeaseException();
        // The game transaction is committed. A failed/uncertain delivery must never repeat the game action.
        return await api.SendAsync(channel, identity.UserId, item.MessageId, result.Reply, token) == TwitchDelivery.Sent
            ? "sent" : "reply-dropped";
    }
}
