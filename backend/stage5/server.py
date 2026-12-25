"""Loopback-only Stage 5 support service. Local simulation by default; keeps no records on disk.

    python3 -B -m backend.stage5.server [--port 8788] [--provider simulation|openai|disabled]"""

import argparse
import json
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

from ..openai_provider import ProviderFailure
from ..support import DIRECT, DISSENT, InvalidSupport, fields, require
from .choices import Analysis, catalog, eligible_plans, resolve
from .contract import TOKEN, SupportRequest, loads, matches
from .display import can_name, check_all
from .prompt import instructions, response_format
from .providers import DEADLINE, OpenAIProvider, SimulationProvider
from .sessions import Refused, Registry
from .versions import CONTRACT_VERSION, PROFILES


ROUTE = "/v3/support"
END_ROUTE = "/v3/support/end"
MAX_BODY = 32_768  # the whole four-round history fits several times over
MAX_ACTIVE = 8


class SupportService:
    """Everything between a decoded request and its reply. Holds no team's facts between calls."""

    def __init__(self, provider):
        self.provider, self.registry = provider, Registry()

    def answer(self, raw):
        request = SupportRequest(raw)
        require(can_name(request.locale, request.profile.ruleset, request.board.name.values()))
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
        analysis = Analysis(request)
        if request.condition == DIRECT and not eligible_plans(analysis):
            return 422, {"error": "no_supported_choice"}
        try:
            output, usage = provider.choose(analysis)
            picked = resolve(output, analysis)
        except ProviderFailure as failure:
            return (504 if str(failure) == "provider_timeout" else 502), {"error": str(failure)}
        except InvalidSupport:
            return 502, {"error": "invalid_provider_output"}
        usage = {"reported": usage is not None, **(usage or {
            "input_tokens": 0, "cached_input_tokens": 0, "output_tokens": 0})}
        return 200, {"version": CONTRACT_VERSION, "game": request.game, "request_id": request.request_id,
                     "lock_id": request.lock_id, "round": request.round, "condition": request.condition,
                     "provider": provider.name, "model": provider.model, "prompt_version": request.profile.prompt_version,
                     "catalog_version": request.profile.catalog, **picked, "usage": usage}

    def end(self, raw):
        fields(raw, "version", "game")
        require(raw["version"] == CONTRACT_VERSION)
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
        action = {ROUTE: service.answer, END_ROUTE: service.end}.get(self.path)
        if action is None:
            return self.refuse(404, "not_found")
        # Loopback programs only: a web page cannot use this service, whatever name it resolves.
        port = self.server.server_port
        if self.headers.get("Origin") is not None or self.headers.get("Host") not in (f"127.0.0.1:{port}", f"localhost:{port}"):
            return self.refuse(403, "local_only")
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


def make_server(port, provider):
    """`provider` None means disabled. Checks every fixed text once, before the first request."""
    for ruleset in PROFILES:
        catalog(ruleset)
        for condition in (DIRECT, DISSENT):
            instructions(condition, ruleset)
            response_format(condition, ruleset)
    check_all(PROFILES)
    server = ThreadingHTTPServer(("127.0.0.1", port), Handler)
    server.daemon_threads = True
    server.support = SupportService(provider)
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
    except ValueError as problem:
        parser.error(str(problem))
    with make_server(args.port, provider) as server:
        print(f"CLSR Stage 5 ({args.provider}) at http://127.0.0.1:{server.server_port}{ROUTE}", flush=True)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass
    if provider is not None:
        print(provider.totals)


if __name__ == "__main__":
    main()
