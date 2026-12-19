using System.Net;
using System.Net.Http.Json;
using DinoTame.Core;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DinoTame.Admin;

internal sealed class ServerLogin(string server, string fingerprint, string key)
{
    public string Server { get; } = server;
    public string Fingerprint { get; } = fingerprint;
    public string Key { get; } = key;

    public HttpClient Open(int seconds)
    {
        if (Key.Length != 64 || !Key.All(Uri.IsHexDigit)) throw new InvalidOperationException("Admin-Schlüssel prüfen.");
        var client = AdminConnection.Create(Server, Fingerprint, seconds);
        client.DefaultRequestHeaders.Authorization = new("Bearer", Key);
        return client;
    }

    public async Task Test(CancellationToken token)
    {
        using var client = Open(8);
        using var reply = await client.GetAsync("settings", token);
        reply.EnsureSuccessStatusCode();
        var data = await reply.Content.ReadFromJsonAsync<SettingsSnapshot>(token);
        if (data is not { Revision: > 0, Rules: not null }) throw new System.IO.InvalidDataException();
        data.Rules.Validate();
    }
}

public static class AdminConnection
{
    internal static ServerLogin? Current { get; set; }
    internal static string? LocalKey { get; set; }

    public static HttpClient Create(int timeoutSeconds = 5)
    {
        if (Current != null) return Current.Open(timeoutSeconds);
        var client = Create(null, null, timeoutSeconds);
        if (LocalKey is { Length: >= 32 }) client.DefaultRequestHeaders.Authorization = new("Bearer", LocalKey);
        return client;
    }

    internal static HttpClient Create(string? server, string? fingerprint, int timeoutSeconds)
    {
        Uri address = new("http://127.0.0.1:5178/");
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false };
        if (server != null || fingerprint != null)
        {
            if (!IPAddress.TryParse(server, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
                || ip.Equals(IPAddress.Any) || ip.ToString() != server || fingerprint?.Length != 64 || !fingerprint.All(Uri.IsHexDigit))
                throw new InvalidOperationException("Server-IP und SHA-256-Fingerabdruck prüfen.");
            address = new($"https://{ip}:5443/");
            var pin = Convert.FromHexString(fingerprint);
            handler.ServerCertificateCustomValidationCallback = (_, cert, _, errors) => Matches(cert, errors, pin);
        }
        return new(handler) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
    }

    internal static bool Matches(X509Certificate2? cert, SslPolicyErrors errors, byte[] pin) =>
        cert != null && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0 &&
        DateTime.Now >= cert.NotBefore && DateTime.Now <= cert.NotAfter &&
        CryptographicOperations.FixedTimeEquals(pin, cert.GetCertHash(HashAlgorithmName.SHA256));
}
