"""Public map state and plan arithmetic. Everything here comes from facts the board shows players."""

from collections import namedtuple
from fractions import Fraction

from ..support import require
from .versions import CARRY_LIMIT


CAMP = "Camp"
TELESCOPE_REACH = 2
MAX_COVERAGES = 5000
MAX_PLANS = 16

# `remaining` is None while a branch total is unknown.
# One branch a plan enters: its state before the plan, and how many unreached sites the plan covers.
Share = namedtuple("Share", "root confirmed remaining unreached covered")
Plan = namedtuple("Plan", "sites targets cost carried expired opens shares certain spread saving")


class Board:
    """The fixed public graph. Site order is map order, and a parent always comes before its children."""

    def __init__(self, sites, branches):
        self.order = tuple(site["id"] for site in sites)
        self.index = {site: i for i, site in enumerate(self.order)}
        self.parent = {site["id"]: site["parent"] for site in sites}
        self.cost = {site["id"]: site["cost"] for site in sites}
        self.root = {}
        for site in self.order:
            parent = self.parent[site]
            self.root[site] = site if parent == CAMP else self.root[parent]
        self.roots = tuple(branch["root"] for branch in branches)
        self.name = {branch["root"]: branch["name"] for branch in branches}
        self.estimate = {branch["root"]: branch["estimate"] for branch in branches}

    def members(self, root):
        return [site for site in self.order if self.root[site] == root]

    def to_confirm(self, root):
        """Strictly more than half of the branch."""
        return len(self.members(root)) // 2 + 1

    def path(self, site):
        """Sites from the first one after Camp to the target."""
        path = []
        while site != CAMP:
            path.append(site)
            site = self.parent[site]
        path.reverse()
        return path

    def ordered(self, sites):
        return sorted(sites, key=self.index.__getitem__)


class PublicState:
    """What the team knows and has reached at one moment. Rebuilt from the history on every call."""

    def __init__(self, board):
        self.board = board
        self.reached = set()
        self.total = dict(board.estimate)
        self.confirmed = set()
        self.observed = dict.fromkeys(board.roots, 0)
        self.rescued = dict.fromkeys(board.roots, 0)
        self.score = 0
        # v4 only: every released observation, site -> [(round, counts entered, rising)]. An empty tuple of counts
        # means that the site was observed and nobody gave a number.
        self.seen = {}
        # v5 only: how many players answered Unsure, site -> {round: number}. It is not a count and never stands for one.
        self.unsure = {}

    def new_sites(self, targets):
        """Unpaid sites on the union of the Camp-to-target paths, each once."""
        union = {site for target in targets for site in self.board.path(target)}
        return self.board.ordered(union - self.reached)

    def price(self, sites):
        return sum(self.board.cost[site] for site in sites)

    def quote(self, targets):
        return self.price(self.new_sites(targets))

    def remaining(self, root):
        """People left under the public total, or None while there is no public total."""
        return None if self.total[root] is None else max(0, self.total[root] - self.rescued[root])

    def unsure_at(self, site):
        """How many answers for a site that is still unreached were Unsure. Its real result replaces them."""
        return 0 if site in self.reached else sum(self.unsure.get(site, {}).values())

    def unreached(self, root=None):
        return [site for site in self.board.order
                if site not in self.reached and (root is None or self.board.root[site] == root)]

    def in_range(self, extra=()):
        """Unreached sites at most two trail edges past Camp or reached ground."""
        ground = self.reached.union(extra)
        return [site for site in self.board.order if site not in ground
                and sum(step not in ground for step in self.board.path(site)) <= TELESCOPE_REACH]

    def branch_table(self):
        return [{"root": root, "total": self.total[root], "confirmed": root in self.confirmed,
                 "observed": self.observed[root], "rescued": self.rescued[root],
                 "remaining": self.remaining(root)} for root in self.board.roots]


def describe_plan(state, sites, balance, last_round):
    """Every public consequence of newly reaching exactly these sites."""
    board = state.board
    inner = {board.parent[site] for site in sites}
    targets = tuple(site for site in sites if site not in inner)
    cost = state.price(sites)
    unspent = balance - cost
    carried = 0 if last_round else min(unspent, CARRY_LIMIT)
    expired = 0 if last_round else unspent - carried
    now = set(state.in_range())
    opens = () if last_round else tuple(site for site in state.in_range(sites) if site not in now)
    shares = tuple(
        Share(root, root in state.confirmed, state.remaining(root), len(state.unreached(root)),
              sum(board.root[site] == root for site in sites))
        for root in board.roots if any(board.root[site] == root for site in sites))
    certain = sum(share.remaining for share in shares if share.confirmed and share.covered == share.unreached)
    spread = sum((Fraction(share.remaining * share.covered, share.unreached) for share in shares if share.remaining is not None), Fraction(0))
    saving = sum(state.quote([target]) for target in targets) - cost
    return Plan(tuple(sites), targets, cost, carried, expired, opens, shares, certain, spread, saving)


def affordable_plans(state, balance, last_round):
    """Every distinct affordable set of newly reached sites, once each, including sending nobody.

    Plans that name different destinations but reach the same new sites are one plan here."""
    board = state.board
    unreached = state.unreached()
    found = []

    def extend(start, chosen, cost):
        found.append(chosen)
        require(len(found) <= MAX_COVERAGES)
        for i in range(start, len(unreached)):
            site = unreached[i]
            parent = board.parent[site]
            if parent != CAMP and parent not in state.reached and parent not in chosen:
                continue
            if cost + board.cost[site] <= balance:
                extend(i + 1, chosen + (site,), cost + board.cost[site])

    extend(0, (), 0)
    return [describe_plan(state, sites, balance, last_round) for sites in found]


def _spread(plan, confirmed):
    return sum((Fraction(share.remaining * share.covered, share.unreached)
                for share in plan.shares if share.confirmed is confirmed and share.remaining is not None), Fraction(0))


def _unknown_ground(plan):
    """Sites a plan reaches on branches without any public number."""
    return sum(share.covered for share in plan.shares if share.remaining is None)


def shortlist(plans, required, state, last_round):
    """At most MAX_PLANS plans that keep the public tradeoffs visible. See README, "Plan shortlist".

    `required` (the current plan, sending nobody, affordable drafts) is always kept. When every
    affordable plan fits, nothing is pruned. Otherwise one plan is kept for the best value on each
    public criterion; ties go to the cheaper plan, then to map order."""
    index = state.board.index

    def position(plan):
        return plan.cost, tuple(index[site] for site in plan.sites)

    by_sites = {plan.sites: plan for plan in plans}
    kept = {sites: by_sites[sites] for sites in required}
    if len(plans) <= MAX_PLANS:
        kept = by_sites
    else:
        paid = [plan for plan in plans if plan.cost > 0]
        cheapest = min(plan.cost for plan in paid)
        criteria = [
            (paid, lambda plan: plan.spread),                                       # overall public expectation
            (paid, lambda plan: _spread(plan, True)),                               # confirmed evidence
            (paid, lambda plan: _spread(plan, False)),                              # estimated evidence (V2 boards)
            (paid, _unknown_ground),                                                # ground nobody has a number for
            (paid, lambda plan: len(plan.sites)),                                   # most ground now
            (paid, lambda plan: len(plan.opens)),                                   # most future access
            (paid, lambda plan: plan.saving),                                       # shared trail
            ([plan for plan in paid if plan.cost == cheapest], lambda plan: plan.spread),   # low cost
            ([plan for plan in paid if not last_round and plan.carried == CARRY_LIMIT and plan.expired == 0],
             lambda plan: plan.spread),                                             # full carryover, no waste
        ]
        for root in state.board.roots:                                              # one plan inside each branch
            criteria.append(([plan for plan in paid if [share.root for share in plan.shares] == [root]],
                             lambda plan: (len(plan.sites), plan.spread)))
        for pool, score in criteria:
            if len(kept) >= MAX_PLANS:
                break
            if not pool:
                continue
            best = max(score(plan) for plan in pool)
            if best:
                choice = min((plan for plan in pool if score(plan) == best), key=position)
                kept[choice.sites] = choice
    return sorted(kept.values(), key=position)
