namespace DinoTame.Core;

public sealed record BackupInfo(string Name, string Kind, DateTimeOffset Created, long Bytes);
public sealed record BackupStatus(string Folder, int IntervalMinutes, int Keep, string? Error, BackupInfo[] Files);
public sealed record GameEvent(long Id, DateTimeOffset At, string Category, string? UserId, string? Login,
    string? DinoId, string Message);
public sealed record EventPage(GameEvent[] Items, bool HasMore, string[] Categories);
