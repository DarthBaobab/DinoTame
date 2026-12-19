"""HTTP integration tests called by verify_server.py against its isolated test server."""
from concurrent.futures import ThreadPoolExecutor
from copy import deepcopy
from urllib.parse import urlencode


def edit(snapshot):
    player = snapshot["player"]
    return dict(revision=snapshot["revision"], login=player["login"], displayName=player["displayName"],
                eggPaste=player["eggPaste"], meat=player["meat"], dinos=deepcopy(snapshot["dinos"]))


def read(request, user_id):
    status, snapshot = request(path="/players/" + user_id)
    assert status == 200, (status, snapshot)
    return snapshot


def expect(request, status, **arguments):
    actual, body = request(**arguments)
    assert actual == status, (arguments.get("path"), actual, body)
    return body


def verify_players(request):
    create = dict(twitchUserId="60100", login="Alpha_Name", displayName="Älpha")
    seed = read(request, "12345")
    for path, method, payload in [
        ("/players", "GET", None), ("/players/12345", "GET", None),
        ("/players", "POST", create), ("/players/12345", "PUT", edit(seed))
    ]:
        expect(request, 401, path=path, method=method, payload=payload, authorized=False)
    expect(request, 404, path="/players/60100")

    alpha = expect(request, 201, path="/players", method="POST", payload=create)
    assert alpha["revision"] == 1 and alpha["dinos"] == []
    assert alpha["player"] == dict(create, eggPaste=1000, meat=0, streamerBotWatchMinutes=0)
    expect(request, 409, path="/players", method="POST", payload=dict(create, displayName="Überschreiben"))
    assert read(request, "60100") == alpha
    beta = expect(request, 201, path="/players", method="POST",
                  payload=dict(twitchUserId="60200", login="alpha_name", displayName="Beta"))
    expect(request, 201, path="/players", method="POST",
           payload=dict(twitchUserId="60300", login="spare_name", displayName="Rare_100% 'Räx'"))

    def search(**query):
        return expect(request, 200, path="/players?" + urlencode(query))

    page = search(offset=0, limit=2)
    assert [item["player"]["twitchUserId"] for item in page["items"]] == ["60100", "60200"]
    assert page["hasMore"] and page["offset"] == 0 and page["limit"] == 2
    page = search(offset=2, limit=2)
    assert [item["player"]["twitchUserId"] for item in page["items"]] == ["60300", "12345"]
    assert not page["hasMore"]
    assert search(offset=100)["items"] == []
    assert search(q="  ALPHA_NAME  ")["items"] == [
        dict(revision=1, player=alpha["player"], dinoCount=0),
        dict(revision=1, player=beta["player"], dinoCount=0)]
    assert search(q="ÄLPHA")["items"][0]["player"]["twitchUserId"] == "60100"
    assert search(q="RÄX")["items"][0]["player"]["twitchUserId"] == "60300"
    assert len(search(q="%")["items"]) == 1
    assert search(q="' OR 1=1 --")["items"] == []
    assert search(q="60100")["items"][0]["player"]["twitchUserId"] == "60100"
    for query in ["limit=0", "limit=-1", "limit=101", "limit=no", "offset=-1", "offset=2147483648", "q=" + "x" * 129]:
        expect(request, 400, path="/players?" + query)
    for user_id in ["0", "0123", "abc", "1" * 33]:
        expect(request, 400, path="/players/" + user_id)
    expect(request, 404, path="/players/99999")

    for field in create:
        missing = dict(create)
        del missing[field]
        expect(request, 400, path="/players", method="POST", payload=missing)
    for payload in [None, [], dict(create, twitchUserId="bad"), dict(create, displayName=None),
                    dict(create, displayName="\0Name"),
                    dict(create, streamerBotWatchMinutes=100), dict(create, eggPaste=100)]:
        expect(request, 400, path="/players", method="POST", payload=payload)

    original_edit = edit(alpha)
    for field in original_edit:
        missing = dict(original_edit)
        del missing[field]
        expect(request, 400, path="/players/60100", method="PUT", payload=missing)
    for payload in [None, [], dict(original_edit, revision=0), dict(original_edit, revision=9223372036854775807),
                    dict(original_edit, eggPaste=-1), dict(original_edit, meat=-1),
                    dict(original_edit, meat=9223372036854775808), dict(original_edit, meat="many"),
                    dict(original_edit, login=None), dict(original_edit, displayName="  "),
                    dict(original_edit, dinos=None), dict(original_edit, dinos=[None]),
                    dict(original_edit, twitchUserId="60200"), dict(original_edit, streamerBotWatchMinutes=99)]:
        expect(request, 400, path="/players/60100", method="PUT", payload=payload)
    assert read(request, "60100") == alpha
    expect(request, 404, path="/players/99999", method="PUT", payload=original_edit)
    expect(request, 400, path="/players/0", method="PUT", payload=original_edit)

    rex = dict(id="10000000-0000-0000-0000-000000000001", species="Rex", tameLevel=150,
               hpPercent=52.5, deadMinutes=0, earnedLevels=2, xp=31)
    dead_rex = dict(rex, id="10000000-0000-0000-0000-000000000002", hpPercent=0, deadMinutes=60)
    for dino in [dict(rex, hpPercent=101), dict(rex, tameLevel=0), dict(rex, id="not-a-guid"), dict(rex, xp=-1),
                 dict(rex, species="\0Rex")]:
        expect(request, 400, path="/players/60100", method="PUT", payload=dict(original_edit, dinos=[dino]))
    expect(request, 400, path="/players/60100", method="PUT", payload=dict(original_edit, dinos=[rex, rex]))
    alpha_edit = dict(original_edit, login="renamed_alpha", displayName="Neuer Älpha", eggPaste=25, meat=9,
                      dinos=[rex, dead_rex])
    alpha = expect(request, 200, path="/players/60100", method="PUT", payload=alpha_edit)
    assert alpha["revision"] == 2 and alpha["player"]["eggPaste"] == 25 and len(alpha["dinos"]) == 2
    assert alpha["dinos"][0]["level"] == 152 and read(request, "60100") == alpha
    expect(request, 409, path="/players/60100", method="PUT", payload=dict(original_edit, meat=999, dinos=[]))
    assert read(request, "60100") == alpha
    summary = search(q="renamed_alpha")["items"][0]
    assert summary == dict(revision=2, player=alpha["player"], dinoCount=2)

    own_dino = dict(rex, id="20000000-0000-0000-0000-000000000001", species="Dodo", tameLevel=20)
    beta = expect(request, 200, path="/players/60200", method="PUT", payload=dict(edit(beta), dinos=[own_dino]))
    fresh_dino = dict(rex, id="20000000-0000-0000-0000-000000000002")
    problem = expect(request, 409, path="/players/60200", method="PUT",
                     payload=dict(edit(beta), meat=999, dinos=[fresh_dino, rex]))
    assert problem["title"] == "Sammlungskonflikt"
    assert read(request, "60200") == beta and read(request, "60100") == alpha

    def concurrent_save(meat):
        return request(path="/players/60100", method="PUT", payload=dict(edit(alpha), meat=meat))

    with ThreadPoolExecutor(max_workers=2) as executor:
        results = list(executor.map(concurrent_save, [10, 20]))
    assert sorted(status for status, _ in results) == [200, 409]
    alpha = next(snapshot for status, snapshot in results if status == 200)
    assert alpha["revision"] == 3 and read(request, "60100") == alpha
    alpha = expect(request, 200, path="/players/60100", method="PUT",
                   payload=dict(edit(alpha), dinos=[alpha["dinos"][1]]))
    assert alpha["revision"] == 4 and len(alpha["dinos"]) == 1

    assert seed["player"]["streamerBotWatchMinutes"] == 4321
    expect(request, 400, path="/players/12345", method="PUT",
           payload=dict(edit(seed), streamerBotWatchMinutes=0))
    seed_after = expect(request, 200, path="/players/12345", method="PUT", payload=dict(edit(seed), eggPaste=1))
    assert seed_after["revision"] == 2 and seed_after["player"]["streamerBotWatchMinutes"] == 4321
    assert seed_after["dinos"] == seed["dinos"]  # Saving does not apply watch time or healing.
    return {user_id: read(request, user_id) for user_id in ["12345", "60100", "60200", "60300"]}


def verify_players_after_restart(request, expected):
    for user_id, snapshot in expected.items():
        assert read(request, user_id) == snapshot
    page = expect(request, 200, path="/players?limit=100")
    assert len(page["items"]) == 4 and not page["hasMore"]
