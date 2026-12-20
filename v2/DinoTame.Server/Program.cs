using DinoTame.Core;
using Microsoft.AspNetCore.DataProtection;
using DinoTame.Server;
using DinoTame.Storage;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
var key = Environment.GetEnvironmentVariable("DINOTAME_ADMIN_KEY");
if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
    throw new InvalidOperationException("DINOTAME_ADMIN_KEY fehlt oder ist zu kurz.");
var expected = Encoding.UTF8.GetBytes("Bearer " + key);
var statusKey = Environment.GetEnvironmentVariable("DINOTAME_BOSS_STATUS_KEY");
var importKey = Environment.GetEnvironmentVariable("DINOTAME_STREAMERBOT_KEY");
if (!string.IsNullOrEmpty(importKey) && (string.IsNullOrWhiteSpace(importKey) || importKey.Length < 32 || importKey == key))
    throw new InvalidOperationException("DINOTAME_STREAMERBOT_KEY muss mindestens 32 Zeichen haben und vom Admin-Schlüssel abweichen.");
var importExpected = string.IsNullOrEmpty(importKey) ? null : Encoding.UTF8.GetBytes("Bearer " + importKey);
if (!string.IsNullOrEmpty(statusKey) && (string.IsNullOrWhiteSpace(statusKey) || statusKey.Length < 32 ||
    statusKey == key || statusKey == importKey))
    throw new InvalidOperationException("DINOTAME_BOSS_STATUS_KEY muss mindestens 32 Zeichen haben und eigenständig sein.");
var statusExpected = string.IsNullOrEmpty(statusKey) ? null : Encoding.UTF8.GetBytes("Bearer " + statusKey);
var viewerKey = Environment.GetEnvironmentVariable("DINOTAME_VIEWER_KEY");
if (!string.IsNullOrEmpty(viewerKey) && (viewerKey.Trim().Length < 32 ||
    viewerKey == key || viewerKey == importKey || viewerKey == statusKey))
    throw new InvalidOperationException("DINOTAME_VIEWER_KEY muss eigenständig und mindestens 32 Zeichen lang sein.");
var viewerExpected = string.IsNullOrEmpty(viewerKey) ? null : Encoding.UTF8.GetBytes("Bearer " + viewerKey);
var bind = Environment.GetEnvironmentVariable("DINOTAME_ADMIN_BIND");
var allowed = Environment.GetEnvironmentVariable("DINOTAME_ADMIN_PC");
var tls = Environment.GetEnvironmentVariable("DINOTAME_TLS_DIR");
IPAddress? adminPc = null;
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(IPAddress.Loopback, 5178);
    if (bind == null && allowed == null && tls == null) return;
    if (!IPAddress.TryParse(bind, out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
        || address.Equals(IPAddress.Any) || !IPAddress.TryParse(allowed, out adminPc)
        || adminPc.AddressFamily != address.AddressFamily || adminPc.Equals(IPAddress.Any)
        || string.IsNullOrWhiteSpace(tls) || !Path.IsPathFullyQualified(tls))
        throw new InvalidOperationException("HTTPS benötigt feste IPv4-Adressen für Server und Admin-PC sowie DINOTAME_TLS_DIR.");
    var certificate = X509Certificate2.CreateFromPemFile(Path.Combine(tls, "server.crt"), Path.Combine(tls, "server.key"));
    // Windows Schannel requires a persisted key handle for PEM server certificates.
    if (OperatingSystem.IsWindows())
    {
        using var pem = certificate;
        var buffer = pem.Export(X509ContentType.Pfx);
        try { certificate = X509CertificateLoader.LoadPkcs12(buffer, null); }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }
    options.Listen(address, 5443, endpoint => endpoint.UseHttps(certificate));
});
var folder = Environment.GetEnvironmentVariable("DINOTAME_DATA")
    ?? Path.Combine(builder.Environment.ContentRootPath, "data");
Directory.CreateDirectory(folder);
var databaseFile = Path.Combine(folder, "dinotame.db");
var backups = new DatabaseBackups(databaseFile,
    Environment.GetEnvironmentVariable("DINOTAME_BACKUP_DIR") ?? Path.Combine(folder, "backups"),
    builder.Configuration.GetValue("DINOTAME_BACKUP_MINUTES",60), builder.Configuration.GetValue("DINOTAME_BACKUP_KEEP",48));
backups.BeforeMigration();
var database = new DinoTameDatabase(databaseFile);
builder.Services.AddSingleton(backups);
builder.Services.AddSingleton(new EventLogStore(database));
builder.Services.AddHostedService<BackupService>();
var store = new SettingsStore(database);
builder.Services.AddSingleton(new PlayerStore(database));
builder.Services.AddSingleton(new WatchTimeStore(database));
builder.Services.AddSingleton(new ChatSettingsStore(database));
builder.Services.AddSingleton(new ChatCommandStore(database));
builder.Services.AddSingleton(new BossStatusStore(database));
builder.Services.AddSingleton<TwitchStatus>();
builder.Services.AddDataProtection().SetApplicationName("DinoTame");
builder.Services.AddSingleton(sp => new TwitchLogin(Path.Combine(folder, "twitch.protected"),
    sp.GetRequiredService<IDataProtectionProvider>().CreateProtector("TwitchLogin.v1")));
builder.Services.AddHostedService<TwitchService>();
var app = builder.Build();
app.UseRouting();
app.Use(async (context, next) =>
{
    var supplied = Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString());
    if (context.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "Viewer")
    {
        if (context.Connection.LocalPort != 5178) context.Response.StatusCode = 403;
        else if (viewerExpected == null) context.Response.StatusCode = 503;
        else if (!CryptographicOperations.FixedTimeEquals(viewerExpected, supplied)) context.Response.StatusCode = 401;
        else await next();
        return;
    }
    if (context.Connection.LocalPort != 5178)
    {
        if (!context.Request.IsHttps || adminPc == null || !adminPc.Equals(context.Connection.RemoteIpAddress)
            || context.Request.Path.StartsWithSegments("/integrations"))
        {
            context.Response.StatusCode = 403;
            return;
        }
        if (!CryptographicOperations.FixedTimeEquals(expected, supplied))
        {
            context.Response.StatusCode = 401;
            return;
        }
        await next();
        return;
    }
    bool importRoute = context.Request.Path.StartsWithSegments("/integrations/streamerbot");
    if (importRoute && importExpected == null)
    {
        context.Response.StatusCode = 503;
        return;
    }
    bool statusAccess = statusExpected != null &&
        context.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "BossStatus" &&
        CryptographicOperations.FixedTimeEquals(statusExpected, supplied);
    if (!statusAccess && !CryptographicOperations.FixedTimeEquals(importRoute ? importExpected! : expected, supplied))
    {
        context.Response.StatusCode = 401;
        return;
    }
    await next();
});
app.MapGet("/settings", () => store.Read());
app.MapGet("/events", (EventLogStore log, string? q, string? category, long? before, int? limit, HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    try { return Results.Ok(log.Read(q, category, before, limit ?? 50)); }
    catch (ArgumentException) { return Results.BadRequest(); }
});
app.MapGet("/backups", () => BackupService.Status(backups, false));
app.MapPost("/backups", () => BackupService.Status(backups, true));
app.MapGet("/settings/bundle", () => store.ReadBundle());
app.MapPut("/settings/bundle", (SettingsBundle input) =>
{
    try
    {
        var saved = store.ApplyBundle(input);
        return saved == null
            ? Results.Problem(statusCode: 409, detail: "Einstellungen inzwischen geändert. Bitte neu laden und erneut vergleichen.")
            : Results.Ok(saved);
    }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, detail: ex.Message); }
});
app.MapGet("/dashboard", async (ChatCommandStore commands, BossStatusStore bosses, TwitchStatus status, HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var data = commands.Dashboard();
    int? percent = null;
    if (data.Arena is { } battle && Duel.Bosses.ContainsKey(battle.Title))
    {
        var estimate = await bosses.GetAsync(context.RequestAborted);
        if (estimate?.Boss == battle.Title && estimate.DeadlineUnixMs == battle.Deadline
            && estimate.Registered == battle.Participants.Length) percent = estimate.WinPercent;
    }
    return new DashboardView(data, status.Read(), percent);
});
app.MapPost("/dashboard/events", async (EventRequest input, TwitchStatus status, CancellationToken cancellation) =>
{
    if (string.IsNullOrEmpty(input.Channel) || input.Key?.Length != 64 ||
        input.Action is not ("spawn" or "resolve" or "arena" or "boss" or "finish"))
        return Results.BadRequest();
    if (status.Read().State != "connected") return Results.Ok(new EventReply(false, "Twitch ist nicht verbunden."));
    return Results.Ok(await status.Control.SubmitAsync(input, cancellation));
});
app.MapGet("/boss/status", async (BossStatusStore bosses, HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var status = await bosses.GetAsync(context.RequestAborted);
    return Results.Ok(new { active = status != null, registration = status });
}).WithName("BossStatus");
app.MapPut("/settings", (SettingsSnapshot input) =>
{
    if (input.Rules is null || input.Revision < 1 || input.Revision == long.MaxValue) return Results.BadRequest();
    try { input.Rules.Validate(); }
    catch (ArgumentOutOfRangeException) { return Results.BadRequest(); }
    if (!store.Update(input)) return Results.Conflict();
    return Results.Ok(input with { Revision = input.Revision + 1 });
});
app.MapGet("/internal/viewer/players/{id}", ViewerEndpoint.Read).WithName("Viewer");
app.MapPlayerEndpoints();
app.MapWatchTimeEndpoints();
app.MapChatEndpoints();
app.MapGet("/chat/connection", (TwitchStatus status) => status.Read());
app.MapPost("/chat/oauth", (LoginRequest request, TwitchLogin login, HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return login.Handle(request, context.RequestAborted);
});
app.Run();
