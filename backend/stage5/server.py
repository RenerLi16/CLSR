"""Loopback-only Stage 5 support service. Local simulation by default; keeps no records on disk.

    python3 -B -m backend.stage5.server [--port 8788] [--provider simulation|openai|disabled]

With CLSR_ROOM_AI_CREDENTIAL set, a room service on this computer can use the internal room routes too (rooms.py)."""

import argparse
import json
import os
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

from ..openai_provider import ProviderFailure
from ..support import DIRECT, DISSENT, InvalidSupport, fields, require
from . import choices, insights
from .choices import catalog
from .contract import TOKEN, SupportRequest, loads, matches, public_board
from .display import can_name, check_all
from .prompt import instructions, response_format
from .providers import DEADLINE, OpenAIProvider, SimulationProvider
from . import rooms
from .sessions import Refused, Registry
from .versions import ANSWER_PROFILES, ANSWERS_CONTRACT, CONTRACT_VERSION, LOCALES, PROFILES, REPORT_PROFILES, REPORTS_CONTRACT


ROUTE = "/v3/support"
END_ROUTE = "/v3/support/end"
# The same service for games with shared reports. A route answers its own contract only, so a new game that reaches an
# older service, or the reverse, is refused and never answered from rules that do not know the other's facts.
REPORTS_ROUTE = "/v4/support"
REPORTS_END_ROUTE = "/v4/support/end"
# And for games where every completed look has an answer, a count or Unsure. The current game asks here.
ANSWERS_ROUTE = "/v5/support"
ANSWERS_END_ROUTE = "/v5/support/end"
MAX_BODY = 32_768  # the whole four-round history fits several times over
MAX_ACTIVE = 8


class SupportService:
    """Everything between a decoded request and its reply. Holds no team's facts between calls."""

    def __init__(self, provider):
        self.provider, self.registry = provider, Registry()

    def answer(self, raw, every_locale=False, contract=CONTRACT_VERSION):
        require(type(raw) is dict and raw.get("version") == contract)
        request = SupportRequest(raw, every_locale)
        for locale in LOCALES if every_locale else (request.locale,):
            require(can_name(locale, request.profile.ruleset, request.board.name.values()))
        provider = self.provider
        if provider is None:
            raise Refused(503, "support_disabled")
        if request.provider != provider.name:
            raise Refused(409, "provider_mismatch")
        if request.pins["prompt_version"] not in (None, request.profile.prompt_version):
            raise Refused(409, "version_changed")
        if request.pins["model"] not in (None, provider.model):
            raise Refused(409, "model_changed")
        lock, first = self.registry.begin(request)
        if first:
            status, body = 500, {"error": "internal_error"}
            try:
                status, body = self._generate(request, provider)
            finally:
                self.registry.finish(lock, status, body)
        elif not lock.done.wait(DEADLINE + 1):
            raise Refused(504, "provider_timeout")
        if self.registry.ended(request.game):
            raise Refused(410, "game_ended")
        return lock.status, lock.body

    @staticmethod
    def _generate(request, provider):
        if request.reports:
            path, analysis = insights, insights.ReportsAnalysis(request)
            supported = bool(analysis.insights)
        else:
            path, analysis = choices, choices.Analysis(request)
            supported = request.condition != DIRECT or bool(choices.eligible_plans(analysis))
        if not supported:
            return 422, {"error": "no_supported_choice"}
        try:
            output, usage = provider.choose(analysis)
            picked = path.resolve(output, analysis)
        except ProviderFailure as failure:
            return (504 if str(failure) == "provider_timeout" else 502), {"error": str(failure)}
        except InvalidSupport:
            return 502, {"error": "invalid_provider_output"}
        usage = {"reported": usage is not None, **(usage or {
            "input_tokens": 0, "cached_input_tokens": 0, "output_tokens": 0})}
        return 200, {"version": request.contract, "game": request.game, "request_id": request.request_id,
                     "lock_id": request.lock_id, "round": request.round, "condition": request.condition,
                     "provider": provider.name, "model": provider.model, "prompt_version": request.profile.prompt_version,
                     "catalog_version": request.profile.catalog, **picked, "usage": usage}

    def answer_reports(self, raw):
        return self.answer(raw, contract=REPORTS_CONTRACT)

    def end_reports(self, raw):
        return self.end(raw, REPORTS_CONTRACT)

    def answer_answers(self, raw):
        return self.answer(raw, contract=ANSWERS_CONTRACT)

    def end_answers(self, raw):
        return self.end(raw, ANSWERS_CONTRACT)

    def end(self, raw, contract=CONTRACT_VERSION):
        fields(raw, "version", "game")
        require(raw["version"] == contract)
        matches(TOKEN, raw["game"])
        self.registry.end(raw["game"])
        return 200, {"ended": True}


class Handler(BaseHTTPRequestHandler):
    timeout = 5

    def log_message(self, *args):
        pass

    def reply(self, status, body):
        encoded = json.dumps(body).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(encoded)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(encoded)

    def refuse(self, status, code):
        self.close_connection = True
        self.reply(status, {"error": code})

    def do_POST(self):
        service = self.server.support
        room_routes = self.server.rooms
        action = {ROUTE: service.answer, END_ROUTE: service.end, REPORTS_ROUTE: service.answer_reports, REPORTS_END_ROUTE: service.end_reports,
                  ANSWERS_ROUTE: service.answer_answers, ANSWERS_END_ROUTE: service.end_answers, **(room_routes.actions if room_routes else {})}.get(self.path)
        if action is None:
            return self.refuse(404, "not_found")
        # Loopback programs only: a web page cannot use this service, whatever name it resolves.
        port = self.server.server_port
        if self.headers.get("Origin") is not None or self.headers.get("Host") not in (f"127.0.0.1:{port}", f"localhost:{port}"):
            return self.refuse(403, "local_only")
        if self.path in rooms.ROUTES and not room_routes.admits(self.headers.get_all("Authorization", [])):
            return self.refuse(401, rooms.DENIED)
        if self.headers.get_content_type() != "application/json":
            return self.refuse(415, "expected_json")
        lengths = self.headers.get_all("Content-Length", [])
        if (len(lengths) != 1 or not lengths[0].isascii() or not lengths[0].isdigit()
                or self.headers.get("Transfer-Encoding") is not None):
            return self.refuse(400, "invalid_content_length")
        if len(lengths[0]) > 5 or int(lengths[0]) > MAX_BODY:
            return self.refuse(413, "body_too_large")
        if not self.server.active.acquire(blocking=False):
            return self.refuse(503, "busy")
        try:
            body = self.rfile.read(int(lengths[0]))
            if len(body) != int(lengths[0]):
                return self.refuse(400, "incomplete_body")
            status, result = action(loads(body))
        except Refused as refused:
            return self.refuse(refused.status, refused.code)
        except (ValueError, RecursionError):
            return self.refuse(400, "invalid_support_request")
        except TimeoutError:
            return self.refuse(408, "request_timeout")
        except Exception:  # never a traceback or a detail of the request
            return self.refuse(500, "internal_error")
        finally:
            self.server.active.release()
        self.reply(status, result)


def check_reports(rulesets, answer_rulesets):
    """The v4 and v5 texts and boards of these rulesets, loaded and checked before the first request."""
    for profile in (*(REPORT_PROFILES[ruleset] for ruleset in rulesets), *(ANSWER_PROFILES[ruleset] for ruleset in answer_rulesets)):
        public_board(profile.ruleset)
        for condition in (DIRECT, DISSENT):
            insights.instructions(condition, profile)


def make_server(port, provider, room_credentials=()):
    """`provider` None means disabled. Checks every fixed text once, before the first request."""
    for ruleset in PROFILES:
        catalog(ruleset)
        for condition in (DIRECT, DISSENT):
            instructions(condition, ruleset)
            response_format(condition, ruleset)
    check_reports(REPORT_PROFILES, ANSWER_PROFILES)
    check_all(PROFILES, REPORT_PROFILES, ANSWER_PROFILES)
    server = ThreadingHTTPServer(("127.0.0.1", port), Handler)
    server.daemon_threads = True
    server.support = SupportService(provider)
    server.rooms = rooms.RoomRoutes(server.support, room_credentials) if room_credentials else None
    server.active = threading.BoundedSemaphore(MAX_ACTIVE)
    return server


def main():
    parser = argparse.ArgumentParser(description="Stage 5 Cedar Valley support service (loopback only).")
    parser.add_argument("--port", type=int, default=8788)
    parser.add_argument("--provider", choices=("simulation", "openai", "disabled"), default="simulation")
    args = parser.parse_args()
    try:
        provider = {"simulation": SimulationProvider, "openai": OpenAIProvider.from_environment,
                    "disabled": lambda: None}[args.provider]()
        room_credentials = rooms.credentials(os.environ.get(rooms.SETTING, ""))
    except ValueError as problem:
        parser.error(str(problem))
    with make_server(args.port, provider, room_credentials) as server:
        print(f"CLSR Stage 5 ({args.provider}) at http://127.0.0.1:{server.server_port}{ANSWERS_ROUTE} (earlier games: {REPORTS_ROUTE}, {ROUTE})", flush=True)
        if room_credentials:
            print("Room routes: on, with the credential of this computer.", flush=True)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass
    if provider is not None:
        print(provider.totals)


if __name__ == "__main__":
    main()
