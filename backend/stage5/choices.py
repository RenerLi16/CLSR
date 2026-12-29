"""Eligible choices for each role, and the checked text shown for the one the model picks.

The model returns IDs only. Which IDs are eligible, and every word and number on screen, comes
from the reviewed catalog and the recomputed public facts."""

import functools
import json
import re
from pathlib import Path

from ..support import DISSENT, fields, require
from .display import ENGLISH, Slot, words
from .facts import affordable_plans, describe_plan, shortlist
from .versions import CARRY_LIMIT, LOCALES, PROFILES


RESOURCES = Path(__file__).resolve().parent / "resources"
MAX_MESSAGE = 360


class Analysis:
    """The shared public calculations for one decision. Identical for both roles."""

    def __init__(self, request):
        self.request, self.state, self.board = request, request.state, request.board
        self.balance, self.last_round = request.opening["opening_lp"], request.last_round
        self.affordable = affordable_plans(self.state, self.balance, self.last_round)
        current = tuple(self.state.new_sites(request.targets))
        required = [current, ()]
        for targets, _, _ in request.proposals:
            sites = tuple(self.state.new_sites(targets))
            if self.state.price(sites) <= self.balance and sites not in required:
                required.append(sites)
        plans = shortlist(self.affordable, required, self.state, self.last_round)
        self.plans = {f"p{number}": plan for number, plan in enumerate(plans, 1)}
        self.current = next(plan for plan in plans if plan.sites == current)


# ----- Constructive dissent: when a question's premise is true of the public provisional plan

QUESTION_RULES = {
    "always": lambda a: True,
    "plan_uses_estimate": lambda a: any(not share.confirmed for share in a.current.shares),
    # Next round's view depends on the choice: affordable plans differ in how much they open.
    "observation_tradeoff": lambda a: not a.last_round and a.current.cost > 0
        and len({len(plan.opens) for plan in a.affordable if plan.cost > 0}) > 1,
    "confirmed_total_spans_sites": lambda a: any(
        share.confirmed and share.remaining > 0 and share.unreached > 1 for share in a.current.shares),
    "plan_is_empty_before_last_round": lambda a: not a.request.targets and not a.last_round,
}


# ----- Direct recommendation: each rule returns the sentence's values, or None when it is not true.
# Values are typed facts, not words: display.py says them in the language of the screen.

def _largest(plan, wanted):
    shares = [share for share in plan.shares if wanted(share)]
    return max(shares, key=lambda share: share.remaining) if shares else None


def _branch(a, share, **values):
    return None if share is None else {"branch": Slot("branch", a.board.name[share.root]), **values}


def _searched(share):
    return Slot("searched", share.covered, share.unreached)


def _observation_access(a, plan):
    if not plan.opens:
        return None
    return {"sites": Slot("names", *plan.opens) if len(plan.opens) <= 5 else Slot("opens", len(plan.opens))}


def _completes_confirmed(a, plan):
    share = _largest(plan, lambda s: s.confirmed and s.remaining > 0 and s.covered == s.unreached)
    return share and _branch(a, share, people=Slot("confirmed", share.remaining))


def _confirmed_people(a, plan):
    share = _largest(plan, lambda s: s.confirmed and s.remaining > 0 and s.covered < s.unreached)
    return share and _branch(a, share, searched=_searched(share),
                             people=Slot("confirmed", share.remaining))


def _estimated_people(a, plan):
    share = _largest(plan, lambda s: not s.confirmed and s.remaining is not None and s.remaining > 0)
    return share and _branch(a, share, searched=_searched(share),
                             people=Slot("estimated", share.remaining))


def _unknown_branch(a, plan):
    """The unconfirmed branch the plan reaches most of. It has no public number, and none is suggested."""
    shares = [share for share in plan.shares if share.remaining is None]
    return _branch(a, max(shares, key=lambda s: s.covered), searched=_searched(max(shares, key=lambda s: s.covered))) if shares else None


REASON_RULES = {
    "observation_access": _observation_access,
    "completes_confirmed_branch": _completes_confirmed,
    "confirmed_people": _confirmed_people,
    "estimated_people": _estimated_people,
    "searches_unknown_branch": _unknown_branch,
    "shared_trail": lambda a, p: {"saving": p.saving} if p.saving > 0 else None,
    "uses_expiring_points": lambda a, p: {} if not a.last_round and p.cost > 0 and p.expired == 0
        and a.balance > CARRY_LIMIT else None,
    "last_round_points": lambda a, p: {} if a.last_round and p.cost > 0 else None,
    "keeps_points": lambda a, p: {"carried": p.carried} if p.carried > 0 else None,  # never in the last round
    "no_affordable_site": lambda a, p: {} if not p.sites and len(a.affordable) == 1 else None,
    "no_certain_rescue": lambda a, p: {} if a.last_round and not p.sites and len(a.affordable) > 1
        and not any(other.certain for other in a.affordable) else None,
    "keeps_current_plan": lambda a, p: {} if p.sites == a.current.sites else None,
}

LIMIT_RULES = {
    # Not offered when the public facts already settle some of the plan's rescues.
    "uncertain_rescues": lambda a, p: {} if p.certain == 0
        and any(not s.confirmed or s.remaining > 0 for s in p.shares) else None,
    "estimate_may_be_wrong": lambda a, p: _branch(a, _largest(p, lambda s: not s.confirmed and s.remaining is not None)),
    "total_unknown": _unknown_branch,
    "no_one_left_in_branch": lambda a, p: _branch(a, _largest(p, lambda s: s.confirmed and s.remaining == 0)),
    "no_new_range": lambda a, p: {} if not a.last_round and not p.opens else None,
    "points_expire": lambda a, p: {"expired": p.expired} if p.expired > 0 else None,
    "nothing_carried": lambda a, p: {} if not a.last_round and p.cost > 0 and p.carried == 0 else None,
    "sites_left": lambda a, p: {"left": Slot("left", len(a.state.unreached()) - len(p.sites))}
        if len(a.state.unreached()) > len(p.sites) else None,
    "no_rescue_now": lambda a, p: {} if not p.sites else None,
}


# ----- Catalog

# Rules that only make sense where a branch has, or lacks, a public number before confirmation.
ONLY_WITH_ESTIMATES = {"estimated_people", "estimate_may_be_wrong"}
ONLY_WITHOUT_ESTIMATES = {"searches_unknown_branch", "total_unknown"}


def _rules(rules, profile):
    left_out = ONLY_WITHOUT_ESTIMATES if profile.estimates else ONLY_WITH_ESTIMATES
    return {name: rule for name, rule in rules.items() if name not in left_out}


@functools.lru_cache(maxsize=None)
def catalog(ruleset):
    """Loads and checks the reviewed text of one ruleset. Drafts live in another file that is never opened."""
    profile = PROFILES[ruleset]
    name = f"catalog_{profile.resources}.json"
    data = json.loads((RESOURCES / name).read_text(encoding="utf-8"))
    if data["catalog_version"] != profile.catalog:
        raise RuntimeError(f"{name} and versions.py name different catalog versions")
    questions = {entry["id"]: entry for entry in data["questions"]}
    reasons = {entry["id"]: entry for entry in data["reasons"]}
    limits = {entry["id"]: entry for entry in data["limits"]}
    if (len(questions) != len(data["questions"]) or reasons.keys() != _rules(REASON_RULES, profile).keys()
            or limits.keys() != _rules(LIMIT_RULES, profile).keys()):
        raise RuntimeError(f"{name} does not match the rules in choices.py")
    for entry in questions.values():
        if entry["when"] not in QUESTION_RULES:
            raise RuntimeError(f"unknown question rule in {name}")
        for phrasing in entry["phrasings"]:
            text = phrasing["text"]
            bare = text.replace("{plan_sites}", "")
            if (phrasing["status"] != "approved" or "{" in bare or not text.endswith("?") or text.count("?") != 1
                    or not 10 <= len(text.split()) <= 30
                    or "next round" in text and entry["when"] != "observation_tradeoff"):
                raise RuntimeError(f"a question wording in {name} is not usable")
    return {"questions": questions, "reasons": reasons, "limits": limits}


def _texts(analysis):
    return catalog(analysis.request.profile.ruleset)


# ----- Eligible IDs

def _wordings(entry, analysis):
    """Approved wordings that fit. A wording may only name sites the public plan already names."""
    named = 1 <= len(analysis.request.targets) <= 3
    return [phrasing for phrasing in entry["phrasings"] if named or "{plan_sites}" not in phrasing["text"]]


def eligible_questions(analysis):
    """Question IDs whose premise holds. `evidence_change` always does, so the list is never empty.

    A question whose only wording was the last one displayed is left out while another applies."""
    found = {name: _wordings(entry, analysis) for name, entry in _texts(analysis)["questions"].items()
             if QUESTION_RULES[entry["when"]](analysis)}
    last = analysis.request.last_shown
    if last is not None and len(found) > 1 and [w["id"] for w in found.get(last[0], [])] == [last[1]]:
        del found[last[0]]
    return found


def eligible_plans(analysis):
    """Plans with at least one true reason and one true limitation, and those IDs."""
    found = {}
    for plan_id, plan in analysis.plans.items():
        reasons = [name for name, rule in _rules(REASON_RULES, analysis.request.profile).items() if rule(analysis, plan) is not None]
        limits = [name for name, rule in _rules(LIMIT_RULES, analysis.request.profile).items() if rule(analysis, plan) is not None]
        if reasons and limits:
            found[plan_id] = {"reason_ids": reasons, "limit_ids": limits}
    return found


def eligible(analysis):
    """The role's part of the input: IDs only. Their meanings are in the fixed instructions."""
    if analysis.request.condition == DISSENT:
        return {"question_ids": list(eligible_questions(analysis))}
    return {"plans": [{"plan_id": plan_id, **ids} for plan_id, ids in eligible_plans(analysis).items()]}


# ----- Checking the returned IDs and rendering the message

def resolve(output, analysis):
    """The reply fields for a model selection. Raises InvalidSupport unless every ID is supported now.

    `message` is the canonical English. A request that names its language also gets that language's
    text for the same selection, rendered here from the same values: there is no second model call."""
    profile, locale = analysis.request.profile, analysis.request.locale
    picked = dict.fromkeys(("question_id", "phrasing_id", "plan_id", "reason_id", "limit_id"))
    picked.update(targets=[], cost=0, matches_provisional=False)
    if analysis.request.condition == DISSENT:
        fields(output, "question_id")
        questions = eligible_questions(analysis)
        require(type(output["question_id"]) is str and output["question_id"] in questions)
        wordings = questions[output["question_id"]]
        last = analysis.request.last_shown
        fresh = [w for w in wordings if last != (output["question_id"], w["id"])]
        wording = (fresh or wordings)[0]
        picked.update(question_id=output["question_id"], phrasing_id=wording["id"])
        def say(language):
            text = language.question(profile, output["question_id"], wording["id"], analysis.request.targets)
            _check_question(text, analysis, language)
            return text
    else:
        fields(output, "plan_id", "reason_id", "limit_id")
        require(all(type(value) is str for value in output.values()))
        choices = eligible_plans(analysis)
        plan_id, reason_id, limit_id = output["plan_id"], output["reason_id"], output["limit_id"]
        require(plan_id in choices and reason_id in choices[plan_id]["reason_ids"]
                and limit_id in choices[plan_id]["limit_ids"])
        # Work the displayed plan out again from its destinations and the committed map.
        plan = describe_plan(analysis.state, analysis.state.new_sites(analysis.plans[plan_id].targets),
                             analysis.balance, analysis.last_round)
        require(plan == analysis.plans[plan_id] and plan.cost <= analysis.balance)
        reason, limit = REASON_RULES[reason_id](analysis, plan), LIMIT_RULES[limit_id](analysis, plan)
        require(reason is not None and limit is not None)
        picked.update(plan_id=plan_id, reason_id=reason_id, limit_id=limit_id, targets=list(plan.targets),
                      cost=plan.cost, matches_provisional=plan.sites == analysis.current.sites)

        def say(language):
            return language.recommendation(profile, plan.targets, plan.cost, reason_id, reason, limit_id, limit)
    picked["message"] = say(ENGLISH)
    require(len(picked["message"]) <= MAX_MESSAGE)
    if analysis.request.names_locale:
        picked.update(locale=locale, display_message=say(words(locale, profile.ruleset)))
        require(0 < len(picked["display_message"]) <= MAX_MESSAGE)
    if analysis.request.every_locale:
        # One selection, said once in each language. A language that cannot say it refuses the whole reply.
        picked["displays"] = {code: say(words(code, profile.ruleset)) for code in LOCALES}
        require(all(0 < len(text) <= MAX_MESSAGE for text in picked["displays"].values()))
    return picked


def _check_question(text, analysis, language):
    """A question never names a site outside the public plan, or a next round that does not exist."""
    named = {site for site in analysis.board.order
             if re.search(r"(?<![A-Za-z0-9])" + re.escape(site) + r"(?![A-Za-z0-9])", text)}
    require(named <= set(analysis.request.targets))
    require(text.endswith(language.question_mark) and text.count("?") + text.count("？") == 1)
    require(not (analysis.last_round and language.next_round in text))


def simulate(analysis):
    """A fixed stand-in for the model: the most specific question, or the team's own plan."""
    if analysis.request.condition == DISSENT:
        return {"question_id": next(iter(eligible_questions(analysis)))}
    choices = eligible_plans(analysis)
    current = next(plan_id for plan_id, plan in analysis.plans.items() if plan.sites == analysis.current.sites)
    plan_id = current if current in choices else next(iter(choices))
    return {"plan_id": plan_id, "reason_id": choices[plan_id]["reason_ids"][0],
            "limit_id": choices[plan_id]["limit_ids"][0]}
