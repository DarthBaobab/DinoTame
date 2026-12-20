using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using DinoTame.Core;
using DinoTame.Storage;

static class ViewerTests
{
    public static async Task Run()
    {
        var collision = new[] {
            new Dino(Guid.Parse("abcdef12000000000000000000000000"), "Rex", 10),
            new Dino(Guid.Parse("abcdef12100000000000000000000000"), "Rex", 20)
        };
        if (ChatCommandEngine.Resolve(collision, "abcdef12").Length != 2 ||
            ChatCommandEngine.Resolve(collision, "abcdef120").Single() != collision[0])
            throw new Exception("ID-Präfix");
        var temp = Directory.CreateTempSubdirectory();
        var key = Guid.NewGuid().ToString("N");
        const string host = "dinotame.darthbaobab.de";
        Process Start(string name)
        {
            var info = new ProcessStartInfo("dotnet", $"bin/Release/net10.0/{name}.dll") {
                WorkingDirectory = Path.GetFullPath(name), UseShellExecute = false
            };
            foreach (var k in info.Environment.Keys.Where(k => k.StartsWith("DINOTAME_")).ToArray())
                info.Environment.Remove(k);
            var env = info.Environment;
            env["DINOTAME_DATA"] = temp.FullName;
            env["DINOTAME_ADMIN_KEY"] = Guid.NewGuid().ToString("N");
            env["DINOTAME_STREAMERBOT_KEY"] = Guid.NewGuid().ToString("N");
            env["DINOTAME_VIEWER_KEY"] = key;
            env["VIEWER_KEYS"] = Path.Combine(temp.FullName, "keys");
            env["TWITCH_VIEWER_CLIENT_ID"] = env["TWITCH_VIEWER_CLIENT_SECRET"] = "mock";
            env["VIEWER_PUBLIC_URL"] = "https://" + host;
            env["DINOTAME_INTERNAL_URL"] = "http://127.0.0.1:5178";
            env["Logging__LogLevel__Default"] = "Warning";
            return Process.Start(info)!;
        }
        var players = new PlayerStore(new DinoTameDatabase(Path.Combine(temp.FullName,"dinotame.db")));
        foreach (var id in new[]{"111","222"})
        {
            players.TryCreate(new Player(id,"mock"+id,"Test"+id,100));
            players.TryUpdate(new PlayerSnapshot(1,players.Read(id)!.Player,
                [new Dino(Guid.NewGuid(),id=="111"?"Rex":"Spino",50)]));
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var server = Start("DinoTame.Server");
        using var viewer = Start("DinoTame.Viewer");
        try
        {
            using var api = new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false});
            using var game = new HttpClient();
            api.BaseAddress = new Uri("http://127.0.0.1:5180");
            api.DefaultRequestHeaders.Host = host;
            game.BaseAddress = new Uri("http://127.0.0.1:5178");
            game.DefaultRequestHeaders.Authorization = new("Bearer",key);
            for(int i=0;i<60;i++)
            {
                if(server.HasExited || viewer.HasExited) throw new Exception("Start fehlgeschlagen");
                try { await game.GetAsync("/"); await api.GetAsync("/"); break; }
                catch(HttpRequestException){await Task.Delay(150);}
            }
            async Task<string> Check(HttpClient client,string path,int status,bool post=false)
            {
                using var response = post ? await client.PostAsync(path,null) : await client.GetAsync(path);
                if((int)response.StatusCode!=status) throw new Exception($"{path}: {response.StatusCode}");
                return await response.Content.ReadAsStringAsync();
            }
            await Check(api,"/",200);
            await Check(api,"/auth/twitch/callback?code=fake&state=wrong",302);
            await Check(api,"/api/me",401);
            await Check(api,"/auth/logout",403,true);
            await Check(api,"/internal/viewer/players/111",404);
            await Check(api,"/api/me/222",404);
            await Check(game,"/settings",401);
            await Check(game,"/players",401,true);
            await Check(game,"/integrations/streamerbot/watch-time",401,true);
            var payload = await Check(game,"/internal/viewer/players/111",200);
            var rules = new ChatSettingsStore(new DinoTameDatabase(Path.Combine(temp.FullName,"dinotame.db"))).Read().Rules;
            var commands = System.Text.Json.JsonDocument.Parse(payload).RootElement.GetProperty("commands");
            foreach (var command in commands.EnumerateObject())
                if (rules.FindCommand(command.Value.GetString()!)?.Command.ToString().ToLowerInvariant() != command.Name)
                    throw new Exception("Chatparser");
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var dp = DataProtectionProvider.Create(temp.CreateSubdirectory("keys"),b=>b.SetApplicationName("DinoTame.Viewer"));
            var format = new TicketDataFormat(dp.CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware","session","v2"));
            foreach(var id in new[]{"111","222","333"})
            {
                var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",id),new Claim("session",id)],"session"));
                var ticket = new AuthenticationTicket(principal,new AuthenticationProperties {ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(2)},"session");
                api.DefaultRequestHeaders.Remove("Cookie");
                api.DefaultRequestHeaders.Add("Cookie","__Host-DinoTame="+format.Protect(ticket));
                await Check(api,"/api/me?id=222",400);
                var body = await Check(api,"/api/me",200);
                if(body.Contains("watch",StringComparison.OrdinalIgnoreCase)||body.Contains("revision")||
                    body.Contains("Rex")!=(id=="111")||body.Contains("Spino")!=(id=="222")||
                    body.Contains("player")!=(id!="333")) throw new Exception("Datenabgrenzung");
            }
            server.Kill();server.WaitForExit();
            await Check(api,"/api/me",503);
            api.DefaultRequestHeaders.Add("Origin","https://"+host);
            api.DefaultRequestHeaders.Add("X-Logout","1");
            await Check(api,"/auth/logout",204,true);
            Console.WriteLine("Viewer HTTP OK");
        }
        finally
        {
            foreach(var p in new[]{viewer,server}) { if(!p.HasExited)p.Kill();p.WaitForExit(); }
            temp.Delete(true);
        }
    }
}
