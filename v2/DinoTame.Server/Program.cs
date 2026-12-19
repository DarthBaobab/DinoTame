using DinoTame.Core;
using System.Net;
using System.Security.Cryptography;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
var key = Environment.GetEnvironmentVariable("DINOTAME_ADMIN_KEY");
if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
    throw new InvalidOperationException("DINOTAME_ADMIN_KEY fehlt oder ist zu kurz.");
var expected = Encoding.UTF8.GetBytes("Bearer " + key);
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 5178));
var folder = Environment.GetEnvironmentVariable("DINOTAME_DATA")
    ?? Path.Combine(builder.Environment.ContentRootPath, "data");
Directory.CreateDirectory(folder);
var store = new SettingsStore(Path.Combine(folder, "dinotame.db"));
var app = builder.Build();
app.Use(async (context, next) =>
{
    var supplied = Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString());
    if (!CryptographicOperations.FixedTimeEquals(expected, supplied))
    {
        context.Response.StatusCode = 401;
        return;
    }
    await next();
});
app.MapGet("/settings", () => store.Read());
app.MapPut("/settings", (SettingsSnapshot input) =>
{
    if (input.Rules is null || input.Revision < 1) return Results.BadRequest();
    try { input.Rules.Validate(); }
    catch (ArgumentOutOfRangeException) { return Results.BadRequest(); }
    if (!store.Update(input)) return Results.Conflict();
    return Results.Ok(input with { Revision = input.Revision + 1 });
});
app.Run();
