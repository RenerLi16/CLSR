"""What both AI roles would be offered at chosen moments of the final-round candidate. OFFLINE EVALUATION ONLY.

    python3 -B Tools/SupportEvaluation/route_diagnostic.py openings [--draft D1] [--planner planner-1] [--out openings.csv]
    python3 -B Tools/SupportEvaluation/route_diagnostic.py states [--locale zh-Hans]

openings: all 56 sets of three different legal first looks, with right counts, against one first-round draft.
states: the worked example, its alternatives and the counterexamples, with every message of both roles.
Positions come from ordinary looks and dispatches (backend/tests/cedar_game.py). This file knows where people are; the support
is asked with public requests only. It describes the rules of the support on an invented team, not a model and not people."""

import argparse
import collections
import csv
import itertools
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(ROOT / "backend" / "tests"), str(ROOT), str(Path(__file__).resolve().parent)]

from absent import why_absent  # noqa: E402
from cedar_game import DIRECT, DISSENT, FINAL_ROUND, Game  # noqa: E402

from backend.stage5 import insights, versions  # noqa: E402
from backend.stage5.contract import public_board  # noqa: E402

PRESET = ROOT / "Tools" / "MapBalance" / "CedarFour" / "V5Dev" / "preset.json"


def placements():
    return dict(zip((site["id"] for site in public_board(FINAL_ROUND)["sites"]), json.loads(PRESET.read_text(encoding="utf-8"))["survivors"]))


PEOPLE = placements()


def game(*rounds):
    """A game whose looks report what is there. rounds: (looks, final plan), the last one without a plan. A look can be a
    (site, count) pair with another count; None as a count is a skipped report."""
    played = Game(FINAL_ROUND, PEOPLE)
    for looks, final in rounds:
        played.look(*(look if type(look) is tuple else (look, PEOPLE[look]) for look in looks))
        if final is not None:
            played.send(final)
    return played


def third(looks=("A3", "A4", "D1")):
    """Round 3 of the worked example: C1 and A1 are reached, and 4 EP are available."""
    return game((("A1", "A2", "C1"), ["C1"]), (("C2", "C3", "C4"), ["A1"]), (looks, None))


# name: (game, draft)
STATES = {
    "both leaves": (third, ["A3", "A4"]),
    "a leaf and Drift Pass": (third, ["A3", "D1"]),
    "one leaf, which keeps C5": (third, ["A3"]),
    "the other leaf": (third, ["A4"]),
    "nobody, one point expires": (third, []),
    "both leaves, C4 reported empty, not true": (lambda: game((("A1", "A2", "C1"), ["C1"]), (("C2", "C3", ("C4", 0)), ["A1"]), (("A3", "A4", "D1"), None)), ["A3", "A4"]),
    "both leaves, no counts for Creek Road": (lambda: game((("A1", "A2", "C1"), ["C1"]), ((("C2", None), ("C3", None), ("C4", None)), ["A1"]), (("A3", "A4", "D1"), None)), ["A3", "A4"]),
    "both leaves, A4 disputed": (lambda: third(("A3", ("A4", 0), ("A4", 4))), ["A3", "A4"]),
    "both leaves, Creek Road reported empty and unconfirmed": (lambda: game((("A1", "A2", "C1"), ["C1"]), ((("C2", 0), ("C2", 0), "D1"), ["A1"]), (("A3", "A4", ("C4", 0)), None)), ["A3", "A4"]),
    "C2 as a draft: the first part of the route is paid": (lambda: game((("C1", "C2", "D1"), ["C1"]), (("C3", "C4", "A1"), []), (("A2", "B1", "D2"), None)), ["C2"]),
    "after C2 is paid, last round": (lambda: game((("C1", "C2", "D1"), ["C1"]), (("C3", "C4", "A1"), []), (("A2", "B1", "D2"), ["C2"]), (("C5",), None)), ["C5"]),
    "C2 is worth its 5 EP against saving": (lambda: game((("C1", "C2", "D1"), ["C1"]), (("C3", "C4", "A1"), []), (("A2", "B1", "D2"), None)), ["D1"]),
    "waiting would let points expire": (lambda: game((("A1", "A2", "C1"), []), (("B1", "B2", "D1"), None)), []),
    "last round, both leaves": (lambda: game((("A1", "A2", "C1"), ["C1"]), (("C2", "C3", "C4"), ["A1"]), (("A3", "A4", "D1"), ["A2"]), (("B1", "B2", "D2"), None)), ["A3", "A4"]),
    "first round, D1": (lambda: game((("A1", "C1", "D1"), None)), ["D1"]),
    "first round, C1": (lambda: game((("A1", "C1", "D1"), None)), ["C1"]),
}


def frozen(analysis_of, planner):
    """The same request under another planner, to compare the logic on one state. Nothing that runs uses this."""
    profile = versions.REPORT_PROFILES[FINAL_ROUND]
    catalog = "cedar-catalog-3" if planner == "planner-1" else profile.catalog
    versions.REPORT_PROFILES[FINAL_ROUND] = profile._replace(planner=planner, catalog=catalog)
    try:
        return analysis_of()
    finally:
        versions.REPORT_PROFILES[FINAL_ROUND] = profile


def openings(args):
    rows, first = [], Game(FINAL_ROUND, PEOPLE)
    for looks in itertools.combinations(first.state.in_range(), 3):
        a = frozen(lambda: game((looks, None)).analysis(args.draft), args.planner)
        shown = next(iter(a.insights.values()))
        plans = lambda targets: " ".join(targets) or "wait"
        rows.append({"looks": " ".join(looks), "draft": plans(args.draft), "best_ranked": plans(a.planner.best.targets), "first_offered": plans(shown.option.targets),
                     "first_comparison": shown.id, "tier": shown.tier, "all_offered": "; ".join(f"{i.id}={plans(i.option.targets)}" for i in a.insights.values()),
                     "lead_of_the_best": a.planner.best.score - a.draft.score, "why_absent": why_absent(a)})
    for column in ("best_ranked", "first_offered", "first_comparison", "why_absent"):
        print(column.ljust(17), dict(collections.Counter(row[column] or "offered" for row in rows).most_common()))
    print("best ranked plan offered in", sum(not row["why_absent"] for row in rows), "of", len(rows))
    if args.out:
        with args.out.open("w", newline="", encoding="utf-8") as file:
            table = csv.DictWriter(file, rows[0].keys())
            table.writeheader()
            table.writerows(rows)


def states(args):
    for name, (build, draft) in STATES.items():
        played = build()
        a = played.analysis(draft)
        best = a.planner.best
        print(f"\n## {name}\nRound {played.round}, {played.balance} EP. Draft: {' '.join(draft) or 'nobody'} for {a.draft.cost} EP."
              f" Best ranked: {' '.join(best.targets) or 'nobody'}. {('Not offered: ' + why_absent(a)) if why_absent(a) else 'Offered.'}")
        for condition in (DIRECT, DISSENT):
            b = played.analysis(draft, condition, locale=args.locale)
            for insight in b.insights:
                print(f"- {condition.split('_')[0]} · {insight}: {insights.resolve({'insight_id': insight}, b)['display_message']}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("what", choices=("openings", "states"))
    parser.add_argument("--draft", nargs="*", default=["D1"])
    parser.add_argument("--planner", choices=("planner-1", "planner-2"), default="planner-2")
    parser.add_argument("--locale", choices=versions.LOCALES, default="en")
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    {"openings": openings, "states": states}[args.what](args)


if __name__ == "__main__":
    main()
