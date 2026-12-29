"""Why the planner's highest-ranked plan is not among the plans the support offers. OFFLINE EVALUATION ONLY.

Every reason is a public one, worked out again from the same analysis that made the offer. The service, the game and the
research record never contain it."""

from backend.stage5 import insights


def why_absent(a):
    """"" when the best-ranked plan is offered, else one short reason."""
    best, draft = a.planner.best, a.draft
    offered = list(a.insights.values())
    if any(insight.option.mask == best.mask for insight in offered):
        return ""
    if insights._waste(a, best):
        return "it pays for ground that is confirmed empty"
    if offered and offered[0].tier == 1:
        return "a certain fact comes first: " + offered[0].id
    if best.mask == draft.mask:
        return "it is the draft, and no comparison endorses it"
    if not insights._survives(a, best):
        return "it depends on which of the different counts is right"
    goals = insights._goals(a, best, draft)
    if goals and offered and offered[0].tier == 2:
        return "another plan of the same kind leads: " + offered[0].id
    if goals:
        return "it keeps a route, but the comparison names too many sites"
    if best.score - draft.score < insights.SMALL:
        return "too close to the draft, and it keeps no route that the draft loses"
    return "no public fact in the catalog separates it from the draft"
