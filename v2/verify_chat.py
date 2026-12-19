"""Automated loopback checks for chat configuration and read-only preview. No Twitch connection."""
from copy import deepcopy
from uuid import uuid4
from verify_players import expect, read


def verify_chat_api(request, import_key):
    expect(request, 401, path="/chat/connection", authorized=False)
    expect(request, 401, path="/chat/connection", token=import_key)
    assert expect(request, 200, path="/chat/connection") == dict(enabled=False, state="disabled")
    expect(request, 401, path="/chat/settings", authorized=False)
    expect(request, 401, path="/chat/settings", token=import_key)
    initial = expect(request, 200, path="/chat/settings")
    assert initial["revision"] == 1 and initial["rules"]["channelId"] == ""
    assert len(initial["rules"]["commands"]) == 27
    assert len(initial["rules"]["abilities"]) == 12
    for field, value in [("chance",101), ("duration",0), ("interval",-1), ("power",101), ("threshold",0), ("boss","Unknown")]:
        invalid = deepcopy(initial)
        invalid["rules"]["abilities"][0][field] = value
        expect(request, 400, path="/chat/settings", method="PUT", payload=invalid)
    for field in ("arenaSeconds", "arenaCost", "arenaPause", "arenaWin", "arenaBonus", "arenaLoss",
                  "bossChance", "miniXp", "gammaXp", "betaXp", "alphaXp", "legendaryXp"):
        invalid = deepcopy(initial)
        invalid["rules"][field] = -1
        expect(request, 400, path="/chat/settings", method="PUT", payload=invalid)
    assert initial["rules"]["huntCost"] == 1 and initial["rules"]["hpPerMeat"] == 250
    for key, value in [("huntCost", -1), ("hpPerMeat", 0)]:
        bad = deepcopy(initial)
        bad["rules"][key] = value
        expect(request, 400, path="/chat/settings", method="PUT", payload=bad)
    updated = deepcopy(initial)
    assert initial["rules"]["legendaryXp"] == 2400
    updated["rules"]["legendaryXp"] = 3100
    updated["rules"]["alphaXp"] = 1111
    updated["rules"]["abilities"][0]["chance"] = 37
    updated["rules"]["channelId"] = "999"
    feed = next(command for command in updated["rules"]["commands"] if command["command"] == "Feed")
    assert not feed["allowOffline"]
    feed["minimumRole"] = "Moderator"
    saved = expect(request, 200, path="/chat/settings", method="PUT", payload=updated)
    assert saved["revision"] == 2
    expect(request, 409, path="/chat/settings", method="PUT", payload=initial)
    for changed in [dict(saved, revision=0), dict(saved, revision=9223372036854775807), dict(saved, rules=None)]:
        expect(request, 400, path="/chat/settings", method="PUT", payload=changed)
    for name, value in [("trigger", "!bad name"), ("cooldownSeconds", -1), ("cooldownSeconds", 3601),
                        ("minimumRole", "SuperUser"), ("minimumRole", 99), ("command", "ExecuteAnything")]:
        invalid = deepcopy(saved)
        invalid["rules"]["commands"][0][name] = value
        expect(request, 400, path="/chat/settings", method="PUT", payload=invalid)
    invalid = deepcopy(saved)
    invalid["rules"]["commands"][1]["trigger"] = invalid["rules"]["commands"][0]["trigger"].upper()
    expect(request, 400, path="/chat/settings", method="PUT", payload=invalid)
    invalid = deepcopy(saved)
    del invalid["rules"]["commands"][0]["allowOffline"]
    expect(request, 400, path="/chat/settings", method="PUT", payload=invalid)
    invalid = deepcopy(saved)
    invalid["rules"]["commands"].pop()
    expect(request, 400, path="/chat/settings", method="PUT", payload=invalid)
    assert expect(request, 200, path="/chat/settings") == saved

    before = read(request, "60100")  # Existing fixture has a dead Rex and 10 or 20 meat.
    dino = before["dinos"][0]
    message = dict(messageId=str(uuid4()), channelId="999", twitchUserId="60100", login="renamed_alpha",
                   displayName="Neuer Älpha", text="!fleisch", isLive=True, role="Viewer")

    def preview(message_value, rules=None, expected=200):
        return expect(request, expected, path="/chat/preview", method="POST",
                      payload=dict(rules=saved["rules"] if rules is None else rules, message=message_value))

    expect(request, 401, path="/chat/preview", method="POST", payload=dict(rules=saved["rules"], message=message), token=import_key)
    reply = preview(message)
    assert reply["status"] == "replied" and not reply["wouldChangePlayer"]
    message["text"] = "!dinostart"
    assert not preview(message)["wouldChangePlayer"]
    unknown = dict(message, twitchUserId="99999", login="neuer", displayName="Neuer")
    assert preview(unknown)["wouldChangePlayer"]
    expect(request, 404, path="/players/99999")
    message["text"] = "!fuettern " + dino["id"] + " 1"
    assert preview(message)["status"] == "denied"
    moderator = dict(message, role="Moderator")
    assert preview(moderator)["status"] == "invalid"  # The fixture dinosaur is dead.
    assert preview(dict(moderator, isLive=False))["status"] == "denied"
    assert preview(dict(message, text="Hallo"))["status"] == "ignored"
    assert preview(dict(message, text="!unbekannt"))["reply"] is None
    assert preview(dict(message, text="!dinohilfe"))["reply"].find("!fuettern") == -1
    for invalid in [None, dict(message, role="Owner"), dict(message, channelId="invalid"), dict(message, text=None),
                    dict(message, twitchUserId="invalid"), dict(message, secretAdmin=True)]:
        preview(invalid, expected=400)
    assert read(request, "60100") == before
    assert expect(request, 200, path="/chat/settings") == saved
    expect(request, 404, path="/chat/messages", method="POST", payload=message)
    return saved
