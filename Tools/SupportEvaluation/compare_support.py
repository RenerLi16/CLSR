"""Compares the earlier support (rescue-support-v3) with the one for shared reports (v4) on the same provisional states.

OFFLINE EVALUATION ONLY. This is the one place that knows where people are, and it never gives that to a service: both
answer from their ordinary public requests, with the fixed offline stand-in and with every other choice a model could
make. No server, network, key or model is used. Run from the project root:

    python3 -B Tools/SupportEvaluation/compare_support.py --games 200 --seed 4100000 --board study --out results.csv

Simulated teams cannot show how people respond to a message, and nothing here is about which condition does better.
What it measures is the ceiling: the most people that could still be rescued after a plan, with everything known.
A recommendation is helpful when its ceiling is higher than the draft's, harmful when it is lower. That is kept apart from
the rescues of the round itself. No public evidence can always find the better plan, so some harmful cases are expected."""

import argparse
import collections
import csv
import json
import random
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(ROOT / "backend" / "tests"), str(ROOT), str(Path(__file__).resolve().parent)]

from absent import why_absent  # noqa: E402
from cedar_game import CANDIDATE, DIRECT, DISSENT, FINAL_ROUND, STUDY, Game, as_v3  # noqa: E402

from backend.stage5 import choices, insights  # noqa: E402
from backend.stage5.contract import SupportRequest, public_board  # noqa: E402
from backend.stage5.planner import PERSON, Outlook, Planner, counts  # noqa: E402
from backend.stage5.versions import CARRY_LIMIT, GRANTS, ROUNDS  # noqa: E402

FOLDERS = {STUDY: "V3", CANDIDATE: "V4Dev", FINAL_ROUND: "V5Dev"}
DRAFTS = ("spend now", "keep one", "random", "best public estimate", "no one")
FIELDS = ("board", "seed", "round", "draft_policy", "support", "choice", "draft", "draft_cost", "draft_ceiling", "best_ceiling", "plan", "plan_cost",
          "plan_ceiling", "change", "rescued_now_draft", "rescued_now_plan", "raises_a_concern", "best_ranked", "best_absent_because")
# The earlier questions that point at something about the draft that could cost it something.
OLD_CONCERNS = {"rescue_vs_observation", "empty_plan_assumption"}


def placements(board):
    preset = json.loads((ROOT / "Tools/MapBalance/CedarFour" / FOLDERS[board] / "preset.json").read_text(encoding="utf-8"))
    return dict(zip((site["id"] for site in public_board(board)["sites"]), preset["survivors"]))


class Ceiling:
    """The most people still to be rescued from a state, with the placements known."""

    def __init__(self, land, people):
        self.land, self.outlook = land, Outlook(land, {site: people[site] * PERSON for site in land.order})

    def after(self, game, targets):
        """The final total within reach once `targets` are sent, and the rescues of this round."""
        mask = self.land.mask(game.state.reached) | self.land.mask(game.state.new_sites(targets))
        left = game.balance - game.state.quote(targets)
        later = 0 if game.round == ROUNDS else self.outlook.best(game.round + 1, mask, GRANTS[game.round] + min(CARRY_LIMIT, left))
        total = self.outlook.gain(mask)
        return (total + later) // PERSON, (total - self.outlook.gain(self.land.mask(game.state.reached))) // PERSON

    def best(self, game):
        return (self.outlook.gain(self.land.mask(game.state.reached)) + self.outlook.best(game.round, self.land.mask(game.state.reached), game.balance)) // PERSON


def observe(game, people, draw, skip, error, together):
    """Three looks in range, spread out when the team coordinates, with counts that may be missing or one too high or low."""
    looks, taken = [], set()
    for _ in range(3):
        fresh = [site for site in game.state.in_range() if site not in taken and (not together or site not in game.state.seen)]
        if not fresh:
            continue
        site = draw.choice(fresh)
        if together:
            taken.add(site)
        value = people[site]
        if draw.random() < error:
            value = min(4, max(0, value + draw.choice((-1, 1))))
        looks.append((site, None if draw.random() < skip else value))
    game.look(*looks)


def draft_of(policy, planner, draw):
    options = [option for option in planner.options if len(option.targets) <= 8]
    if policy == "no one":
        return next(option for option in options if not option.sites)
    if policy == "random":
        return draw.choice(options)
    if policy == "best public estimate":
        return options[0]
    most = max(option.cost for option in options)
    wanted = most if policy == "spend now" or most == 0 else most - 1
    level = [option for option in options if option.cost == wanted] or [option for option in options if option.cost == most]
    return max(level, key=lambda option: (option.now, draw.random()))


def old_answers(raw):
    """Every selection the earlier service accepts, its stand-in's own first: (choice, targets or None)."""
    analysis = choices.Analysis(SupportRequest(raw))
    if raw["condition"] == DISSENT:
        first = choices.simulate(analysis)["question_id"]
        yield from sorted(((name, None) for name in choices.eligible_questions(analysis)), key=lambda item: item[0] != first)
        return
    eligible = choices.eligible_plans(analysis)
    if eligible:
        first = choices.simulate(analysis)["plan_id"]
        for name in sorted(eligible, key=lambda name: name != first):
            yield name, list(analysis.plans[name].targets)


def new_answers(raw):
    analysis = insights.ReportsAnalysis(SupportRequest(raw))
    for name, insight in analysis.insights.items():
        yield name, None if raw["condition"] == DISSENT else list(insight.option.targets), insight.tier <= 2


def positions(board, first, games, args):
    people = placements(board)
    for seed in range(first, first + games):
        draw, game, truth = random.Random(seed), Game(board, people), None
        policy = DRAFTS[seed % len(DRAFTS)]
        for number in range(ROUNDS):
            observe(game, people, draw, args.skip, args.error, not args.separate)
            planner = Planner(game.state, game.round, game.balance)
            truth = truth or Ceiling(planner.land, people)
            draft = draft_of(policy, planner, draw)
            yield seed, policy, game, truth, list(draft.targets)
            game.send(list(draft.targets))  # the draft is played, so every position comes from a team without support


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--games", type=int, default=200)
    parser.add_argument("--seed", type=int, default=4100000)
    parser.add_argument("--board", choices=("study", "candidate", "final-round"), default="study")
    parser.add_argument("--skip", type=float, default=.15, help="share of skipped counts")
    parser.add_argument("--error", type=float, default=.05, help="share of counts that are one off")
    parser.add_argument("--separate", action="store_true", help="players choose without agreeing first")
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    board = {"study": STUDY, "candidate": CANDIDATE, "final-round": FINAL_ROUND}[args.board]

    found = collections.Counter()
    with args.out.open("w", newline="", encoding="utf-8") as file:
        table = csv.DictWriter(file, FIELDS)
        table.writeheader()
        for seed, policy, game, truth, draft in positions(board, args.seed, args.games, args):
            (ceiling, now), best = truth.after(game, draft), truth.best(game)
            analysis = game.analysis(draft)  # the offer is the same for both roles, and so is this diagnostic
            ranked, absent = " ".join(analysis.planner.best.targets), why_absent(analysis)
            found["v4", "planner", "any", "best ranked plan " + ("not offered: " + absent if absent else "offered")] += 1
            for condition in (DIRECT, DISSENT):
                raw = game.request(draft, condition)
                answers = [("v4", *answer) for answer in new_answers(raw)]
                if board == STUDY:  # the earlier service never knew the prices of a development board
                    answers += [("v3", name, plan, name in OLD_CONCERNS) for name, plan in old_answers(as_v3(raw))]
                firsts = set()
                for support, choice, plan, concern in answers:
                    row = dict(board=board, seed=seed, round=game.round, draft_policy=policy, support=support, choice=choice, draft=" ".join(draft),
                               draft_cost=game.state.quote(draft), draft_ceiling=ceiling, best_ceiling=best, rescued_now_draft=now, raises_a_concern=int(concern),
                               **(dict(best_ranked=ranked, best_absent_because=absent) if support == "v4" else {}))
                    shown = support not in firsts  # the stand-in's own answer; the others are what a model might pick
                    firsts.add(support)
                    key = support, "stand-in" if shown else "other choices"
                    if plan is None:
                        found[(*key, "dissent", ("draft gives something up" if ceiling < best else "draft keeps the best result") + (", concern raised" if concern else ", no concern"))] += 1
                        if shown:
                            table.writerow(row)
                        continue
                    after, rescued = truth.after(game, plan)
                    cost, change = game.state.quote(plan), after - ceiling
                    kind = "same ceiling" if change == 0 else "helpful" if change > 0 else "harmful"
                    found[(*key, "direct", kind)] += 1
                    if change < 0:
                        found[(*key, "direct", "  harmful by saving more" if cost < row["draft_cost"] else "  harmful by spending more" if cost > row["draft_cost"] else "  harmful at the same price")] += 1
                    if ceiling < best:
                        found[(*key, "direct", "draft gives something up: " + ("found the best again" if after == best else "partly" if change > 0 else "missed"))] += 1
                    elif change < 0:
                        found[(*key, "direct", "argued against a draft that kept the best result")] += 1
                    table.writerow({**row, "plan": " ".join(plan), "plan_cost": cost, "plan_ceiling": after, "change": change, "rescued_now_plan": rescued})
    print(f"{board}, seeds {args.seed}-{args.seed + args.games - 1}, skipped counts {args.skip}, count errors {args.error}, "
          f"{'separate' if args.separate else 'coordinated'} looks. Drafts by turns: {', '.join(DRAFTS)}.")
    for key, number in sorted(found.items()):
        print("  ".join(key).ljust(100), number)


if __name__ == "__main__":
    main()
