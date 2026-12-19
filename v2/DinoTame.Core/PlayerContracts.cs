using System.Text.Json.Serialization;

namespace DinoTame.Core;

public sealed record PlayerSummary(long Revision, Player Player, int DinoCount);
public sealed record PlayerSearchResult(IReadOnlyList<PlayerSummary> Items, int Offset, int Limit, bool HasMore);

// Administration requests deliberately exclude the externally supplied Streamer.bot watch time.
// Reject unknown fields so clients cannot mistake an ignored watch-time edit for a successful import.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreatePlayerRequest(
    [property: JsonRequired] string TwitchUserId,
    [property: JsonRequired] string Login,
    [property: JsonRequired] string DisplayName);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdatePlayerRequest(
    [property: JsonRequired] long Revision,
    [property: JsonRequired] string Login,
    [property: JsonRequired] string DisplayName,
    [property: JsonRequired] long EggPaste,
    [property: JsonRequired] long Meat,
    [property: JsonRequired] IReadOnlyList<Dino> Dinos);
