"""Compares what a team could do now and in the rounds that are left, from public facts only.

Two kinds of numbers are kept apart. Prices, balances, reach, confirmed totals and what a confirmed total rules out are
exact. How many people a site may hold is a planning weight: symmetric for sites nobody knows anything about, bent
by the counts players entered, and made to agree with confirmed totals and the published number of people. A weight never
leaves this service, not even towards the model, and nothing here knows where anyone really is.

The search holds the weights fixed for the whole look ahead. That is a planning approximation: it cannot say what a later
look will show, so access to unseen ground is counted separately, and a plan is called sound when it comes close to the
best one, not when it is proven best."""

import functools
from collections import namedtuple

from .facts import TELESCOPE_REACH
from .versions import CARRY_LIMIT, GRANTS, MAX_COUNT, ROUNDS


PERSON = 1000          # weights are whole thousandths of a person, so every sum and tie is exact and repeatable
TRUST = 9              # a count, or an even share, makes up 9 or 1 tenths of a reported site's weight
LEAST_UNKNOWN = PERSON // 4  # ground without any information is never treated as empty
ACCESS = 60            # one useful new site in telescope range next round, for up to three looks
SOUND = 300            # this close to the best plan still counts as a defensible choice
CLEAR = 750            # a difference this large settles which comparison matters


class Terrain:
    """Every set of sites that connected trails can reach, as bit masks. The same for every game on a board."""

    def __init__(self, order, parents, costs):
        index = {site: i for i, site in enumerate(order)}
        self.order, self.index = order, index
        self.path = []
        for site, parent in zip(order, parents):
            self.path.append((self.path[index[parent]] if parent in index else 0) | 1 << index[site])
        reachable = [(0, 0)]
        for i, cost in enumerate(costs):
            before = self.path[i] & ~(1 << i)
            reachable += [(mask | 1 << i, paid + cost) for mask, paid in reachable if mask & before == before]
        self.sets = tuple(reachable)
        self.cost = dict(reachable)

    def mask(self, sites):
        return functools.reduce(lambda mask, site: mask | 1 << self.index[site], sites, 0)

    def sites(self, mask):
        return tuple(site for i, site in enumerate(self.order) if mask >> i & 1)

    def tips(self, mask):
        """The destinations that pay for exactly these sites."""
        inner = 0
        for i, path in enumerate(self.path):
            if mask >> i & 1:
                inner |= path & ~(1 << i)
        return self.sites(mask & ~inner)

    def view(self, reached):
        """Sites the telescope can frame from this ground."""
        return functools.reduce(lambda mask, i: mask | 1 << i, (i for i, path in enumerate(self.path)
                                if 0 < bin(path & ~reached).count("1") <= TELESCOPE_REACH), 0)


@functools.lru_cache(maxsize=8)
def terrain(order, parents, costs):
    return Terrain(order, parents, costs)


# ----- Evidence

def counts(state, site):
    """The different counts entered for a site that is still unreached, rising. Its real result replaces them."""
    if site in state.reached:
        return ()
    return tuple(sorted({value for _, values in state.seen.get(site, ()) for value in values}))


def exhausted(state, root):
    """A confirmed total that leaves nobody. The one way to know that ground is empty without going there."""
    return root in state.confirmed and state.remaining(root) == 0


def weights(state, reading):
    """The planning weight of each unreached site. `reading` turns several different counts into one number of thousandths.

    On a confirmed branch the weights add up to the people left there. Elsewhere, sites without a count share what the
    published number of people leaves over. A count pulls its own site nine tenths of the way."""
    board, found, loose, spare = state.board, {}, [], state.board.population - state.score
    for root in board.roots:
        sites = state.unreached(root)
        if root not in state.confirmed:
            loose += sites
            continue
        left = state.remaining(root) * PERSON
        spare -= state.remaining(root)
        if not sites:
            continue
        told = {site: reading(counts(state, site)) for site in sites if counts(state, site)}
        blank, total = len(sites) - len(told), sum(told.values())
        if total > left or not blank:  # the confirmed total outranks the counts
            shares = {site: left * value // total if total else left // len(sites) for site, value in told.items()}
        else:
            shares = dict(told)
        rest = max(0, left - sum(shares.values()))
        for site in sites:
            own = shares[site] if site in shares else rest // blank
            found[site] = (TRUST * own + left // len(sites)) // (TRUST + 1)
    told = {site: reading(counts(state, site)) for site in loose if counts(state, site)}
    blank = len(loose) - len(told)
    even = max(LEAST_UNKNOWN, min(MAX_COUNT * PERSON, (max(0, spare) * PERSON - sum(told.values())) // blank)) if blank else \
        max(LEAST_UNKNOWN, min(MAX_COUNT * PERSON, max(0, spare) * PERSON // max(1, len(loose))))
    for site in loose:
        found[site] = (TRUST * told[site] + even) // (TRUST + 1) if site in told else even
    return found


READINGS = {"middle": lambda values: PERSON * sum(values) // len(values),
            "low": lambda values: PERSON * values[0], "high": lambda values: PERSON * values[-1]}


# ----- Search

# One affordable plan. pool: next round's balance, None in the last round. now, later: planning weights, never shown.
Option = namedtuple("Option", "mask sites targets cost left carried expired pool now later access score")


class Outlook:
    """The best continuation from every state the team can still get to, for one fixed set of weights."""

    def __init__(self, land, weight):
        self._land = land
        self._gain = {}
        single = [weight.get(site, 0) for site in land.order]
        for mask, _ in land.sets:
            low = mask & -mask
            self._gain[mask] = 0 if not mask else single[low.bit_length() - 1] + self._sum(mask ^ low, single)
        self._memo = {}

    def _sum(self, mask, single):
        total = 0
        while mask:
            low = mask & -mask
            total += single[low.bit_length() - 1]
            mask ^= low
        return total

    def gain(self, mask):
        return self._gain[mask]

    def best(self, number, reached, pool):
        """The most weight that can be gathered from round `number` on, with this balance, grant included."""
        key = number, reached, pool
        if key in self._memo:
            return self._memo[key]
        paid, here, found = self._land.cost[reached], self._gain[reached], 0
        for mask, cost in self._land.sets:
            left = pool - cost + paid
            if left < 0 or mask & reached != reached:
                continue
            value = self._gain[mask] - here
            if number < ROUNDS:
                value += self.best(number + 1, mask, GRANTS[number] + min(CARRY_LIMIT, left))
            if value > found:
                found = value
        self._memo[key] = found
        return found


class Planner:
    """Every affordable plan of this round, each with its exact consequences and its place in the comparison."""

    def __init__(self, state, number, balance):
        board = state.board
        self.state, self.board, self.round, self.balance = state, board, number, balance
        self.last_round = number == ROUNDS
        self.land = terrain(board.order, tuple(board.parent[site] for site in board.order), tuple(board.cost[site] for site in board.order))
        self.reached = self.land.mask(state.reached)
        self.useful = self.land.mask(site for site in state.unreached() if site not in state.seen and not exhausted(state, board.root[site]))
        self.disputed = [site for site in state.unreached() if len(counts(state, site)) > 1]
        self.weight = weights(state, READINGS["middle"])
        self.options = self._compare(self.weight)
        self.by_mask = {option.mask: option for option in self.options}
        self.best = self.options[0]

    def _compare(self, weight):
        outlook, land, paid = Outlook(self.land, weight), self.land, self.land.cost[self.reached]
        view, found = land.view(self.reached), []
        for mask, cost in land.sets:
            left = self.balance - cost + paid
            if left < 0 or mask & self.reached != self.reached:
                continue
            new = mask & ~self.reached
            carried = 0 if self.last_round else min(CARRY_LIMIT, left)
            pool = None if self.last_round else GRANTS[self.round] + carried
            now = outlook.gain(mask) - outlook.gain(self.reached)
            later = 0 if self.last_round else outlook.best(self.round + 1, mask, pool)
            access = 0 if self.last_round else bin(land.view(mask) & ~view & self.useful).count("1")
            found.append(Option(new, land.sites(new), land.tips(new), cost - paid, left, carried,
                                0 if self.last_round else left - carried, pool, now, later, access, now + later + ACCESS * min(3, access)))
        # Best first. A tie goes to the earlier rescue, then to the cheaper plan, then to map order.
        return sorted(found, key=lambda option: (-option.score, -option.now, option.cost, option.sites))

    def option(self, targets):
        return self.by_mask[self.land.mask(self.state.new_sites(targets))]

    def sound(self, option):
        return option.score >= self.best.score - SOUND

    def pick(self, fits):
        """The best plan that fits, if it is a defensible one."""
        return next((option for option in self.options if option.score >= self.best.score - SOUND and fits(option)), None)

    def extra_cost(self, option, targets):
        """What these destinations would cost on top of a plan."""
        return self.state.quote([*option.sites, *targets]) - option.cost

    @functools.cached_property
    def extremes(self):
        """The comparison again with the lowest and with the highest count of every disputed site: [(scores, best)]."""
        found = []
        for reading in ("low", "high"):
            options = self._compare(weights(self.state, READINGS[reading]))
            found.append(({option.mask: option.score for option in options}, options[0].score))
        return found

    def robust(self, option):
        """Defensible whichever of the different counts is right."""
        return self.sound(option) and all(scores[option.mask] >= best - SOUND for scores, best in self.extremes)
