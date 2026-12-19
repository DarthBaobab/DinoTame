namespace DinoTame.Core;

public record DashboardRound(string Title, long? Deadline, string[] Participants, string Details);
public record DashboardData(string Channel, long ServerTime, int Players, int Dinos, int Species, int Dead,
    DashboardRound? Encounter, DashboardRound? Arena, long PauseUntil, string EncounterKey, string ArenaKey,
    string? Challenge, long ChallengeUntil);
public record DashboardView(DashboardData Data, ChatConnectionStatus Twitch, int? WinPercent);
public record EventRequest(string Channel, string Action, string Key, string? Target = null, int Level = 0);
public record EventReply(bool Applied, string Message);
