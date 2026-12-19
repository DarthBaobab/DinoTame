"""HTTP integration tests for the separate Streamer.bot import route."""
from concurrent.futures import ThreadPoolExecutor
from copy import deepcopy
from math import isclose
from uuid import uuid4
from verify_players import edit, expect, read


def verify_watch_time(request, import_key):
    path = "/integrations/streamerbot/watch-time"
    player_id = "90300"
    expect(request, 201, path="/players", method="POST",
           payload=dict(twitchUserId=player_id, login="watch_spieler", displayName="WatchSpieler"))
    first = read(request, player_id)
    rex = dict(id="30000000-0000-0000-0000-000000000001", species="Rex", tameLevel=150,
               hpPercent=50, deadMinutes=0, earnedLevels=2, xp=31)
    dodo = dict(rex, id="30000000-0000-0000-0000-000000000002", species="Dodo", hpPercent=0, deadMinutes=1439)
    before = expect(request, 200, path="/players/" + player_id, method="PUT",
                    payload=dict(edit(first), eggPaste=10, meat=20, dinos=[rex, dodo]))
    sample = dict(sourceId=str(uuid4()), sequence=1, twitchUserId=player_id, login="twitch_name",
                  displayName="TwitchName", counterSeconds=720000, isLive=True)

    def deliver(payload, expected=200, token=import_key):
        return expect(request, expected, path=path, method="POST", payload=payload, token=token)

    expect(request, 401, path=path, method="POST", payload=sample)  # Admin key cannot import.
    expect(request, 401, path="/settings", token=import_key)
    expect(request, 401, path="/players", token=import_key)
    expect(request, 401, path=path, method="POST", payload=sample, authorized=False)
    for field in sample:
        missing = dict(sample)
        del missing[field]
        deliver(missing, expected=400)
    for invalid in [None, dict(sample, sourceId="00000000-0000-0000-0000-000000000000"),
                    dict(sample, counterSeconds=-1), dict(sample, sequence=0), dict(sample, isLive="yes"),
                    dict(sample, meat=999), dict(sample, twitchUserId="invalid")]:
        deliver(invalid, expected=400)
    baseline = deliver(sample)
    assert baseline["status"] == "initialized" and baseline["creditedMinutes"] == 0
    initialized = read(request, player_id)
    assert initialized["player"]["streamerBotWatchMinutes"] == 12000
    assert initialized["dinos"] == before["dinos"]
    duplicate = deliver(sample)
    assert duplicate["status"] == "duplicate" and duplicate["playerRevision"] == initialized["revision"]
    deliver(dict(sample, counterSeconds=sample["counterSeconds"] + 1), expected=409)
    deliver(dict(sample, sourceId=str(uuid4()), twitchUserId="90301"), expected=409)
    expect(request, 404, path="/players/90301")

    sample.update(sequence=2, counterSeconds=720060)
    applied = deliver(sample)
    assert applied["creditedMinutes"] == 1 and applied["totalCreditedMinutes"] == 1
    regenerated = read(request, player_id)
    assert isclose(regenerated["dinos"][0]["hpPercent"], 50 + 5 / 60)
    assert regenerated["dinos"][1]["hpPercent"] == 100 and regenerated["dinos"][1]["deadMinutes"] == 0
    assert regenerated["player"]["meat"] == 20 and regenerated["player"]["eggPaste"] == 10
    assert regenerated["player"]["displayName"] == "WatchSpieler"  # Import does not overwrite admin names.
    expect(request, 409, path="/players/" + player_id, method="PUT", payload=dict(edit(before), meat=999))
    assert deliver(dict(sample, sequence=1, counterSeconds=999999))["status"] == "stale"
    assert read(request, player_id) == regenerated

    sample.update(sequence=3, counterSeconds=0)
    assert deliver(sample)["status"] == "reset"
    sample.update(sequence=4, counterSeconds=30)
    assert deliver(sample)["creditedMinutes"] == 0
    sample.update(sequence=5, counterSeconds=60)
    assert deliver(sample)["creditedMinutes"] == 1
    sample.update(sequence=6, counterSeconds=120, isLive=False)
    assert deliver(sample)["creditedMinutes"] == 0
    sample.update(sequence=7, counterSeconds=180, isLive=True)
    resumed = deliver(sample)
    assert resumed["status"] == "resumed" and resumed["creditedMinutes"] == 1
    sample.update(sequence=8, counterSeconds=240)
    assert deliver(sample)["creditedMinutes"] == 1

    unknown = dict(sample, twitchUserId="90302", sequence=9, counterSeconds=12345)
    assert deliver(unknown)["playerRevision"] == 1
    created = read(request, "90302")
    assert created["player"]["streamerBotWatchMinutes"] == 205 and created["dinos"] == []
    assert created["player"]["meat"] == 0 and created["player"]["eggPaste"] == 1000
    sample.update(sequence=10, counterSeconds=300)
    with ThreadPoolExecutor(max_workers=2) as executor:
        results = list(executor.map(deliver, [deepcopy(sample), deepcopy(sample)]))
    assert sum(result["creditedMinutes"] for result in results) == 1
    assert sorted(result["status"] for result in results) == ["applied", "duplicate"]
    assert all(result["totalCreditedMinutes"] == 5 for result in results)
    return dict(sample=deepcopy(sample), player=read(request, player_id), unknown=created)


def verify_watch_time_after_restart(request, import_key, expected):
    sample = expected["sample"]
    repeated = expect(request, 200, path="/integrations/streamerbot/watch-time", method="POST",
                      payload=sample, token=import_key)
    assert repeated["status"] == "duplicate" and repeated["creditedMinutes"] == 0
    assert read(request, sample["twitchUserId"]) == expected["player"]
    assert read(request, "90302") == expected["unknown"]
