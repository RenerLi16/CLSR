"""Validates a rescue-support-v3, -v4 or -v5 request and rebuilds the public game from its history.

The client's own totals are never trusted: every price, balance, score, branch total and reached
site is recomputed from the first round on, and any disagreement rejects the request. The result
holds only typed, canonical values, so nothing outside this allowlist can go further."""

import functools
import hashlib
import json
import re
from pathlib import Path

from ..support import DIRECT, DISSENT, REASONS, fields, integer, require, site_id
from .facts import CAMP, Board, PublicState
from .versions import (ANSWER_PROFILES, ANSWERS_CONTRACT, CARRY_LIMIT, CONTRACT_VERSION, GRANTS, LOCALES, MAX_COUNT, PLAYERS, PROFILES, REPORT_PROFILES,
                       REPORTS_CONTRACT, ROUNDS, SOURCE_LOCALE)


PROVIDERS = ("simulation", "openai")
MAX_SITES = 24
TOKEN = re.compile(r"[0-9a-f]{32}")
LABEL = re.compile(r"[A-Za-z0-9._\-]{1,120}")
CODE = re.compile(r"[a-z0-9_]{1,40}")
NAME = re.compile(r"[A-Za-z][A-Za-z '\-]{0,39}")


def matches(pattern, value):
    require(type(value) is str and pattern.fullmatch(value) is not None)


def items(value, most):
    require(type(value) is list and len(value) <= most)
    return value


def digest(value):
    encoded = json.dumps(value, sort_keys=True, separators=(",", ":")).encode("utf-8")
    return hashlib.sha256(encoded).hexdigest()


def loads(body):
    """Strict JSON: no duplicate keys, NaN or infinity."""
    def unique(pairs):
        found = dict(pairs)
        require(len(found) == len(pairs))
        return found

    def refuse(_):
        require(False)

    return json.loads(body.decode("utf-8"), object_pairs_hook=unique, parse_constant=refuse)


class SupportRequest:
    """A checked request. `state` is the public game at the provisional lock.

    `every_locale`: a room of players with different languages asks once and needs the same selection in all of them.
    Only the internal room route sets it (rooms.py); no browser can."""

    def __init__(self, raw, every_locale=False):
        # `locale` is optional: earlier clients do not send it, and their replies keep their earlier shape.
        require(type(raw) is dict)
        self.names_locale = "locale" in raw
        self.contract = raw.get("version")
        self.answers = self.contract == ANSWERS_CONTRACT  # every completed look has a count or an Unsure
        self.reports = self.answers or self.contract == REPORTS_CONTRACT
        fields(raw, "version", "game", "request_id", "lock_id", "round", "condition", "provider",
               "pins", "shown" if self.reports else "last_shown", "input", *(("locale",) if self.names_locale else ()))
        self.locale = raw["locale"] if self.names_locale else SOURCE_LOCALE
        require(type(self.locale) is str and self.locale in LOCALES)
        self.every_locale = every_locale
        require(not every_locale or self.names_locale and self.locale == SOURCE_LOCALE)
        require(self.reports or self.contract == CONTRACT_VERSION)
        for name in ("game", "request_id", "lock_id"):
            matches(TOKEN, raw[name])
        require(raw["condition"] in (DIRECT, DISSENT) and raw["provider"] in PROVIDERS)
        integer(raw["round"], 1, ROUNDS)
        self.game, self.request_id, self.lock_id = raw["game"], raw["request_id"], raw["lock_id"]
        self.round, self.condition, self.provider = raw["round"], raw["condition"], raw["provider"]
        self.last_round = self.round == ROUNDS

        fields(raw["pins"], "prompt_version", "model")
        for pin in raw["pins"].values():
            if pin is not None:
                matches(LABEL, pin)
        self.pins = dict(raw["pins"])
        # The last question actually displayed: used to avoid repeating it, never sent to the model.
        self.last_shown, self.shown = None, ()
        if self.reports:
            # The comparisons this game was already shown. Only to vary equally useful ones; never sent to the model.
            self.shown = tuple(items(raw["shown"], ROUNDS - 1))
            for value in self.shown:
                matches(CODE, value)
            # v5 lists one for each message shown, in order. A repeat is a fact: it decides the wording of the next one.
            require((self.answers or len(set(self.shown)) == len(self.shown)) and len(self.shown) < self.round)
        elif raw["last_shown"] is not None:
            fields(raw["last_shown"], "question_id", "phrasing_id")
            for value in raw["last_shown"].values():
                matches(CODE, value)
            require(self.round > 1 and self.condition == DISSENT)
            self.last_shown = (raw["last_shown"]["question_id"], raw["last_shown"]["phrasing_id"])

        fields(raw["input"], "board", "history", "current")
        read = read_reports_board if self.reports else read_board
        self.board, self.board_view, self.profile = read(raw["input"]["board"])
        if self.answers:
            self.profile = ANSWER_PROFILES[self.profile.ruleset]
        release = read_answers if self.answers else read_reports if self.reports else read_release
        self.state = PublicState(self.board)
        history = items(raw["input"]["history"], ROUNDS - 1)
        require(len(history) == self.round - 1)  # every completed round, none twice
        self.rounds, carried = [], 0
        for number, record in enumerate(history, 1):
            entry, carried = read_round(record, number, carried, self.state, release)
            self.rounds.append(entry)
        self._read_current(raw["input"]["current"], carried, release)

        self.digest = digest(raw)
        self.board_digest = digest(self.board_view)
        self.history_digests = [digest(entry) for entry in self.rounds]

    def _read_current(self, raw, carried, release):
        fields(raw, "round", "opening_lp", "grant", "carry_in", "released", "provisional", "proposals", "state")
        state = self.state
        self.opening = read_opening(raw, self.round, carried)
        self.released = release(raw["released"], state, self.round)
        self.targets, self.cost = read_plan(raw["provisional"], state, self.opening["opening_lp"])

        # Private first drafts, as an unordered set of three. They need not be affordable.
        proposals = []
        require(len(items(raw["proposals"], PLAYERS)) == PLAYERS)
        for proposal in raw["proposals"]:
            fields(proposal, "targets", "reason", *(() if self.reports else ("branch",)))
            reason, branch = proposal["reason"], None if self.reports else proposal["branch"]
            require(reason is None or (type(reason) is str and reason in REASONS))
            require(branch is None or (type(branch) is str and branch in self.board.roots))
            proposals.append((read_targets(proposal["targets"], self.board), reason, branch))
        self.proposals = sorted(proposals, key=lambda item: (
            [self.board.index[site] for site in item[0]], item[1] or "", item[2] or ""))

        # The game's own public view at the lock must agree with the replayed history.
        fields(raw["state"], "score", "upcoming_grants", "reached", "branches", "quotes", *(("reports",) if self.reports else ()))
        require(raw["state"] == {
            **({"reports": report_table(state, self.answers)} if self.reports else {}),
            "score": state.score, "upcoming_grants": list(GRANTS[self.round:]),
            "reached": self.board.ordered(state.reached), "branches": state.branch_table(),
            "quotes": [{"id": site, "alone": state.quote([site])} for site in state.unreached()]})


def read_board(raw):
    fields(raw, "ruleset", "rounds", "grants", "carry_limit", "sites", "branches")
    integer(raw["rounds"], ROUNDS, ROUNDS)
    integer(raw["carry_limit"], CARRY_LIMIT, CARRY_LIMIT)
    require(type(raw["ruleset"]) is str and raw["ruleset"] in PROFILES and raw["grants"] == list(GRANTS))
    profile = PROFILES[raw["ruleset"]]
    known, roots, sites, branches = set(), [], [], []
    for site in items(raw["sites"], MAX_SITES):
        fields(site, "id", "parent", "cost")
        site_id(site["id"])
        site_id(site["parent"])
        integer(site["cost"], 1, 20)
        require(site["id"] != CAMP and site["id"] not in known)
        require(site["parent"] == CAMP or site["parent"] in known)
        known.add(site["id"])
        if site["parent"] == CAMP:
            roots.append(site["id"])
        sites.append({"id": site["id"], "parent": site["parent"], "cost": site["cost"]})
    for branch in items(raw["branches"], MAX_SITES):
        fields(branch, "root", "name", "estimate")
        matches(NAME, branch["name"])
        if profile.estimates:
            integer(branch["estimate"], 0, 100)
        else:
            require(branch["estimate"] is None)  # unknown is never sent as a number, not even zero
        branches.append({"root": branch["root"], "name": branch["name"], "estimate": branch["estimate"]})
    require(sites and [branch["root"] for branch in branches] == roots)
    require(len({branch["name"] for branch in branches}) == len(branches))
    return Board(sites, branches), {"ruleset": profile.ruleset, "sites": sites, "branches": branches}, profile


def read_reports_board(raw):
    """v4: exactly one of the known public boards. A name stands for its prices, so other prices are refused."""
    require(type(raw) is dict and type(raw.get("ruleset")) is str and raw["ruleset"] in REPORT_PROFILES)
    require(digest(raw) == digest(public_board(raw["ruleset"])))  # the whole board, and 1 is neither 1.0 nor true
    sites, branches = [dict(site) for site in raw["sites"]], [dict(branch) for branch in raw["branches"]]
    board = Board(sites, [{**branch, "estimate": None} for branch in branches])
    board.population = raw["population"]
    return board, {"ruleset": raw["ruleset"], "population": raw["population"], "sites": sites, "branches": branches}, REPORT_PROFILES[raw["ruleset"]]


@functools.lru_cache(maxsize=None)
def public_board(ruleset):
    """The board as the game's own serializer wrote it (Tools/CLSR.Offline, "fixtures"). Public facts only."""
    path = Path(__file__).resolve().parent / "resources" / f"board_{ruleset}.json"
    return json.loads(path.read_text(encoding="utf-8"))


def read_opening(raw, number, carried):
    integer(raw["round"], number, number)
    grant = GRANTS[number - 1]
    integer(raw["grant"], grant, grant)
    integer(raw["carry_in"], carried, carried)
    integer(raw["opening_lp"], carried + grant, carried + grant)
    return {"round": number, "opening_lp": carried + grant, "grant": grant, "carry_in": carried}


def read_answers(raw, state, number):
    """v5: the same with what every completed look must have, a count or an Unsure. See `read_reports`."""
    return read_reports(raw, state, number, answers=True)


def read_reports(raw, state, number, answers=False):
    """v4: the round's observations with the counts players entered, before anyone proposed or anything was sent.

    A count may be wrong, so it is checked for form only. What must hold is the public arithmetic around it: every site
    was in range when the round opened, no more looks than players, and progress and confirmations that follow."""
    board = state.board
    fields(raw, "sites", "progress", "confirmed")
    visible, listed, looks, before = set(state.in_range()), [], 0, dict(state.observed)
    for item in items(raw["sites"], PLAYERS):
        fields(item, "id", "values", *(("unsure_count",) if answers else ()))
        require(type(item["id"]) is str and item["id"] in visible)
        values = items(item["values"], PLAYERS)
        for value in values:
            integer(value, 0, MAX_COUNT)
        require(values == sorted(values))
        listed.append(item["id"])
        if answers:
            # One answer for each look: a listed site without any was not observed, and nothing stands in for an answer.
            integer(item["unsure_count"], 0, PLAYERS)
            require(len(values) + item["unsure_count"] > 0)
            looks += len(values) + item["unsure_count"]
        else:
            looks += max(1, len(values))
    require(len(set(listed)) == len(listed) and listed == board.ordered(listed) and looks <= PLAYERS)
    entry = {item["id"]: list(item["values"]) for item in raw["sites"]}
    for site in listed:
        if site not in state.seen:
            state.observed[board.root[site]] += 1
        state.seen.setdefault(site, []).append((number, tuple(entry[site])))
    if answers:
        for item in raw["sites"]:
            if item["unsure_count"]:
                state.unsure.setdefault(item["id"], {})[number] = item["unsure_count"]
        entry = {item["id"]: {"values": list(item["values"]), "unsure_count": item["unsure_count"]} for item in raw["sites"]}
    progress = [{"root": root, "observed": state.observed[root]} for root in board.roots if state.observed[root] != before[root]]
    require(raw["progress"] == progress)
    due = [root for root in board.roots if root not in state.confirmed and state.observed[root] >= board.to_confirm(root)]
    require([item.get("root") if type(item) is dict else None for item in items(raw["confirmed"], len(board.roots))] == due)
    for item in raw["confirmed"]:
        fields(item, "root", "total")
        integer(item["total"], state.rescued[item["root"]], board.population)
        state.confirmed.add(item["root"])
        state.total[item["root"]] = item["total"]
    # What is confirmed can never be more than the published number of people.
    require(sum(state.total[root] if root in state.confirmed else state.rescued[root] for root in board.roots) <= board.population)
    return {"observed_sites": entry, "progress": {item["root"]: item["observed"] for item in progress},
            "confirmed": {root: state.total[root] for root in due}}


def report_table(state, answers=False):
    """Every released observation in map order, then by round, as the game's own board has it."""
    return [{"id": site, "round": number, "values": list(values), **({"unsure_count": state.unsure.get(site, {}).get(number, 0)} if answers else {})}
            for site in state.board.order for number, values in state.seen.get(site, ())]


def read_release(raw, state, number=None):
    """What became public when discussion opened: new observation counts and confirmed totals."""
    board = state.board
    fields(raw, "progress", "confirmed")
    observed, confirmed, added = {}, {}, 0
    for item in items(raw["progress"], len(board.roots)):
        fields(item, "root", "observed")
        root = item["root"]
        require(type(root) is str and root in board.roots and root not in observed)
        integer(item["observed"], state.observed[root] + 1, len(board.members(root)))
        added += item["observed"] - state.observed[root]
        observed[root] = item["observed"]
    require(added <= PLAYERS)  # one look each
    state.observed.update(observed)
    for item in items(raw["confirmed"], len(board.roots)):
        fields(item, "root", "estimate_before", "total")
        root = item["root"]
        require(type(root) is str and root in board.roots and root not in state.confirmed)
        require(type(item["estimate_before"]) is type(state.total[root]) and item["estimate_before"] == state.total[root])
        integer(item["total"], state.rescued[root], 100)
        confirmed[root] = {"estimate_before": state.total[root], "total": item["total"]}
        state.confirmed.add(root)
    for root, change in confirmed.items():
        state.total[root] = change["total"]
    for root in board.roots:
        require((root in state.confirmed) == (state.observed[root] >= board.to_confirm(root)))
    return {"observed": {root: observed[root] for root in board.roots if root in observed},
            "confirmed": {root: confirmed[root] for root in board.roots if root in confirmed}}


def read_targets(raw, board):
    for target in items(raw, len(board.order)):
        require(type(target) is str and target in board.index)
    require(len(set(raw)) == len(raw))
    return board.ordered(raw)


def read_plan(raw, state, budget):
    fields(raw, "targets", "cost")
    targets = read_targets(raw["targets"], state.board)
    cost = state.quote(targets)
    integer(raw["cost"], cost, cost)
    require(cost <= budget)
    return targets, cost


def read_round(raw, number, carried, state, release=None):
    """One completed round. Applies it to `state` and returns its canonical entry and the carryover."""
    fields(raw, "round", "opening_lp", "grant", "carry_in", "released", "provisional", "final", "result")
    entry = read_opening(raw, number, carried)
    balance = entry["opening_lp"]
    entry["released"] = (release or read_release)(raw["released"], state, number)
    provisional, provisional_cost = read_plan(raw["provisional"], state, balance)
    final, cost = read_plan(raw["final"], state, balance)
    entry["provisional"] = {"targets": provisional, "cost": provisional_cost}
    entry["final"] = {"targets": final, "cost": cost}
    entry["revision"] = {"added": [site for site in final if site not in provisional],
                         "removed": [site for site in provisional if site not in final]}

    result = raw["result"]
    fields(result, "dispatches", "sites", "rescued", "score", "spent", "balance_after", "carried", "expired")
    board, new_sites, found = state.board, state.new_sites(final), {}
    require(len(items(result["sites"], len(board.order))) == len(new_sites))
    for item, site in zip(result["sites"], new_sites):
        fields(item, "id", "rescued")
        require(item["id"] == site)
        integer(item["rescued"], 0, 100)
        found[site] = item["rescued"]
    # Each new site belongs to the first dispatch, in map order, that crosses it.
    dispatches, crossed = [], set(state.reached)
    for target in final:
        fresh = [site for site in board.path(target) if site not in crossed]
        crossed.update(fresh)
        dispatches.append({"target": target, "new_sites": fresh, "rescued": sum(found[site] for site in fresh)})
    require(result["dispatches"] == dispatches)

    state.reached.update(new_sites)
    for site, people in found.items():
        state.rescued[board.root[site]] += people
        state.score += people
    for root in state.confirmed:
        require(state.rescued[root] <= state.total[root])
    left = balance - cost
    carried = min(left, CARRY_LIMIT)
    expected = {"dispatches": dispatches, "sites": found, "rescued": sum(found.values()), "score": state.score,
                "spent": cost, "balance_after": left, "carried": carried, "expired": left - carried}
    for name in ("rescued", "score", "spent", "balance_after", "carried", "expired"):
        integer(result[name], expected[name], expected[name])
    entry["result"] = expected
    return entry, carried
