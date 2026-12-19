using System.Threading.Channels;
using DinoTame.Storage;

namespace DinoTame.Twitch;

public sealed class TwitchWorker(ChatSettingsStore settings, ChatCommandStore commands, ITwitchApi api,
    ITwitchEvents events, Action<string> status, Action<string> report, EventControl? control = null)
{
    private readonly Guid owner = Guid.NewGuid();

    public async Task RunAsync(CancellationToken stopping)
    {
        int failures = 0;
        while (!stopping.IsCancellationRequested)
        {
            string channel = settings.Read().Rules.ChannelId;
            if (channel.Length == 0)
            {
                status("waiting-for-channel");
                await Task.Delay(TimeSpan.FromSeconds(2), stopping);
                continue;
            }
            if (!commands.TryAcquire(channel, owner))
            {
                status("another-processor");
                await Task.Delay(TimeSpan.FromSeconds(5), stopping);
                continue;
            }
            TimeSpan retry = TimeSpan.Zero;
            try
            {
                status("connecting");
                var identity = await api.ValidateAsync(stopping);
                await RunConnection(channel, identity, () => { failures = 0; status("connected"); }, stopping);
                throw new IOException("Twitch-Verbindung unerwartet beendet.");
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { break; }
            catch (TwitchAuthorizationException)
            {
                status("login-required");
                report("login-required");
                return; // No repeated login attempts or continued use of a revoked token.
            }
            catch (TwitchChannelChangedException) { }
            catch (Exception ex)
            {
                status("retrying");
                report(ex is TwitchApiException { StatusCode: 429 } ? "rate-limited" : "connection-interrupted");
                retry = ex is TwitchApiException apiError ? apiError.RetryAfter
                    : TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Min(failures++, 4))));
            }
            finally { commands.Release(channel, owner); }
            if (retry > TimeSpan.Zero) await Task.Delay(retry, stopping);
        }
        status("stopped");
    }

    private async Task RunConnection(string channel, TwitchIdentity identity, Action connected, CancellationToken stopping)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var queue = Channel.CreateBounded<TwitchChatEvent>(new BoundedChannelOptions(100)
        {
            SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait
        });
        var dispatcher = new TwitchCommandDispatcher(settings, commands, api);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task receiver = events.RunAsync(channel, identity.UserId, item =>
        {
            // Never block the socket/keepalive reader behind slow API calls or an overloaded game queue.
            if (!queue.Writer.TryWrite(item)) report("queue-full");
        }, () => { connected(); ready.TrySetResult(); }, lifetime.Token);
        Task rounds = ScheduleRounds();
        Task processor = Process();
        Task maintenance = Maintain();
        try
        {
            Task completed = await Task.WhenAny(receiver, processor, maintenance, rounds);
            await completed;
            stopping.ThrowIfCancellationRequested();
        }
        finally
        {
            lifetime.Cancel();
            queue.Writer.TryComplete();
            try { await Task.WhenAll(receiver, processor, maintenance, rounds); } catch { /* Original task failure is propagated above. */ }
        }

        async Task ScheduleRounds()
        {
            var token = lifetime.Token;
            await ready.Task.WaitAsync(token);
            static DateTimeOffset Next() => DateTimeOffset.UtcNow.AddSeconds(Random.Shared.Next(900, 1801));
            var next = Next();
            static DateTimeOffset NextArena() => DateTimeOffset.UtcNow.AddSeconds(Random.Shared.Next(600,5001));
            var nextArena = NextArena();
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do
            {
                token.ThrowIfCancellationRequested();
                if (Volatile.Read(ref identity).ExpiresAt <= DateTimeOffset.UtcNow) throw new TwitchAuthorizationException();
                if (control != null) await control.ProcessAsync(channel, owner, identity, api, commands, settings, token);
                bool spawn = false;
                if (DateTimeOffset.UtcNow >= next)
                {
                    next = Next();
                    var rules = settings.Read().Rules;
                    if (rules.ChannelId != channel) throw new TwitchChannelChangedException();
                    if (!rules.ManualTaming) spawn = await api.IsLiveAsync(channel, token);
                }
                token.ThrowIfCancellationRequested();
                bool arena = false;
                if (!spawn && DateTimeOffset.UtcNow >= nextArena)
                {
                    nextArena = NextArena();
                    arena = await api.IsLiveAsync(channel, token);
                    token.ThrowIfCancellationRequested();
                }
                var announcement = commands.TickTaming(channel, owner, spawn, arena);
                if (announcement != null && settings.Read().Rules.ChannelId == channel
                    && await api.SendAsync(channel, identity.UserId, "", announcement, token) == TwitchDelivery.Dropped)
                    report("announcement-dropped");
            } while (await timer.WaitForNextTickAsync(token));
        }

        async Task Process()
        {
            await foreach (var item in queue.Reader.ReadAllAsync(lifetime.Token))
            {
                string result = await dispatcher.HandleAsync(item, channel, Volatile.Read(ref identity), owner, lifetime.Token);
                if (result == "reply-dropped") report(result);
                // Conservative pacing for this account/channel: at most 18 attempts per 30 seconds.
                await Task.Delay(TimeSpan.FromMilliseconds(1700), lifetime.Token);
            }
        }

        async Task Maintain()
        {
            DateTimeOffset validateAt = DateTimeOffset.UtcNow.AddMinutes(45);
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), lifetime.Token);
                if (settings.Read().Rules.ChannelId != channel) throw new TwitchChannelChangedException();
                if (!commands.TryAcquire(channel, owner)) throw new ChatLeaseException();
                if (identity.ExpiresAt <= DateTimeOffset.UtcNow) throw new TwitchAuthorizationException();
                if (DateTimeOffset.UtcNow >= validateAt)
                {
                    var validated = await api.ValidateAsync(lifetime.Token);
                    if (validated.UserId != identity.UserId) throw new TwitchAuthorizationException();
                    Volatile.Write(ref identity, validated);
                    validateAt = DateTimeOffset.UtcNow.AddMinutes(45);
                }
            }
        }
    }
}
