using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DinoTame.Admin;

internal static class HttpsTests
{
    public static async Task Run(string path)
    {
        string folder = Directory.CreateTempSubdirectory("dinotame-https-").FullName;
        try
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(san.Build());
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
            File.WriteAllText(Path.Combine(folder, "server.crt"), cert.ExportCertificatePem());
            File.WriteAllText(Path.Combine(folder, "server.key"), rsa.ExportPkcs8PrivateKeyPem());
            string pin = cert.GetCertHashString(HashAlgorithmName.SHA256);
            if (AdminConnection.Matches(cert, SslPolicyErrors.RemoteCertificateNameMismatch, Convert.FromHexString(pin)))
                throw new Exception("Falscher Servername akzeptiert");
            string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            string viewer = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            foreach (var allowed in new[] { "127.0.0.1", "192.0.2.1" })
            {
                var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, WorkingDirectory = folder };
                start.ArgumentList.Add(Path.GetFullPath(path));
                foreach (string key in start.Environment.Keys.Where(k => k.StartsWith("DINOTAME_")).ToArray())
                    start.Environment.Remove(key);
                start.Environment["DINOTAME_DATA"] = folder;
                start.Environment["DINOTAME_ADMIN_KEY"] = secret;
                start.Environment["DINOTAME_BOSS_STATUS_KEY"] = viewer;
                start.Environment["DINOTAME_TLS_DIR"] = folder;
                start.Environment["DINOTAME_ADMIN_BIND"] = "127.0.0.1";
                start.Environment["DINOTAME_ADMIN_PC"] = allowed;
                start.Environment["Logging__LogLevel__Default"] = "Warning";
                using var process = Process.Start(start)!;
                try
                {
                    using var client = AdminConnection.Create("127.0.0.1", pin, 3);
                    for (int i = 0; ; i++)
                    {
                        if (process.HasExited) throw new Exception("Server beendet");
                        try { using var ready = await client.GetAsync("settings"); break; }
                        catch (HttpRequestException) when (i < 25) { await Task.Delay(200); }
                    }
                    async Task Expect(string route, string key, HttpStatusCode expected)
                    {
                        client.DefaultRequestHeaders.Authorization = new("Bearer", key);
                        using var reply = await client.GetAsync(route);
                        if (reply.StatusCode != expected) throw new Exception($"{route} {reply.StatusCode} statt {expected}");
                    }
                    if (allowed == "127.0.0.1")
                    {
                        await Expect("settings", secret, HttpStatusCode.OK);
                        var login = new ServerLogin("127.0.0.1", pin, secret);
                        await login.Test(default);
                        if (OperatingSystem.IsWindows())
                        {
                            var store = new WindowsLoginStore("DinoTame.Tests/" + Guid.NewGuid().ToString("N"));
                            try
                            {
                                store.Save(login);
                                var loaded = store.Read() ?? throw new Exception("Testanmeldung fehlt");
                                await loaded.Test(default);
                                store.Save(new ServerLogin(login.Server, pin, viewer));
                                if (store.Read()?.Key != viewer) throw new Exception("Änderung fehlt");
                            }
                            finally { store.Delete(); }
                            if (store.Read() != null) throw new Exception("Testanmeldung noch vorhanden");
                        }
                        await Expect("boss/status", viewer, HttpStatusCode.Unauthorized);
                        await Expect("settings", "wrong", HttpStatusCode.Unauthorized);
                        await Expect("integrations/streamerbot", secret, HttpStatusCode.Forbidden);
                        await Expect("internal/viewer/players/111", secret, HttpStatusCode.Forbidden);
                        using var wrong = AdminConnection.Create("127.0.0.1", new string('0', 64), 3);
                        try { using var bad = await wrong.GetAsync("settings"); throw new Exception("Falscher Pin akzeptiert"); }
                        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.SecureConnectionError) { }
                    }
                    else
                    {
                        client.DefaultRequestHeaders.Add("X-Forwarded-For", allowed);
                        await Expect("settings", secret, HttpStatusCode.Forbidden);
                    }
                }
                finally
                {
                    if (!process.HasExited) process.Kill();
                    await process.WaitForExitAsync();
                }
            }
            Console.WriteLine("HTTPS, Zertifikat, IP-Filter und Admin-Berechtigungen erfolgreich geprüft.");
        }
        finally
        {
            for (int i = 0; ; i++)
            {
                try { Directory.Delete(folder, true); break; }
                catch (IOException) when (i < 20) { await Task.Delay(150); }
            }
        }
    }
}
