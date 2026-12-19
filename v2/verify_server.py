"""Integration test for the published server. Run in v2 with a free port 5178."""
import json
import os
import secrets
import subprocess
import tempfile
import time
from contextlib import contextmanager
from urllib.request import Request, urlopen
from urllib.error import HTTPError, URLError

key = secrets.token_hex(32)


def request(payload=None, authorized=True):
    headers = {"Content-Type": "application/json"}
    if authorized:
        headers["Authorization"] = "Bearer " + key
    req = Request("http://127.0.0.1:5178/settings",
                  data=None if payload is None else json.dumps(payload).encode(),
                  method="GET" if payload is None else "PUT", headers=headers)
    try:
        with urlopen(req, timeout=2) as res:
            return res.status, json.load(res)
    except HTTPError as exc:
        return exc.code, None


@contextmanager
def running(folder):
    env = dict(os.environ, DINOTAME_ADMIN_KEY=key, DINOTAME_DATA=folder)
    proc = subprocess.Popen(["dotnet", "publish/DinoTame.Server.dll"], env=env)
    try:
        for _ in range(100):
            if proc.poll() is not None:
                raise RuntimeError("Server exited")
            try:
                status, snapshot = request()
                assert status == 200
                yield snapshot
                return
            except URLError:
                time.sleep(0.1)
        raise TimeoutError("Server startup")
    finally:
        proc.terminate()
        proc.wait(timeout=10)


with tempfile.TemporaryDirectory() as folder:
    with running(folder) as data:
        assert request(authorized=False)[0] == 401
        assert data["revision"] == 1
        data["rules"]["referencePlayers"] = 0
        assert request(data)[0] == 400
        data["rules"]["referencePlayers"] = 8
        status, saved = request(data)
        assert status == 200 and saved["revision"] == 2
        assert request(data)[0] == 409
    with running(folder) as data:
        assert data == saved and data["rules"]["referencePlayers"] == 8
