using System.Text.Json;
using System.Text.Json.Nodes;
using DinoTame.Admin;
using DinoTame.Core;

internal static class ProfileTests
{
    public static void Run()
    {
        static void Check(bool value, string name)
        {
            if (!value) throw new Exception("Profile: " + name);
        }
        var chat = ChatRules.Defaults() with { ChannelId = "987654321", ManualTaming = true };
        var bundle = new SettingsBundle(new(3, new Rules()), new(7,chat));
        var profile = BalanceProfile.Capture("Frühling",bundle);
        var folder = Directory.CreateTempSubdirectory("dinotame-profiles-");
        var path = Path.Combine(folder.FullName,"test.json");
        try
        {
            profile.Write(path,false);
            string json = File.ReadAllText(path);
            Check(!json.Contains(chat.ChannelId) && !json.Contains("revision"),"Keine Kanalbindung oder Revision");
            var read = BalanceProfile.Read(path);
            Check(read.Name == profile.Name && ProfileChange.Compare(bundle,read.Prepare(bundle,true)).Count == 0,
                "Unveränderter Rundlauf");
            var templates = BalanceProfile.Templates();
            foreach (var template in templates) template.Validate();
            var target = templates[1].Prepare(bundle,false);
            Check(target.Chat.Rules.ManualTaming && target.Chat.Rules.ChannelId == chat.ChannelId &&
                target.Chat.Rules.LegendaryXp == 4800 && target.Chat.Rules.ArenaBonus == 50, "Event mit unveränderten Befehlen");
            Check(ProfileChange.Compare(bundle,target).Count == 8,"Alle XP-Unterschiede");
            var changed = profile with
            {
                Game = profile.Game with { HourlyPaste = 75 },
                Chat = profile.Chat with
                {
                    ManualTaming = false,
                    Abilities = chat.Abilities.Select(a => a.Boss == "Dragon" ? a with { Power = 42 } : a).ToArray(),
                    Commands = chat.Commands.Select(c => c.Command == GameCommand.Hunt ?
                        c with { MinimumRole = ChatRole.Moderator, Trigger = "!jagd" } : c).ToArray()
                }
            };
            Check(ProfileChange.Compare(bundle,changed.Prepare(bundle,false)).Count == 2 &&
                ProfileChange.Compare(bundle,changed.Prepare(bundle,true)).Count == 5,"Optionale Befehle und Rollen");
            try { changed.Write(path,false); throw new Exception("Überschreiben ohne Freigabe"); }
            catch (IOException) { }
            Check(File.ReadAllText(path) == json,"Bestehende Datei unverändert");
            changed.Write(path,true);
            Check(BalanceProfile.Read(path).Game.HourlyPaste == 75,"Profil ersetzen");
            void RejectFile(string content)
            {
                File.WriteAllText(path, content);
                try { BalanceProfile.Read(path); }
                catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException) { return; }
                throw new Exception("Ungültiges Profil akzeptiert");
            }
            foreach (var edit in new Action<JsonNode>[] {
                n => n["version"] = 2, n => n["adminKey"] = "test", n => n["chat"]!["channelId"] = "555",
                n => n["game"]!.AsObject().Remove("hourlyPaste"), n => n["chat"]!["bossChance"] = 101,
                n => n["chat"]!["commands"]!.AsArray().RemoveAt(0), n => n["game"]!["bossDinoLimit"] = 0 })
            {
                var invalid = JsonNode.Parse(json)!;
                edit(invalid);
                RejectFile(invalid.ToJsonString());
            }
            RejectFile("{");
            RejectFile(json.Insert(1, "\"version\":1,"));
            RejectFile(new string(' ', 262145));
            Console.WriteLine("Profile: Import, Export, Vorlagen, Vergleich, Rollen und Dateiprüfung erfolgreich.");
        }
        finally { File.Delete(path); folder.Delete(); }
    }
}
