"""The internal routes of the online game's room service (backend/rooms). Machine to machine, never from a browser.

They run the same service as /v5/support: the same contract, replay records, eligibility, provider, limits and wording.
Two things differ. The caller proves itself with a service credential, checked before anything else. And one request,
always in the canonical language, returns the one selection in every language, because the three players of a room may
each read their own. There is no second selection and no second model call for that."""

import hashlib
import hmac
import re

from ..support import require
from .versions import ANSWERS_CONTRACT, CONTRACT_VERSION, REPORTS_CONTRACT


SETTING = "CLSR_ROOM_AI_CREDENTIAL"
# Each pair takes one contract only. v3: rooms where every completed look has an answer (v5 contract). v2: a room service
# from before that (v4). v1: one from before the shared reports (v3).
OLD_ROUTE = "/internal/v1/rooms/support"
OLD_END_ROUTE = "/internal/v1/rooms/support/end"
REPORTS_ROUTE = "/internal/v2/rooms/support"
REPORTS_END_ROUTE = "/internal/v2/rooms/support/end"
ROUTE = "/internal/v3/rooms/support"
END_ROUTE = "/internal/v3/rooms/support/end"
ROUTES = frozenset((ROUTE, END_ROUTE, REPORTS_ROUTE, REPORTS_END_ROUTE, OLD_ROUTE, OLD_END_ROUTE))
OLD_ENVELOPE, REPORTS_ENVELOPE, ENVELOPE = "clsr-room-support-1", "clsr-room-support-2", "clsr-room-support-3"  # the room service checks it (SupportClient.cs)
DENIED = "credential_denied"


def credentials(text):
    """The accepted service credentials. Two at a time let the operator change one without a gap."""
    found = [item.strip() for item in text.split(",") if item.strip()]
    if len(found) > 3 or not all(re.fullmatch(r"[!-+\--~]{32,256}", item) for item in found):
        raise ValueError(f"{SETTING} must hold one to three credentials of 32 to 256 printable characters, separated by commas.")
    return found


class RoomRoutes:
    def __init__(self, service, accepted):
        self._service = service
        self._accepted = [hashlib.sha256(f"Bearer {item}".encode("ascii")).digest() for item in accepted]
        self.actions = {ROUTE: self.answer, END_ROUTE: service.end_answers, REPORTS_ROUTE: self.answer_reports, REPORTS_END_ROUTE: service.end_reports,
                        OLD_ROUTE: self.answer_old, OLD_END_ROUTE: service.end}

    def admits(self, headers):
        """Exactly one Authorization header that holds an accepted credential. Every one is compared, always in full."""
        sent = hashlib.sha256((headers[0] if len(headers) == 1 else "").encode("utf-8", "replace")).digest()
        return sum(hmac.compare_digest(sent, item) for item in self._accepted) > 0

    def answer(self, raw):
        return self._answer(raw, ANSWERS_CONTRACT, ENVELOPE)

    def answer_reports(self, raw):
        return self._answer(raw, REPORTS_CONTRACT, REPORTS_ENVELOPE)

    def answer_old(self, raw):
        return self._answer(raw, CONTRACT_VERSION, OLD_ENVELOPE)

    def _answer(self, raw, contract, envelope):
        status, body = self._service.answer(raw, every_locale=True, contract=contract)
        if status != 200:
            return status, body
        reply = {name: value for name, value in body.items() if name != "displays"}
        require("displays" in body)
        return 200, {"version": envelope, "reply": reply, "displays": body["displays"]}
