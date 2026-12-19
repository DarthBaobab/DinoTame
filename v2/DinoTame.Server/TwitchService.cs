using DinoTame.Storage;
using DinoTame.Twitch;
using DinoTame.Core;

namespace DinoTame.Server;

public sealed class TwitchStatus
{
    public EventControl Control { get; } = new();
    private ChatConnectionStatus current = new(false, "disabled");
    public ChatConnectionStatus Read() => Volatile.Read(ref current);
    public void Set(bool enabled, string state) => Volatile.Write(ref current, new(enabled, state));
}

internal sealed class TwitchService(ChatSettingsStore settings, ChatCommandStore commands, TwitchStatus state,
    TwitchLogin login, ILogger<TwitchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!login.Enabled) return;
        TwitchGrant? renewed = null;
        DateTimeOffset retryAfter = default;
        while (!stoppingToken.IsCancellationRequested)
        {
            var grant = login.Current;
            try
            {
                await login.Load(stoppingToken);
                grant = login.Current;
                if (grant == null)
                {
                    await WaitForChange(null, "configuration-required", stoppingToken);
                    continue;
                }
                try
                {
                    await Run(grant, stoppingToken);
                    continue;
                }
                catch (TwitchAuthorizationException) when (grant.Refresh.Length > 0 &&
                    (!ReferenceEquals(grant, renewed) || DateTimeOffset.UtcNow > retryAfter))
                {
                    state.Set(true, "retrying");
                    await login.Renew(grant, stoppingToken);
                    renewed = login.Current;
                    retryAfter = DateTimeOffset.UtcNow.AddMinutes(2);
                }
            }
            catch (TwitchAuthorizationException)
            {
                await WaitForChange(grant, "login-required", stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch
            {
                logger.LogWarning("Twitch-Anmeldung oder Speicherung fehlgeschlagen. Erneuter Versuch folgt.");
                state.Set(true, "retrying");
                for (int i = 0; i < 30 && ReferenceEquals(grant, login.Current); i++)
                    await Task.Delay(1000, stoppingToken);
            }
        }
    }

    private async Task WaitForChange(TwitchGrant? grant, string status, CancellationToken token)
    {
        state.Set(true, status);
        while (ReferenceEquals(grant, login.Current)) await Task.Delay(500, token);
    }

    private async Task Run(TwitchGrant grant, CancellationToken token)
    {
        var api = new TwitchApi(login.Http, grant.ClientId, grant.Access);
        bool managed = grant.Refresh.Length != 0;
        DateTimeOffset check = DateTimeOffset.UtcNow.AddMinutes(45);
        DateTimeOffset expiry = DateTimeOffset.MaxValue;
        async Task Validate()
        {
            var identity = await api.ValidateAsync(token);
            if (identity.UserId != grant.UserId) throw new TwitchAuthorizationException();
            expiry = identity.ExpiresAt.AddMinutes(-1);
            check = DateTimeOffset.UtcNow.AddMinutes(45);
        }
        if (managed) await Validate();
        if (!ReferenceEquals(grant, login.Current)) return;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var worker = new TwitchWorker(settings, commands, api, new EventSubSession(api, new EventSubSocketFactory()),
            status => state.Set(true, status), code => logger.LogWarning("Twitch: {Code}", code), state.Control);
        var running = worker.RunAsync(lifetime.Token);
        try
        {
            while (ReferenceEquals(grant, login.Current))
            {
                if (running.IsCompleted || DateTimeOffset.UtcNow >= expiry) throw new TwitchAuthorizationException();
                if (managed && DateTimeOffset.UtcNow >= check) await Validate();
                await Task.Delay(500, token);
            }
        }
        finally
        {
            lifetime.Cancel();
            try { await running; }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
    }
}
