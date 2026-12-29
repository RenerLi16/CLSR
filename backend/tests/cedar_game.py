"""Builds legal positions for the support tests and the offline evaluation. OFFLINE; no part of the service.

A game starts at Camp and goes through real observations and dispatches, so a confirmed branch, a balance or a history
that could not happen cannot be constructed here either. The placements are given by the caller. They decide only what
the rules make public: rescues at reached sites and the total of a confirmed branch."""

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

from backend.stage5.contract import SupportRequest, public_board, read_reports_board  # noqa: E402
from backend.stage5.facts import PublicState  # noqa: E402
from backend.stage5.insights import ReportsAnalysis  # noqa: E402
from backend.stage5.versions import ANSWERS_CONTRACT, CARRY_LIMIT, GRANTS, REPORTS_CONTRACT, ROUNDS  # noqa: E402

DIRECT, DISSENT = "direct_recommendation", "constructive_dissent"
STUDY, CANDIDATE, FINAL_ROUND = "cedar_four_round_v3", "cedar_four_round_v4_dev", "cedar_four_round_v5_dev"
RELEASE = "cedar_four_round_v5"  # the default of new games; STUDY is the earlier V3 board
# Invented placements with the published 21 people, unlike the map's own. Tests that need no particular ones use these.
INVENTED = dict(A1=1, A2=0, A3=2, A4=1, B1=0, B2=3, B3=2, B4=0, C1=1, C2=1, C3=2, C4=0, C5=2, D1=2, D2=3, D3=1)


UNSURE = "unsure"


class Game:
    """`answers` True writes the v5 contract, where every look has a count or UNSURE. Otherwise v4, where None skips a count."""

    def __init__(self, ruleset=STUDY, people=INVENTED, answers=False):
        self.answers = answers
        self.raw_board = public_board(ruleset)
        self.board, _, _ = read_reports_board(self.raw_board)
        assert sum(people.values()) == self.board.population and set(people) == set(self.board.order)
        self.people, self.state = people, PublicState(self.board)
        self.history, self.carried, self.shown = [], 0, []

    @property
    def round(self):
        return len(self.history) + 1

    @property
    def balance(self):
        return GRANTS[self.round - 1] + self.carried

    def look(self, *looks):
        """The round's one release: up to three (site, answer) pairs. None is a skipped report of v4, UNSURE an answer of v5."""
        assert all((count is None) <= (not self.answers) and (count == UNSURE) <= self.answers for _, count in looks), "an answer of the other contract"
        state, visible = self.state, set(self.state.in_range())
        assert len(looks) <= 3 and all(site in visible for site, _ in looks), "out of range"
        before, found = dict(state.observed), {}
        for site, count in looks:
            found.setdefault(site, []).extend([] if count in (None, UNSURE) else [count])
        unsure = {site: sum(1 for other, count in looks if other == site and count == UNSURE) for site in found}
        for site in found:
            if site not in state.seen:
                state.observed[self.board.root[site]] += 1
            state.seen.setdefault(site, []).append((self.round, tuple(sorted(found[site]))))
            if unsure[site]:
                state.unsure.setdefault(site, {})[self.round] = unsure[site]
        confirmed = [root for root in self.board.roots if root not in state.confirmed and state.observed[root] >= self.board.to_confirm(root)]
        for root in confirmed:
            state.confirmed.add(root)
            state.total[root] = sum(self.people[site] for site in self.board.members(root))
        self.released = {"sites": [{"id": site, "values": sorted(found[site]), **({"unsure_count": unsure[site]} if self.answers else {})} for site in self.board.ordered(found)],
                         "progress": [{"root": root, "observed": state.observed[root]} for root in self.board.roots if state.observed[root] != before[root]],
                         "confirmed": [{"root": root, "total": state.total[root]} for root in confirmed]}
        return self

    def _plan(self, targets):
        cost = self.state.quote(targets)
        assert cost <= self.balance, "not affordable"
        return {"targets": self.board.ordered(targets), "cost": cost}

    def _opening(self):
        return {"round": self.round, "opening_lp": self.balance, "grant": GRANTS[self.round - 1], "carry_in": self.carried, "released": self.released}

    def request(self, draft, condition=DIRECT, proposals=None, provider="simulation", number=1, **more):
        """The request at a provisional lock on `draft`."""
        state = self.state
        given = [{"targets": self.board.ordered(targets), "reason": reason} for targets, reason in (proposals or [(draft, "access"), ((), None), (draft, None)])]
        given.sort(key=lambda item: json.dumps(item, separators=(",", ":")))
        return {"version": ANSWERS_CONTRACT if self.answers else REPORTS_CONTRACT, "game": f"{number:032x}", "request_id": f"{number * 10 + self.round:032x}", "lock_id": f"{number * 100 + self.round:032x}",
                "round": self.round, "condition": condition, "provider": provider, "pins": {"prompt_version": None, "model": None}, "shown": list(self.shown),
                "input": {"board": json.loads(json.dumps(self.raw_board)), "history": json.loads(json.dumps(self.history)), "current": {
                    **self._opening(), "provisional": self._plan(draft), "proposals": given, "state": {
                        "score": state.score, "upcoming_grants": list(GRANTS[self.round:]), "reached": self.board.ordered(state.reached),
                        "branches": state.branch_table(), "quotes": [{"id": site, "alone": state.quote([site])} for site in state.unreached()],
                        "reports": [{"id": site, "round": number, "values": list(values), **({"unsure_count": state.unsure.get(site, {}).get(number, 0)} if self.answers else {})} for site in self.board.order for number, values in state.seen.get(site, ())]}}},
                **more}

    def analysis(self, draft, condition=DIRECT, **more):
        return ReportsAnalysis(SupportRequest(self.request(draft, condition, **more)))

    def send(self, final=(), provisional=None):
        """The locked plan is carried out and the next round opens."""
        state, entry = self.state, self._opening()
        entry["provisional"], entry["final"] = self._plan(final if provisional is None else provisional), self._plan(final)
        new, crossed, dispatches = state.new_sites(final), set(state.reached), []
        for target in entry["final"]["targets"]:
            fresh = [site for site in self.board.path(target) if site not in crossed]
            crossed.update(fresh)
            dispatches.append({"target": target, "new_sites": fresh, "rescued": sum(self.people[site] for site in fresh)})
        left = self.balance - entry["final"]["cost"]
        state.reached.update(new)
        for site in new:
            state.rescued[self.board.root[site]] += self.people[site]
        rescued = sum(self.people[site] for site in new)
        state.score += rescued
        carried = min(left, CARRY_LIMIT)
        entry["result"] = {"dispatches": dispatches, "sites": [{"id": site, "rescued": self.people[site]} for site in new], "rescued": rescued,
                           "score": state.score, "spent": entry["final"]["cost"], "balance_after": left, "carried": carried, "expired": left - carried}
        self.history.append(entry)
        self.carried, self.released = carried if len(self.history) < ROUNDS else 0, None
        return self


def as_v3(raw):
    """The same decision as the earlier contract knew it: no reports, no list of observed sites and no population."""
    old = json.loads(json.dumps(raw))
    old["version"], old["last_shown"] = "rescue-support-v3", None
    del old["shown"], old["input"]["board"]["population"], old["input"]["current"]["state"]["reports"]
    for branch in old["input"]["board"]["branches"]:
        branch["estimate"] = None
    for entry in (*old["input"]["history"], old["input"]["current"]):
        del entry["released"]["sites"]
        for item in entry["released"]["confirmed"]:
            item["estimate_before"] = None
    for proposal in old["input"]["current"]["proposals"]:
        proposal["branch"] = None
    return old
