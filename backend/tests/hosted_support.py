"""Test helpers for the hosted service. OFFLINE: a fake opener stands where the network would be.

The real OpenAIProvider builds the outbound request and reads the answer. Only the HTTP transport below it is
replaced. Nothing here is imported by the service or copied into its image.

    python3 -B backend/tests/hosted_support.py lines               # one request per line, one reply per line (C# tests)
    python3 -B backend/tests/hosted_support.py serve --origin http://127.0.0.1:8123 [--port 8790]   # browser fixture
"""

import argparse
import io
import json
import sys
import tempfile
import threading
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

from backend.openai_provider import DEFAULT_MODEL  # noqa: E402
from backend.stage5 import web  # noqa: E402
from backend.stage5.quota import Ledger  # noqa: E402

DUMMY_KEY = "dummy-test-key-not-a-secret"
ORIGIN = "https://game.example.invalid"
FIXTURE = Path(__file__).with_name("fixtures") / "cedar_v3_requests.json"


def requests(play="reference", condition="constructive_dissent"):
    """The four requests of one played game, written by the game's own serializer."""
    every = json.loads(FIXTURE.read_text(encoding="utf-8"))
    start = {"reference": 0, "nobody": 8}[play] + {"direct_recommendation": 0, "constructive_dissent": 4}[condition]
    return every[start:start + 4]


def new_game(raw, number):
    """The same request as another game's."""
    return {**raw, "game": f"{number:032x}", "request_id": f"{number + (1 << 64):032x}", "lock_id": f"{number + (1 << 65):032x}"}


def pick(sent):
    """An eligible selection for the request the adapter built: the last eligible choice, unlike the simulation's first."""
    offered = json.loads(sent["input"])["eligible"]
    if "question_ids" in offered:
        return {"question_id": offered["question_ids"][-1]}
    plan = offered["plans"][-1]
    return {"plan_id": plan["plan_id"], "reason_id": plan["reason_ids"][-1], "limit_id": plan["limit_ids"][-1]}


def result(selection, **changes):
    """A synthetic Responses API result around a selection."""
    return {"status": "completed", "output": [{"type": "message", "status": "completed", "content": [
        {"type": "output_text", "text": json.dumps(selection)}]}],
        "usage": {"input_tokens": 1500, "input_tokens_details": {"cached_tokens": 1000}, "output_tokens": 20}, **changes}


class FakeOpenAI:
    """Stands in for urllib's opener. Keeps every outbound request in memory and answers with `respond`."""

    def __init__(self, respond=lambda sent: result(pick(sent)), delay=0):
        self.respond, self.delay, self.calls, self._lock = respond, delay, [], threading.Lock()

    def open(self, outgoing, timeout):
        sent = json.loads(outgoing.data)
        with self._lock:
            self.calls.append({"url": outgoing.full_url, "method": outgoing.get_method(), "headers": dict(outgoing.header_items()),
                               "body": sent, "raw": outgoing.data.decode("utf-8"), "timeout": timeout})
        if self.delay:
            time.sleep(self.delay)
        answer = self.respond(sent)
        if isinstance(answer, Exception):
            raise answer
        return io.BytesIO(answer if type(answer) is bytes else json.dumps(answer).encode("utf-8"))


class Clock:
    def __init__(self, now=1_800_000_000.0):
        self.now = now

    def __call__(self):
        return self.now


def hosted(folder, fake, origins=(ORIGIN,), daily=1000, per_minute=1000, active=4, clock=time.time, model=DEFAULT_MODEL, **options):
    """The production application with the fake transport and a quota file in `folder`."""
    provider = web.HostedProvider(model, DUMMY_KEY, opener=fake)
    provider.attach(Ledger(Path(folder) / "quota.sqlite3", daily, per_minute, clock), active)
    return web.build(provider, origins, **options)


def call(app, path="/v3/support", body=None, method="POST", origin=ORIGIN, content_type="application/json", **environ):
    """One request through the WSGI interface: (status, headers, decoded body)."""
    data = body if type(body) is bytes else b"" if body is None else json.dumps(body).encode("utf-8")
    env = {"REQUEST_METHOD": method, "PATH_INFO": path, "QUERY_STRING": "", "CONTENT_TYPE": content_type,
           "CONTENT_LENGTH": str(len(data)), "HTTP_HOST": "support.example.invalid", "wsgi.input": io.BytesIO(data)}
    if origin is not None:
        env["HTTP_ORIGIN"] = origin
    env.update(environ)
    seen = {}

    def start(status, headers):
        seen["status"], seen["headers"] = int(status.split()[0]), dict(headers)

    payload = b"".join(app({name: value for name, value in env.items() if value is not None}, start))
    return seen["status"], seen["headers"], json.loads(payload) if payload else None


def lines():
    fake = FakeOpenAI()
    with tempfile.TemporaryDirectory() as folder:
        app = hosted(folder, fake)
        for line in sys.stdin:
            status, _, body = call(app, body=line.strip().encode("utf-8"))
            print(json.dumps({"status": status, "calls": len(fake.calls), "body": body}), flush=True)


def serve(port, origin, delay):
    """The hosted application on this computer, for a nonproduction web build. Control words change its behaviour:
    GET /fixture/ok, /fixture/disabled, /fixture/reject, /fixture/slow, and /fixture/calls."""
    from socketserver import ThreadingMixIn
    from wsgiref.simple_server import WSGIRequestHandler, WSGIServer, make_server

    class Server(ThreadingMixIn, WSGIServer):
        daemon_threads = True

    class Quiet(WSGIRequestHandler):
        def log_message(self, *args):
            pass

    log, state = [], {"mode": "ok"}

    def respond(sent):
        if state["mode"] == "reject":
            return b"<html>not json</html>"
        if state["mode"] == "slow":
            time.sleep(30)
        return result(pick(sent))

    fake = FakeOpenAI(respond, delay)
    folder = tempfile.mkdtemp()
    live, off = hosted(folder, fake, [origin]), web.build(None, [origin])

    def app(environ, start):
        path = environ["PATH_INFO"]
        if path.startswith("/fixture/"):
            word = path.rsplit("/", 1)[1]
            if word != "calls":
                state["mode"] = word
            start("200 OK", [("Content-Type", "application/json")])
            return [json.dumps({"mode": state["mode"], "model_calls": len(fake.calls), "http": log}).encode()]
        entry = {"method": environ["REQUEST_METHOD"], "path": path, "headers": sorted(
            name[5:].lower().replace("_", "-") for name in environ if name.startswith("HTTP_")),
            "origin": environ.get("HTTP_ORIGIN"), "wanted": environ.get("HTTP_ACCESS_CONTROL_REQUEST_HEADERS"),
            "type": environ.get("CONTENT_TYPE")}
        log.append(entry)

        def started(status, headers):
            entry["status"] = int(status.split()[0])
            return start(status, headers)

        return (off if state["mode"] == "disabled" else live)(environ, started)

    print(f"OFFLINE fixture at http://127.0.0.1:{port} for {origin}. No OpenAI.", flush=True)
    make_server("127.0.0.1", port, app, Server, Quiet).serve_forever()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Offline fixture of the hosted service.")
    parser.add_argument("mode", choices=("lines", "serve"))
    parser.add_argument("--port", type=int, default=8790)
    parser.add_argument("--origin", default="http://127.0.0.1:8123")
    parser.add_argument("--delay", type=float, default=0)
    args = parser.parse_args()
    lines() if args.mode == "lines" else serve(args.port, args.origin, args.delay)
