using System.Text.Json;

namespace DinoTame.Core;

public record BossUnit(string Name, int Health, int Damage);
public record BossResult(bool Won, Dino[] Team, int Rounds, int Reward, IReadOnlyDictionary<string,int> Activations);

public static partial class Duel
{
    public static readonly IReadOnlyDictionary<string,BossUnit[]> Bosses = LoadBosses();

    private static Dictionary<string,BossUnit[]> LoadBosses()
    {
        using var stream = typeof(Duel).Assembly.GetManifestResourceStream("WildDinos.json")!;
        using var data = JsonDocument.Parse(stream);
        var groups = new Dictionary<string,List<BossUnit>>();
        foreach (var row in data.RootElement.EnumerateArray())
        {
            string group = row.GetProperty("Boss").ToString().Trim();
            if (group.Length == 0) continue;
            var stats = row.GetProperty("Stats");
            int Base(string key)
            {
                var value = stats.GetProperty(key);
                return value.GetProperty("Base").GetInt32() + value.GetProperty("Wild").GetInt32();
            }
            if (!groups.TryGetValue(group, out var units)) groups[group] = units = [];
            units.Add(new(row.GetProperty("Name").GetString()!, Base("Health"), Base("Damage")));
        }
        return groups.ToDictionary(g => g.Key, g => g.Value.ToArray());
    }

    public static BossResult Raid(string group, (string User,Dino Dino)[] team, ChatRules rules, Rules game, Random dice,
        CancellationToken cancellation = default)
    {
        rules.Validate();
        game.Validate();
        if (team.Length == 0 || team.Any(t => !Eligible(t.Dino))) throw new ArgumentException("Kein gültiges Team.");
        var entries = team.Select(t => new Entry(t.User,t.Dino.Id)).ToArray();
        var enemies = Bosses[group];
        var life = enemies.Select(e => (double)game.BossHealth(e.Health,entries)).ToArray();
        var full = life.ToArray();
        var skills = rules.Abilities.ToDictionary(a => a.Boss);
        var activeUntil = new int[enemies.Length];
        var stunnedUntil = new int[team.Length];
        var effects = new Dictionary<(int Source,int Target),(int Until,double Damage)>();
        var spiders = new List<(int Until,double Health,double Damage)>();
        var activations = new Dictionary<string,int>();
        var max = team.Select(t => Stat(t.Dino,"Health")).ToArray();
        var dodge = team.Select(t => DodgeChance(t.Dino)).ToArray();
        var extra = team.Select(t => ExtraAttackChance(t.Dino)).ToArray();
        var hp = team.Select((t,i) => max[i]*(double)t.Dino.HpPercent/100).ToArray();
        var fighters = Enumerable.Range(0,team.Length).ToList();
        var bosses = Enumerable.Range(0,enemies.Length).ToList();
        double Crit() => dice.NextDouble()*100 < rules.CritPercent ? rules.CritMultiplier : 1;
        int rounds = 0;
        while (fighters.Count > 0 && bosses.Count > 0 && rounds < 10000)
        {
            cancellation.ThrowIfCancellationRequested();
            rounds++;
            spiders.RemoveAll(s => s.Until < rounds);
            bool Trigger(int j, BossAbility skill)
            {
                if (skill.Chance == 0 || (rounds-1) % skill.Interval != 0
                    || life[j]*100 > full[j]*skill.Threshold
                    || (skill.Chance < 100 && dice.NextDouble()*100 >= skill.Chance)) return false;
                activations[skill.Boss] = activations.GetValueOrDefault(skill.Boss) + 1;
                return true;
            }
            foreach (int j in bosses)
            {
                string name = enemies[j].Name;
                if (name is not ("Overseer" or "Steinbjörn" or "Forest Titan" or "King Titan" or "Hati" or "Sköll" or "Attack Drone")) continue;
                if (name == "Overseer" && !bosses.Any(k => enemies[k].Name == "Defense Unit")) continue;
                if (name is "Hati" or "Sköll" && bosses.Any(k => k != j && enemies[k].Name is "Hati" or "Sköll")) continue;
                var skill = skills[name];
                if (Trigger(j,skill)) activeUntil[j] = rounds + skill.Duration - 1;
                if (name == "Forest Titan" && activeUntil[j] >= rounds)
                    life[j] = Math.Min(full[j],life[j]+full[j]*skill.Power/100d);
            }
            foreach (var (key,effect) in effects.ToArray())
            {
                if (rounds > effect.Until || hp[key.Target] <= 0) { effects.Remove(key); continue; }
                hp[key.Target] -= effect.Damage;
                if (hp[key.Target] <= 0) fighters.Remove(key.Target);
            }
            if (fighters.Count == 0) break;
            foreach (int i in fighters)
            {
                if (stunnedUntil[i] >= rounds) continue;
                var d = team[i].Dino;
                int hits = dice.NextDouble() < extra[i] ? 2 : 1;
                for (int h = 0; h < hits && bosses.Count > 0; h++)
                {
                    int slot = dice.Next(bosses.Count + spiders.Count);
                    double damage = Stat(d,"Damage")*Crit();
                    if (slot >= bosses.Count)
                    {
                        int index = slot - bosses.Count;
                        var spider = spiders[index];
                        if (spider.Health <= damage) spiders.RemoveAt(index);
                        else spiders[index] = (spider.Until,spider.Health-damage,spider.Damage);
                        continue;
                    }
                    int target = bosses[slot];
                    string name = enemies[target].Name;
                    if (activeUntil[target] >= rounds && (name == "Steinbjörn" ||
                        name == "Overseer" && bosses.Any(k => enemies[k].Name == "Defense Unit")))
                        damage *= 1 - skills[name].Power/100d;
                    life[target] -= damage;
                    if (life[target] <= 0) bosses.Remove(target);
                }
                if (bosses.Count == 0) break;
            }
            if (bosses.Count == 0) break;
            foreach (var spider in spiders)
            {
                int victim = fighters[dice.Next(fighters.Count)];
                hp[victim] -= spider.Damage;
                if (hp[victim] <= 0) fighters.Remove(victim);
                if (fighters.Count == 0) break;
            }
            if (fighters.Count == 0) break;
            foreach (int j in bosses)
            {
                var enemy = enemies[j];
                int target = enemy.Name == "Attack Drone" && activeUntil[j] >= rounds
                    ? fighters.MinBy(i => hp[i]/max[i]) : fighters[dice.Next(fighters.Count)];
                if (dice.NextDouble() >= dodge[target])
                {
                    double boost = activeUntil[j] >= rounds && enemy.Name is "Hati" or "Sköll" or "King Titan"
                        ? 1 + skills[enemy.Name].Power/100d : 1;
                    hp[target] -= enemy.Damage*Crit()*boost;
                    if (hp[target] > 0 && enemy.Name is "Dragon" or "Beyla" or "Megapithecus" or "Ice Titan" or "Broodmother Lysrix")
                    {
                        var skill = skills[enemy.Name];
                        if (Trigger(j,skill))
                        {
                            if (enemy.Name is "Megapithecus" or "Ice Titan")
                                stunnedUntil[target] = Math.Max(stunnedUntil[target], rounds + skill.Duration);
                            else if (enemy.Name == "Broodmother Lysrix")
                                spiders.Add((rounds + skill.Duration,full[j]*.005,enemy.Damage*skill.Power/100d));
                            else
                                effects[(j,target)] = (rounds + skill.Duration, enemy.Damage*skill.Power/100d);
                        }
                    }
                }
                if (hp[target] <= 0) fighters.Remove(target);
                if (fighters.Count == 0) break;
            }
        }
        bool won = bosses.Count == 0;
        int reward = won ? BossRank.All[group].RewardXp(rules) : 0;
        return new(won,team.Select((t,i) => Finish(t.Dino,hp[i],max[i],reward,game)).ToArray(),rounds,reward,activations);
    }
}
