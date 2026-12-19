"""Integration test for the published server. Run in v2 with a free port 5178."""
import json
import os
import secrets
import sqlite3
import subprocess
import tempfile
import time
from contextlib import closing, contextmanager
from urllib.request import Request, urlopen
from urllib.error import HTTPError, URLError
from verify_players import verify_players, verify_players_after_restart
from verify_watch_time import verify_watch_time, verify_watch_time_after_restart
from verify_chat import verify_chat_api

key = secrets.token_hex(32)
import_key = secrets.token_hex(32)
status_key = secrets.token_hex(32)


def request(payload=None, authorized=True, path="/settings", method=None, token=None):
    headers = {"Content-Type": "application/json"}
    if authorized:
        headers["Authorization"] = "Bearer " + (key if token is None else token)
    method = method or ("GET" if payload is None else "PUT")
    body = json.dumps(payload).encode() if payload is not None or method in ("POST", "PUT") else None
    req = Request("http://127.0.0.1:5178" + path, data=body, method=method, headers=headers)
    try:
        with urlopen(req, timeout=2) as res:
            return res.status, json.load(res)
    except HTTPError as exc:
        body = exc.read()
        try:
            return exc.code, json.loads(body) if body else None
        except ValueError:
            return exc.code, None


@contextmanager
def running(folder, enable_import=False, incomplete_twitch=False):
    env = dict(os.environ, DINOTAME_ADMIN_KEY=key, DINOTAME_DATA=folder,
               DINOTAME_BACKUP_DIR=os.path.join(folder, "backups"), DINOTAME_BACKUP_MINUTES="60", DINOTAME_BACKUP_KEEP="2",
               DINOTAME_BOSS_STATUS_KEY=status_key,
               DINOTAME_STREAMERBOT_KEY=import_key if enable_import else "",
               DINOTAME_TWITCH_ENABLED="1" if incomplete_twitch else "",
               DINOTAME_TWITCH_ACCESS_TOKEN="", DINOTAME_TWITCH_CLIENT_ID="")
    for name in ("DINOTAME_ADMIN_BIND", "DINOTAME_ADMIN_PC", "DINOTAME_TLS_DIR"):
        env.pop(name, None)
    proc = subprocess.Popen(["dotnet", "publish/DinoTame.Server.dll"], env=env)
    try:
        for _ in range(100):
            if proc.poll() is not None:
                raise RuntimeError("Server exited")
            try:
                status, snapshot = request()
            except URLError:
                time.sleep(0.1)
                continue
            assert status == 200
            break
        else:
            raise TimeoutError("Server startup")
        yield snapshot
    finally:
        proc.terminate()
        proc.wait(timeout=10)


with tempfile.TemporaryDirectory() as folder:
    with running(folder) as data:
        path = "/settings/bundle"
        assert request(path=path, authorized=False)[0] == 401
        assert request(path=path, token=status_key)[0] == 401
        snapshot = request(path=path)[1]
        assert snapshot["game"] == data
        snapshot["game"]["rules"]["hourlyPaste"] = 42
        snapshot["chat"]["rules"]["bossChance"] = 50
        assert request(snapshot, path=path, token=status_key)[0] == 401
        snapshot["chat"]["rules"]["channelId"] = "123"
        assert request(snapshot, path=path)[0] == 409
        snapshot["chat"]["rules"]["channelId"] = ""
        snapshot["chat"]["rules"]["bossChance"] = 101
        assert request(snapshot, path=path)[0] == 400
        snapshot["chat"]["rules"]["bossChance"] = 50
        other = request(path="/chat/settings")[1]
        other["rules"]["critPercent"] = 33
        assert request(other, path="/chat/settings")[0] == 200
        assert request(snapshot, path=path)[0] == 409
        assert request()[1] == data
        assert request(path="/chat/settings")[1]["rules"]["critPercent"] == 33
        snapshot["chat"]["revision"] = 2
        status, result = request(snapshot, path=path)
        assert status == 200 and result["game"]["revision"] == 2 and result["chat"]["revision"] == 3
        assert result["game"]["rules"]["hourlyPaste"] == 42 and result["chat"]["rules"]["bossChance"] == 50
        assert request(snapshot, path=path)[0] == 409
    with running(folder):
        assert request(path=path)[1] == result
        for route in ("/backups", "/events"):
            assert request(path=route, authorized=False)[0] == 401
            assert request(path=route, token=status_key)[0] == 401
        assert request(path="/backups", method="POST", token=status_key)[0] == 401
        assert request(path="/events?limit=101")[0] == 400
        assert request(path="/events?before=0")[0] == 400
        assert request(path="/events")[1]["items"] == []
        status, backups = request(path="/backups", method="POST")
        assert status == 200 and backups["intervalMinutes"] == 60 and backups["keep"] == 2
        manual = next(f for f in backups["files"] if f["kind"] == "manual")
        with closing(sqlite3.connect(os.path.join(folder, "backups", manual["name"]))) as copy:
            assert copy.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
            assert copy.execute("SELECT revision FROM settings").fetchone()[0] == 2

with tempfile.TemporaryDirectory() as folder:
    with running(folder, incomplete_twitch=True):
        assert request(path="/chat/connection")[1] == dict(enabled=True, state="configuration-required")
        assert request(dict(action="status"), path="/chat/oauth", method="POST")[1]["state"] == "idle"
        assert request(dict(action="start", clientId="!"), path="/chat/oauth", method="POST")[1]["state"] == "invalid"
        assert request(path="/chat/settings")[1]["revision"] == 1

with tempfile.TemporaryDirectory() as folder:
    with running(folder) as data:
        assert request(authorized=False)[0] == 401
        for credential in (status_key, import_key, ""):
            assert request(dict(action="status"), path="/chat/oauth", method="POST", token=credential)[0] == 401
        assert request(dict(action="start", clientId="app"), path="/chat/oauth", method="POST")[1]["state"] == "disabled"
        assert request(path="/boss/status", authorized=False)[0] == 401
        assert request(path="/boss/status", token=status_key) == (200, dict(active=False, registration=None))
        assert request(token=status_key)[0] == 401
        assert request(path="/chat/settings", token=status_key)[0] == 401
        assert request(path="/dashboard", token=status_key)[0] == 401
        assert request(path="/dashboard", authorized=False)[0] == 401
        overview = request(path="/dashboard")[1]
        assert overview["data"]["players"] == 0 and overview["twitch"]["state"] == "disabled"
        action = dict(channel="999", action="spawn", key=overview["data"]["encounterKey"])
        assert request(action, path="/dashboard/events", method="POST", token=status_key)[0] == 401
        assert not request(action, path="/dashboard/events", method="POST")[1]["applied"]
        assert request(dict(action, action="unknown"), path="/dashboard/events", method="POST")[0] == 400
        assert data["rules"]["bossDinoLimit"] == 20
        assert data["revision"] == 1
        data["rules"]["referencePlayers"] = 0
        assert request(data)[0] == 400
        data["rules"]["referencePlayers"] = 8
        assert request(dict(data, revision=9223372036854775807))[0] == 400
        status, saved = request(data)
        assert status == 200 and saved["revision"] == 2
        assert request(data)[0] == 409
        with closing(sqlite3.connect(os.path.join(folder, "dinotame.db"))) as db:
            assert db.execute("PRAGMA user_version").fetchone()[0] == 11
            assert db.execute("SELECT count(*) FROM players").fetchone()[0] == 0
            assert db.execute("SELECT count(*) FROM dinos").fetchone()[0] == 0
            rules_json = db.execute("SELECT rules FROM settings WHERE id=1").fetchone()[0]
            db.execute("INSERT INTO players (twitch_user_id, login, display_name, meat, streamerbot_watch_minutes) "
                       "VALUES ('12345', 'test_spieler', 'TestSpieler', 12, 4321)")
            db.execute("INSERT INTO dinos VALUES (?, '12345', 'Rex', 150, '52.5', 0, 2, 31)",
                       ("15ca7b91-5f80-4ce8-9187-556a8cf71a31",))
            db.commit()
        expected_players = verify_players(request)
        events = request(path="/events?q=60100&category=Registrierung")[1]
        assert len(events["items"]) == 1 and events["items"][0]["userId"] == "60100"
        expected_chat = verify_chat_api(request, import_key)
    with running(folder) as data:
        assert data == saved and data["rules"]["referencePlayers"] == 8
        with closing(sqlite3.connect(os.path.join(folder, "dinotame.db"))) as db:
            assert db.execute("SELECT meat, streamerbot_watch_minutes, revision FROM players "
                              "WHERE twitch_user_id='12345'").fetchone() == (12, 4321, 2)
            assert db.execute("SELECT owner_id, species, hp_percent, earned_levels, xp FROM dinos "
                              "WHERE owner_id='12345'").fetchone() == (
                "12345", "Rex", "52.5", 2, 31)
        verify_players_after_restart(request, expected_players)
        assert request(path="/chat/settings")[1] == expected_chat
    with closing(sqlite3.connect(os.path.join(folder, "dinotame.db"))) as db:
        old = expected_chat["rules"]
        old["commands"] = old["commands"][:8]
        old["commands"][0]["trigger"] = "!wild"
        stored = json.loads(db.execute("SELECT rules FROM chat_settings").fetchone()[0])
        stored["Commands"] = stored["Commands"][:8]
        stored.pop("LegendaryXp")
        stored["Commands"][0]["Trigger"] = "!wild"
        db.execute("UPDATE chat_settings SET rules=?", (json.dumps(stored),))
        db.execute("DROP TABLE taming")
        db.execute("PRAGMA user_version=3")
        db.commit()
    with running(folder):
        migrated = request(path="/chat/settings")[1]
        assert migrated["revision"] == expected_chat["revision"] + 1
        assert migrated["rules"]["commands"][:8] == old["commands"]
        assert migrated["rules"]["legendaryXp"] == 2400 and migrated["rules"]["alphaXp"] == 1111
        assert migrated["rules"]["commands"][8]["trigger"] == "!wild_"
    with closing(sqlite3.connect(os.path.join(folder, "dinotame.db"))) as db:
        stored = json.loads(db.execute("SELECT rules FROM chat_settings").fetchone()[0])
        stored["Commands"] = stored["Commands"][:12]
        stored["Commands"][0]["Trigger"] = "!KILL"
        stored["ManualTaming"] = True
        db.execute("UPDATE chat_settings SET rules=?", (json.dumps(stored),))
        db.execute("PRAGMA user_version=5")
        db.commit()
    with running(folder):
        upgraded = request(path="/chat/settings")[1]["rules"]
        assert upgraded["manualTaming"] and upgraded["commands"][0]["trigger"] == "!KILL"
        assert upgraded["commands"][12]["trigger"] == "!kill_"

# A pre-existing v2 database only has settings and no schema version.
with tempfile.TemporaryDirectory() as folder:
    with closing(sqlite3.connect(os.path.join(folder, "dinotame.db"))) as db:
        db.execute("CREATE TABLE settings (id INTEGER PRIMARY KEY CHECK(id=1), revision INTEGER NOT NULL, rules TEXT NOT NULL)")
        db.execute("INSERT INTO settings VALUES (1, 9, ?)", (rules_json,))
        db.commit()
    with running(folder) as data:
        assert data["revision"] == 9 and data["rules"] == saved["rules"]
        with closing(sqlite3.connect(os.path.join(folder, "dinotame.db"))) as db:
            assert db.execute("PRAGMA user_version").fetchone()[0] == 11
            assert db.execute("SELECT count(*) FROM players").fetchone()[0] == 0
            assert db.execute("SELECT count(*) FROM dinos").fetchone()[0] == 0
        data["rules"]["meatHealing"] = 7
        status, migrated = request(data)
        assert status == 200 and migrated["revision"] == 10
    with running(folder) as data:
        assert data == migrated

with tempfile.TemporaryDirectory() as folder:
    with running(folder):
        assert request(path="/integrations/streamerbot/watch-time", method="POST", payload={})[0] == 503
    with running(folder, enable_import=True):
        expected_watch = verify_watch_time(request, import_key)
    with running(folder, enable_import=True):
        verify_watch_time_after_restart(request, import_key, expected_watch)

print("Server: Spieler-API, Chat-Vorschau, Streamer.bot-Import, Migration und Persistenz nach Neustart erfolgreich.")
