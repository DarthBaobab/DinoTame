using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
string Required(string name) => builder.Configuration[name] is { Length: > 0 } value
    ? value : throw new InvalidOperationException(name + " fehlt.");
var origin = Required("VIEWER_PUBLIC_URL");
var backend = Required("DINOTAME_INTERNAL_URL");
var key = Required("DINOTAME_VIEWER_KEY");
var clientId = Required("TWITCH_VIEWER_CLIENT_ID");
var secret = Required("TWITCH_VIEWER_CLIENT_SECRET");
if (origin != "https://dinotame.darthbaobab.de" || backend != "http://127.0.0.1:5178" || key.Trim().Length < 32)
    throw new InvalidOperationException("Viewer-Konfiguration ungültig.");

builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 5180));
// Avoid recording callback query strings, tokens and internal request paths.
builder.Logging.ClearProviders();
builder.Services.AddDataProtection().SetApplicationName("DinoTame.Viewer")
    .PersistKeysToFileSystem(Directory.CreateDirectory(builder.Configuration["VIEWER_KEYS"]
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DinoTame.Viewer")));
builder.Services.AddHttpClient("game", c =>
{
    c.BaseAddress = new Uri(backend);
    c.DefaultRequestHeaders.Authorization = new("Bearer", key);
    c.Timeout = TimeSpan.FromSeconds(6);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler {
    AllowAutoRedirect = false, UseProxy = false, UseCookies = false
});
builder.Services.AddAuthentication("session").AddCookie("session", o =>
{
    o.Cookie.Name = "__Host-DinoTame";
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromHours(4);
    o.SlidingExpiration = false;
}).AddOpenIdConnect("twitch", o =>
{
    o.Authority = "https://id.twitch.tv/oauth2";
    o.ClientId = clientId;
    o.ClientSecret = secret;
    o.CallbackPath = "/auth/twitch/callback";
    o.ResponseType = "code";
    o.ResponseMode = "query";
    o.UsePkce = true;
    o.Scope.Clear();
    o.Scope.Add("openid");
    o.MapInboundClaims = false;
    o.SaveTokens = false;
    o.TokenValidationParameters.ValidAlgorithms = ["RS256"];
    o.TokenValidationParameters.ValidAudience = clientId;
    o.TokenValidationParameters.ValidIssuer = o.Authority;
    o.Events.OnTicketReceived = ctx =>
    {
        var sub = ctx.Principal?.FindFirstValue("sub");
        if (sub is not { Length: > 0 and <= 32 } || sub[0] == '0' || !sub.All(char.IsAsciiDigit))
            ctx.Fail("Ungültiges Konto");
        else
        {
            ctx.Principal = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim("sub", sub), new Claim("session", Guid.NewGuid().ToString("N"))
            ], "session"));
            ctx.ReturnUri = "/";
        }
        return Task.CompletedTask;
    };
    o.Events.OnRemoteFailure = ctx =>
    {
        ctx.HandleResponse();
        ctx.Response.Redirect("/?error=login");
        return Task.CompletedTask;
    };
});
var app = builder.Build();
using var login = Limit(100);
using var reads = Limit(3000);
app.Use(async (ctx, next) =>
{
    var req = ctx.Request;
    var res = ctx.Response;
    res.Headers.CacheControl = "private, no-store";
    res.Headers["Referrer-Policy"] = "no-referrer";
    res.Headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'";
    if (req.Host.Value != new Uri(origin).Host || !IPAddress.Loopback.Equals(ctx.Connection.RemoteIpAddress))
    {
        res.StatusCode = 400;
        return;
    }
    // Only the local tunnel connects here. Ignore all forwarded headers.
    req.Scheme = "https";
    using var lease = req.Path.StartsWithSegments("/auth/twitch") ? login.AttemptAcquire()
        : req.Path.StartsWithSegments("/api") ? reads.AttemptAcquire() : null;
    if (lease is { IsAcquired: false })
    {
        res.StatusCode = 429;
        return;
    }
    try { await next(); }
    catch when (!res.HasStarted) { res.StatusCode = 503; }
});
app.UseStaticFiles();
app.UseAuthentication();
app.MapGet("/", () => Results.File(Path.Combine(app.Environment.WebRootPath, "index.html"), "text/html; charset=utf-8"));
app.MapGet("/auth/twitch", () => Results.Challenge(new AuthenticationProperties { RedirectUri = "/" }, ["twitch"]));
app.MapPost("/auth/logout", async (HttpContext ctx) =>
{
    if (ctx.Request.Headers.Origin != origin || ctx.Request.Headers["X-Logout"] != "1")
        return Results.StatusCode(403);
    await ctx.SignOutAsync("session");
    return Results.NoContent();
});
app.MapGet("/api/me", async (HttpContext ctx, IHttpClientFactory clients) =>
{
    if (ctx.User.FindFirstValue("sub") is not string id)
        return Results.Json(new { error = "Anmeldung erforderlich" }, statusCode: 401);
    if (ctx.Request.QueryString.HasValue) return Results.BadRequest();
    ctx.Response.Headers["X-Session"] = ctx.User.FindFirstValue("session");
    var ticket = await ctx.AuthenticateAsync("session");
    ctx.Response.Headers["X-Expires"] = ticket.Properties?.ExpiresUtc?.ToUnixTimeMilliseconds().ToString();
    using var response = await clients.CreateClient("game").GetAsync("/internal/viewer/players/" + id, ctx.RequestAborted);
    if (response.StatusCode != HttpStatusCode.OK) return Results.StatusCode(503);
    return Results.Json(await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ctx.RequestAborted));
});
app.Run();

static FixedWindowRateLimiter Limit(int permits) => new(new FixedWindowRateLimiterOptions {
    PermitLimit = permits, Window = TimeSpan.FromMinutes(1)
});
