using System.Text.Json.Serialization;

namespace DinoTame.Core;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WatchTimeImport(
    [property: JsonRequired] Guid SourceId,
    [property: JsonRequired] long Sequence,
    [property: JsonRequired] string TwitchUserId,
    [property: JsonRequired] string Login,
    [property: JsonRequired] string DisplayName,
    [property: JsonRequired] long CounterSeconds,
    [property: JsonRequired] bool IsLive)
{
    public void Validate()
    {
        if (SourceId == Guid.Empty) throw new ArgumentException("Die Streamer.bot-Quelle benötigt eine feste ID.", nameof(SourceId));
        if (Sequence < 1) throw new ArgumentOutOfRangeException(nameof(Sequence));
        ArgumentOutOfRangeException.ThrowIfNegative(CounterSeconds);
        new Player(TwitchUserId, Login, DisplayName).Validate();
    }
}

public sealed record WatchTimeImportResult(string Status, long AcceptedSequence, long CounterSeconds,
    long CreditedMinutes, long TotalCreditedMinutes, long PlayerRevision);
