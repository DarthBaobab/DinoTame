using DinoTame.Core;
using DinoTame.Storage;

namespace DinoTame.Twitch;

// Only the active channel worker may change a round and announce it.
public sealed class EventControl
{
    private sealed record Pending(EventRequest Request, CancellationToken Token, TaskCompletionSource<EventReply> Reply);
    private Pending? pending;

    public async Task<EventReply> SubmitAsync(EventRequest request, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        var item = new Pending(request, limit.Token, new(TaskCreationOptions.RunContinuationsAsynchronously));
        if (Interlocked.CompareExchange(ref pending, item, null) != null)
            return new(false, "Eine andere Aktion läuft bereits.");
        try { return await item.Reply.Task.WaitAsync(limit.Token); }
        catch (OperationCanceledException) { return new(false, "Antwort ausstehend. Vor einem erneuten Versuch den Stand prüfen."); }
        finally { Interlocked.CompareExchange(ref pending, null, item); }
    }

    internal async Task ProcessAsync(string channel, Guid owner, TwitchIdentity identity, ITwitchApi api,
        ChatCommandStore commands, ChatSettingsStore settings, CancellationToken token)
    {
        var item = Volatile.Read(ref pending);
        if (item == null || item.Token.IsCancellationRequested || item.Reply.Task.IsCompleted) return;
        EventReply result = new(false, "Keine Bestätigung erhalten. Bitte den Stand prüfen.");
        try
        {
            if (item.Request.Channel != channel) { result = new(false, "Kanal gewechselt."); return; }
            bool live = item.Request.Action is not ("resolve" or "finish") && await api.IsLiveAsync(channel, token);
            token.ThrowIfCancellationRequested();
            if (item.Token.IsCancellationRequested) return;
            result = commands.Control(item.Request, owner, live);
            if (!result.Applied) return;
            var applied = result;
            result = new(true, applied.Message + " · Chatversand nicht bestätigt.");
            if (settings.Read().Rules.ChannelId == channel &&
                await api.SendAsync(channel, identity.UserId, "", applied.Message, token) == TwitchDelivery.Sent)
                result = applied;
        }
        finally { item.Reply.TrySetResult(result); }
    }
}
