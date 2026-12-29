#!/usr/bin/env python3
"""Independent check of records from online rooms (schema cedar_research_online_v2, and the earlier cedar_research_online_v1).

Uses Python's own csv and json modules, the small model of the published rules in check_research_csv.py, and none of the
game's or the room service's code. It
  1. reads one or more files, checks header, keys, order, constants, JSON cells and escaping, and joins them: the same
     session twice is counted once, two different sessions under one ID are a conflict;
  2. rebuilds every completed session from the rows: three observations that ran at the same time with their counts, the one
     release of them before any proposal (v1: without counts, after the proposals), the owner's locks, who really saw a message, every form, and one result per round; and recomputes
     costs, carry, confirmations and rescues;
  3. checks that a session that did not complete kept only its first and last row.

    python3 check_online_csv.py FILE.csv [FILE.csv ...] [--summary]

Exit code 0 when everything agrees. Problems name a session, a row and a column, never an answer.
"""
import argparse
import csv
import io
import json
import os
import sys
from collections import Counter, defaultdict

from check_research_csv import ANSWERS, BALANCE, EXTENDED, FINAL, OPTIONS, SKIPS, SPECIAL, SURVEY, THRESHOLD, ROOTS, VERSIONS, Valley, check, decode, dictionary_of, flag, num, problems, public_reports, reports, root_of

HERE = os.path.dirname(os.path.abspath(__file__))
SCHEMAS = {"cedar_research_online_v1": "ONLINE_DATA_DICTIONARY_V1.md", "cedar_research_online_v2": "ONLINE_DATA_DICTIONARY.md"}
SEATS, ROUNDS = (1, 2, 3), (1, 2, 3, 4)
CONSTANT = ["schema_version", "survey_version", "build_version", "ruleset", "run_kind", "session_mode", "condition", "condition_source", "pacing_mode",
            "skip_timers", "platform_class", "connection_mode", "owner_slot", "session_status", "main_analysis_eligible"]
LOOK_ENDS = ("look_finish", "look_skip", "look_interrupted")
CONFIRMED_BY_SERVER = {"session_start", "phase_enter", "phase_exit", "observations_released", "provisional_lock", "message_ready", "reconsider_done", "final_lock",
                       "round_result", "proposal_submit", "look_start", "look_finish", "look_report", "form_submit", "survey_item", "message_displayed", "session_complete"}


def load(file):
    raw = open(file, "rb").read()
    name = os.path.basename(file)
    check(not raw.startswith(b"\xef\xbb\xbf"), f"{name}: starts with a byte-order mark")
    table = list(csv.reader(io.StringIO(raw.decode("utf-8"), newline=""), strict=True))
    if not check(len(table) > 1, f"{name}: no rows"):
        return []
    header, body = table[0], table[1:]
    dictionary, events = dictionary_of(header, SCHEMAS.values())
    if not check(dictionary is not None, f"{name}: the header is not one of an online format. Single-device files have their own checker"):
        return []
    rows = []
    for i, cells in enumerate(body, 2):
        if check(len(cells) == len(header), f"{name} record {i}: {len(cells)} fields instead of {len(header)}"):
            rows.append(decode(dict(zip(header, cells))))
    check({r["event_type"] for r in rows} <= events, f"{name}: an event type is not in the dictionary")
    return rows


def join(files):
    """Sessions of all files. A repeated import changes nothing; a different one under the same ID is reported and left out."""
    sessions, repeated = {}, 0
    for file in files:
        own = defaultdict(list)
        for row in load(file):
            own[row["session_id"]].append(row)
        for sid, rows in own.items():
            if sid not in sessions:
                sessions[sid] = rows
            elif check(sessions[sid] == rows, f"{sid[:9]}: two files hold different records under this ID"):
                repeated += 1
    return sessions, repeated


def structure(sid, own):
    tag = sid[:9]
    check([num(r, "seq") for r in own] == list(range(1, len(own) + 1)), f"{tag}: the sequence has a gap, a repeat or a wrong order")
    times = [num(r, "elapsed_ms") for r in own]
    check(all(a <= b for a, b in zip(times, times[1:])), f"{tag}: the server's time runs backwards")
    for name in CONSTANT:
        check(len({r[name] for r in own}) == 1, f"{tag}: {name} changes inside the session")
    first = own[0]
    check(SCHEMAS.get(first["schema_version"]) == ("ONLINE_DATA_DICTIONARY.md" if "observation_protocol" in first else "ONLINE_DATA_DICTIONARY_V1.md"), f"{tag}: schema_version does not fit the header")
    check("observation_protocol" not in first or {r["observation_protocol"] for r in own} in ({SKIPS}, {ANSWERS}), f"{tag}: observation_protocol is unknown or changes inside the session")
    check( first["connection_mode"] == "online_room" and first["owner_slot"] == "1", f"{tag}: not marked as an online session")
    check(first["event_type"] == "session_start" and own[-1]["event_type"] == "session_complete", f"{tag}: first or last row is wrong")
    check(not {"handoff"} & {r["phase"] for r in own}, f"{tag}: a pass-the-device step in an online game")
    for r in own:
        seat = num(r, "player_slot")
        check((r["actor_role"] is None) == (seat is None) and (seat is None or r["actor_role"] == ("owner" if seat == 1 else "guest")), f"{tag} seq {r['seq']}: role and seat")
        check(r["time_basis"] in ("server", "device") and (r["time_basis"] == "device") == (r["client_seq"] is not None), f"{tag} seq {r['seq']}: time basis")
        check(r["event_type"] not in CONFIRMED_BY_SERVER or r["time_basis"] == "server", f"{tag} seq {r['seq']}: {r['event_type']} came from a device")
        for name in ("targets_before", "targets_after", "added_targets", "removed_targets", "paths_json", "public_state_json", "new_sites", "review_reasons"):
            if r[name] is not None:
                json.loads(r[name])
    for seat in SEATS:
        numbers = [num(r, "client_seq") for r in own if num(r, "player_slot") == seat and r["client_seq"] is not None]
        check(all(a < b for a, b in zip(numbers, numbers[1:])), f"{tag} p{seat}: device reports repeat or are out of order")


def one(own, kind, rnd, seat=None):
    found = [r for r in own if r["event_type"] == kind and num(r, "round") == rnd and (seat is None or num(r, "player_slot") == seat)]
    if len(found) != 1:
        raise ValueError(f"{len(found)} {kind} rows in round {rnd}" + (f" for seat {seat}" if seat else ""))
    return found[0]


def answers(tag, own, rnd, seat, ai, condition, version, extended):
    expected = list(SURVEY["proposal"]) + list(SURVEY["pre_outcome"]) + list(SURVEY["post_outcome"]) + ((FINAL + (EXTENDED if extended else [])) if rnd == 4 else [])
    items = [r for r in own if r["event_type"] == "survey_item" and num(r, "round") == rnd and num(r, "player_slot") == seat]
    check([r["question_id"] for r in items] == expected, f"{tag} r{rnd} p{seat}: the questions are not the approved schedule")
    for r in items:
        q, status = r["question_id"], r["response_status"]
        where, gated = f"{tag} r{rnd} p{seat} {q}", q in ("ai_usefulness", "ai_reliance") and not ai
        check(flag(r, "shown") == (not gated), f"{where}: shown flag against this player's own exposure")
        if gated:
            check(status == "not_shown" and r["response_code"] is None and r["skip_reason"] == ("neutral_condition" if condition == "no_ai" else "message_unavailable"), f"{where}: suppression")
        elif q in FINAL + EXTENDED:
            check(status == "answered" and r["response_text"] is not None and num(r, "text_length") == len(r["response_text"].encode("utf-16-le")) // 2, f"{where}: written answer")
        else:
            label, number = OPTIONS[q].get(r["response_code"], (None, None))
            check(label is not None and r["response_label"] == label and (None if r["response_value"] is None else int(r["response_value"])) == number, f"{where}: not an approved answer")
            check(status == SPECIAL.get(r["response_code"], "answered") and status != "declined", f"{where}: status")
    check(version == 4, f"{tag}: online rooms use cedar_short_v4")
    return len(items)


def rebuild(sid, own, balance):
    tag, valley, total, survey_rows = sid[:9], Valley(balance), 0, 0
    condition = own[0]["condition"]
    version, extended = VERSIONS.get(own[0]["survey_version"], (0, False))
    at = lambda row: num(row, "seq")
    shared = "observation_protocol" in own[0]
    for seat in SEATS:
        check(sum(r["event_type"] == "practice_complete" and num(r, "player_slot") == seat for r in own) == 1, f"{tag} p{seat}: tutorial")
    for rnd in ROUNDS:
        here, opening, finished = f"{tag} r{rnd}", valley.pool, []
        release, lock = one(own, "observations_released", rnd), one(own, "provisional_lock", rnd)
        ready, reconsider = one(own, "message_ready", rnd), one(own, "reconsider_done", rnd)
        final, result = one(own, "final_lock", rnd), one(own, "round_result", rnd)
        closed, answered = {}, {}
        check(at(release) < at(lock) < at(ready) < at(reconsider) < at(final) < at(result), f"{here}: the team's steps are out of order")
        for seat in SEATS:
            where = f"{here} p{seat}"
            ends = [r for r in own if r["event_type"] in LOOK_ENDS and num(r, "round") == rnd and num(r, "player_slot") == seat]
            if check(len(ends) == 1, f"{where}: {len(ends)} looks ended instead of one"):
                look = closed[seat] = ends[0]
                answered[seat] = [r for r in own if r["event_type"] == "look_report" and num(r, "round") == rnd and num(r, "player_slot") == seat]
                check(not shared or max([at(look)] + [at(r) for r in answered[seat]]) < at(release), f"{where}: an observation after the release")
                starts = [r for r in own if r["event_type"] == "look_start" and num(r, "round") == rnd and num(r, "player_slot") == seat]
                check(len(starts) == (0 if look["event_type"] == "look_skip" else 1), f"{where}: {len(starts)} looks started")
                if look["event_type"] == "look_finish":
                    finished.append(look["site_id"])
                    check(num(look, "duration_ms") >= 9400, f"{where}: a completed look of {look['duration_ms']} ms")
                    for view in (r for r in own if r["event_type"] == "look_view" and num(r, "round") == rnd and num(r, "player_slot") == seat):
                        check(num(view, "figures_rendered") in (None, 0 if look["site_id"] in valley.reached else valley.people[look["site_id"]]), f"{where}: figures drawn")
            sent = one(own, "proposal_submit", rnd, seat)
            targets = json.loads(sent["targets_after"])
            check(num(sent, "plan_cost") == valley.price(targets) and flag(sent, "empty_plan") == (not targets), f"{where}: price of the proposal")
            check(at(release) < at(sent) < at(lock) if shared else at(sent) < at(release), f"{where}: the proposal is on the wrong side of the release")
        # ----- one release for everyone
        if shared:
            reports(tag, rnd, closed, answered, valley)
            for state in (r for r in own if r["event_type"] == "public_state" and num(r, "round") == rnd and r["status"] in ("after_release", "after_result")):
                public_reports(f"{here} {state['status']}", json.loads(state["public_state_json"]), valley)
        before = {b: len({s for s in valley.seen if root_of(s) == b}) >= THRESHOLD[b] for b in ROOTS}
        valley.seen |= set(finished)
        confirmed = {b: sum(n for s, n in valley.people.items() if root_of(s) == b) for b in ROOTS
                     if not before[b] and len({s for s in valley.seen if root_of(s) == b}) >= THRESHOLD[b]}
        rows = [r for r in own if r["event_type"] == "branch_verified" and num(r, "round") == rnd]
        check({r["branch_id"]: num(r, "branch_estimate") for r in rows} == confirmed and len(rows) == len(confirmed), f"{here}: confirmed branches")
        check(num(release, "distinct_sightings") == len(valley.seen), f"{here}: distinct sightings")
        # ----- the owner's plans, exactly as the server accepted them
        draft = set()
        for r in (r for r in own if r["event_type"] in ("plan_edit", "provisional_lock", "reconsider_done", "final_lock") and r["actor"] == "team" and num(r, "round") == rnd):
            after = json.loads(r["targets_after"])
            if r["event_type"] == "plan_edit":
                check(set(json.loads(r["targets_before"])) == draft, f"{here} seq {r['seq']}: an edit starts from another draft")
                draft = set(after)
            else:
                check(set(after) == draft and num(r, "plan_cost") == valley.price(after), f"{here}: {r['event_type']} is not the accepted draft or its price")
            check(num(r, "player_slot") == 1, f"{here} seq {r['seq']}: a team action that is not the owner's")
        for r in (lock, final):
            check(num(r, "plan_cost") <= opening, f"{here}: {r['event_type']} costs more than the team had")
        # ----- provider result, assignment and exposure are three things
        valid = ready["message_status"] == "shown"
        check(flag(ready, "ai_shown") == valid and (condition != "no_ai" or ready["message_status"] == "neutral"), f"{here}: message status")
        check(ready["provider_result"] == ("accepted" if valid else "not_requested" if ready["message_status"] == "neutral" or ready["failure_code"] == "support_disabled" else "failed"), f"{here}: provider result")
        check(sum(r["event_type"] == "message_requested" and num(r, "round") == rnd for r in own) <= (0 if condition == "no_ai" else 1), f"{here}: more than one support request")
        for seat in SEATS:
            seen, closed = one(own, "message_displayed", rnd, seat), one(own, "message_closed", rnd, seat)
            check(at(ready) < at(seen) < at(closed) < at(reconsider) and flag(seen, "ai_shown") == valid, f"{here} p{seat}: message receipt")
            check(seen["locale"] != "en" or seen["message_text"] == ready["message_text"], f"{here} p{seat}: another English text than the canonical one")
            survey_rows += answers(tag, own, rnd, seat, flag(seen, "ai_shown"), condition, version, extended)
            forms = {r["form_id"].split("_", 2)[2]: r for r in own if r["event_type"] == "form_submit" and num(r, "round") == rnd and num(r, "player_slot") == seat}
            if check(set(forms) == {"proposal", "pre_outcome", "post_outcome"}, f"{here} p{seat}: forms"):
                check(at(final) < at(forms["pre_outcome"]) < at(result) < at(forms["post_outcome"]), f"{here} p{seat}: order of the forms")
        # ----- one resolution
        plan = json.loads(final["targets_after"])
        fresh, spent = valley.new_sites(plan), valley.price(plan)
        rescued, left = sum(valley.people[s] for s in fresh), opening - spent
        total += rescued
        check((num(result, "points_available"), num(result, "points_spent"), num(result, "balance_after")) == (opening, spent, left), f"{here}: spending")
        check(json.loads(result["new_sites"]) == fresh and (num(result, "rescued_round"), num(result, "rescued_total")) == (rescued, total), f"{here}: sites or rescues")
        if rnd < 4:
            carried = min(valley.carry, left)
            check((num(result, "points_carried"), num(result, "points_expired"), num(result, "next_grant")) == (carried, left - carried, valley.grants[rnd]), f"{here}: carry, expiry or grant")
            valley.pool = carried + valley.grants[rnd]
        else:
            check(num(result, "unused_at_end") == left, f"{here}: points left at the end")
        valley.reached |= set(fresh)
        for state in (r for r in own if r["event_type"] == "public_state" and num(r, "round") == rnd):
            for branch in json.loads(state["public_state_json"])["branches"]:
                check(branch["verified"] or branch["total"] is None and branch["remaining"] is None, f"{here}: a branch has a number before it was confirmed")
        for r in (r for r in own if r["event_type"] == "phase_exit" and num(r, "round") == rnd):
            check(0 <= (num(r, "disconnect_ms") or 0) <= num(r, "duration_ms"), f"{here}: time stood still in {r['phase']}")
    end = own[-1]
    eligible = own[0]["run_kind"] == "study" and own[0]["skip_timers"] == "false"
    check(num(end, "completed_rounds") == 4 and num(end, "tutorials_completed") == 3 and flag(end, "main_analysis_eligible") == eligible, f"{tag}: ending or eligibility")
    whole = [r for r in own if r["event_type"] == "telemetry_summary"]
    check(sorted(num(r, "player_slot") for r in whole) == [1, 2, 3], f"{tag}: telemetry summaries")
    reasons = json.loads(end["review_reasons"] or "[]")
    check(flag(end, "review_flag") == bool(reasons), f"{tag}: review flag")
    check(all(flag(r, "telemetry_complete") for r in whole) or "telemetry_incomplete" in reasons, f"{tag}: missing device reports are not flagged")
    return total, survey_rows, reasons


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("files", nargs="+")
    ap.add_argument("--summary", action="store_true", help="one line for each session, without answers")
    args = ap.parse_args()
    sessions, repeated = join(args.files)
    balances = {ruleset: json.load(open(file, encoding="utf-8")) for ruleset, file in BALANCE.items()}
    for sid, own in sessions.items():
        status, story = own[0]["session_status"], ""
        structure(sid, own)
        if status != "completed":
            check(len(own) == 2 and all(r[c] is None for r in own for c in ("response_text", "response_code", "targets_after", "message_text", "public_state_json", "review_reasons")),
                  f"{sid[:9]}: a {status} session keeps more than its status")
        else:
            try:
                total, survey_rows, reasons = rebuild(sid, own, balances[own[0]["ruleset"]])
                story = f", {total} of 21 rescued, {survey_rows} survey rows" + (", review: " + ", ".join(reasons) if reasons else "")
            except (KeyError, IndexError, TypeError, ValueError) as gap:
                check(False, f"{sid[:9]}: could not be rebuilt ({gap if isinstance(gap, ValueError) else type(gap).__name__})")
        if args.summary:
            print(f"{sid[:9]}  {own[0]['run_kind']}, {own[0]['condition']}, {status}{story}")
    print(f"{len(sessions)} sessions: " + ", ".join(f"{n} {s}" for s, n in Counter(o[0]["session_status"] for o in sessions.values()).items()) + (f"; {repeated} already present in an earlier file" if repeated else ""))
    print(f"{len(problems)} problems")
    for p in problems[:60]:
        print("  PROBLEM " + p)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
