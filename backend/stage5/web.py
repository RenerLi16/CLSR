"""The hosted support service for the public web game: a small WSGI application behind managed HTTPS.

It reuses the Stage 5 service as it is (contract, replay, eligibility, provider, wording) and adds what a public
address needs: exact browser origins, a fixed list of boards for each contract, durable limits on model attempts, and a switch that is off
unless the operator turns it on. The development server in server.py stays private and is not used here.

    gunicorn -c backend/stage5/deploy/gunicorn.conf.py "backend.stage5.web:production()"
    python3 -B -m backend.stage5.web status        # private readiness and today's totals, for the operator

The room service of the online game uses two more routes (rooms.py). They need a service credential, refuse every
browser, and can be the only billable ones: CLSR_WEB_PUBLIC_ROUTES=0 closes the routes of the one-device web game.

An Origin header limits which web pages can use this address. It does not prove who is asking, so the attempt
limits are what bounds spending. See deploy/README.md."""

import collections
import json
import os
import re
import sqlite3
import sys
import threading
import time
from pathlib import Path

from ..openai_provider import DEFAULT_MODEL, ProviderFailure
from .choices import RESOURCES, catalog
from .contract import TOKEN, loads, matches, public_board
from .display import check_all
from .prompt import instructions, response_format
from .providers import OpenAIProvider
from .quota import Ledger
from .server import (ANSWERS_END_ROUTE, ANSWERS_ROUTE, END_ROUTE, MAX_BODY, REPORTS_END_ROUTE, REPORTS_ROUTE, ROUTE, SupportService, check_reports)
from .sessions import Refused, Registry
from . import rooms
from .versions import ANSWERS_CONTRACT, CONTRACT_VERSION, HOSTED_ANSWER_BOARDS, HOSTED_REPORT_BOARDS, OBSERVATION, REPORTS_CONTRACT
from ..support import DIRECT, DISSENT, fields, require


HEALTH = "/healthz"
ALLOWED_HEADERS = {"content-type"}   # all that the shipped web player sends beyond the browser's own
BODY_SECONDS = 5
THREADS = 16                         # gunicorn threads; some always stay free for health checks and refusals
MAX_HANDLED = 12
MAX_GAMES = 2048
NOT_STARTED = 4                      # gunicorn stops for good on this exit code instead of starting workers again
REQUESTS_PER_MINUTE = 600            # everything from allowed pages, also what never costs anything

# Every error this service sends, and its HTTP status. SupportFailure.ServiceCodes in the game holds the same
# names; anything else a player's browser receives is treated as a generic failure.
CODES = {
    "invalid_support_request": 400, "invalid_content_length": 400, "incomplete_body": 400, "unsupported_board": 400,
    rooms.DENIED: 401,
    "origin_denied": 403, "host_denied": 403, "preflight_denied": 403,
    "not_found": 404, "method_not_allowed": 405, "request_timeout": 408,
    "provider_mismatch": 409, "version_changed": 409, "model_changed": 409, "game_changed": 409, "stale_round": 409,
    "history_changed": 409, "lock_conflict": 409, "reused_id": 409, "round_already_used": 409,
    "game_ended": 410, "body_too_large": 413, "expected_json": 415, "no_supported_choice": 422,
    "quota_exhausted": 429, "rate_limited": 429, "internal_error": 500,
    "provider_rejected": 502, "provider_unavailable": 502, "provider_incomplete": 502, "provider_refused": 502,
    "invalid_provider_output": 502,
    "support_disabled": 503, "storage_unavailable": 503, "too_many_games": 503, "busy": 503,
    "provider_timeout": 504,
}
REASONS = {200: "OK", 204: "No Content", 400: "Bad Request", 401: "Unauthorized", 403: "Forbidden", 404: "Not Found", 405: "Method Not Allowed",
           408: "Request Timeout", 409: "Conflict", 410: "Gone", 413: "Content Too Large", 415: "Unsupported Media Type",
           422: "Unprocessable Content", 429: "Too Many Requests", 500: "Internal Server Error", 502: "Bad Gateway",
           503: "Service Unavailable", 504: "Gateway Timeout"}


# ----- The provider and the service behind it

class HostedProvider(OpenAIProvider):
    """The existing OpenAI adapter, with a durable reservation immediately before each call."""

    def attach(self, ledger, max_active):
        self.ledger = ledger
        self._slots = threading.BoundedSemaphore(max_active)
        self._attempt = threading.local()  # usage is read on the thread that made the reservation
        return self

    def choose(self, analysis):
        request = analysis.request
        if not self._slots.acquire(blocking=False):
            raise Refused(503, "busy")  # before anything is spent
        try:
            request.reserved = self._attempt.day = self.ledger.reserve(request.game, request.round)
            return super().choose(analysis)
        except ProviderFailure:
            raise  # the call began, so _post gives the slot back when the connection really ends
        except BaseException:
            self._slots.release()  # it never began
            raise

    def _post(self, body):
        # Runs on the call's own thread, which can outlive the 9-second answer to the player.
        try:
            return super()._post(body)
        finally:
            self._slots.release()

    def _read_usage(self, response):
        counts = super()._read_usage(response)
        if counts is not None:
            self.ledger.add(self._attempt.day, usage_reported=1, **counts)
        return counts


class HostedService(SupportService):
    """The Stage 5 service for the public boards of released games, with its attempts counted."""

    def __init__(self, provider, clock=time.monotonic):
        super().__init__(provider)
        self.registry = Registry(clock, MAX_GAMES)
        self._clock = clock
        # Whole public boards by contract, on the browser routes and the room routes alike. The earlier contract has V3
        # only. Development boards, unknown names and other prices under a known name are refused here.
        self.boards = {CONTRACT_VERSION: (json.loads((RESOURCES / "hosted_board_v3.json").read_text(encoding="utf-8")),),
                       REPORTS_CONTRACT: tuple(public_board(board) for board in HOSTED_REPORT_BOARDS),
                       ANSWERS_CONTRACT: tuple(public_board(board) for board in HOSTED_ANSWER_BOARDS)}

    def answer(self, raw, every_locale=False, contract=CONTRACT_VERSION):
        # Only the maps that released games ship. Anything malformed falls through to the typed contract.
        if type(raw) is dict and type(raw.get("input")) is dict and type(raw["input"].get("board")) is dict:
            if raw["input"]["board"] not in self.boards[contract]:
                raise Refused(400, "unsupported_board")
        return super().answer(raw, every_locale, contract)

    def _generate(self, request, provider):
        request.reserved, started = None, self._clock()
        try:
            status, body = SupportService._generate(request, provider)
        except Refused as refused:  # kept for this lock like every other outcome
            status, body = refused.status, {"error": refused.code}
        if request.reserved is not None:
            provider.ledger.add(request.reserved, body.get("error"), latency_ms=1000 * (self._clock() - started),
                                **({"succeeded": 1} if status == 200 else {"failed": 1}))
        return status, body

    def end(self, raw, contract=CONTRACT_VERSION):
        fields(raw, "version", "game")
        require(raw["version"] == contract)
        matches(TOKEN, raw["game"])
        # Known, unknown and repeated tokens are answered alike. The registry's markers are bounded and expire;
        # the ledger's keep a game that spent an attempt closed after a restart too.
        self.registry.end(raw["game"])
        if self.provider is not None:
            self.provider.ledger.end(raw["game"])
        return 200, {"ended": True}


# ----- HTTP

class Throttle:
    """A sliding count for the whole service. It keeps no address and no identity."""

    def __init__(self, most, clock=time.monotonic):
        self._most, self._clock, self._lock, self._times = most, clock, threading.Lock(), collections.deque()

    def allows(self):
        with self._lock:
            now = self._clock()
            while self._times and self._times[0] <= now - 60:
                self._times.popleft()
            if len(self._times) >= self._most:
                return False
            self._times.append(now)
            return True


class WebApp:
    """`origins` are the exact documents allowed to call. `hosts` empty means the Host header is not checked.
    `public` False closes the browser routes; `room_credentials` open the internal ones."""

    def __init__(self, service, origins, hosts=(), clock=time.monotonic, requests_per_minute=REQUESTS_PER_MINUTE,
                 public=True, room_credentials=()):
        self.service, self.origins, self.hosts = service, frozenset(origins), frozenset(hosts)
        self._actions = {ROUTE: service.answer, END_ROUTE: service.end, REPORTS_ROUTE: service.answer_reports, REPORTS_END_ROUTE: service.end_reports,
                         ANSWERS_ROUTE: service.answer_answers, ANSWERS_END_ROUTE: service.end_answers} if public else {}
        self._throttle = Throttle(requests_per_minute, clock)
        self._rooms = rooms.RoomRoutes(service, room_credentials) if room_credentials else None
        self._room_throttle = Throttle(requests_per_minute, clock)  # visitors cannot use up the rooms' share
        self._handling = threading.BoundedSemaphore(MAX_HANDLED)

    def __call__(self, environ, start_response):
        origin = environ.get("HTTP_ORIGIN")
        headers = {"Cache-Control": "no-store", "Vary": "Origin"}
        if origin in self.origins:
            headers["Access-Control-Allow-Origin"] = origin
        try:
            status, body = self._respond(environ, origin, headers)
        except Refused as refused:
            status, body = refused.status, {"error": refused.code}
        except (ValueError, RecursionError):
            status, body = 400, {"error": "invalid_support_request"}
        except Exception:  # never a traceback or a detail of the request
            status, body = 500, {"error": "internal_error"}
        encoded = b"" if body is None else json.dumps(body).encode("utf-8")
        if body is not None:
            headers.update({"Content-Type": "application/json", "Content-Length": str(len(encoded)), "X-Content-Type-Options": "nosniff"})
        start_response(f"{status} {REASONS[status]}", list(headers.items()))
        return [encoded] if encoded else []

    def _respond(self, environ, origin, headers):
        method, path = environ["REQUEST_METHOD"], environ.get("PATH_INFO", "")
        if environ.get("QUERY_STRING"):
            raise Refused(404, "not_found")
        if path == HEALTH:
            if method != "GET":
                raise Refused(405, "method_not_allowed")
            return 200, {"status": "ok"}
        if path in rooms.ROUTES and self._rooms is not None:
            return self._room(environ, method, path, origin)
        action = self._actions.get(path)
        if action is None:
            raise Refused(404, "not_found")
        if method not in ("POST", "OPTIONS"):
            headers["Allow"] = "POST, OPTIONS"
            raise Refused(405, "method_not_allowed")
        if self.hosts and environ.get("HTTP_HOST", "").lower() not in self.hosts:
            raise Refused(403, "host_denied")
        # Missing, opaque ("null"), repeated and unlisted origins all fail this exact comparison.
        if origin not in self.origins:
            raise Refused(403, "origin_denied")
        if method == "OPTIONS":
            return self._preflight(environ, headers)
        if not self._throttle.allows():
            raise Refused(429, "rate_limited")
        return self._handle(environ, action)

    def _room(self, environ, method, path, origin):
        """Machine to machine. The credential is checked before anything is read; a request from any web page is refused."""
        if method != "POST":
            raise Refused(405, "method_not_allowed")
        if self.hosts and environ.get("HTTP_HOST", "").lower() not in self.hosts:
            raise Refused(403, "host_denied")
        if origin is not None:
            raise Refused(403, "origin_denied")
        value = environ.get("HTTP_AUTHORIZATION")
        if not self._rooms.admits([] if value is None else [value]):
            raise Refused(401, rooms.DENIED)
        if not self._room_throttle.allows():
            raise Refused(429, "rate_limited")
        return self._handle(environ, self._rooms.actions[path])

    def _handle(self, environ, action):
        if not _is_json(environ.get("CONTENT_TYPE", "")):
            raise Refused(415, "expected_json")
        length = _declared_length(environ)
        if not self._handling.acquire(blocking=False):
            raise Refused(503, "busy")
        try:
            return action(loads(_read(environ, length)))
        finally:
            self._handling.release()

    @staticmethod
    def _preflight(environ, headers):
        headers["Vary"] = "Origin, Access-Control-Request-Method, Access-Control-Request-Headers"
        wanted = [name.strip().lower() for name in environ.get("HTTP_ACCESS_CONTROL_REQUEST_HEADERS", "").split(",") if name.strip()]
        if environ.get("HTTP_ACCESS_CONTROL_REQUEST_METHOD") != "POST" or not ALLOWED_HEADERS.issuperset(wanted):
            raise Refused(403, "preflight_denied")
        headers.update({"Access-Control-Allow-Methods": "POST", "Access-Control-Allow-Headers": "Content-Type",
                        "Access-Control-Max-Age": "600"})
        return 204, None


def _is_json(value):
    return re.fullmatch(r'application/json(\s*;\s*charset="?utf-8"?)?\s*', value, re.IGNORECASE) is not None


def _declared_length(environ):
    """The Content-Length, or None for a chunked body that the server ends itself."""
    length = environ.get("CONTENT_LENGTH") or ""
    if environ.get("HTTP_TRANSFER_ENCODING"):
        if length or not environ.get("wsgi.input_terminated"):
            raise Refused(400, "invalid_content_length")
        return None
    if not length.isascii() or not length.isdigit():
        raise Refused(400, "invalid_content_length")
    if len(length.lstrip("0")) > 5 or int(length) > MAX_BODY:
        raise Refused(413, "body_too_large")
    return int(length)


def _read(environ, length):
    """At most MAX_BODY bytes, and never a wait without an end for a slow sender."""
    connection = environ.get("gunicorn.socket")
    if connection is not None:
        connection.settimeout(BODY_SECONDS)
    limit, chunks, size = MAX_BODY + 1 if length is None else length, [], 0
    ends = time.monotonic() + BODY_SECONDS
    try:
        while size < limit:
            chunk = environ["wsgi.input"].read(min(8192, limit - size))
            if not chunk:
                break
            chunks.append(chunk)
            size += len(chunk)
            if time.monotonic() > ends:
                raise TimeoutError
    except TimeoutError:
        raise Refused(408, "request_timeout") from None
    if size > MAX_BODY:
        raise Refused(413, "body_too_large")
    if length is not None and size != length:
        raise Refused(400, "incomplete_body")
    return b"".join(chunks)


# ----- Configuration. Messages name a setting and never show its value.

class BadSetting(ValueError):
    pass


HOST = re.compile(r"(?=.{4,253}\Z)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]*[a-z0-9]")
TEMPORARY = ("/tmp", "/var/tmp", "/dev", "/proc", "/run")


def allowed_origins(text):
    """Exact https origins, as a browser writes them. No wildcard, path, address literal or "null"."""
    found = [item.strip() for item in text.split(",") if item.strip()]
    for item in found:
        host, colon, port = item.removeprefix("https://").partition(":")
        if not item.startswith("https://") or not HOST.fullmatch(host) or colon and not (port.isascii() and port.isdigit()
                and 0 < int(port) < 65536 and port != "443" and port[0] != "0"):
            raise BadSetting("CLSR_WEB_ALLOWED_ORIGINS must be exact https origins, separated by commas.")
    return found


def public_hosts(text):
    found = [item.strip().lower() for item in text.split(",") if item.strip()]
    if not all(HOST.fullmatch(item) for item in found):
        raise BadSetting("CLSR_WEB_PUBLIC_HOST must be host names without a scheme, port or path.")
    return found


def limit(env, name, most):
    value = env.get(name, "")
    if not re.fullmatch(r"[1-9][0-9]{0,5}", value) or int(value) > most:
        raise BadSetting(f"{name} must be a whole number from 1 to {most}.")
    return int(value)


def ledger_path(env):
    path = Path(env.get("CLSR_WEB_DB_PATH", ""))
    if not path.is_absolute() or path.is_dir():
        raise BadSetting("CLSR_WEB_DB_PATH must be the full path of a file on a persistent disk.")
    folder = path.parent.resolve()
    code = Path(__file__).resolve().parents[2]
    if any(folder.is_relative_to(place) for place in TEMPORARY) or folder.is_relative_to(code):
        raise BadSetting("CLSR_WEB_DB_PATH points to temporary storage or into the code. Use a persistent disk.")
    if not folder.is_dir() or not os.access(folder, os.W_OK):
        raise BadSetting("The folder of CLSR_WEB_DB_PATH does not exist or cannot be written.")
    return path


def routes(env):
    """Which routes exist: (public browser routes, credentials of the room service)."""
    public = env.get("CLSR_WEB_PUBLIC_ROUTES", "1")
    if public not in ("0", "1"):
        raise BadSetting("CLSR_WEB_PUBLIC_ROUTES must be 1 or 0.")
    found = rooms.credentials(env.get(rooms.SETTING, ""))
    if public == "0" and not found:
        raise BadSetting(f"CLSR_WEB_PUBLIC_ROUTES is 0 and {rooms.SETTING} is empty: nobody could use this service.")
    return public == "1", found


def live_settings(env):
    """Everything a billable service needs, or BadSetting. Reads nothing from the network."""
    origins = allowed_origins(env.get("CLSR_WEB_ALLOWED_ORIGINS", ""))
    if not origins and routes(env)[0]:
        raise BadSetting("CLSR_WEB_ALLOWED_ORIGINS is empty.")
    return {"origins": origins, "daily": limit(env, "CLSR_WEB_DAILY_CALLS", 100_000),
            "per_minute": limit(env, "CLSR_WEB_CALLS_PER_MINUTE", 1000),
            "max_active": limit(env, "CLSR_WEB_MAX_ACTIVE", MAX_HANDLED), "path": ledger_path(env)}


def one_process(path):
    """Holds a lock for the life of the process. A second worker would keep separate replay records."""
    import fcntl
    holder = open(f"{path}.lock", "a")
    for _ in range(50):  # a replaced instance may need a few seconds to finish
        try:
            fcntl.flock(holder, fcntl.LOCK_EX | fcntl.LOCK_NB)
            return holder
        except OSError:
            time.sleep(0.2)
    holder.close()
    raise BadSetting("Another process already uses CLSR_WEB_DB_PATH. Run exactly one worker and one instance.")


def check_texts():
    """Loads every fixed text of the hosted boards once, so a broken image fails at start."""
    catalog(OBSERVATION.ruleset)
    for condition in (DIRECT, DISSENT):
        instructions(condition, OBSERVATION.ruleset)
        response_format(condition, OBSERVATION.ruleset)
    check_reports(HOSTED_REPORT_BOARDS, HOSTED_ANSWER_BOARDS)  # development boards are refused here, and the image holds none of them
    check_all([OBSERVATION.ruleset], HOSTED_REPORT_BOARDS, HOSTED_ANSWER_BOARDS)


def build(provider, origins, hosts=(), clock=time.monotonic, **options):
    """The application around a provider that is already attached to its ledger, or None for disabled."""
    return WebApp(HostedService(provider, clock), origins, hosts, clock, **options)


def production():
    """What the application server starts. Disabled unless CLSR_ALLOW_LIVE is exactly 1; then every
    setting must be valid, or it does not start. There is no simulated provider on this path."""
    env = os.environ
    try:
        check_texts()
        hosts = public_hosts(env.get("CLSR_WEB_PUBLIC_HOST", ""))
        public, room_credentials = routes(env)
        if env.get("CLSR_ALLOW_LIVE") != "1":
            print("CLSR hosted support: disabled. Every request is answered without a model call.", flush=True)
            return build(None, allowed_origins(env.get("CLSR_WEB_ALLOWED_ORIGINS", "")), hosts, public=public, room_credentials=room_credentials)
        settings = live_settings(env)
        provider = HostedProvider.from_environment()
        holder = one_process(settings["path"])
        try:
            ledger = Ledger(settings["path"], settings["daily"], settings["per_minute"])
        except (sqlite3.Error, OSError):
            raise BadSetting("The quota file at CLSR_WEB_DB_PATH cannot be opened.") from None
    except ValueError as problem:
        print(f"CLSR hosted support did not start: {problem}", file=sys.stderr, flush=True)
        raise SystemExit(NOT_STARTED) from None
    provider.attach(ledger, settings["max_active"]).process_lock = holder
    print("CLSR hosted support: live. Model attempts are billable and limited.", flush=True)
    return build(provider, settings["origins"], hosts, public=public, room_credentials=room_credentials)


# ----- For the operator, on the server only

def status(out=print):
    """0 ready for live support, 1 something is wrong, 2 disabled. Shows settings by name, and today's totals."""
    env = os.environ
    live, problems = env.get("CLSR_ALLOW_LIVE") == "1", []
    out(f"live support      {'on' if live else 'off (CLSR_ALLOW_LIVE is not 1)'}")
    for check in (check_texts, lambda: public_hosts(env.get("CLSR_WEB_PUBLIC_HOST", "")), lambda: routes(env), lambda: live_settings(env)):
        try:
            check()
        except ValueError as problem:
            if str(problem) not in problems:
                problems.append(str(problem))
    try:
        OpenAIProvider(env.get("CLSR_OPENAI_MODEL", DEFAULT_MODEL), env.get("OPENAI_API_KEY", ""))
    except ValueError as problem:
        problems.append(str(problem))
    out(f"allowed origins   {len([o for o in env.get('CLSR_WEB_ALLOWED_ORIGINS', '').split(',') if o.strip()])}")
    out(f"browser routes    {'closed' if env.get('CLSR_WEB_PUBLIC_ROUTES') == '0' else 'open'}")
    out(f"room routes       {'open' if env.get(rooms.SETTING, '').strip() else 'closed'}")
    try:
        path = ledger_path(env)
        if path.exists():
            _print_totals(Ledger.totals(path), env, out)
            if os.stat(path).st_dev == os.stat("/").st_dev:
                out("storage           on the system disk: confirm that it survives a restart")
        else:
            out("quota file        not created yet; the first live start creates it")
    except BadSetting:
        pass  # already listed
    except (sqlite3.Error, OSError):
        problems.append("The quota file cannot be read. New live requests are refused.")
    for problem in problems:
        out(f"problem           {problem}")
    out("ready             " + ("no" if problems else "yes" if live else "yes, once live support is turned on"))
    return 2 if not live else 1 if problems else 0


def _print_totals(totals, env, out):
    attempts = totals["attempts"]
    cap = env.get("CLSR_WEB_DAILY_CALLS", "")
    left = max(0, int(cap) - attempts) if cap.isascii() and cap.isdigit() else "unknown"
    out(f"quota file        since {totals['created']}")
    out(f"UTC day           {totals['day']}")
    out(f"model attempts    {attempts}, {left} left today")
    out(f"finished          {totals['succeeded']} shown to a game, {totals['failed']} failed")
    for code, number in totals["failures"].items():
        out(f"  {code:<24}{number}")
    done = totals["succeeded"] + totals["failed"]
    out(f"average time      {totals['latency_ms'] // done if done else 0} ms")
    out(f"tokens            {totals['input_tokens']} input (of which {totals['cached_input_tokens']} cached), {totals['output_tokens']} output")
    if attempts > totals["usage_reported"]:
        out(f"usage unknown     for {attempts - totals['usage_reported']} attempts. They may still be billed")


if __name__ == "__main__":
    if sys.argv[1:] != ["status"]:
        raise SystemExit("Usage: python3 -B -m backend.stage5.web status")
    raise SystemExit(status())
