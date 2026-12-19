using System.Text.Json;

namespace DinoTame.Twitch;

public sealed record DeviceChallenge(string Device, string Code, int Interval, DateTimeOffset Deadline)
{
    public override string ToString() => "[Twitch challenge]";
}

public sealed record TwitchGrant(string ClientId, string Access, string Refresh, string UserId)
{
    public override string ToString() => "[Twitch credentials]";
}

public sealed class TwitchOAuth(HttpClient http)
{
    private const string Scopes = "user:read:chat user:write:chat";

    public async Task<DeviceChallenge> Start(string client, CancellationToken token)
    {
        var data = await Post("device", new() { ["client_id"] = client, ["scopes"] = Scopes }, token);
        var code = Required(data, "user_code");
        int interval = data.GetProperty("interval").GetInt32();
        int seconds = data.GetProperty("expires_in").GetInt32();
        if (interval is < 1 or > 300 || seconds is < 1 or > 86400 || code.Length > 64 ||
            code.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) throw new InvalidDataException();
        return new(Required(data, "device_code"), code, interval, DateTimeOffset.UtcNow.AddSeconds(seconds));
    }

    public async Task<TwitchGrant?> Poll(string client, DeviceChallenge challenge, CancellationToken token)
    {
        if (DateTimeOffset.UtcNow >= challenge.Deadline) throw new TwitchAuthorizationException();
        var data = await Post("token", new() { ["client_id"] = client, ["scopes"] = Scopes,
            ["device_code"] = challenge.Device, ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code" }, token);
        if (data.ValueKind == JsonValueKind.Undefined) return null;
        var grant = ReadGrant(client, data, "");
        var identity = await new TwitchApi(http, client, grant.Access).ValidateAsync(token);
        return grant with { UserId = identity.UserId };
    }

    public async Task<TwitchGrant> Refresh(TwitchGrant current, CancellationToken token)
    {
        var data = await Post("token", new() { ["client_id"] = current.ClientId,
            ["grant_type"] = "refresh_token", ["refresh_token"] = current.Refresh }, token);
        return ReadGrant(current.ClientId, data, current.UserId);
    }

    private static TwitchGrant ReadGrant(string client, JsonElement data, string user) =>
        new(client, Required(data, "access_token"), Required(data, "refresh_token"), user);

    private static string Required(JsonElement data, string key) =>
        data.GetProperty(key).GetString() is { Length: > 0 and <= 4096 } value ? value : throw new InvalidDataException();

    private async Task<JsonElement> Post(string path, Dictionary<string,string> fields, CancellationToken token)
    {
        using var form = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync("https://id.twitch.tv/oauth2/" + path, form, token);
        if ((int)response.StatusCode is 400 or 401 or 403)
        {
            if (fields.ContainsKey("device_code"))
            {
                using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
                foreach (var item in error.RootElement.EnumerateObject())
                    if (item.Name is "message" or "error" && item.Value.GetString() == "authorization_pending")
                        return default;
            }
            throw new TwitchAuthorizationException();
        }
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        return document.RootElement.Clone();
    }
}
