using DinoTame.Core;

namespace DinoTame.Storage;

public sealed record BossStatus(string Boss, int Rank, int Tier, string Difficulty, long DeadlineUnixMs,
    int Registered, int Limit, int Eligible, int Players, int? WinPercent, int Trials, int RewardXp);

public sealed class BossStatusStore(DinoTameDatabase database, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim gate = new(1, 1);
    private sealed record Snapshot(long Deadline, string Boss, Rules Game, ChatSettingsSnapshot Chat,
        int Registered, (string User, Dino Dino)[] Team);
    private Snapshot? previous;
    private int wins;

    private Snapshot? Read()
    {
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        var chat = ChatSettingsStore.Read(db, tx);
        if (chat.Rules.ChannelId.Length == 0) return null;
        long now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var (deadline, state) = new Arena(db, tx, chat.Rules, now).Read();
        if (deadline <= now || state is not { Boss: not null, Game: not null }) return null;
        var owners = state.Entries.Select(e => e.User).Distinct()
            .ToDictionary(user => user, user => PlayerStore.Read(db, tx, user));
        var team = new List<(string, Dino)>();
        foreach (var e in state.Entries)
        {
            var dino = owners[e.User]?.Dinos.SingleOrDefault(d => d.Id == e.DinoId);
            if (dino != null && Duel.Eligible(dino)) team.Add((e.User, dino));
        }
        return new(deadline, state.Boss, state.Game, chat, state.Entries.Length, team.ToArray());
    }

    public async Task<BossStatus?> GetAsync(CancellationToken cancellation = default)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            // Release the database snapshot before running any fights.
            var s = Read();
            if (s == null) { previous = null; return null; }
            const int trials = 100;
            if (s.Team.Length > 0 && (previous == null || previous.Deadline != s.Deadline ||
                previous.Boss != s.Boss || previous.Game != s.Game || previous.Chat.Revision != s.Chat.Revision ||
                !previous.Team.SequenceEqual(s.Team)))
            {
                var seeds = new Random(42);
                int victories = 0;
                for (int i = 0; i < trials; i++)
                    if (Duel.Raid(s.Boss, s.Team, s.Chat.Rules, s.Game, new Random(seeds.Next()), cancellation).Won)
                        victories++;
                wins = victories;
                previous = s;
            }
            if (time.GetUtcNow().ToUnixTimeMilliseconds() >= s.Deadline) return null;
            var rank = BossRank.All[s.Boss];
            return new(s.Boss, rank.Rank, rank.Tier, rank.Difficulty, s.Deadline, s.Registered,
                s.Game.BossDinoLimit, s.Team.Length, s.Team.Select(t => t.User).Distinct().Count(),
                s.Team.Length == 0 ? null : wins * 100 / trials, s.Team.Length == 0 ? 0 : trials,
                rank.RewardXp(s.Chat.Rules));
        }
        finally { gate.Release(); }
    }
}
