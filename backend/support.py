"""Versioned support contract for local synthetic tests."""

import re


VERSION = "rescue-support-v2"
DIRECT = "direct_recommendation"
DISSENT = "constructive_dissent"
NO_AI = "no_ai"
REASONS = frozenset({
    "branch_count", "difficulty", "access", "previous_search",
    "days_left", "logistics", "other",
})
SITE_ID = re.compile(r"[A-Za-z0-9][A-Za-z0-9 '\-]{0,39}")


class InvalidSupport(ValueError):
    pass


def require(valid):
    if not valid:
        raise InvalidSupport("invalid_support_request")


def fields(value, *names):
    require(type(value) is dict and value.keys() == set(names))


def integer(value, low, high):
    require(type(value) is int and low <= value <= high)


def site_id(value):
    require(type(value) is str and SITE_ID.fullmatch(value) is not None)


def validate_plan(plan, targets, budget, max_expeditions):
    require(type(plan) is list and len(plan) <= max_expeditions)
    used = set()
    total = 0
    for entry in plan:
        fields(entry, "target", "points")
        target = entry["target"]
        site_id(target)
        require(target in targets and target not in used)
        integer(entry["points"], 1, budget)
        used.add(target)
        total += entry["points"]
    require(total <= budget)


SITE_FIELDS = ("id", "parent", "known_difficulty", "initial_branch_report",
               "initial_branch_note", "known_branch_remaining", "known_remaining_here",
               "known_remaining_beyond", "available_cache_reward")
SHARED_SITE_FIELDS = SITE_FIELDS + ("reached", "route_quote", "branch_estimate",
                                    "remaining_destinations", "average_remaining_quote")
# Four-round rules: released telescope progress per branch (counts only) and each site's own outcome.
TELESCOPE_SITE_FIELDS = SHARED_SITE_FIELDS + ("rescued_here", "branch_verified", "branch_remaining",
                                              "sites_observed", "observations_needed")


def path_from_camp(target, parents):
    path = []
    current = target
    while current != "Camp":
        path.append(current)
        current = parents[current]
    path.reverse()
    return path


def shared_quote(targets, parents, costs, reached):
    """Shared-path price: every unpaid site on the selected paths, each once (mirrors RoutePricing)."""
    counted = set()
    total = 0
    for target in targets:
        for node in path_from_camp(target, parents):
            if node in reached or node in counted:
                continue
            counted.add(node)
            total += costs[node]
    return total


def validate_destinations(plan, parents, costs, reached, budget):
    """A shared-path plan: distinct destinations whose joint price fits the balance.

    Summing standalone route prices would double-count shared trail, so a legal joint plan may
    exceed the balance under that sum; the joint price is what is charged."""
    require(type(plan) is list and len(plan) <= len(parents))
    used = set()
    for entry in plan:
        fields(entry, "target")
        target = entry["target"]
        site_id(target)
        require(target in parents and target not in used)
        used.add(target)
    cost = shared_quote([entry["target"] for entry in plan], parents, costs, reached)
    require(cost <= budget)
    return cost


def validate_shared_request(context):
    telescope = "carry_limit" in context
    fields(context, "shared_path_costs", "day", "total_days", "points_available", "upcoming_grants",
           "sites", "released_route_reports", "provisional_plan", "provisional_plan_cost",
           "initial_judgments", *(("carry_limit",) if telescope else ()))
    if telescope:
        integer(context["carry_limit"], 0, 100)
    require(context["shared_path_costs"] is True)
    integer(context["total_days"], 1, 14)
    integer(context["day"], 1, context["total_days"])
    integer(context["points_available"], 0, 100)
    grants = context["upcoming_grants"]
    require(type(grants) is list and len(grants) == context["total_days"] - context["day"])
    for grant in grants:
        integer(grant, 0, 100)

    sites = context["sites"]
    require(type(sites) is list and 1 <= len(sites) <= 64)
    parents, costs, reached, quotes, roots = {}, {}, set(), {}, {}
    for site in sites:
        fields(site, *(TELESCOPE_SITE_FIELDS if telescope else SHARED_SITE_FIELDS))
        node, parent = site["id"], site["parent"]
        site_id(node)
        site_id(parent)
        require(node != "Camp" and node not in parents)
        parents[node] = parent
        integer(site["known_difficulty"], 0, 100)
        costs[node] = site["known_difficulty"]
        require(type(site["reached"]) is bool)
        if site["reached"]:
            reached.add(node)
        integer(site["route_quote"], 0, 100)
        quotes[node] = site["route_quote"]
        for name in ("initial_branch_report", "known_branch_remaining", "known_remaining_here",
                     "known_remaining_beyond", "branch_estimate", "remaining_destinations"):
            if site[name] is not None:
                integer(site[name], 0, 100)
        require(site["available_cache_reward"] is None)
        average = site["average_remaining_quote"]
        if average is not None:
            require(type(average) in (int, float) and 0 <= average <= 100)
        note = site["initial_branch_note"]
        if note is not None:
            require(parent == "Camp" and type(note) is str and 1 <= len(note) <= 200
                    and note.isprintable())
        if parent != "Camp":
            require(site["initial_branch_report"] is None and site["branch_estimate"] is None
                    and site["remaining_destinations"] is None and average is None)
        if telescope:
            # A reached site reveals only its own outcome; nothing beyond it or about a sub-branch.
            require(site["known_remaining_beyond"] is None and site["known_branch_remaining"] is None)
            if site["rescued_here"] is not None:
                integer(site["rescued_here"], 0, 100)
                require(site["reached"])
            else:
                require(not site["reached"])
            names = ("branch_verified", "branch_remaining", "sites_observed", "observations_needed")
            if parent == "Camp":
                require(type(site["branch_verified"]) is bool)
                integer(site["sites_observed"], 0, 100)
                integer(site["observations_needed"], 1, 100)
                if site["branch_estimate"] is None:
                    # No public number: only before confirmation, and then nowhere else either.
                    require(not site["branch_verified"] and site["branch_remaining"] is None
                            and site["initial_branch_report"] is None)
                else:
                    integer(site["branch_remaining"], 0, 100)
                    require(site["branch_remaining"] <= site["branch_estimate"])
            else:
                require(all(site[name] is None for name in names))
        roots[node] = parent == "Camp"
    for target in parents:
        seen = set()
        current = target
        while current != "Camp":
            require(current in parents and current not in seen)
            seen.add(current)
            current = parents[current]
    for target in parents:
        # A site is reached only along a reached trail, and each quote is the committed price.
        require(all(node in reached for node in path_from_camp(target, parents)) or target not in reached)
        require(quotes[target] == shared_quote([target], parents, costs, reached))

    reports = context["released_route_reports"]
    require(type(reports) is list and len(reports) <= 14)
    for report in reports:
        require(type(report) is str and 1 <= len(report) <= 300 and report.isprintable())

    budget = context["points_available"]
    cost = validate_destinations(context["provisional_plan"], parents, costs, reached, budget)
    integer(context["provisional_plan_cost"], 0, 100)
    require(context["provisional_plan_cost"] == cost)
    judgments = context["initial_judgments"]
    require(type(judgments) is list and len(judgments) == 3)
    for judgment in judgments:
        fields(judgment, "branch", "reason", "plan")
        if judgment["branch"] is not None:
            site_id(judgment["branch"])
            require(parents.get(judgment["branch"]) == "Camp")
        if judgment["reason"] is not None:
            require(type(judgment["reason"]) is str and judgment["reason"] in REASONS)
        # Private proposals were drafted against the same balance but are not charged; they only
        # need to name real, distinct destinations.
        require(type(judgment["plan"]) is list and len(judgment["plan"]) <= len(parents))
        used = set()
        for entry in judgment["plan"]:
            fields(entry, "target")
            site_id(entry["target"])
            require(entry["target"] in parents and entry["target"] not in used)
            used.add(entry["target"])


def is_shared(context):
    return type(context) is dict and context.get("shared_path_costs") is True


def shared_layout(context):
    parents = {site["id"]: site["parent"] for site in context["sites"]}
    costs = {site["id"]: site["known_difficulty"] for site in context["sites"]}
    reached = {site["id"] for site in context["sites"] if site["reached"]}
    return parents, costs, reached


def validate_request(request):
    fields(request, "version", "condition", "context")
    require(request["version"] == VERSION)
    require(request["condition"] in (DIRECT, DISSENT, NO_AI))
    context = request["context"]
    require(type(context) is dict)
    if is_shared(context):
        validate_shared_request(context)
        return
    optional = []
    if "cumulative_costs" in context:
        require(type(context["cumulative_costs"]) is bool)
        optional.append("cumulative_costs")
    fields(context, *optional, "day", "total_days", "points_available", "daily_cap",
           "max_expeditions", "sites", "released_route_reports",
           "provisional_plan", "initial_judgments")
    integer(context["total_days"], 1, 14)
    integer(context["day"], 1, context["total_days"])
    integer(context["points_available"], 0, 100)
    integer(context["daily_cap"], 1, 100)
    integer(context["max_expeditions"], 1, 12)
    budget = min(context["points_available"], context["daily_cap"])

    sites = context["sites"]
    require(type(sites) is list and 1 <= len(sites) <= 64)
    parents = {}
    for site in sites:
        fields(site, "id", "parent", "known_difficulty", "initial_branch_report",
               "initial_branch_note", "known_branch_remaining", "known_remaining_here",
               "known_remaining_beyond", "available_cache_reward")
        node, parent = site["id"], site["parent"]
        site_id(node)
        site_id(parent)
        require(node != "Camp" and node not in parents)
        parents[node] = parent
        for name in ("known_difficulty", "initial_branch_report", "known_branch_remaining",
                     "known_remaining_here", "known_remaining_beyond", "available_cache_reward"):
            if site[name] is not None:
                integer(site[name], 0, 100)
        note = site["initial_branch_note"]
        if note is not None:
            require(parent == "Camp" and type(note) is str and 1 <= len(note) <= 200
                    and note.isprintable())
        if site["initial_branch_report"] is not None:
            require(parent == "Camp")
    for target in parents:
        seen = set()
        current = target
        while current != "Camp":
            require(current in parents and current not in seen)
            seen.add(current)
            current = parents[current]

    reports = context["released_route_reports"]
    require(type(reports) is list and len(reports) <= 14)
    for report in reports:
        require(type(report) is str and 1 <= len(report) <= 300 and report.isprintable())

    max_expeditions = context["max_expeditions"]
    validate_plan(context["provisional_plan"], parents, budget, max_expeditions)
    judgments = context["initial_judgments"]
    require(type(judgments) is list and len(judgments) == 3)
    for judgment in judgments:
        fields(judgment, "branch", "reason", "plan")
        if judgment["branch"] is not None:
            site_id(judgment["branch"])
            require(parents.get(judgment["branch"]) == "Camp")
        if judgment["reason"] is not None:
            require(type(judgment["reason"]) is str and judgment["reason"] in REASONS)
        validate_plan(judgment["plan"], parents, budget, max_expeditions)


def describe_plan(plan, cost=None):
    if not plan:
        return "Launch no expeditions"
    if cost is not None:
        return ("Send teams to " + ", ".join(leg["target"] for leg in plan)
                + f" ({cost} {'point' if cost == 1 else 'points'} for the whole plan)")
    return "Send " + ", ".join(f"{leg['points']} LP to {leg['target']}" for leg in plan)


def validate_model_output(output, request):
    fields(output, "message", "recommended_plan")
    message = output["message"]
    require(type(message) is str and 25 <= len(message) <= 360
            and message == message.strip() and message.isprintable()
            and "<" not in message and ">" not in message)
    plan = output["recommended_plan"]
    context = request["context"]
    if request["condition"] == DIRECT and is_shared(context):
        parents, costs, reached = shared_layout(context)
        cost = validate_destinations(plan, parents, costs, reached, context["points_available"])
        return f"{describe_plan(plan, cost)}. {message}", plan
    if request["condition"] == DIRECT:
        validate_plan(plan, {site["id"] for site in context["sites"]},
                      min(context["points_available"], context["daily_cap"]),
                      context["max_expeditions"])
        # Display the checked plan rather than asking the model to repeat it in prose.
        return f"{describe_plan(plan)}. {message}", plan
    require(request["condition"] == DISSENT and plan is None and message.endswith("?"))
    return message, None


def build_mock_response(request):
    validate_request(request)
    condition, context = request["condition"], request["context"]
    plan = None
    if condition == NO_AI:
        provider = "none"
        message = "Continue discussing the rescue plan. No additional information is provided."
    elif condition == DIRECT and is_shared(context):
        provider = "mock"
        plan = context["provisional_plan"]
        cost = context["provisional_plan_cost"]
        carry = context.get("carry_limit")
        if plan:
            targets = ", ".join(leg["target"] for leg in plan)
            message = (f"Test recommendation: send teams to {targets} for {cost} "
                       f"{'point' if cost == 1 else 'points'}. Reached trail is free; each new site is paid once.")
        elif carry is not None:
            message = (f"Test recommendation: send no teams this round. At most {carry} unspent "
                       f"{'point carries' if carry == 1 else 'points carry'} into the next round; the rest expire.")
        else:
            message = "Test recommendation: send no teams this round and keep the balance for later rounds."
    elif condition == DIRECT:
        provider = "mock"
        plan = context["provisional_plan"]
        options = ", ".join(f"{leg['points']} LP to {leg['target']}" for leg in plan)
        if plan:
            message = f"Test recommendation: send {options}. Unknown route difficulties could still stop an expedition."
        else:
            message = "Test recommendation: launch no expeditions and retain today's unspent points."
    else:
        provider = "mock"
        message = "Test discussion prompt: what assumption about route difficulty or survivor distribution would change your plan?"
    return {"version": VERSION, "condition": condition, "provider": provider,
            "message": message, "recommended_plan": plan}
