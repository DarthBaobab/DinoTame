using DinoTame.Core;
using DinoTame.Twitch;
using Microsoft.AspNetCore.DataProtection;
using System.Text.Json;

namespace DinoTame.Server;

internal sealed class TwitchLogin(string path, IDataProtector protector, HttpMessageHandler? transport = null,
    bool? enabled = null) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    public HttpClient Http { get; } = new(transport ?? new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(8) };
    public bool Enabled { get; } = enabled ?? (Environment.GetEnvironmentVariable("DINOTAME_TWITCH_ENABLED") == "1");
    private readonly string client = Environment.GetEnvironmentVariable("DINOTAME_TWITCH_CLIENT_ID") ?? "";
    private volatile TwitchGrant? current;
    public TwitchGrant? Current => current;
    private bool loaded;
    private DeviceChallenge? pending;
    private LoginView attempt = new("idle");
    private DateTimeOffset next;

    private static bool Valid(string? value, int max) => value is { Length: > 0 } && value.Length <= max &&
        value.All(char.IsAsciiLetterOrDigit);

    public async Task Load(CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (loaded) return;
            if (File.Exists(path))
                current = JsonSerializer.Deserialize<TwitchGrant>(protector.Unprotect(File.ReadAllBytes(path)));
            else if (Environment.GetEnvironmentVariable("DINOTAME_TWITCH_ACCESS_TOKEN") is string access &&
                Valid(client, 256) && Valid(access, 4096))
                current = new(client, access, "", "");
            loaded = true;
        }
        finally { gate.Release(); }
    }

    private void Save(TwitchGrant? grant)
    {
        var encrypted = protector.Protect(JsonSerializer.SerializeToUtf8Bytes(grant));
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, encrypted);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
        current = grant;
        loaded = true;
    }

    public async Task Renew(TwitchGrant previous, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (current == null || !ReferenceEquals(current, previous)) return;
            // Persist the rotated single-use refresh token before further network requests.
            Save(await new TwitchOAuth(Http).Refresh(previous, token));
        }
        finally { gate.Release(); }
    }

    public async Task<LoginView> Handle(LoginRequest request, CancellationToken token)
    {
        if (!Enabled) return new("disabled");
        try
        {
            if (request.Action == "status") await Load(token);
            await gate.WaitAsync(token);
            try
            {
                var oauth = new TwitchOAuth(Http);
                switch (request.Action)
                {
                    case "status":
                        return new(current == null ? "idle" : current.Refresh.Length == 0 ? "manual" : "saved",
                            current?.ClientId ?? (Valid(client, 256) ? client : ""), current?.UserId ?? "");
                    case "forget":
                        Save(null);
                        pending = null;
                        return new("idle");
                    case "start" when Valid(request.ClientId, 256):
                        pending = await oauth.Start(request.ClientId, token);
                        next = DateTimeOffset.UtcNow.AddSeconds(pending.Interval);
                        return attempt = new("pending", request.ClientId, "", Guid.NewGuid(), pending.Code, pending.Interval);
                    case "poll" when pending != null && request.Attempt == attempt.Attempt:
                        if (DateTimeOffset.UtcNow < next) return attempt;
                        next = DateTimeOffset.UtcNow.AddSeconds(pending.Interval);
                        var grant = await oauth.Poll(attempt.ClientId, pending, token);
                        if (grant == null) return attempt;
                        Save(grant);
                        pending = null;
                        return new("saved", grant.ClientId, grant.UserId);
                    default: return new("invalid");
                }
            }
            finally { gate.Release(); }
        }
        catch (TwitchAuthorizationException) { return new("rejected"); }
        catch { return new("error"); }
    }

    public void Dispose() { Http.Dispose(); gate.Dispose(); }
}
