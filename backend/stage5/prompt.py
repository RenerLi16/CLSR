"""Builds the provider input. This file decides exactly what leaves the machine.

Fixed instructions first, then the unchanging map, the completed rounds in order, and the current
decision last. Routing tokens, version pins and the record of earlier messages are not included."""

import functools
import json

from ..support import DIRECT, DISSENT
from . import insights
from .choices import RESOURCES, catalog, eligible
from .facts import MAX_PLANS
from .versions import CARRY_LIMIT, GRANTS, PROFILES, ROUNDS


MAX_OUTPUT_TOKENS = 120


def _resource(name, version="v1"):
    return (RESOURCES / f"{name}_{version}.md").read_text(encoding="utf-8").strip()


def _meanings(entries):
    return "\n".join(f"- {name}: {entry['purpose']}" for name, entry in entries.items())


@functools.lru_cache(maxsize=None)
def instructions(condition, ruleset):
    """Layer 1 (shared rules), then only the assigned Layer 2. The same text for the whole game."""
    texts, version = catalog(ruleset), PROFILES[ruleset].resources
    parts = [_resource("rules", version), _resource("input_guide", version), _resource("role_" + condition), _resource("format_" + condition)]
    if condition == DISSENT:
        parts.append(_meanings(texts["questions"]))
    else:
        parts += ["Reasons:\n" + _meanings(texts["reasons"]), "Limitations:\n" + _meanings(texts["limits"])]
    return "\n\n".join(parts)


@functools.lru_cache(maxsize=None)
def response_format(condition, ruleset):
    """A strict schema for the role. It lists the catalog's IDs, so it does not change between rounds;
    choices.resolve checks which of them are eligible now."""
    texts = catalog(ruleset)
    values = ({"question_id": list(texts["questions"])} if condition == DISSENT else
              {"plan_id": [f"p{number}" for number in range(1, MAX_PLANS + 1)],
               "reason_id": list(texts["reasons"]), "limit_id": list(texts["limits"])})
    return {"type": "json_schema", "name": condition, "strict": True, "schema": {
        "type": "object",
        "properties": {name: {"type": "string", "enum": allowed} for name, allowed in values.items()},
        "required": list(values), "additionalProperties": False}}


def _confirmed_only(released):
    """A release on a board without estimates: there is no earlier number to mention."""
    return {**released, "confirmed": {root: {"total": change["total"]} for root, change in released["confirmed"].items()}}


def _without_estimates(entry):
    return {**entry, "released": _confirmed_only(entry["released"])}


def model_input(analysis):
    """An explicit projection of the checked request. Nothing is copied from the transport body."""
    request, state, board = analysis.request, analysis.state, analysis.board
    estimates = request.profile.estimates

    def status(root):
        return "confirmed" if root in state.confirmed else "estimate" if estimates else "unknown"

    return {
        "board": {
            "rounds": ROUNDS, "grants": list(GRANTS), "carry_limit": CARRY_LIMIT,
            "sites": [{"id": site, "parent": board.parent[site], "cost": board.cost[site]} for site in board.order],
            "branches": [{"root": root, "name": board.name[root], "sites": len(board.members(root)),
                          **({"start_estimate": board.estimate[root]} if estimates else {}), "to_confirm": board.to_confirm(root)}
                         for root in board.roots],
        },
        "completed_rounds": [_without_estimates(entry) for entry in request.rounds] if not estimates else request.rounds,
        "current_round": {
            **request.opening,
            "rounds_after_this": ROUNDS - request.round,
            "future_grants": list(GRANTS[request.round:]),
            "released": request.released if estimates else _confirmed_only(request.released),
            "score": state.score,
            "reached": board.ordered(state.reached),
            "branches": [{"root": root, "total": state.total[root],
                          "status": status(root),
                          "observed": state.observed[root], "rescued": state.rescued[root],
                          "remaining": state.remaining(root), "not_reached": state.unreached(root)}
                         for root in board.roots],
            "price_alone": {site: state.quote([site]) for site in state.unreached()},
            "telescope_range": state.in_range(),
            "proposals": [{"targets": targets, "reason": reason, "branch": branch, "cost": state.quote(targets),
                           "affordable": state.quote(targets) <= analysis.balance}
                          for targets, reason, branch in request.proposals],
            "provisional": {"targets": request.targets, "cost": request.cost},
        },
        "plans": [{"plan_id": plan_id, "targets": list(plan.targets), "new_sites": list(plan.sites),
                   "cost": plan.cost, "carried": plan.carried, "expired": plan.expired,
                   "new_in_range": list(plan.opens), "certain_rescues": plan.certain,
                   ("even_spread" if estimates else "confirmed_spread"): round(float(plan.spread), 1), "trail_saving": plan.saving,
                   "is_current": plan.sites == analysis.current.sites}
                  for plan_id, plan in analysis.plans.items()],
        "eligible": eligible(analysis),
    }


def provider_payload(model, analysis):
    """One self-contained Responses API request: no tools, no conversation, no earlier response."""
    condition, ruleset = analysis.request.condition, analysis.request.profile.ruleset
    assert condition in (DIRECT, DISSENT)
    if analysis.request.reports:
        rules, shape, facts = insights.instructions(condition, analysis.profile), insights.decision_format(analysis), insights.model_input(analysis)
    else:
        rules, shape, facts = instructions(condition, ruleset), response_format(condition, ruleset), model_input(analysis)
    return {
        "model": model,
        "instructions": rules,
        "input": json.dumps(facts, ensure_ascii=False, separators=(",", ":")),
        "reasoning": {"effort": "none"},
        "text": {"format": shape},
        "max_output_tokens": MAX_OUTPUT_TOKENS,
        "store": False,
    }
