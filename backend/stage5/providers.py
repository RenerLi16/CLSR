"""Where a selection comes from: a fixed local simulation, or one OpenAI Responses API call."""

import http.client
import json
import os
import queue
import re
import threading
import time
import urllib.error
import urllib.request

from ..openai_provider import DEFAULT_MODEL, ENDPOINT, MAX_REPLY, MODELS, NoRedirect, ProviderFailure
from . import choices, insights
from .prompt import provider_payload


# The whole call, including connecting and reading. Unity waits 12 s, longer than this on purpose.
DEADLINE = 9.0
SOCKET_TIMEOUT = 8


class UsageTotals:
    """Token totals for this process. Numbers only: no text, game or team."""

    def __init__(self):
        self._lock = threading.Lock()
        self.calls = self.reported = self.input = self.cached = self.output = 0

    def started(self):
        with self._lock:
            self.calls += 1

    def add(self, usage):
        with self._lock:
            self.reported += 1
            self.input += usage["input_tokens"]
            self.cached += usage["cached_input_tokens"]
            self.output += usage["output_tokens"]

    def __str__(self):
        # Cached tokens are part of the input total, so they are shown inside it, never added.
        return (f"{self.calls} model calls, {self.reported} with usage: {self.input} input tokens "
                f"(of which {self.cached} cached), {self.output} output tokens")


class SimulationProvider:
    """Local and free. Never contacts a model, and every reply says provider "simulation"."""
    name, model = "simulation", None

    def __init__(self):
        self.totals = UsageTotals()

    def choose(self, analysis):
        return (insights if analysis.request.reports else choices).simulate(analysis), None


class OpenAIProvider:
    """One stateless request per provisional lock. No retry, fallback or second provider."""
    name = "openai"

    def __init__(self, model, api_key, opener=None):
        if model not in MODELS:
            raise ValueError("CLSR_OPENAI_MODEL is not on the backend's model list.")
        if not api_key or not re.fullmatch(r"[!-~]{1,256}", api_key):
            raise ValueError("Live mode needs a valid OPENAI_API_KEY in the backend environment.")
        self.model = model
        self.totals = UsageTotals()
        self._api_key = api_key
        self._opener = opener if opener is not None else urllib.request.build_opener(
            urllib.request.ProxyHandler({}), NoRedirect())

    @classmethod
    def from_environment(cls):
        """Called only when the operator starts the service with --provider openai."""
        if os.environ.get("CLSR_ALLOW_LIVE") != "1":
            raise ValueError("Live OpenAI calls are disabled. Set CLSR_ALLOW_LIVE=1 to approve billable requests.")
        return cls(os.environ.get("CLSR_OPENAI_MODEL", DEFAULT_MODEL), os.environ.get("OPENAI_API_KEY", ""))

    def choose(self, analysis):
        body = json.dumps(provider_payload(self.model, analysis), ensure_ascii=False).encode("utf-8")
        answer = queue.Queue(1)

        def work():
            try:
                answer.put((self._post(body), None))
            except ProviderFailure as failure:
                answer.put((None, str(failure)))
            except Exception:  # keep provider details private
                answer.put((None, "provider_unavailable"))

        # Socket timeouts apply to each step. Waiting on a thread bounds the whole call.
        self.totals.started()
        threading.Thread(target=work, daemon=True).start()
        try:
            raw, failure = answer.get(timeout=DEADLINE)
        except queue.Empty:
            raise ProviderFailure("provider_timeout") from None
        if failure is not None:
            raise ProviderFailure(failure)
        try:
            response = json.loads(raw)
            usage = self._read_usage(response)
            return self._read_output(response), usage
        except (ValueError, TypeError, KeyError, RecursionError):
            raise ProviderFailure("invalid_provider_output") from None

    def _post(self, body):
        outgoing = urllib.request.Request(ENDPOINT, data=body, method="POST", headers={
            "Authorization": "Bearer " + self._api_key, "Content-Type": "application/json"})
        ends = time.monotonic() + DEADLINE
        chunks, size = [], 0
        try:
            with self._opener.open(outgoing, timeout=SOCKET_TIMEOUT) as response:
                while True:
                    chunk = response.read(8192)
                    if not chunk:
                        break
                    size += len(chunk)
                    chunks.append(chunk)
                    if size > MAX_REPLY:
                        raise ProviderFailure("invalid_provider_output")
                    if time.monotonic() > ends:
                        raise ProviderFailure("provider_timeout")
        except urllib.error.HTTPError as failure:
            failure.close()
            raise ProviderFailure("provider_rejected") from None
        except urllib.error.URLError as failure:
            raise ProviderFailure("provider_timeout" if isinstance(failure.reason, TimeoutError)
                                  else "provider_unavailable") from None
        except TimeoutError:
            raise ProviderFailure("provider_timeout") from None
        except (OSError, http.client.HTTPException):
            raise ProviderFailure("provider_unavailable") from None
        return b"".join(chunks)

    def _read_usage(self, response):
        """Counts the tokens even when the answer turns out to be unusable: they were billed."""
        if type(response) is not dict:
            raise ValueError
        usage = response.get("usage")
        if type(usage) is not dict:
            return None
        details = usage.get("input_tokens_details")
        counts = {"input_tokens": usage.get("input_tokens"),
                  "cached_input_tokens": details.get("cached_tokens", 0) if type(details) is dict else 0,
                  "output_tokens": usage.get("output_tokens")}
        if any(type(value) is not int or value < 0 for value in counts.values()):
            return None
        self.totals.add(counts)
        return counts

    @staticmethod
    def _read_output(response):
        """The single completed JSON object, or a failure. Partial and refused answers are never used."""
        if response["status"] == "incomplete":
            raise ProviderFailure("provider_incomplete")
        if response["status"] != "completed" or type(response["output"]) is not list:
            raise ValueError
        messages = [item for item in response["output"] if item["type"] != "reasoning"]
        if len(messages) != 1 or messages[0]["type"] != "message" or messages[0]["status"] != "completed":
            raise ValueError
        content = messages[0]["content"]
        if type(content) is not list or len(content) != 1:
            raise ValueError
        if content[0]["type"] == "refusal":
            raise ProviderFailure("provider_refused")
        if content[0]["type"] != "output_text":
            raise ValueError
        return json.loads(content[0]["text"])
