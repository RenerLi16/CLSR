"""The v4 and v5 support path: verified comparisons for one provisional plan, and the checked text of the one that is shown.

Both roles share everything up to the last step. The planner compares the draft with every affordable plan. Each rule below
then looks for one kind of comparison and returns it only when all of its facts hold. A comparison already contains a
complete recommendation (one legal plan, its reason, one limitation) and a question about the same facts, so a model can
only choose between finished pieces: it returns one insight ID and never a plan, a price or a sentence.

The planner's weights decide which comparisons are offered. They never appear in a text or in the model's input."""

import functools
import json
import re
from collections import namedtuple
from pathlib import Path

from ..support import DIRECT, DISSENT, fields, require
from .facts import Share
from .planner import CLEAR, PERSON, SOUND, Planner, counts, exhausted
from .versions import CARRY_LIMIT, GRANTS, LOCALES, MAX_COUNT, ROUNDS


RESOURCES = Path(__file__).resolve().parent / "resources"
MAX_MESSAGE = 360
MAX_OFFERED = 4
MAX_NAMED = 4        # more sites than this do not read as one short sentence
SMALL = 150          # a gain below this is not worth a warning, and the draft is endorsed instead
OPEN_TRADEOFF = 800  # planner-2: where a route decided by a smaller gain than that stands among the third-tier comparisons
ROUTES = {"route_vs_empty", "route_vs_search", "advance_route", "route_elsewhere"}
SCOUTING = {"opens_view", "unknown_ground", "covers_ground", "last_round_ground"}  # true of almost any plan, so weak support on their own
DIVERGENCE = {"proposal_divergence", "proposal_divergence_access"}
SLOT = re.compile(r"\{([a-z_]+)\}")

# option: the recommended plan. reason and question: slot values. limit: (id, values).
Insight = namedtuple("Insight", "id tier gain option reason limit question")

# What a slot holds: destinations by label, one branch by its first site, or a whole number.
SITES = {"skip", "added", "goal", "site", "sites"}
BRANCHES = {"branch"}
NUMBERS = {"saved", "extra", "left", "pool", "goal_cost", "people", "balance", "expired", "carried", "saving", "count", "low", "high", "cost"}


class ReportsAnalysis:
    """One decision. Identical for both roles, whatever the condition of the request."""

    def __init__(self, request):
        self.request, self.state, self.board = request, request.state, request.board
        self.balance, self.last_round = request.opening["opening_lp"], request.last_round
        self.profile, self.catalog, self.compares_routes = request.profile, request.profile.catalog, request.profile.planner != "planner-1"
        self.answers = request.answers  # v5: an Unsure is on record, and the comparisons that need it exist
        self.planner = Planner(self.state, request.round, self.balance)
        self.draft = self.planner.option(request.targets)
        self.insights = {insight.id: insight for insight in _offered(self)}


# ----- Small facts about one plan

def _waste(a, option):
    """What a plan pays for on ground that is certain to be empty."""
    return [site for site in option.sites if exhausted(a.state, a.board.root[site])]


def _covered(a, option):
    """The branches a plan enters, as far as it searches them."""
    return [Share(root, root in a.state.confirmed, a.state.remaining(root), len(a.state.unreached(root)),
                  sum(a.board.root[site] == root for site in option.sites))
            for root in a.board.roots if any(a.board.root[site] == root for site in option.sites)]


def _opens(a, option):
    """New and still useful ground in telescope range next round."""
    if a.last_round:
        return []
    now = set(a.state.in_range())
    return [site for site in a.state.in_range(option.sites) if site not in now and site not in a.state.seen
            and not exhausted(a.state, a.board.root[site])]


def _saving(a, option):
    return sum(a.state.quote([target]) for target in option.targets) - option.cost


def _unreported(a, option):
    """New ground with neither a report nor a confirmed total."""
    return [site for site in option.sites if site not in a.state.seen and a.board.root[site] not in a.state.confirmed]


def _tips(a, sites):
    """The destinations among a set of sites: a parent that is only on the way is not named."""
    inner = {a.board.parent[site] for site in sites}
    return [site for site in sites if site not in inner]


def _reported_zero(a, site):
    """Everybody who gave an answer entered 0. With an Unsure beside it, "was reported empty" would say too much."""
    return counts(a.state, site) == (0,) and not a.state.unsure_at(site)


def conflict_or_unsure(state, site):
    """The evidence for an unreached site is not one clear number: somebody was unsure, or different numbers were entered.
    Two equal counts are no conflict. Always worked out here from the released answers, never taken from a request."""
    return state.unsure_at(site) > 0 or len(counts(state, site)) > 1


def _worth(a, sites):
    return sum(a.planner.weight.get(site, 0) for site in sites)


def _sure(a, option):
    """The part of a plan's planning weight that lies on confirmed branches, where somebody certainly still waits."""
    return _worth(a, [site for site in option.sites if a.board.root[site] in a.state.confirmed])


def _support(a, fits, scouting=False):
    """The team's own draft when it is sound and fits, otherwise the best plan that fits and wastes nothing.

    `scouting`: the reason would only be new ground or a new view. From planner-2 on that alone supports a draft only when
    nothing clearly better was found."""
    strong = a.planner.best.score - a.draft.score < SMALL or not (scouting and a.compares_routes)
    if strong and fits(a.draft) and a.planner.sound(a.draft) and not _waste(a, a.draft):
        return a.draft
    return a.planner.pick(lambda option: fits(option) and not _waste(a, option))


# ----- Limitations. The first that is true of the plan and fits the comparison is used.

def _limit(a, option, *first, branch=None):
    """`branch` is the one that the reason names. One message then speaks of no other branch, in words that could be mixed up."""
    board, shares = a.board, [share for share in _covered(a, option) if branch in (None, share.root)]
    unknown = [share for share in shares if not share.confirmed]
    partly = [share for share in shares if share.confirmed and share.remaining > 0 and share.covered < share.unreached]
    found = {
        "total_unknown": {"branch": max(unknown, key=lambda share: share.covered).root} if unknown else None,
        "place_unknown": {"branch": max(partly, key=lambda share: share.remaining).root} if partly else None,
        "report_may_be_wrong": {} if any(counts(a.state, site) for site in option.sites) else None,
        "points_expire": {"expired": option.expired} if option.expired else None,
        "nothing_carried": {} if not a.last_round and option.cost and not option.carried else None,
        "no_rescue_now": {} if not option.sites else None,
        "leaves_ground": {} if len(a.state.unreached()) > len(option.sites) else None,
        "nothing_more": {},
    }
    order = [*first, "total_unknown", "place_unknown", "points_expire", "no_rescue_now", "nothing_carried", "leaves_ground", "nothing_more"]
    name = next(name for name in order if found[name] is not None)
    return name, found[name]


def _goal_limit(a, goal):
    return ("goal_reported" if counts(a.state, goal) else "goal_unknown"), {"goal": [goal]}


# ----- Routes next round

def _goals(a, option, without):
    """Sites a plan leaves affordable next round and `without` does not, the most promising route first."""
    if a.last_round:
        return []
    found = []
    for site in a.state.unreached():
        if site in option.sites or site in without.sites or exhausted(a.state, a.board.root[site]) or _reported_zero(a, site):
            continue
        here, there = a.planner.extra_cost(option, [site]), a.planner.extra_cost(without, [site])
        if here <= option.pool and there > without.pool:
            route = [step for step in a.board.path(site) if step not in a.state.reached and step not in option.sites]
            # Of routes with the same promise the farther end is named: it is what the budget decides.
            found.append((-_worth(a, route), -here, a.board.index[site], site))
    return [entry[-1] for entry in sorted(found)]


def _survives(a, option):
    """With disputed counts: the plan does at least as well as the draft whichever of them is right."""
    return not a.planner.disputed or all(scores[option.mask] >= scores[a.draft.mask] for scores, _ in a.planner.extremes)


def _routes(a):
    """planner-2: the best plan of each kind that keeps a route the draft gives up, however small its lead is.

    inside: a part of the draft, or nobody at all. advance: it pays for the first part of the route now. elsewhere: a cheaper
    plan with other ground in it, which keeps the route only by the points it leaves. Every price is the one after that plan.
    Returns {kind: (option, goal)}."""
    draft, found = a.draft, {}
    if a.last_round or not draft.sites:
        return found
    for option in a.planner.options:
        if option.score <= draft.score or not a.planner.sound(option):
            break
        if _waste(a, option) or not _survives(a, option):
            continue
        goals = _goals(a, option, draft)
        if not goals:
            continue
        paid = [goal for goal in goals if any(step in option.sites for step in a.board.path(goal)[:-1])]
        kind = "inside" if not option.mask & ~draft.mask else "advance" if paid else "elsewhere"
        goal = (paid if kind == "advance" else goals)[0]
        if kind == "elsewhere" and found.get("inside", (None, None))[1] == goal:
            continue  # leaving out part of the draft already does as much for this route
        found.setdefault(kind, (option, goal))
    return found


def _standing(gain):
    """Tier and rank of a route. A small lead is an open tradeoff: worth naming beside other reasons, not over them."""
    return (2, gain) if gain >= SMALL else (3, OPEN_TRADEOFF + gain)


def _losses(a):
    """planner-1. Spending that costs a route: the best plan inside the draft that keeps one the draft gives up."""
    draft = a.draft
    if a.last_round or not draft.sites:
        return None
    for option in a.planner.options:
        if option.score < draft.score + SMALL:
            return None
        if option.mask & ~draft.mask or not a.planner.sound(option) or _waste(a, option) or not _survives(a, option):
            continue
        goals = _goals(a, option, draft)
        if goals:
            return option, goals[0]
    return None


# ----- v5: what the three private proposals show about the team's own tradeoff

def _divergence(a):
    """The three first drafts, made after the release, contain different affordable strategies: one searches more ground
    now, another keeps a route affordable next round. The draft on the table takes one of these sides.

    The proposals only decide that this public tradeoff is worth naming. Everything in the text follows from the public
    board and the provisional plan. A site that only a private draft names is never named, and nothing says that there
    were proposals, how many, whose, or that anybody disagreed. Drafts are compared by the sites they pay for, so order,
    repeated or already reached destinations, sites on the way, reason codes and equal plans make no difference."""
    draft, state = a.draft, a.state
    if not a.answers or a.last_round or not a.planner.sound(draft) or _waste(a, draft) or len(draft.targets) > MAX_NAMED:
        return None
    private, plans = set(), {}
    for targets, _, _ in a.request.proposals:
        sites = state.new_sites(targets)
        private.update(sites)
        if state.price(sites) <= a.balance:  # an unaffordable draft shows no strategy that the team could choose
            option = a.planner.option(targets)
            plans[option.mask] = option
    if len(plans) < 2:
        return None

    def keeps(option, goal):
        return a.planner.extra_cost(option, [goal]) <= option.pool

    waiting = a.planner.option([])
    goals = []
    for goal in state.unreached():
        if goal in draft.sites or goal in private or exhausted(state, a.board.root[goal]) or _reported_zero(a, goal) or not keeps(waiting, goal):
            continue  # a route that nobody could pay for next round is not given up by any plan
        kept, lost = ([option for option in plans.values() if keeps(option, goal) == side] for side in (True, False))
        if not any(len(more.sites) > len(less.sites) and _worth(a, set(more.sites) - set(less.sites)) > 0 for more in lost for less in kept):
            continue
        route = [step for step in a.board.path(goal) if step not in state.reached and step not in draft.sites]
        goals.append((-_worth(a, route), state.quote([goal]), a.board.index[goal], goal))
    if not goals:
        return None
    goal = min(goals)[-1]
    facts = {"goal": [goal], "goal_cost": a.planner.extra_cost(draft, [goal]), "pool": draft.pool}
    if not keeps(draft, goal):
        return Insight("proposal_divergence", 3, 680, draft, {**facts, "sites": list(draft.targets)}, _goal_limit(a, goal), {**facts, "sites": list(draft.targets)})
    # The other side of it: some affordable site more, and the route is out of reach.
    if not any(state.quote([*draft.sites, site]) <= a.balance and not keeps(a.planner.option([*draft.sites, site]), goal)
               for site in state.unreached() if site not in draft.sites and not exhausted(state, a.board.root[site])):
        return None
    return Insight("proposal_divergence_access", 3, 680, draft, facts, _goal_limit(a, goal), facts)


# ----- v5: how much a plan rests on a report

def _best_if(a, site, people):
    """The comparison again as if this many people were certain at one site: (every plan's score, the best plan)."""
    options = a.planner._compare({**a.planner.weight, site: people * PERSON})
    return {option.mask: option.score for option in options}, options[0]


def _most_at(a, site):
    """The most people that public facts still allow at one site."""
    left = a.state.remaining(a.board.root[site])
    return MAX_COUNT if left is None else min(MAX_COUNT, left)


def _loss_if_empty(a, site):
    """How far the draft falls behind the best plan if nobody is at this site, when that is what decides: with many people
    there it is a defensible choice, with nobody it is not. Otherwise 0."""
    (many, top), (none, best) = _best_if(a, site, _most_at(a, site)), _best_if(a, site, 0)
    gap = best.score - none[a.draft.mask]
    return gap if gap > SOUND >= top.score - many[a.draft.mask] else 0


def _matters(a, site):
    """Whether the number of people at a site decides if the best plan goes there."""
    return (site in _best_if(a, site, 0)[1].sites) != (site in _best_if(a, site, _most_at(a, site))[1].sites)


def _uncertain(a):
    """A site in the draft where somebody was unsure, when the plan depends on it. Without any number, or beside exactly
    one. Different numbers are a conflict and have their own comparison."""
    if not a.answers:
        return []
    found = []
    for mixed in (False, True):
        sites = [site for site in a.draft.sites if a.state.unsure_at(site) and len(counts(a.state, site)) == mixed and _matters(a, site)]
        if not sites:
            continue
        lost = {site: _loss_if_empty(a, site) for site in sites}
        site = max(sites, key=lambda site: (lost[site], a.planner.weight.get(site, 0), -a.board.index[site]))
        facts = {"site": [site], **({"count": counts(a.state, site)[0]} if mixed else {})}
        tier, rank = (2, lost[site]) if lost[site] else (3, 690)
        option = _support(a, lambda option: site in option.sites)
        if option:
            found.append(Insight("mixed_report" if mixed else "unsure_site", tier, rank, option, facts, _limit(a, option), facts))
        elif not mixed:
            option = a.planner.pick(lambda option: site not in option.sites and not _waste(a, option))
            if option:
                found.append(Insight("unsure_avoided", tier, rank, option, facts, _limit(a, option), facts))
    return found


# ----- The comparisons

def _exhausted(a):
    waste = _waste(a, a.draft)
    option = waste and a.planner.pick(lambda option: not _waste(a, option))
    if not option or len(_tips(a, waste)) > MAX_NAMED:
        return None
    root = a.board.root[waste[0]]
    mine = [site for site in _tips(a, waste) if a.board.root[site] == root]
    return Insight("exhausted_branch", 1, a.planner.best.score - a.draft.score, option, {"branch": root},
                   _limit(a, option, branch=root), {"branch": root, "sites": mine})


def _larger(a, fits=lambda option: True):
    """The best plan that keeps everything in the draft and adds ground that may hold somebody."""
    draft = a.draft
    return a.planner.pick(lambda option: option.mask != draft.mask and draft.mask & ~option.mask == 0 and fits(option) and not _waste(a, option)
                          and _worth(a, [site for site in option.sites if site not in draft.sites]) > 0)


def _addition(a, option):
    return _tips(a, [site for site in option.sites if site not in a.draft.sites])


def _extension(a):
    option = a.last_round and a.draft.left and _larger(a)
    if not option or len(_addition(a, option)) > MAX_NAMED:
        return None
    added, extra, gain = _addition(a, option), option.cost - a.draft.cost, option.score - a.draft.score
    return Insight("last_round_extension", 1 if gain >= SMALL else 3, gain, option, {"added": added, "extra": extra},
                   _limit(a, option, "report_may_be_wrong"), {"left": a.draft.left, "added": added, "extra": extra})


def _finishing(a):
    """The affordable plan that surely rescues the most: every site left on a confirmed branch."""
    best = None
    for root in a.board.roots:
        if root not in a.state.confirmed or not a.state.remaining(root):
            continue
        left = a.state.unreached(root)
        if set(left) <= set(a.draft.sites):
            continue
        # Only as an argument about confirmed people: a draft that already goes to more of them is not answered with fewer.
        option = a.planner.pick(lambda option: set(left) <= set(option.sites) and not _waste(a, option) and _sure(a, option) > _sure(a, a.draft))
        if option and (best is None or a.state.remaining(root) > a.state.remaining(best[0])):
            best = root, option
    if best is None:
        return None
    root, option = best
    gain, people = min(option.score - a.draft.score, _sure(a, option) - _sure(a, a.draft)), a.state.remaining(root)
    facts = {"branch": root, "people": people}
    return Insight("finishes_confirmed", 1 if gain >= CLEAR else 2 if gain >= SMALL else 3, gain, option, facts, _limit(a, option, branch=root),
                   {**facts, "extra": a.state.quote(a.state.unreached(root))})


def _route_kept(a):
    found = a.routes.get("inside") if a.compares_routes else _losses(a)
    if found is None:
        return None
    option, goal = found
    skipped = [site for site in a.draft.sites if site not in option.sites]
    skip, gain = _tips(a, skipped), option.score - a.draft.score
    if len(skip) > MAX_NAMED:
        return None
    empty = len(skipped) == 1 and _reported_zero(a, skipped[0])
    ahead = {"skip": skip, "pool": a.draft.pool, "goal": [goal], "goal_cost": a.planner.extra_cost(a.draft, [goal])}
    tier, rank = _standing(gain) if a.compares_routes else (2, gain)
    return Insight("route_vs_empty" if empty else "route_vs_search", tier, rank, option,
                   {"skip": skip, "saved": a.draft.cost - option.cost, "goal": [goal]}, _goal_limit(a, goal), ahead)


def _advance(a, option, goal, tier, rank):
    return Insight("advance_route", tier, rank, option,
                   {"goal": [goal], "goal_cost": a.planner.extra_cost(option, [goal]), "pool": option.pool}, _goal_limit(a, goal),
                   {"goal": [goal], "goal_cost": a.planner.extra_cost(a.draft, [goal]), "pool": a.draft.pool})


def _route_elsewhere(a):
    """planner-2: a cheaper plan with other ground. It never touches the route, it only leaves enough points for it."""
    if "elsewhere" not in a.routes:
        return None
    option, goal = a.routes["elsewhere"]
    tier, rank = _standing(option.score - a.draft.score)
    return Insight("route_elsewhere", tier, rank, option,
                   {"saved": a.draft.cost - option.cost, "pool": option.pool, "goal": [goal], "goal_cost": a.planner.extra_cost(option, [goal])},
                   _goal_limit(a, goal), {"pool": a.draft.pool, "goal": [goal], "goal_cost": a.planner.extra_cost(a.draft, [goal])})


def _route_opened(a):
    """A different plan, not just a smaller one, that keeps a route the draft gives up."""
    if a.compares_routes:
        option, goal = a.routes.get("advance", (None, None))
        return option and _advance(a, option, goal, *_standing(option.score - a.draft.score))
    if a.last_round or not a.draft.sites:
        return None
    for option in a.planner.options:
        if option.score < a.draft.score + SMALL or not a.planner.sound(option):
            return None
        if not option.mask & ~a.draft.mask or _waste(a, option) or not _survives(a, option):
            continue
        goals = [goal for goal in _goals(a, option, a.draft)
                 if any(step in option.sites for step in a.board.path(goal)[:-1])]  # its first part is paid for now
        if goals:
            goal, gain = goals[0], option.score - a.draft.score
            return _advance(a, option, goal, 2 if gain >= CLEAR else 3, gain)
    return None


def _last_people(a):
    """planner-2, last round: confirmed people on a branch that the draft does not enter, when going there compares better."""
    if not a.compares_routes or not a.last_round or not 0 < len(a.draft.targets) <= MAX_NAMED:
        return None
    mine = {a.board.root[site] for site in a.draft.sites}

    def waiting(option):
        shares = [share for share in _covered(a, option) if share.confirmed and share.remaining and share.root not in mine]
        return max(shares, key=lambda share: share.remaining) if shares else None

    option = a.planner.pick(lambda option: waiting(option) and not _waste(a, option) and _sure(a, option) > _sure(a, a.draft))
    if not option or option.score < a.draft.score + SMALL:
        return None
    share = waiting(option)
    facts = {"branch": share.root, "people": share.remaining}
    return Insight("last_round_people", 2, option.score - a.draft.score, option, facts, _limit(a, option, "place_unknown", branch=share.root),
                   {**facts, "sites": list(a.draft.targets)})


def _expiring(a):
    if a.last_round or not a.draft.expired:
        return None
    option = _larger(a, lambda option: option.expired < a.draft.expired)
    if not option or len(_addition(a, option)) > MAX_NAMED:
        return None
    added, extra, gain = _addition(a, option), option.cost - a.draft.cost, option.score - a.draft.score
    return Insight("uses_expiring", 2 if gain >= SMALL else 3, gain, option, {"added": added, "extra": extra},
                   _limit(a, option, "report_may_be_wrong"), {"expired": a.draft.expired, "added": added, "extra": extra})


def _nothing_left(a):
    unreached = a.state.unreached()
    if a.draft.sites or not unreached or not all(exhausted(a.state, a.board.root[site]) for site in unreached):
        return None
    return Insight("nothing_left", 1, 0, a.draft, {}, ("nothing_more", {}), {})


def _unaffordable(a):
    if len(a.planner.options) > 1 or not a.state.unreached():
        return None
    return Insight("nothing_affordable", 1, 0, a.draft, {"balance": a.balance}, ("no_rescue_now", {}), {"balance": a.balance})


def _disputed(a):
    sites = [site for site in a.planner.disputed if site in a.draft.sites]
    if not sites:
        return None
    site = max(sites, key=lambda site: (counts(a.state, site)[-1] - counts(a.state, site)[0], -a.board.index[site]))
    values = counts(a.state, site)
    facts = {"site": [site], "low": values[0], "high": values[-1]}
    # v5: a draft that is only defensible with one of the numbers is a problem of its own, not one remark among others.
    gaps = [best - scores[a.draft.mask] for scores, best in a.planner.extremes] if a.answers else [0]
    tier, rank = (2, max(gaps)) if max(gaps) > SOUND >= min(gaps) else (3, 700)
    option = _support(a, lambda option: site in option.sites and a.planner.robust(option))
    if option:
        return Insight("reports_conflict", tier, rank, option, facts, _limit(a, option), facts)
    option = a.planner.pick(lambda option: site not in option.sites and not _waste(a, option) and a.planner.robust(option))
    return option and Insight("conflict_avoided", tier, rank, option, facts, _limit(a, option), facts)


def _reported(a):
    def people(option):
        found = [(counts(a.state, site)[0], -a.board.index[site], site) for site in option.sites
                 if len(counts(a.state, site)) == 1 and counts(a.state, site)[0] > 0 and a.board.root[site] not in a.state.confirmed
                 and not a.state.unsure_at(site)]  # a number beside an Unsure has its own comparison
        return max(found) if found else None

    option = people(a.draft) and _support(a, lambda option: people(option) is not None)
    if not option:
        return None
    (count, _, site), (mine, _, own) = people(option), people(a.draft)
    return Insight("relies_on_report", 3, 600, option, {"site": [site], "count": count},
                   _limit(a, option, "report_may_be_wrong"), {"site": [own], "count": mine})


def _confirmed(a, whole):
    def best(option):
        shares = [share for share in _covered(a, option) if share.confirmed and share.remaining and (share.covered == share.unreached) == whole]
        return max(shares, key=lambda share: share.remaining) if shares else None

    option = best(a.draft) and _support(a, lambda option: best(option) is not None)
    if not option:
        return None
    share, mine = best(option), best(a.draft)
    facts, own = {"branch": share.root, "people": share.remaining}, {"branch": mine.root, "people": mine.remaining}
    if whole:
        return Insight("confirmed_plan", 3, 900, option, facts, _limit(a, option, branch=share.root), own)
    sites = [site for site in a.draft.targets if a.board.root[site] == mine.root]
    return Insight("confirmed_people", 3, 650, option, facts, _limit(a, option, "place_unknown", branch=share.root), {**own, "sites": sites})


def _view(a):
    fits = lambda option: 0 < len(_opens(a, option)) <= MAX_NAMED
    option = not a.last_round and fits(a.draft) and _support(a, fits, scouting=True)
    return Insight("opens_view", 3, 100 * len(_opens(a, option)), option, {"sites": _opens(a, option)}, _limit(a, option),
                   {"sites": _opens(a, a.draft)}) if option else None


def _shared(a):
    fits = lambda option: _saving(a, option) > 0
    option = fits(a.draft) and _support(a, fits)
    return Insight("shared_path", 3, 50 * _saving(a, option), option, {"saving": _saving(a, option)}, _limit(a, option),
                   {"saving": _saving(a, a.draft)}) if option else None


def _kept(a):
    fits = lambda option: option.carried > 0 and not option.expired and option.pool is not None
    option = not a.last_round and fits(a.draft) and _support(a, fits)
    return Insight("keeps_points", 3, 250, option, {"carried": option.carried, "pool": option.pool}, _limit(a, option),
                   {"carried": a.draft.carried, "pool": a.draft.pool}) if option else None


def _empty(a):
    if a.draft.sites or a.last_round or a.planner.sound(a.draft):
        return None
    option = a.planner.pick(lambda option: 0 < len(option.targets) <= MAX_NAMED and not _waste(a, option))
    gain = option and option.score - a.draft.score
    return option and Insight("empty_plan", 2 if gain >= CLEAR else 3, gain, option, {"sites": list(option.targets)}, _limit(a, option), {"pool": a.draft.pool})


def _unknown(a):
    fits = lambda option: 0 < len(_tips(a, _unreported(a, option))) <= MAX_NAMED
    option = fits(a.draft) and _support(a, fits, scouting=True)
    return Insight("unknown_ground", 3, 200, option, {"sites": _tips(a, _unreported(a, option))}, _limit(a, option),
                   {"sites": _tips(a, _unreported(a, a.draft))}) if option else None


def _ground(a):
    fits = lambda option: 0 < len(option.targets) <= MAX_NAMED
    option = fits(a.draft) and _support(a, fits, scouting=True)
    # Trail that stays free is an argument only while there is a later round.
    return Insight("last_round_ground" if a.compares_routes and a.last_round else "covers_ground", 4, 0, option, {"sites": list(option.targets)}, _limit(a, option),
                   {"sites": list(a.draft.targets), "cost": a.draft.cost}) if option else None


RULES = (_exhausted, _extension, _finishing, _route_kept, _route_opened, _route_elsewhere, _last_people, _expiring, _nothing_left, _unaffordable, _disputed, _reported,
         functools.partial(_confirmed, whole=True), functools.partial(_confirmed, whole=False), _view, _shared, _kept, _empty, _unknown, _ground)


def _offered(a):
    """The strongest comparisons, first the most consequential. A dominant one is not diluted with weaker ones."""
    a.routes = _routes(a) if a.compares_routes else {}
    found = [insight for insight in (rule(a) for rule in RULES) if insight] + _uncertain(a)
    found += _tradeoff(a, found)
    if a.routes and any(insight.id in ROUTES for insight in found):
        # The draft gives a route up. That it also shows new ground is no answer to that, so it does not stand in for one.
        found = [insight for insight in found if insight.id not in SCOUTING]
    found.sort(key=lambda insight: (insight.tier, -insight.gain))
    if not found:
        return []
    if found[0].tier == 1:
        return [insight for insight in found if insight.tier == 1][:MAX_OFFERED]
    if found[0].tier == 2:
        return [insight for insight in found if insight.tier == 2][:MAX_OFFERED]
    # Equally useful ones: what this game has already seen steps back while something else is true.
    level = [insight for insight in found if insight.tier == found[0].tier]
    fresh = [insight for insight in level if insight.id not in a.request.shown]
    if a.answers and fresh and level[0] not in fresh and level[0].gain - fresh[0].gain >= SMALL:
        fresh.insert(0, level[0])  # clearly the most relevant one stays, also a second time and in other words
    return (fresh or level)[:MAX_OFFERED]


def _tradeoff(a, found):
    """The divergence comparison, unless a verified one already speaks about the same route. It is the general remark, so it
    gives way. Points that are kept for that very route are then not offered as a second remark either."""
    insight = _divergence(a)
    if insight is None or any(other.id in ROUTES and a.board.root[other.reason["goal"][0]] == a.board.root[insight.reason["goal"][0]] for other in found):
        return []
    if insight.id == "proposal_divergence_access":
        found[:] = [other for other in found if other.id != "keeps_points"]
    return [insight]


# ----- Texts

@functools.lru_cache(maxsize=None)
def texts(catalog):
    """The fixed wording of one catalog, checked once: every rule has its texts, and every slot is one that a rule can fill.

    A later catalog names the one it `extends` and holds only what is new, so an approved sentence exists once."""
    file = f"catalog_v{catalog.removeprefix('cedar-catalog-')}.json"
    data = json.loads((RESOURCES / file).read_text(encoding="utf-8"))
    if data["catalog_version"] != catalog:
        raise RuntimeError(f"{file} and versions.py name different catalog versions")
    for entry in data["insights"]:
        # Several reviewed wordings of one question (from cedar-catalog-5 on), or the one it always had.
        entry.setdefault("questions", {None: entry.get("question")})
    earlier = texts(data["extends"]) if "extends" in data else {"insights": {}, "limits": {}}
    insights = {**earlier["insights"], **{entry["id"]: entry for entry in data["insights"]}}
    limits = {**earlier["limits"], **{entry["id"]: entry["text"] for entry in data["limits"]}}
    if len(insights) != len(earlier["insights"]) + len(data["insights"]) or len(limits) != len(earlier["limits"]) + len(data["limits"]):
        raise RuntimeError(f"{file} names an entry twice")
    for name, entry in insights.items():
        wordings = list(entry["questions"].values())
        if not all(text.endswith("?") and text.count("?") == 1 for text in wordings) or "?" in entry["reason"]:
            raise RuntimeError(f"{file}: the question of {name} is not usable")
        if len({frozenset(SLOT.findall(text)) for text in wordings}) != 1 or len({("next round" in text, "last round" in text) for text in wordings}) != 1:
            raise RuntimeError(f"{file}: the wordings of {name} do not state the same facts")
    for text in [text for entry in insights.values() for text in (entry["reason"], *entry["questions"].values())] + list(limits.values()):
        if not set(SLOT.findall(text)) <= SITES | BRANCHES | NUMBERS or re.search(r"[<>\n]", text) or re.search(r"[{}]", SLOT.sub("", text)):
            raise RuntimeError(f"{file} has a template that cannot be filled")
    return {"insights": insights, "limits": limits}


def question_texts(insights):
    """Every question of a catalog by its key: the insight's ID, and the wording's when there are several."""
    return {name if wording is None else f"{name}.{wording}": text for name, entry in insights.items() for wording, text in entry["questions"].items()}


def phrasing(a, name):
    """Which wording this decision shows: the next one each time the same comparison comes back in a game. It follows from
    the request alone, so a retry, every seat and every language get the same one, and the game can check it."""
    wordings = list(texts(a.catalog)["insights"][name]["questions"])
    return wordings[a.request.shown.count(name) % len(wordings)]


def slots(template, values, exact=True):
    """The values of one template, as the game receives them: typed, by label, and complete. A question of a catalog with
    several wordings may leave a fact of its comparison unsaid (`exact` False)."""
    names = SLOT.findall(template)
    require(set(names) == set(values) if exact else set(names) <= set(values))
    found = []
    for name in dict.fromkeys(names):
        value = values[name]
        if name in SITES:
            require(type(value) is list and 0 < len(value) <= MAX_NAMED)
            found.append({"name": name, "sites": list(value), "number": -1})
        elif name in BRANCHES:
            found.append({"name": name, "sites": [value], "number": -1})
        else:
            require(type(value) is int and value >= 0)
            found.append({"name": name, "sites": [], "number": value})
    return found


# ----- What the model sees

def model_input(a):
    """An explicit projection of the checked request. No token, pin, language or condition, no planning weight, and no
    word of an earlier message."""
    request, state, board = a.request, a.state, a.board

    def evidence(site):
        rounds = [{"round": number, "values": list(values)} for number, values in state.seen[site]]
        if not a.answers:
            return {"site": site, "by_round": rounds}
        for entry in rounds:
            entry["unsure_count"] = state.unsure.get(site, {}).get(entry["round"], 0)
        return {"site": site, "by_round": rounds, "counts_differ": len(counts(state, site)) > 1, "any_unsure": state.unsure_at(site) > 0,
                "has_conflict_or_unsure": conflict_or_unsure(state, site)}

    def supported(insight):
        option = insight.option
        return {"targets": list(option.targets), "new_sites": list(option.sites), "cost": option.cost, "carried": option.carried,
                "expired": option.expired, "next_pool": option.pool, "new_in_range": _opens(a, option), "is_current": option.mask == a.draft.mask}

    return {
        "board": {
            "rounds": ROUNDS, "grants": list(GRANTS), "carry_limit": CARRY_LIMIT, "population": board.population,
            "sites": [{"id": site, "parent": board.parent[site], "cost": board.cost[site]} for site in board.order],
            "branches": [{"root": root, "name": board.name[root], "sites": len(board.members(root)), "to_confirm": board.to_confirm(root)}
                         for root in board.roots],
        },
        "completed_rounds": request.rounds,
        "current_round": {
            **request.opening,
            "rounds_after_this": ROUNDS - request.round,
            "future_grants": list(GRANTS[request.round:]),
            "released": request.released,
            "score": state.score,
            "reached": board.ordered(state.reached),
            "branches": [{"root": root, "total": state.total[root], "status": "confirmed" if root in state.confirmed else "unknown",
                          "observed": state.observed[root], "rescued": state.rescued[root],
                          "remaining": state.remaining(root), "not_reached": state.unreached(root)} for root in board.roots],
            "reports": [evidence(site) for site in state.unreached() if site in state.seen],
            "price_alone": {site: state.quote([site]) for site in state.unreached()},
            "telescope_range": state.in_range(),
            "proposals": [{"targets": targets, "reason": reason, "cost": state.quote(targets), "affordable": state.quote(targets) <= a.balance}
                          for targets, reason, _ in request.proposals],
            "provisional": {"targets": request.targets, "cost": request.cost},
        },
        "insights": [{"insight_id": insight.id, "about_the_draft": dict(insight.question), "about_the_supported_plan": dict(insight.reason),
                      "supported_plan": supported(insight)} for insight in a.insights.values()],
    }


@functools.lru_cache(maxsize=None)
def instructions(condition, profile):
    """The shared rules, the input guide, then only the assigned role. The same text for the whole game."""
    def resource(name, version):
        return (RESOURCES / f"{name}_v{version}.md").read_text(encoding="utf-8").strip()

    rules, roles = profile.rules.removeprefix("rules-"), profile.roles.removeprefix("roles-")
    meanings = "\n".join(f"- {name}: {entry['about']}" for name, entry in texts(profile.catalog)["insights"].items())
    return "\n\n".join((resource("rules", rules), resource("input_guide", rules), resource(f"role_{condition}", roles), resource("format", roles))) + "\n" + meanings


def response_format(condition, offered):
    """A strict schema for one string out of `offered`: in v5 exactly the IDs of this decision, in their order. Made new for
    every call and never kept, so two rooms or two rounds cannot share one. `resolve` checks the answer again."""
    offered = list(offered)
    if not offered or len(set(offered)) != len(offered):
        raise ValueError("a response format needs the comparisons of one decision")  # no provider is asked without one
    return {"type": "json_schema", "name": condition, "strict": True, "schema": {
        "type": "object", "properties": {"insight_id": {"type": "string", "enum": offered}},
        "required": ["insight_id"], "additionalProperties": False}}


def decision_format(a):
    """v5: only what this decision offers. v4 is frozen with its whole catalog (schema-3), for the games that began with it."""
    return response_format(a.request.condition, a.insights if a.answers else texts(a.catalog)["insights"])


# ----- Checking the returned ID and rendering the message

def resolve(output, a):
    """The reply fields for a selection. Raises InvalidSupport unless the ID is offered for this decision."""
    from .display import report_words

    fields(output, "insight_id")
    require(type(output["insight_id"]) is str and output["insight_id"] in a.insights)
    insight, request, catalog = a.insights[output["insight_id"]], a.request, texts(a.catalog)
    entry = catalog["insights"][insight.id]
    picked = {"insight_id": insight.id, "limit_id": None, "targets": [], "cost": 0, "matches_provisional": False}
    if a.answers:
        picked["phrasing_id"] = phrasing(a, insight.id) if request.condition == DISSENT else None
    if request.condition == DISSENT:
        values = [("question", entry["questions"][picked.get("phrasing_id")], insight.question)]
    else:
        option, limit = insight.option, insight.limit
        # Work the recommended plan out again from its destinations and the committed map.
        require(option.cost == a.state.quote(option.targets) <= a.balance and list(option.sites) == a.state.new_sites(option.targets))
        picked.update(limit_id=limit[0], targets=list(option.targets), cost=option.cost, matches_provisional=option.mask == a.draft.mask)
        values = [("reason", entry["reason"], insight.reason), ("limit", catalog["limits"][limit[0]], limit[1])]
    # One slot name can appear in the reason and in the limitation; it then has to mean the same.
    merged = {}
    for _, template, given in values:
        for slot in slots(template, given, exact=not a.answers):
            require(merged.setdefault(slot["name"], slot) == slot)
    picked["values"] = list(merged.values())

    def say(locale):
        text = report_words(locale, a.catalog).message(request, insight, picked)
        _check(text, a, picked, request.condition, locale)
        return text

    picked["message"] = say("en")
    if request.names_locale:
        picked.update(locale=request.locale, display_message=say(request.locale))
    if request.every_locale:
        picked["displays"] = {locale: say(locale) for locale in LOCALES}
    return picked


def _check(text, a, picked, condition, locale):
    """The last check of a finished sentence: its length, its form, and every site it names."""
    require(0 < len(text) <= MAX_MESSAGE and not re.search(r"[<>{}\n]", text))
    named = {site for site in a.board.order if re.search(r"(?<![A-Za-z0-9])" + re.escape(site) + r"(?![A-Za-z0-9])", text)}
    given = {site for slot in picked["values"] if slot["name"] in SITES for site in slot["sites"]}
    require(named == given | set(picked["targets"]))
    require(not named & a.state.reached)
    marks = text.count("?") + text.count("？")
    require(marks == (1 if condition == DISSENT else 0) and (condition == DIRECT or text[-1] in "?？"))
    if a.last_round:
        require("next round" not in text and "下回合" not in text)


def simulate(a):
    """The fixed offline stand-in for the model: the strongest comparison, in both roles."""
    return {"insight_id": next(iter(a.insights))}
