#!/usr/bin/env python3
"""Independent check of a Cedar Valley research CSV (schema cedar_research_v2, and the earlier cedar_research_v1).

Uses only Python's own csv and json modules and none of the game's code. It
  1. reads the file and checks its structure (header, keys, order, constants, JSON cells, escaping);
  2. reconstructs every completed session from the file alone: each player's proposals and answers, the
     team's provisional, reconsidered and final plans, exposure, decision times, branch confirmations,
     costs and rescues, and recomputes costs, carry, expiry, branch totals and rescues from the map's
     balance file with its own small model;
     In v2 every completed look has one answer to its count prompt (0 to 4, or Unsure; in earlier v2 files, or a skipped one), and the one release of a round comes after the last
     observation and before the first proposal. In v1 there were no reports, and the release came after the proposals;
  3. if a scripted run left its own account (truth.json), compares every item with it.

    python3 check_research_csv.py cedar_research.csv [--truth truth.json] [--story SESSION] [--max-timing-error 0.5]

Exit code 0 when everything agrees. Problems are described by row and column, never by quoting answers.
"""
import argparse
import csv
import io
import json
import os
import statistics
import sys
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
PARENT = {"N1": None, "N2": "N1", "N3": "N2", "N4": "N2", "W1": None, "W2": "W1", "W3": "W2", "W4": "W2",
          "R1": None, "R2": "R1", "R3": "R2", "R4": "R2", "R5": "R4", "C1": None, "C2": "C1", "C3": "C2"}
ROOTS = ["N1", "W1", "R1", "C1"]
THRESHOLD = {"N1": 3, "W1": 3, "R1": 3, "C1": 2}
SURVEY = {
    "proposal": ["proposal_confidence", "proposal_reason"],
    "pre_outcome": ["concerns_addressed", "team_confidence"],
    "post_outcome": ["preference_change", "ai_usefulness", "ai_reliance"],
}
FINAL = ["last_round_reflection", "decisive_choice"]
EXTENDED = ["overall_strategy", "replay_change"]
BALANCE = {"cedar_four_round_v2": os.path.join(HERE, "..", "MapBalance", "CedarFour", "balanced.json"),
           "cedar_four_round_v3": os.path.join(HERE, "..", "MapBalance", "CedarFour", "V3", "preset.json"),
           "cedar_four_round_v4_dev": os.path.join(HERE, "..", "MapBalance", "CedarFour", "V4Dev", "preset.json"),
           "cedar_four_round_v5": os.path.join(HERE, "..", "MapBalance", "CedarFour", "V5Dev", "preset.json"),  # one file, two names
           "cedar_four_round_v5_dev": os.path.join(HERE, "..", "MapBalance", "CedarFour", "V5Dev", "preset.json")}
SCHEMAS = {"cedar_research_v1": "DATA_DICTIONARY_V1.md", "cedar_research_v2": "DATA_DICTIONARY.md"}
# observation_protocol of every v2 row; v1 has no such column. In the first a player could give the look or the count up.
# In the second every player with a site in range looks and answers, with a number or "unsure".
SKIPS, ANSWERS = "shared_reports_v1", "shared_reports_v2"
VERSIONS = {"cedar_short_v2": (2, False), "cedar_short_v2_extended": (2, True), "cedar_short_v3": (3, False), "cedar_short_v3_extended": (3, True),
            "cedar_short_v4": (4, False), "cedar_short_v4_extended": (4, True)}


def scale(*pairs, extra=()):
    """code -> (label, number): numbers run from 1, an extra choice has none."""
    return {**{code: (label, i + 1) for i, (code, label) in enumerate(pairs)}, **{code: (label, None) for code, label in extra}}


# the approved answers, typed from CEDAR_SURVEY_REVIEW.md and not read from the game's code
OPTIONS = {
    "proposal_confidence": scale(("very_low_confidence", "Very low confidence"), ("low_confidence", "Low confidence"), ("moderate_confidence", "Moderate confidence"),
                                 ("high_confidence", "High confidence"), ("very_high_confidence", "Very high confidence")),
    "proposal_reason": scale(extra=[("survivor_estimate", "Number of survivors in a branch"), ("telescope_observation", "What I saw through the telescope"),
                                    ("route_costs", "Route costs"), ("trail_access", "Trail connections and accessibility"),
                                    ("prior_information", "Information from previous expeditions"), ("rounds_left", "Remaining rounds"),
                                    ("points_available", "Available points"), ("other_uncertain", "Other / Uncertain"), ("prefer_not_to_answer", "Prefer not to answer")]),
    "concerns_addressed": scale(("not_addressed", "Not addressed at all"), ("addressed_a_little", "Addressed a little"), ("addressed_moderately", "Addressed to a moderate extent"),
                                ("addressed_greatly", "Addressed to a great extent"), ("completely_addressed", "Completely addressed"),
                                extra=[("no_concerns", "I did not raise any concerns")]),
    "team_confidence": scale(("not_at_all_confident", "Not at all confident"), ("slightly_confident", "Slightly confident"), ("moderately_confident", "Moderately confident"),
                             ("very_confident", "Very confident"), ("extremely_confident", "Extremely confident")),
    "preference_change": scale(("no_change", "No change"), ("changed_a_little", "Changed a little"), ("changed_moderately", "Changed moderately"),
                               ("changed_a_lot", "Changed a lot"), ("changed_completely", "Changed completely")),
    "ai_usefulness": scale(("not_at_all_useful", "Not at all useful"), ("slightly_useful", "Slightly useful"), ("moderately_useful", "Moderately useful"),
                           ("very_useful", "Very useful"), ("extremely_useful", "Extremely useful"), extra=[("unable_to_judge", "Unable to judge")]),
    "ai_reliance": scale(("did_not_rely", "Did not rely on it"), ("relied_a_little", "Relied on it a little"), ("relied_moderately", "Relied on it moderately"),
                         ("relied_very_much", "Relied on it very much"), ("relied_completely", "Relied on it completely")),
}
SPECIAL = {"no_concerns": "no_concerns", "unable_to_judge": "unable_to_judge", "prefer_not_to_answer": "declined"}  # statuses of their own
ONLY_FROM_V3 = {("proposal_reason", "telescope_observation")}
PHASES = {"Observe": "round_map", "Handoff": "handoff", "TelescopeSelect": "telescope_select", "TelescopeView": "telescope_view", "TelescopeReport": "telescope_report",
          "Initial": "private_proposal", "Discuss": "discussion", "WaitForSupport": "message_wait", "Intervention": "message",
          "Reconsider": "reconsideration", "FinalPlan": "final_plan", "PreOutcome": "pre_outcome_form", "Result": "result",
          "PostOutcome": "post_outcome_form"}

problems, passed = [], 0


def check(ok, what):
    global passed
    if ok:
        passed += 1
    else:
        problems.append(what)
    return ok


def root_of(site):
    while PARENT[site]:
        site = PARENT[site]
    return site


def path(site):
    line = []
    while site:
        line.append(site)
        site = PARENT[site]
    return line[::-1]


class Valley:
    """The published rules, written again: shared trail paid once, revisits free, carry two."""

    def __init__(self, balance):
        self.cost = dict(zip(balance["ids"], balance["costs"]))
        self.people = dict(zip(balance["ids"], balance["survivors"]))
        self.order = balance["ids"]
        self.grants, self.carry = balance["grants"], balance["carry"]
        self.estimate = dict(zip(ROOTS, balance.get("estimates", [None] * 4)))  # V3 publishes no number before confirmation
        self.reached, self.seen, self.pool = set(), set(), balance["grants"][0]
        self.reports = defaultdict(list)  # site -> [{"round", "values"}], as every player sees them after the release

    def new_sites(self, targets):
        found = {s for t in targets for s in path(t)} - self.reached
        return [s for s in self.order if s in found]

    def price(self, targets):
        return sum(self.cost[s] for s in self.new_sites(targets))


def decode(row):
    """Named columns with formula escaping undone; blank cells become None."""
    escaped = json.loads(row["escaped_fields"]) if row["escaped_fields"] else []
    out = {}
    for name, value in row.items():
        if name in escaped:
            check(value.startswith("'"), f"seq {row['seq']}: {name} is listed as escaped but has no apostrophe")
            value = value[1:]
        out[name] = value if value != "" else None
    return out


def num(row, name):
    return None if row[name] is None else int(row[name])


def flag(row, name):
    return {None: None, "true": True, "false": False}[row[name]]


def dictionary_of(header, files):
    """The columns and events of the format whose header this is, or (None, set()) when no dictionary has it."""
    for name in files:
        listed = [line.split("`")[1] for line in open(os.path.join(HERE, name), encoding="utf-8") if line.startswith("| `")]
        if listed[: len(header)] == header:
            return name, set(listed[len(header):])
    return None, set()


def reports(tag, rnd, looks, answered, valley):
    """The count prompts of one round (v2). `looks`: slot -> closing row. Every kind of observation has one form only."""
    entered, unsure = defaultdict(list), Counter()
    for slot, look in looks.items():
        where = f"{tag} r{rnd} p{slot}"
        given, old = answered.get(slot, []), look["observation_protocol"] == SKIPS
        check(old or look["event_type"] != "look_skip" or look["status"] == "no_target", f"{where}: a look was skipped although nobody could")
        if look["event_type"] != "look_finish":
            check(not given and look["report_status"] == "no_opportunity" and look["reported_count"] is None, f"{where}: a report without a completed look")
            continue
        if not check(len(given) == 1, f"{where}: {len(given)} answers to one count prompt"):
            continue
        row, count = given[0], num(given[0], "reported_count")
        check(row["site_id"] == look["site_id"] and row["look_id"] == look["look_id"] and int(row["seq"]) > int(look["seq"]), f"{where}: the report belongs to another look")
        check(row["report_status"] == "submitted" and count in (0, 1, 2, 3, 4) or row["report_status"] == ("report_skipped" if old else "unsure") and count is None, f"{where}: status and count disagree")
        entered[look["site_id"]] += [] if count is None else [count]  # never compared with the people who were there
        unsure[look["site_id"]] += row["report_status"] == "unsure"
    for site, values in entered.items():
        said = {"round": rnd, "values": sorted(values)}  # an earlier file has no word for a skipped count here, and gets none
        valley.reports[site].append(said if all(look["observation_protocol"] == SKIPS for look in looks.values()) else {**said, "unsure_count": unsure[site]})


def public_reports(where, state, valley):
    """What the public map says about reports: the released ones by site and round, and no player."""
    for node in state["sites"]:
        if "id" in node and "reports" in node:
            check(node["reports"] == valley.reports.get(node["id"], []), f"{where}: the public reports of {node['id']}")


def load(file):
    raw = open(file, "rb").read()
    check(not raw.startswith(b"\xef\xbb\xbf"), "the file starts with a byte-order mark")
    text = raw.decode("utf-8")
    table = list(csv.reader(io.StringIO(text, newline=""), strict=True))
    header, body = table[0], table[1:]
    check(len(set(header)) == len(header), "duplicate column names")
    name, events = dictionary_of(header, SCHEMAS.values())
    if check(name is not None, "the header is not the one of a known data dictionary"):
        check({r[header.index("event_type")] for r in body} <= events, f"an event type is not in {name}")
        check({r[header.index("schema_version")] for r in body} <= {schema for schema, file in SCHEMAS.items() if file == name}, "schema_version does not fit the header")
    for i, cells in enumerate(body):
        check(len(cells) == len(header), f"record {i + 2}: {len(cells)} fields instead of {len(header)}")
    return [decode(dict(zip(header, cells))) for cells in body], header


def structure(rows):
    sessions = defaultdict(list)
    for row in rows:
        sessions[row["session_id"]].append(row)
    constant = ["schema_version", "survey_version", "build_version", "ruleset", "run_kind", "session_mode", "condition", "condition_source",
                "pacing_mode", "skip_timers", "platform_class", "session_status", "main_analysis_eligible"]
    if rows and "observation_protocol" in rows[0]:
        constant.append("observation_protocol")
        check({r["observation_protocol"] for r in rows} <= {SKIPS, ANSWERS}, "unknown observation_protocol")
    for sid, own in sessions.items():
        tag = sid[:8]
        check([int(r["seq"]) for r in own] == list(range(1, len(own) + 1)), f"{tag}: sequence has gaps, repeats or is out of order")
        times = [int(r["elapsed_ms"]) for r in own if r["elapsed_ms"] is not None]
        check(times == sorted(times), f"{tag}: elapsed time runs backwards")
        for name in constant:
            check(len({r[name] for r in own}) == 1, f"{tag}: {name} changes inside the session")
        check(own[0]["event_type"] == "session_start" and own[-1]["event_type"] == "session_complete", f"{tag}: first or last row is wrong")
        for r in own:
            for name in ("targets_before", "targets_after", "added_targets", "removed_targets", "paths_json", "public_state_json", "new_sites"):
                if r[name] is not None:
                    json.loads(r[name])
    keys = [(r["session_id"], r["seq"]) for r in rows]
    check(len(set(keys)) == len(keys), "duplicate session_id + seq")
    return sessions


def reconstruct(sid, own, balance):
    """Everything the team did, in order, from the rows alone."""
    tag, valley = sid[:8], Valley(balance)
    condition = own[0]["condition"]
    check(own[0]["survey_version"] in VERSIONS, f"{tag}: unknown survey version")
    version, extended = VERSIONS.get(own[0]["survey_version"], (3, own[0]["survey_version"].endswith("_extended")))
    story = {"session": sid, "condition": condition, "extended": extended, "survey_version": own[0]["survey_version"], "rounds": []}
    of = lambda kind, rnd=None: [r for r in own if r["event_type"] == kind and (rnd is None or num(r, "round") == rnd)]
    total, survey_rows, offered = 0, 0, 0
    shared = "observation_protocol" in own[0]  # v2: counts are entered and released before the proposals
    for rnd in (1, 2, 3, 4):
        this = {"round": rnd, "proposals": {}, "looks": {}, "answers": {}, "reports": {}}
        closed, answered = {}, {}
        opening = valley.pool
        # ----- looks: one start-to-finish, or one row that says why there was none, for every player
        for slot in (1, 2, 3):
            mine = [r for r in own if num(r, "round") == rnd and num(r, "player_slot") == slot]
            done = [r for r in mine if r["event_type"] in ("look_finish", "look_skip", "look_interrupted")]
            if check(len(done) == 1, f"{tag} r{rnd} p{slot}: {len(done)} looks closed instead of one"):
                look = done[0]
                this["looks"][slot] = (look["site_id"], look["event_type"])
                closed[slot], answered[slot] = look, [r for r in mine if r["event_type"] == "look_report"]
                this["reports"][slot] = (answered[slot][0]["report_status"], num(answered[slot][0], "reported_count")) if answered[slot] else (None, None)
                if look["event_type"] == "look_finish":
                    site = look["site_id"]
                    gestures = [r for r in mine if r["event_type"] == "look_focus"]
                    check(num(look, "figures_rendered") == (0 if site in valley.reached else valley.people[site]), f"{tag} r{rnd} p{slot}: figures_rendered does not match the people at {site}")
                    check(abs(num(look, "duration_ms") - 10000) < 400 and num(look, "look_limit_ms") == 10000, f"{tag} r{rnd} p{slot}: the look lasted {look['duration_ms']} ms")
                    check(num(look, "focus_adjustments") == len(gestures), f"{tag} r{rnd} p{slot}: focus gestures do not add up")
                    check(abs(sum(float(g["focus_travel"]) for g in gestures) - float(look["focus_travel"])) < .02, f"{tag} r{rnd} p{slot}: focus travel does not add up")
                else:
                    check(look["figures_rendered"] is None, f"{tag} r{rnd} p{slot}: figures without a finished look")
            # ----- private proposal
            sent = [r for r in mine if r["event_type"] == "proposal_submit"]
            if check(len(sent) == 1, f"{tag} r{rnd} p{slot}: {len(sent)} proposals instead of one"):
                p, targets = sent[0], json.loads(sent[0]["targets_after"])
                this["proposals"][slot] = targets
                check(num(p, "plan_cost") == valley.price(targets), f"{tag} r{rnd} p{slot}: proposal cost {p['plan_cost']} is not {valley.price(targets)}")
                check(flag(p, "empty_plan") == (not targets) and num(p, "dispatch_count") == len(targets), f"{tag} r{rnd} p{slot}: empty flag or count")
                check(num(p, "points_available") == opening, f"{tag} r{rnd} p{slot}: balance shown")
                check(replay([r for r in mine if r["event_type"] == "plan_edit"], []) == set(targets), f"{tag} r{rnd} p{slot}: the edits do not lead to the proposal")
        # ----- sightings become public together
        release = of("observations_released", rnd)
        if check(len(release) == 1, f"{tag} r{rnd}: {len(release)} releases instead of one"):
            at, sent = int(release[0]["seq"]), [int(r["seq"]) for r in of("proposal_submit", rnd)]
            if shared:
                last = [int(r["seq"]) for kind in ("look_finish", "look_skip", "look_interrupted", "look_report") for r in of(kind, rnd)]
                check(max(last, default=0) < at < min(sent, default=at + 1), f"{tag} r{rnd}: the release is not between the last observation and the first proposal")
            else:
                check(max(sent, default=0) < at, f"{tag} r{rnd}: the release came before a proposal")
        if shared:
            for state in of("public_state", rnd):
                if state["status"] == "round_open":
                    public_reports(f"{tag} r{rnd} opening", json.loads(state["public_state_json"]), valley)
            reports(tag, rnd, closed, answered, valley)
            for state in of("public_state", rnd):
                if state["status"] in ("after_release", "after_result"):
                    public_reports(f"{tag} r{rnd} {state['status']}", json.loads(state["public_state_json"]), valley)
        finished = [v[0] for v in this["looks"].values() if v[1] == "look_finish"]
        before = {b: len({s for s in valley.seen if root_of(s) == b}) >= THRESHOLD[b] for b in ROOTS}
        valley.seen |= set(finished)
        confirmed = []
        for b in ROOTS:
            if not before[b] and len({s for s in valley.seen if root_of(s) == b}) >= THRESHOLD[b]:
                confirmed.append(b)
                valley.estimate[b] = sum(n for s, n in valley.people.items() if root_of(s) == b)
        rows = of("branch_verified", rnd)
        check(sorted(r["branch_id"] for r in rows) == sorted(confirmed), f"{tag} r{rnd}: confirmed branches {[r['branch_id'] for r in rows]} instead of {confirmed}")
        for r in rows:
            check(num(r, "branch_estimate") == valley.estimate[r["branch_id"]], f"{tag} r{rnd}: confirmed total of {r['branch_id']}")
        this["confirmed"] = {b: valley.estimate[b] for b in confirmed}
        # ----- team plans
        edits = [r for r in of("plan_edit", rnd) if r["player_slot"] is None]
        plans = {}
        for stage, kind in (("provisional", "provisional_lock"), ("reconsidered", "reconsider_done"), ("final", "final_lock")):
            locks = of(kind, rnd)
            if not check(len(locks) == 1, f"{tag} r{rnd}: {len(locks)} {kind} rows instead of one"):
                continue
            lock, targets = locks[0], json.loads(locks[0]["targets_after"])
            plans[stage] = targets
            check(lock["plan_stage"] == stage, f"{tag} r{rnd}: {kind} says {lock['plan_stage']}")
            check(num(lock, "plan_cost") == valley.price(targets), f"{tag} r{rnd}: {stage} cost {lock['plan_cost']} is not {valley.price(targets)}")
            check(replay([e for e in edits if int(e["seq"]) < int(lock["seq"])], []) == set(targets), f"{tag} r{rnd}: the edits do not lead to the {stage} plan")
        this["plans"] = plans
        lock = of("final_lock", rnd)[0]
        check(flag(lock, "provisional_changed") == (set(plans["final"]) != set(plans["provisional"])), f"{tag} r{rnd}: provisional_changed")
        # ----- exposure
        shown = of("message_shown", rnd)
        check(len(shown) == 1 and len(of("message_closed", rnd)) == 1, f"{tag} r{rnd}: message rows")
        ai = flag(shown[0], "ai_shown")
        check(bool(shown[0]["message_text"]) and (condition != "no_ai" or not ai), f"{tag} r{rnd}: exposure")
        this["message"] = {"status": shown[0]["message_status"], "ai_shown": ai, "text": shown[0]["message_text"], "source": shown[0]["message_source"]}
        # ----- answers: exactly the approved schedule, in order
        for slot in (1, 2, 3):
            expected = list(SURVEY["proposal"]) + list(SURVEY["pre_outcome"]) + list(SURVEY["post_outcome"])
            if rnd == 4:
                expected += FINAL + (EXTENDED if extended else [])
            items = [r for r in of("survey_item", rnd) if num(r, "player_slot") == slot]
            survey_rows += len(items)
            check([r["question_id"] for r in items] == expected, f"{tag} r{rnd} p{slot}: questions {[r['question_id'] for r in items]}")
            answers = {}
            for r in items:
                q, status = r["question_id"], r["response_status"]
                where = f"{tag} r{rnd} p{slot} {q}"
                gated = q in ("ai_usefulness", "ai_reliance") and not ai
                offered += flag(r, "shown")
                check(flag(r, "shown") == (not gated), f"{where}: shown flag")
                if gated:
                    check(status == "not_shown" and r["skip_reason"] == ("neutral_condition" if condition == "no_ai" else "message_unavailable"), f"{where}: suppression")
                rating = r["response_value"]
                check(rating is None or (status == "answered" and rating in "12345"), f"{where}: a number on something that is not a rating")
                if status in ("skipped", "unanswered", "not_shown"):
                    label = "Skip / no response" if status == "skipped" else None  # the option the player pressed, or nothing at all
                    check(r["response_code"] is None and r["response_label"] == label and r["response_text"] is None, f"{where}: content without an answer")
                elif q in FINAL + EXTENDED:
                    check(r["response_text"] is not None and num(r, "text_length") == len(r["response_text"].encode("utf-16-le")) // 2, f"{where}: text length")
                else:
                    label, number = OPTIONS[q].get(r["response_code"], (None, None))
                    check(label is not None and r["response_label"] == label, f"{where}: code and label are not an approved pair")
                    check((None if rating is None else int(rating)) == number, f"{where}: number of the answer")
                    check(status == SPECIAL.get(r["response_code"], "answered"), f"{where}: status of the answer")
                    check(version >= 3 or (q, r["response_code"]) not in ONLY_FROM_V3, f"{where}: an answer that version {version} did not offer")
                answers[q] = {"status": status, "code": r["response_code"], "value": None if rating is None else int(rating), "label": r["response_label"], "text": r["response_text"],
                              "first_ms": num(r, "first_response_ms"), "changes": num(r, "change_count")}
            this["answers"][slot] = answers
        for kind, count in (("form_open", 9), ("form_submit", 9)):
            check(len(of(kind, rnd)) == count, f"{tag} r{rnd}: {len(of(kind, rnd))} {kind} rows instead of {count}")
        # ----- the joint result
        final = plans["final"]
        fresh, spent = valley.new_sites(final), valley.price(final)
        rescued = sum(valley.people[s] for s in fresh)
        total += rescued
        results = of("round_result", rnd)
        if check(len(results) == 1, f"{tag} r{rnd}: {len(results)} results instead of one"):
            r = results[0]
            left = opening - spent
            carried = min(valley.carry, left) if rnd < 4 else None
            check((num(r, "points_available"), num(r, "points_spent"), num(r, "balance_after")) == (opening, spent, left), f"{tag} r{rnd}: spending")
            check(json.loads(r["new_sites"]) == fresh and num(r, "rescued_round") == rescued and num(r, "rescued_total") == total, f"{tag} r{rnd}: sites or rescues")
            check(set(json.loads(r["targets_after"])) == set(final) and num(r, "population") == 21, f"{tag} r{rnd}: destinations or population")
            if rnd < 4:
                check((num(r, "points_carried"), num(r, "points_expired"), num(r, "next_grant")) == (carried, left - carried, valley.grants[rnd]), f"{tag} r{rnd}: carry, expiry or grant")
                valley.pool = carried + valley.grants[rnd]
            else:
                check(num(r, "unused_at_end") == left and r["next_grant"] is None, f"{tag} r4: points left at the end")
            check({x["site_id"]: num(x, "rescued_at_site") for x in of("site_result", rnd)} == {s: valley.people[s] for s in fresh}, f"{tag} r{rnd}: site results")
            check(int(r["seq"]) < min(int(x["seq"]) for x in of("form_submit", rnd) if x["phase"] == "post_outcome_form"), f"{tag} r{rnd}: evaluations precede the result")
        valley.reached |= set(fresh)
        this.update(opening=opening, spent=spent, rescued=rescued, total=total)
        # ----- hidden numbers never appear in what everyone could see
        for state in of("public_state", rnd):
            for node in json.loads(state["public_state_json"])["sites"]:
                site = node.get("id")
                shown_people = [k for k, v in node.items() if "rescued" in k and v not in (None, 0)]
                check(site in valley.reached or not shown_people, f"{tag} r{rnd}: {site} shows people before it is reached")
            for branch in json.loads(state["public_state_json"])["branches"]:
                if "estimates" not in balance and not branch["verified"]:
                    check(branch["total"] is None and branch["remaining"] is None and branch["initial_estimate"] is None, f"{tag} r{rnd}: {branch['id']} has a number before it was confirmed")
        # ----- decision times
        this["times"] = [(r["phase"], num(r, "player_slot"), num(r, "duration_ms"), num(r, "pause_ms") or 0) for r in of("phase_exit", rnd)]
        for r in of("phase_exit", rnd):
            check(num(r, "active_ms") == num(r, "duration_ms") - (num(r, "pause_ms") or 0), f"{tag} r{rnd}: foreground time of {r['phase']}")
        story["rounds"].append(this)
    check(survey_rows == (96 if extended else 90), f"{tag}: {survey_rows} survey rows")
    ai_rounds = sum(r["message"]["ai_shown"] for r in story["rounds"])
    check(offered == 66 + 6 * ai_rounds + (6 if extended else 0), f"{tag}: {offered} questions offered with {ai_rounds} AI rounds")
    check(len(of("scenario_complete")) == 1 and num(own[-1], "completed_rounds") == 4 and "reasoning" not in {r["phase"] for r in own}, f"{tag}: ending")
    story.update(total=total, survey_rows=survey_rows, offered=offered)
    return story


def replay(edits, start):
    draft = set(start)
    for e in edits:
        if set(json.loads(e["targets_before"])) != draft:
            return None
        draft = set(json.loads(e["targets_after"]))
    return draft


def compare(story, own, truth, limit):
    """The file against the driver's own account of what it pressed."""
    tag = truth["label"]
    say = lambda ok, what: check(ok, f"session {tag}: {what}")
    say(story["condition"] == truth["condition"] and story["extended"] == truth["extended"] and story["total"] == truth["rescued"], "condition, questionnaire or total")
    for look in truth["looks"]:
        site, how = story["rounds"][look["round"] - 1]["looks"][look["slot"]]
        lost = look["lost"] if "lost" in look else look["skipped"]  # accounts of earlier runs have the older words
        say((site or "") == look["site"] and (how != "look_finish") == lost, f"look r{look['round']} p{look['slot']}")
        said = "unsure" if "unsure" in look else "countSkipped" if "countSkipped" in look else None
        if said and not lost:
            wanted = ("unsure" if said == "unsure" else "report_skipped", None) if look[said] else ("submitted", look["count"])
            say(story["rounds"][look["round"] - 1]["reports"][look["slot"]] == wanted, f"count r{look['round']} p{look['slot']}")
        if not lost:
            n = sum(1 for r in own if r["event_type"] == "look_focus" and num(r, "round") == look["round"] and num(r, "player_slot") == look["slot"])
            say(n == look["wheel"], f"{n} focus gestures r{look['round']} p{look['slot']} instead of {look['wheel']}")
    for plan in truth["plans"]:
        rnd = story["rounds"][plan["round"] - 1]
        got = rnd["proposals"][plan["slot"]] if plan["stage"] == "private" else rnd["plans"][plan["stage"]]
        say(set(got) == set(plan["targets"]) and len(got) == len(plan["targets"]), f"{plan['stage']} plan r{plan['round']} p{plan['slot']}")
    edits = [(num(r, "round"), num(r, "player_slot") or 0, r["phase"], r["site_id"], not r["action"].endswith("remove")) for r in own if r["event_type"] == "plan_edit"]
    said = [(e["round"], e["slot"], PHASES[e["phase"]], e["site"], e["added"]) for e in truth["edits"]]
    say(edits == said, f"{len(edits)} plan edits in order against {len(said)} presses")
    asked = 0
    for reply in truth["replies"]:
        got = story["rounds"][reply["round"] - 1]["answers"][reply["slot"]][reply["question"]]
        same = got["status"] == reply["status"] and (got["code"] or "") == reply["code"] and (got["text"] or "") == reply["text"]
        say(same, f"answer {reply['question']} r{reply['round']} p{reply['slot']}: {got['status']} against {reply['status']}")
        asked += 1
    say(asked == story["offered"], f"{asked} questions answered by the driver, {story['offered']} offered in the file")
    for made in truth["rounds"]:
        rnd = story["rounds"][made["round"] - 1]
        say((rnd["opening"], rnd["spent"], rnd["rescued"], rnd["total"]) == (made["opening"], made["spent"], made["rescued"], made["total"]), f"outcome r{made['round']}")
        say(rnd["message"]["text"] == made["message"] and rnd["message"]["ai_shown"] == made["ai_shown"], f"message r{made['round']}")
    # the same steps in the same order, and the same durations by two different clocks
    file_steps = [(p, s, d / 1000) for r in story["rounds"] for p, s, d, _ in r["times"]]
    own_steps = [(PHASES[s["phase"]], s["slot"], s["seconds"]) for s in truth["steps"]]
    # steps shorter than a frame or two (the message wait without a server) can be missed by the driver's stopwatch
    file_steps = [s for s in file_steps if s[0] != "message_wait"]
    own_steps = [s for s in own_steps if s[0] != "message_wait"]
    say([s[0] for s in file_steps] == [s[0] for s in own_steps], f"order of {len(file_steps)} steps against {len(own_steps)}")
    errors = [abs(a[2] - b[2]) for a, b in zip(file_steps, own_steps)]
    if errors:
        say(max(errors) <= limit, f"a step time differs by {max(errors):.2f} s")
    for pause in truth["pauses"]:
        lost = [p / 1000 for r in story["rounds"] for name, _, _, p in r["times"] if name == PHASES[pause["phase"]] and p]
        say(any(abs(v - pause["seconds"]) < limit for v in lost), "time away from the window")
    return errors


def tell(story):
    print(f"\nSession {story['session'][:8]}: {story['condition']}, {story['total']} of 21 rescued, {story['offered']} questions offered in {story['survey_rows']} survey rows")
    plan = lambda t: "+".join(t) if t else "no one"
    for r in story["rounds"]:
        said = lambda s: "" if r["reports"].get(s, (None, None))[0] is None else f" ({'unsure' if r['reports'][s][0] == 'unsure' else 'no number' if r['reports'][s][1] is None else r['reports'][s][1]})"
        looks = ", ".join(f"P{s} {'no look' if how == 'look_skip' else site}{said(s)}" for s, (site, how) in r["looks"].items())
        print(f"  Round {r['round']}  {r['opening']} points.  Looks: {looks}." + (f"  Confirmed: {r['confirmed']}" if r["confirmed"] else ""))
        print("    proposals  " + "; ".join(f"P{s} {plan(t)}" for s, t in r["proposals"].items()))
        print(f"    team       provisional {plan(r['plans']['provisional'])} -> message {r['message']['status']}{' (AI)' if r['message']['ai_shown'] else ''} -> final {plan(r['plans']['final'])}: "
              f"{r['spent']} spent, {r['rescued']} rescued, {r['total']} in all")
        by_phase = defaultdict(list)
        for name, _, ms, _ in r["times"]:
            by_phase[name].append(ms / 1000)
        print("    seconds    " + "; ".join(f"{k} {'/'.join(f'{v:.1f}' for v in vs)}" for k, vs in by_phase.items() if k in ("private_proposal", "discussion", "message", "reconsideration", "final_plan")))
        for slot, answers in r["answers"].items():
            print(f"    P{slot} answers " + "; ".join(f"{q}={a['value'] if a['value'] else a['code'] or ('text, ' + str(len(a['text'])) + ' characters' if a['text'] else a['status'])}" for q, a in answers.items()))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv")
    ap.add_argument("--truth")
    ap.add_argument("--story", help="print one session (a label from truth.json, or the start of a session_id), or 'all'")
    ap.add_argument("--balance", help="use this balance file for every session instead of the one its ruleset names")
    ap.add_argument("--max-timing-error", type=float, default=.5)
    args = ap.parse_args()
    rows, header = load(args.csv)
    sessions = structure(rows)
    balances = {ruleset: json.load(open(args.balance or file, encoding="utf-8")) for ruleset, file in BALANCE.items()}
    truth = {t["session_id"]: t for t in json.load(open(args.truth, encoding="utf-8"))["sessions"]} if args.truth else {}
    stories, errors = {}, []
    for sid, own in sessions.items():
        status = own[0]["session_status"]
        if status != "completed":
            kinds = {r["event_type"] for r in own}
            check(kinds <= {"session_start", "session_complete"} and all(r["response_text"] is None and r["targets_after"] is None and r["message_text"] is None for r in own),
                  f"{sid[:8]}: a {status} session keeps more than its status")
            continue
        try:
            stories[sid] = reconstruct(sid, own, balances[own[0]["ruleset"]])
            if sid in truth:
                errors += compare(stories[sid], own, truth[sid], args.max_timing_error)
        except (KeyError, IndexError, TypeError, ValueError) as gap:
            check(False, f"{sid[:8]}: the session is incomplete and could not be reconstructed ({type(gap).__name__})")
    for t in truth.values():
        if t["recorded"]:
            check(t["session_id"] in sessions and sessions[t["session_id"]][0]["session_status"] == t["end"], f"session {t['label']}: missing, or its status differs")
        else:
            check(t["session_id"] == "" or t["session_id"] not in sessions, f"session {t['label']}: was not to be recorded")
    if args.truth:
        check(len(sessions) == sum(t["recorded"] for t in truth.values()), "number of sessions")
    for sid, story in stories.items():
        label = truth.get(sid, {}).get("label", "")
        if args.story and (args.story in ("all", label) or sid.startswith(args.story)):
            tell(story)
    print(f"\n{len(rows)} rows, {len(header)} columns, {len(sessions)} sessions: " + ", ".join(f"{n} {s}" for s, n in Counter(o[0]["session_status"] for o in sessions.values()).items()))
    print("survey versions: " + ", ".join(f"{n} {v}" for v, n in Counter(o[0]["survey_version"] for o in sessions.values()).items()))
    reasons = Counter(a["proposal_reason"]["code"] or a["proposal_reason"]["status"] for s in stories.values() for r in s["rounds"] for a in r["answers"].values())
    print("proposal_reason: " + ", ".join(f"{k} {n}" for k, n in sorted(reasons.items())))
    if errors:
        print(f"step times: {len(errors)} compared with the driver's stopwatch, median difference {statistics.median(errors) * 1000:.0f} ms, largest {max(errors) * 1000:.0f} ms")
    print(f"{passed} checks passed, {len(problems)} failed")
    for p in problems[:60]:
        print("  PROBLEM " + p)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
