"""Offline checks of the frozen support for games with optional counts (rescue-support-v4; test_answers.py has v5): the contract, the planner, both roles
and the hosted and room routes. Positions are legal games from Camp (cedar_game.py). No server, network, key or model."""

import copy
import io
import json
import re
import tempfile
import unittest
from itertools import combinations, product
from pathlib import Path

from cedar_game import CANDIDATE, DIRECT, DISSENT, FINAL_ROUND, INVENTED, RELEASE, STUDY, Game, as_v3
from hosted_support import CANDIDATE as CANDIDATE_FILE
from hosted_support import FINAL_ROUND as FINAL_ROUND_FILE
from hosted_support import RELEASE as RELEASE_FILE
from hosted_support import FINAL_ROUND_PLAYS, ORIGIN, PLAYS, REPORTS, FakeOpenAI, as_game, call, hosted, new_game, pick, report_requests, result

from backend.stage5 import insights, planner, web
from backend.stage5.contract import SupportRequest, public_board
from backend.stage5.deploy import make_context
from backend.stage5.deploy.make_context import private_traces
from backend.stage5.insights import ReportsAnalysis, model_input, resolve, simulate
from backend.stage5.providers import SimulationProvider
from backend.stage5.rooms import REPORTS_ENVELOPE
from backend.stage5.server import SupportService
from backend.stage5.versions import CARRY_LIMIT, GRANTS, HOSTED_REPORT_BOARDS, LOCALES, REPORT_PROFILES, ROUNDS
from backend.support import InvalidSupport

BOARDS = (STUDY, CANDIDATE)
ROOT = Path(__file__).resolve().parents[2]
SITE = r"\b[A-D][1-5]\b"
MAPS = ROOT / "Tools/MapBalance/CedarFour"


def every_request():
    for file in (REPORTS, CANDIDATE_FILE, FINAL_ROUND_FILE, RELEASE_FILE):
        yield from json.loads(file.read_text(encoding="utf-8"))


def third_round(board=STUDY, people=INVENTED, counts=(0, 4, 2)):
    """The brief's acceptance state: D2, then B1, then looks at B3, B4 and C1. Earlier looks have skipped reports."""
    game = Game(board, people)
    game.look(("D1", None), ("D2", None), ("B1", None)).send(["D2"])
    game.look(("A1", None), ("A2", None), ("B2", None)).send(["B1"])
    return game.look(*zip(("B3", "B4", "C1"), counts))


def messages(analysis):
    """Every message a model could make this service show for one decision."""
    return {name: resolve({"insight_id": name}, analysis) for name in analysis.insights}


def brute_quote(game, targets):
    """A price worked out again from the printed board: the paths, each unreached site once."""
    parent, cost = {s["id"]: s["parent"] for s in game.raw_board["sites"]}, {s["id"]: s["cost"] for s in game.raw_board["sites"]}
    paid = set()
    for site in targets:
        while site != "Camp":
            paid.add(site)
            site = parent[site]
    return sum(cost[site] for site in paid - game.state.reached)


class Contract(unittest.TestCase):
    def test_the_games_own_requests_are_accepted_and_rebuilt(self):
        for raw in every_request():
            request = SupportRequest(raw)
            self.assertEqual((raw["round"], raw["input"]["current"]["provisional"]["targets"]), (request.round, request.targets))

    def test_the_test_games_equal_the_games_own_serializer(self):
        """The builder of these tests against the C# rules and serializer, with the placements of the real map."""
        for board, file, folder in ((STUDY, REPORTS, "V3"), (CANDIDATE, CANDIDATE_FILE, "V4Dev")):
            preset = json.loads((ROOT / "Tools/MapBalance/CedarFour" / folder / "preset.json").read_text(encoding="utf-8"))
            people = dict(zip((site["id"] for site in public_board(board)["sites"]), preset["survivors"]))
            wanted = report_requests("third_round", DISSENT, file)
            game = third_round(board, people)
            for name in ("history", "board"):
                self.assertEqual(wanted[2]["input"][name], game.request(["B3", "B4", "C1"])["input"][name])
            mine, theirs = game.request(["B3", "B4", "C1"])["input"]["current"], wanted[2]["input"]["current"]
            self.assertEqual({**theirs, "proposals": None}, {**mine, "proposals": None})

    def test_changed_facts_are_refused(self):
        good = third_round().request(["B3", "B4", "C1"], DISSENT)
        SupportRequest(good)

        def refused(change, note):
            raw = copy.deepcopy(good)
            change(raw["input"], raw)
            with self.assertRaises(InvalidSupport, msg=note):
                SupportRequest(raw)

        now = lambda i: i["current"]
        refused(lambda i, r: now(i)["released"]["sites"][0].update(values=[5]), "no such count")
        refused(lambda i, r: now(i)["released"]["sites"][0].update(values=None), "a list, also when it is empty")
        refused(lambda i, r: now(i)["released"]["sites"][0].update(values=[0, 0, 0]), "more counts than looks")
        refused(lambda i, r: now(i)["released"]["sites"][0].update(values=[1]), "the state still says 0")
        refused(lambda i, r: now(i)["released"]["sites"][0].update(player=1), "never who it was")
        refused(lambda i, r: now(i)["released"]["sites"].reverse(), "map order")
        refused(lambda i, r: now(i)["released"]["sites"][2].update(id="C3"), "out of range")
        refused(lambda i, r: now(i)["released"]["progress"][0].update(observed=5), "progress that the looks do not explain")
        refused(lambda i, r: now(i)["released"]["confirmed"].append({"root": "C1", "total": 2}), "a confirmation that is not due")
        refused(lambda i, r: now(i)["state"]["reports"].pop(), "a report left out")
        refused(lambda i, r: now(i)["state"]["branches"][0].update(total=0), "unknown is null")
        refused(lambda i, r: i["history"][0]["released"]["sites"][0].update(values=[4]), "a rewritten past")
        refused(lambda i, r: i["board"]["sites"][1].update(cost=3), "another board's price under this name")
        refused(lambda i, r: i["board"].update(ruleset=CANDIDATE), "or this board under another name")
        refused(lambda i, r: i["board"].update(population=22), "population")
        refused(lambda i, r: now(i)["provisional"].update(cost=3), "price")
        refused(lambda i, r: now(i)["proposals"][0].update(branch=None), "a field of the earlier contract")
        refused(lambda i, r: r.update(version="rescue-support-v3"), "the earlier contract does not know reports")
        refused(lambda i, r: r.update(shown=["a", "b", "c"]), "at most one comparison per finished round")
        refused(lambda i, r: r.update(last_shown=None), "extra field")

    def test_each_route_takes_its_own_contract(self):
        service, new = SupportService(SimulationProvider()), third_round().request(["C1"])
        self.assertEqual(200, service.answer_reports(new)[0])
        self.assertEqual(200, service.answer({**as_v3(new), "game": "a" * 32})[0])
        for ask, raw in ((service.answer, new), (service.answer_reports, as_v3(new))):
            with self.assertRaises(InvalidSupport):
                ask(raw)


class Arithmetic(unittest.TestCase):
    def test_the_worked_rows(self):
        """cost, next pool, the extra price of A4 next round, and whether that is within reach. The same on both boards."""
        rows = {("B3", "B4", "C1"): (4, 6, 7, False), ("B4", "C1"): (3, 7, 7, True), ("A1", "C1"): (4, 6, 4, True)}
        for board in BOARDS:
            game = third_round(board)
            plans = game.analysis([]).planner
            for targets, (cost, pool, extra, within) in rows.items():
                option = plans.option(list(targets))
                self.assertEqual((cost, pool, extra), (option.cost, option.pool, plans.extra_cost(option, ["A4"])))
                self.assertEqual(within, extra <= option.pool)
                self.assertEqual(extra, brute_quote(game, [*targets, "A4"]) - brute_quote(game, targets))

    def test_a_draft_that_costs_a_route(self):
        for board, far in ((STUDY, "A4"), (CANDIDATE, None)):  # on the candidate A3 and A4 are equally far; either is right
            found = messages(third_round(board).analysis(["B3", "B4", "C1"]))
            self.assertIn("route_vs_empty", found)
            values = {value["name"]: value["sites"] or value["number"] for value in found["route_vs_empty"]["values"]}
            self.assertEqual((["B3"], 1), (values["skip"], values["saved"]))
            self.assertEqual("A", values["goal"][0][0])
            self.assertIn(values["goal"], ([[far]] if far else [["A3"], ["A4"]]))
            self.assertEqual((["B4", "C1"], 3), (found["route_vs_empty"]["targets"], found["route_vs_empty"]["cost"]))
            question = messages(third_round(board).analysis(["B3", "B4", "C1"], DISSENT))["route_vs_empty"]["message"]
            self.assertIn("6 EP next round", question)
            self.assertIn(f"{values['goal'][0]} would cost 7 EP", question)

    def test_no_such_warning_when_the_route_stays(self):
        for board, draft in product(BOARDS, (["A1", "C1"], ["B4", "C1"])):
            for condition in (DIRECT, DISSENT):
                for name, reply in messages(third_round(board).analysis(draft, condition)).items():
                    self.assertFalse(name.startswith("route_vs") and re.search("A[34]", reply["message"]), (draft, reply["message"]))

    def test_every_plan_against_a_second_calculation(self):
        for board in BOARDS:
            game = third_round(board)
            options = game.analysis([]).planner.options
            self.assertEqual(len(options), len({option.sites for option in options}))
            for option in options:
                cost, left = brute_quote(game, option.sites), game.balance - brute_quote(game, option.sites)
                self.assertEqual((cost, left, min(CARRY_LIMIT, left), max(0, left - CARRY_LIMIT), GRANTS[3] + min(CARRY_LIMIT, left)),
                                 (option.cost, option.left, option.carried, option.expired, option.pool))
                self.assertEqual(cost, brute_quote(game, option.targets))

    def test_every_displayed_number_is_true(self):
        """Each number and claim of every offered message again, from the printed board alone."""
        for game, draft in self.positions():
            pool = lambda cost: GRANTS[game.round] + min(CARRY_LIMIT, game.balance - cost) if game.round < ROUNDS else None
            for condition in (DIRECT, DISSENT):
                analysis = game.analysis(draft, condition)
                for name, reply in messages(analysis).items():
                    values = {value["name"]: value["sites"] or value["number"] for value in reply["values"]}
                    plan, mine = (reply["targets"] if condition == DIRECT else draft), brute_quote(game, draft)
                    cost = brute_quote(game, plan)
                    self.assertLessEqual(cost, game.balance)
                    expected = {"cost": cost, "balance": game.balance, "left": game.balance - cost, "pool": pool(cost), "saved": mine - cost,
                                "carried": min(CARRY_LIMIT, game.balance - cost), "expired": max(0, game.balance - cost - CARRY_LIMIT)}
                    if "goal" in values:
                        expected["goal_cost"] = brute_quote(game, [*plan, *values["goal"]]) - cost
                        within = expected["goal_cost"] <= pool(cost)
                        self.assertEqual(condition == DIRECT, within, (name, reply["message"]))
                    for slot in expected.keys() & values.keys():
                        self.assertEqual(expected[slot], values[slot], (name, slot, reply["message"]))
                    if "added" in values:
                        self.assertEqual(brute_quote(game, [*draft, *values["added"]]) - mine, values["extra"])
                    if "branch" in values and "people" in values:
                        self.assertIn(values["branch"][0], game.state.confirmed)
                        self.assertEqual(game.state.remaining(values["branch"][0]), values["people"])

    @staticmethod
    def positions():
        for board in BOARDS:
            game = Game(board)
            for looks, drafts, final in (
                    ([("B1", 0), ("C1", 3), ("C1", 1)], ([], ["B1"], ["C2"], ["D2"], ["C1", "D1"]), ["C1"]),
                    ([("D1", 2), ("D2", None), ("C2", 0)], ([], ["D2"], ["C3"], ["B1"], ["C2", "D1"]), ["D2"]),
                    ([("D3", 1), ("C3", 2), ("C3", 0)], ([], ["D3"], ["C3"], ["A1"], ["B4"], ["B1", "C2"]), ["B2"]),
                    ([("B3", 2), ("B4", 0), ("A1", 0)], ([], ["B3"], ["B4"], ["A2"], ["B3", "D3"], ["C5"]), None)):
                game.look(*looks)
                for draft in drafts:
                    if game.state.quote(draft) <= game.balance:
                        yield game, draft
                if final is not None:
                    game.send(final)


class Evidence(unittest.TestCase):
    def test_a_zero_is_not_a_skipped_count(self):
        zero, skipped = (third_round(counts=(count, 4, 2)).analysis(["B3", "B4", "C1"]) for count in (0, None))
        self.assertEqual(((0,), ()), (planner.counts(zero.state, "B3"), planner.counts(skipped.state, "B3")))
        self.assertIn("route_vs_empty", zero.insights)
        self.assertNotIn("route_vs_empty", skipped.insights)
        for reply in messages(skipped).values():
            self.assertNotIn("reported empty", reply["message"])

    def test_different_counts_are_all_kept(self):
        game = Game().look(("B2", 0), ("B2", 2), ("B2", 4))
        self.assertEqual((0, 2, 4), planner.counts(game.state, "B2"))
        game.send([]).look(("B2", 1), ("B1", None))
        self.assertEqual((0, 1, 2, 4), planner.counts(game.state, "B2"))
        self.assertEqual(2, game.state.observed["B1"])
        draft = game.analysis(["B2"])
        self.assertTrue({"reports_conflict", "conflict_avoided"} & set(draft.insights) or draft.insights)
        for name in ("reports_conflict", "conflict_avoided"):
            if name in draft.insights:
                self.assertIn("from 0 to 4", resolve({"insight_id": name}, draft)["message"])

    def test_a_visit_replaces_the_counts(self):
        game = Game().look(("C1", 4), ("C2", 3), ("B1", 0)).send(["C1"]).look(("C2", 0))
        self.assertEqual(((), (0, 3)), (planner.counts(game.state, "C1"), planner.counts(game.state, "C2")))
        for reply in messages(game.analysis(["C2"], DISSENT)).values():
            self.assertNotRegex(reply["message"], r"\bC1\b")

    def test_the_confirmed_total_outranks_the_counts(self):
        """Six people are certain on Drift Pass, whatever was entered; and a skipped count still confirms."""
        for counts in ((0, 0), (4, 4), (None, None)):
            state = Game().look(("D1", counts[0]), ("D2", counts[1])).state
            self.assertIn("D1", state.confirmed)
            weight = planner.weights(state, planner.READINGS["middle"])
            self.assertAlmostEqual(6 * planner.PERSON, sum(weight[site] for site in ("D1", "D2", "D3")), delta=6)

    def test_only_a_confirmed_total_rules_ground_out(self):
        people = {**INVENTED, "D1": 4, "D2": 2, "D3": 0}
        game = Game(people=people).look(("D1", 0), ("D2", 0)).send(["D2"]).look(("D3", 4))
        self.assertTrue(planner.exhausted(game.state, "D1"))
        analysis = game.analysis(["D3"])
        self.assertEqual(["exhausted_branch"], list(analysis.insights)[:1])
        self.assertNotIn("D3", resolve(simulate(analysis), analysis)["targets"])
        reported = Game().look(("C1", 0), ("C2", 0))  # reported empty, never certain
        self.assertFalse(planner.exhausted(reported.state, "C1"))
        self.assertTrue(all(weight > 0 for site, weight in planner.weights(reported.state, planner.READINGS["middle"]).items() if site[0] == "C"))

    def test_nothing_on_disk_that_the_service_reads_holds_placements(self):
        """The files of the hosted image, and the support modules that the local service adds. Not unity_bridge.py: that
        is an Editor launcher which never enters the image, reads no request and names the project's folder on purpose."""
        self.assertEqual([], list(make_context.problems()))  # the list, the Dockerfile and what the modules import agree
        files = make_context.RUNTIME
        self.assertFalse([name for name in files if re.search(r"unity_bridge|preview|_dev\.|Assets|MapBalance|tests/|examples|\.asset|question_drafts", name)])
        resources = [path.relative_to(ROOT).as_posix() for path in (ROOT / "backend/stage5/resources").iterdir()]
        for name in {*files, *resources}:
            text = (ROOT / name).read_text(encoding="utf-8")
            self.assertEqual([], private_traces(text), name)
            if name.startswith("backend/stage5/") and name.endswith(".py"):
                self.assertNotRegex(text, r"Assets|MapBalance|preset|survivors", name)

    def test_private_board_data_would_be_noticed(self):
        """The scan itself: each form in which a map with its hidden values could slip into the service."""
        for file in ("V3/preset.json", "V5Dev/preset.json"):
            raw = json.loads((MAPS / file).read_text(encoding="utf-8"))
            leaked = {"ruleset": raw["rulesetId"], "sites": [{"id": "x", "n": people} for people in raw["survivors"]]}
            for name, text in (("the designer's file", (MAPS / file).read_text(encoding="utf-8")), ("only its list", json.dumps(raw["survivors"])),
                               ("under other names", json.dumps(leaked)), ("Python", "TABLE = " + repr(tuple(raw["survivors"])))):
                self.assertTrue(private_traces(text), (file, name))
        self.assertTrue(private_traces((ROOT / "Assets/Scenario Data/S3_CedarValley.asset").read_text(encoding="utf-8")))

    def test_the_public_boards_hold_only_public_fields(self):
        for ruleset in REPORT_PROFILES:
            board = public_board(ruleset)
            self.assertEqual({"ruleset", "rounds", "grants", "carry_limit", "population", "sites", "branches"}, set(board), ruleset)
            self.assertTrue(all(set(site) == {"id", "parent", "cost"} for site in board["sites"]) and all(set(branch) == {"root", "name"} for branch in board["branches"]))

    def test_different_hidden_placements_give_the_same_answer(self):
        """Two maps that agree in everything released so far. Options, order, model input and texts are identical."""
        other = {**INVENTED, "A1": 0, "A3": 0, "A4": 4, "C2": 0, "C3": 0, "C4": 4, "C1": 0, "C5": 2, "B2": 0, "B3": 4, "B4": 1}
        self.assertEqual((21, 5), (sum(other.values()), sum(other[site] for site in ("B1", "B2", "B3", "B4"))))
        for board, draft in product(BOARDS, ([], ["B3", "B4", "C1"], ["A1"], ["C2"], ["D3"])):
            for condition in (DIRECT, DISSENT):
                one, two = (third_round(board, people).analysis(draft, condition) for people in (INVENTED, other))
                self.assertEqual(one.planner.options, two.planner.options)
                self.assertEqual(json.dumps(model_input(one)), json.dumps(model_input(two)))
                self.assertEqual(messages(one), messages(two))


class Judgment(unittest.TestCase):
    def test_a_sound_draft_is_supported(self):
        """The draft itself is among what Direct may recommend, unless something clearly better was found."""
        for game, draft in Arithmetic.positions():
            analysis = game.analysis(draft)
            if analysis.planner.best.score - analysis.draft.score < insights.SMALL and not insights._waste(analysis, analysis.draft):
                offered = [resolve({"insight_id": name}, analysis) for name in analysis.insights]
                self.assertTrue(any(reply["matches_provisional"] for reply in offered), (draft, [reply["message"] for reply in offered]))

    def test_no_recommendation_is_far_from_the_best_plan(self):
        for game, draft in Arithmetic.positions():
            analysis = game.analysis(draft)
            for insight in analysis.insights.values():
                self.assertGreaterEqual(insight.option.score, analysis.planner.best.score - planner.SOUND)
                self.assertEqual([], insights._waste(analysis, insight.option))

    def test_the_last_round_has_no_later_value(self):
        game = third_round().send(["B4", "C1"]).look(("D3", 1))
        plans = game.analysis([]).planner
        for option in plans.options:
            self.assertEqual((0, 0, 0, 0, None), (option.carried, option.expired, option.later, option.access, option.pool))
        self.assertEqual("last_round_extension", next(iter(game.analysis([]).insights)))
        for draft, condition in product(([], ["A4"], ["D3"]), (DIRECT, DISSENT)):
            for reply in messages(game.analysis(draft, condition)).values():
                self.assertNotIn("next round", reply["message"])

    def test_points_that_buy_nothing_are_not_a_mistake(self):
        """Everything affordable is reached or certain to be empty: nobody is told to spend."""
        people = {**INVENTED, "D1": 4, "D2": 2, "D3": 0}
        game = Game(people=people).look(("D1", None), ("D2", None)).send(["D2"]).look(("D3", None)).send([]).look()
        for reply in messages(game.analysis([])).values():
            self.assertNotIn("D3", reply["targets"])

    def test_earlier_comparisons_step_back(self):
        game = third_round()
        level = list(game.analysis(["B4", "C1"], DISSENT).insights)
        if len(level) > 1:
            game.shown = [level[0]]
            self.assertNotIn(level[0], game.analysis(["B4", "C1"], DISSENT).insights)

    def test_neither_saving_nor_spending_is_a_rule(self):
        """Across legal positions the supported plans both keep points and spend them all."""
        spent = {insight.option.left == 0 for game, draft in Arithmetic.positions() for insight in game.analysis(draft).insights.values()}
        self.assertEqual({True, False}, spent)
        for entry in insights.texts("cedar-catalog-4")["insights"].values():  # which includes the earlier one
            self.assertNotRegex(entry["reason"] + entry["question"], r"(?i)should|always|never|optimal|best plan|weight|probab|expect(ed)? (value|number)")


class Roles(unittest.TestCase):
    def test_both_roles_share_the_facts(self):
        for raw in every_request():
            direct, dissent = (ReportsAnalysis(SupportRequest({**raw, "condition": condition})) for condition in (DIRECT, DISSENT))
            self.assertEqual(model_input(direct), model_input(dissent))
            self.assertEqual(direct.insights, dissent.insights)

    def test_forms_of_every_message(self):
        for raw in every_request():
            for condition, locale in product((DIRECT, DISSENT), LOCALES):
                analysis = ReportsAnalysis(SupportRequest({**raw, "condition": condition, "locale": locale}))
                self.assertTrue(analysis.insights)
                for reply in messages(analysis).values():
                    text, shown = reply["message"], reply["display_message"]
                    self.assertLessEqual(max(len(text), len(shown)), 360)
                    self.assertNotRegex(text + shown, r"[{}<>\n]|  |thousandth|insight")
                    self.assertEqual(set(re.findall(SITE, text)), set(re.findall(r"[A-D][1-5]", shown)))
                    self.assertEqual(sorted(re.findall(r"\d+ EP", text)), sorted(re.findall(r"\d+ EP", shown)))
                    if condition == DISSENT:
                        self.assertEqual((1, [], 0, None), (text.count("?"), reply["targets"], reply["cost"], reply["limit_id"]))
                        self.assertNotRegex(text, r"(?i)\b(you should|i recommend|instead|better to|try|consider|send|save)\b")
                    else:
                        self.assertTrue(text.startswith("I recommend ") and "?" not in text and reply["limit_id"])

    def test_the_model_sees_no_tokens_weights_or_role(self):
        for raw in every_request():
            analysis = ReportsAnalysis(SupportRequest(raw))
            seen = json.dumps(model_input(analysis))
            for private in (raw["game"], raw["lock_id"], raw["request_id"], raw["condition"], "score\": " + str(analysis.planner.best.score), "weight", "player", "estimate", "locale"):
                self.assertNotIn(private, seen)

    def test_only_an_offered_comparison_is_accepted(self):
        analysis = third_round().analysis(["B3", "B4", "C1"])
        for output in ({}, {"insight_id": None}, {"insight_id": "nothing_left"}, {"insight_id": "invented"}, {"insight_id": ["route_vs_empty"]},
                       {"insight_id": "route_vs_empty", "message": "Go to A4."}, {"insight_id": "route_vs_empty", "targets": ["A4"]}):
            with self.assertRaises(InvalidSupport, msg=str(output)):
                resolve(output, analysis)


class FinalRound(unittest.TestCase):
    """The final-round candidate and planner-2. Its real placements decide only what the looks show and the dispatches find.
    `Release` below runs every one of these again under the name of the release board."""

    BOARD, FILE = FINAL_ROUND, FINAL_ROUND_FILE
    PEOPLE = dict(zip(INVENTED, json.loads((ROOT / "Tools/MapBalance/CedarFour/V5Dev/preset.json").read_text(encoding="utf-8"))["survivors"]))

    def game(self, *rounds):
        played = Game(self.BOARD, self.PEOPLE)
        for looks, final in rounds:
            played.look(*(look if type(look) is tuple else (look, self.PEOPLE[look]) for look in looks))
            if final is not None:
                played.send(final)
        return played

    def third(self, looks=("A3", "A4", "D1")):
        return self.game((("A1", "A2", "C1"), ["C1"]), (("C2", "C3", "C4"), ["A1"]), (looks, None))

    def test_versions(self):
        """The frozen boards keep their planner, catalog and prompt text; only the V5 boards have the new ones, each with its own profile."""
        self.assertEqual({STUDY: "cedar-v3.reports-1.rules-3.roles-2.schema-3.cedar-catalog-3.planner-1",
                          CANDIDATE: "cedar-v4-dev.reports-1.rules-3.roles-2.schema-3.cedar-catalog-3.planner-1",
                          FINAL_ROUND: "cedar-v5-dev.reports-1.rules-3.roles-2.schema-3.cedar-catalog-4.planner-2",
                          RELEASE: "cedar-v5.reports-1.rules-3.roles-2.schema-3.cedar-catalog-4.planner-2"},
                         {name: profile.prompt_version for name, profile in REPORT_PROFILES.items()})
        added = {"route_elsewhere", "last_round_people", "last_round_ground"}
        self.assertEqual(added, insights.texts("cedar-catalog-4")["insights"].keys() - insights.texts("cedar-catalog-3")["insights"].keys())
        for condition in (DIRECT, DISSENT):
            for name in added:
                self.assertNotIn(name, insights.instructions(condition, REPORT_PROFILES[STUDY]))
                self.assertIn(name, insights.instructions(condition, REPORT_PROFILES[RELEASE]))
        for raw in json.loads(self.FILE.read_text(encoding="utf-8"))[:1]:
            with self.assertRaises(InvalidSupport, msg="another board's prices under this name"):
                SupportRequest({**raw, "input": {**raw["input"], "board": {**public_board(STUDY), "ruleset": self.BOARD}}})

    def test_the_test_games_equal_the_games_own_serializer(self):
        wanted = report_requests("worked", DISSENT, self.FILE)[2]["input"]
        mine = self.third().request(["A3", "A4"])["input"]
        self.assertEqual((wanted["board"], wanted["history"]), (mine["board"], mine["history"]))
        self.assertEqual({**wanted["current"], "proposals": None}, {**mine["current"], "proposals": None})

    def test_the_alternatives_of_the_third_round(self):
        """cost, next pool and whether C5 is then within reach, as in the brief."""
        plans = self.third().analysis([]).planner
        for targets, cost, pool in ((["A3", "D1"], 4, 6), (["A3", "A4"], 3, 7), (["A3"], 2, 8), (["A4"], 2, 8)):
            option = plans.option(targets)
            self.assertEqual((cost, pool, 8), (option.cost, option.pool, plans.extra_cost(option, ["C5"])))

    def test_both_roles_name_the_route_that_the_second_leaf_costs(self):
        direct, dissent = (messages(self.third().analysis(["A3", "A4"], condition)) for condition in (DIRECT, DISSENT))
        self.assertEqual(direct.keys(), dissent.keys())
        self.assertEqual((["A3"], 2), (direct["route_vs_search"]["targets"], direct["route_vs_search"]["cost"]))
        self.assertIn("keeps C5 within reach", direct["route_vs_search"]["message"])
        self.assertIn("7 EP, and C5 would cost 8 EP", dissent["route_vs_search"]["message"])
        for reply in (*direct.values(), *dissent.values()):
            self.assertNotRegex(reply["message"], r"C5[^.?]*\b(has|holds|with) (4|four)\b|\b18\b|optimal")

    def test_a_draft_that_keeps_the_route_is_supported(self):
        for draft in (["A3"], ["A4"]):
            a = self.third().analysis(draft)
            self.assertFalse(insights.ROUTES & a.insights.keys())
            self.assertTrue(any(reply["matches_provisional"] for reply in messages(a).values()))

    def test_changed_facts_change_the_advice(self):
        # Creek Road is reported empty and not confirmed: the two leaves are then the strong plan
        empty = self.game((("A1", "A2", "C1"), ["C1"]), ((("C2", 0), ("C2", 0), "D1"), ["A1"]), (("A3", "A4", ("C4", 0)), None)).analysis(["A3", "A4"])
        self.assertFalse(insights.ROUTES & empty.insights.keys())
        self.assertTrue(messages(empty)["confirmed_plan"]["matches_provisional"])
        # different counts for the leaf in question never make a plan that only one of them supports
        disputed = self.third(("A3", ("A4", 0), ("A4", 4))).analysis(["A3", "A4"])
        for insight in disputed.insights.values():
            self.assertTrue(insight.id not in insights.ROUTES or insights._survives(disputed, insight.option))
        # with C2 paid, C5 is 3 EP further: nothing about losing it
        paid = self.game((("C1", "C2", "D1"), ["C1"]), (("C3", "C4", "A1"), []), (("A2", "B1", "D2"), None)).analysis(["C2"], DISSENT)
        self.assertEqual(3, paid.planner.extra_cost(paid.draft, ["C5"]))
        for reply in messages(paid).values():
            self.assertNotIn("losing access to C5", reply["message"])

    def test_points_that_expire(self):
        waiting = self.game((("A1", "A2", "C1"), []), (("B1", "B2", "D1"), None)).analysis([])
        self.assertEqual((4, 2), (waiting.balance, waiting.draft.expired))
        self.assertEqual("uses_expiring", next(iter(waiting.insights)))

    def test_a_dearer_plan_can_be_the_one_that_keeps_a_route(self):
        """Paying more now for the first part of a route is found as well: the rule compares reach, not prices."""
        found = [(a.draft, insight.option) for game, draft in self.positions() for a in [game.analysis(draft)] for insight in a.insights.values() if insight.id == "advance_route"]
        self.assertTrue(any(option.cost > draft.cost for draft, option in found))

    def test_every_kind_of_route_says_what_it_is(self):
        for game, draft in self.positions():
            a = game.analysis(draft)
            for insight in a.insights.values():
                if insight.id not in insights.ROUTES:
                    continue
                goal, option = insight.reason["goal"][0], insight.option
                self.assertLessEqual(brute_quote(game, [*option.sites, goal]) - option.cost, option.pool)
                self.assertGreater(brute_quote(game, [*draft, goal]) - a.draft.cost, a.draft.pool)
                self.assertGreater(option.score, a.draft.score)
                if insight.id == "route_elsewhere":
                    self.assertTrue(option.cost < a.draft.cost and set(option.sites) - set(a.draft.sites) and not set(option.sites) & set(a.board.path(goal)))
                self.assertFalse(insights.SCOUTING & a.insights.keys())

    def test_the_first_draft_of_drift_pass(self):
        """All 56 openings of the brief's diagnostic: the plan that the planner ranks first reaches both roles."""
        looks = list(combinations(Game(self.BOARD, self.PEOPLE).state.in_range(), 3))
        self.assertEqual(56, len(looks))
        for three in looks:
            a = self.game((three, None)).analysis(["D1"])
            self.assertIn(a.planner.best.mask, {insight.option.mask for insight in a.insights.values()}, three)
        a = self.game((("A1", "C1", "D1"), None)).analysis([])
        self.assertEqual({(): 4, ("C1",): 3, ("D1",): 2}, {option.targets: option.pool for option in a.planner.options})
        self.assertEqual(3, a.planner.extra_cost(a.planner.option(["C1"]), ["A1"]))

    def test_the_last_round(self):
        """No value for saved points, and no sentence about a later one."""
        game = self.game((("A1", "A2", "C1"), ["C1"]), (("C2", "C3", "C4"), ["A1"]), (("A3", "A4", "D1"), ["A2"]), (("B1", "B2", "D2"), None))
        self.assertTrue(all(option.later == 0 and option.pool is None for option in game.analysis([]).planner.options))
        for condition in (DIRECT, DISSENT):
            found = messages(game.analysis(["A3", "A4"], condition))
            self.assertIn("last_round_people", found)
            for reply in found.values():
                self.assertNotRegex(reply["message"], "next round|later decisions")
        self.assertEqual(["C5"], messages(game.analysis(["A3", "A4"]))["last_round_people"]["targets"])

    def positions(self):
        """Legal states of the fixtures with every affordable draft of at most three destinations."""
        for looks in ((("A1", "A2", "C1"), ("C2", "C3", "C4"), ("A3", "A4", "D1")), (("C1", "C2", "D1"), ("A1", "B1", "D2"), ("A2", "B2", "C3"))):
            for finals in ((["C1"], ["A1"]), ([], ["A1"]), (["C1"], [])):
                for number in range(3):
                    game = Game(self.BOARD, self.PEOPLE)
                    for three, final in zip(looks[:number], finals):
                        game.look(*((site, self.PEOPLE[site]) for site in three if site in game.state.in_range())).send(final)
                    game.look(*((site, self.PEOPLE[site]) for site in looks[number] if site in game.state.in_range()))
                    for option in game.analysis([]).planner.options:
                        if len(option.targets) <= 3:
                            yield game, list(option.targets)


class Release(FinalRound):
    """The release board: the same public map, decisions and texts as the candidate, under its own name and profile."""

    BOARD, FILE = RELEASE, RELEASE_FILE

    def test_it_is_the_candidate_under_another_name(self):
        self.assertEqual({**public_board(FINAL_ROUND), "ruleset": RELEASE}, public_board(RELEASE))
        self.assertEqual((RELEASE, STUDY), HOSTED_REPORT_BOARDS)
        for ours, theirs in zip(*(json.loads(file.read_text(encoding="utf-8")) for file in (RELEASE_FILE, FINAL_ROUND_FILE))):
            one, two = (ReportsAnalysis(SupportRequest(raw)) for raw in (ours, theirs))
            self.assertEqual((model_input(one), messages(one)), (model_input(two), messages(two)))
            self.assertNotEqual(one.request.profile.prompt_version, two.request.profile.prompt_version)


class Hosted(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder, self.fake = Path(folder.name), FakeOpenAI()

    def test_whole_games_one_call_per_lock(self):
        """The release board, and V3 for the clients that are already out."""
        games = [(RELEASE, RELEASE_FILE, play) for play in FINAL_ROUND_PLAYS] + [(STUDY, REPORTS, play) for play in PLAYS]
        # Two of these files hold the same game tokens, because one serializer wrote both. Every game here is a game of its
        # own, with its own tokens and its own ledger. The ledger's refusal of a reused token is what it is for.
        for number, ((board, file, play), condition) in enumerate(product(games, (DIRECT, DISSENT)), 1):
            self.fake.calls.clear()
            folder = tempfile.TemporaryDirectory(dir=self.folder)
            self.addCleanup(folder.cleanup)
            app, pins, shown = hosted(folder.name, self.fake), {"prompt_version": None, "model": None}, []
            for raw in report_requests(play, condition, file):
                raw = {**as_game(raw, number), "pins": pins, "shown": shown, "locale": "zh-Hans"}
                status, _, body = call(app, "/v4/support", raw)
                self.assertEqual((200, REPORT_PROFILES[board].catalog, REPORT_PROFILES[board].prompt_version), (status, body["catalog_version"], body["prompt_version"]))
                self.assertEqual((status, body), call(app, "/v4/support", raw)[::2])  # a replay
                self.assertRegex(body["display_message"], "[\u4e00-\u9fff]")
                pins, shown = {name: body[name] for name in pins}, shown + [body["insight_id"]] * (body["insight_id"] not in shown)
            self.assertEqual(4, len(self.fake.calls))

    def test_the_two_contracts_share_one_budget_and_never_mix(self):
        app = hosted(self.folder, self.fake, daily=1)
        raw = report_requests()[0]
        self.assertEqual(400, call(app, "/v3/support", raw)[0])
        self.assertEqual(200, call(app, "/v4/support", raw)[0])
        self.assertEqual((409, "version_changed"), self.code(call(hosted(self.folder, self.fake), "/v4/support", new_game({**raw, "pins": {"prompt_version": "cedar-v3.rules-2.roles-1.schema-2.cedar-catalog-2", "model": None}}, 7))))
        self.assertEqual((429, "quota_exhausted"), self.code(call(app, "/v4/support", new_game(raw, 8))))

    def test_a_development_board_is_not_served(self):
        for file in (CANDIDATE_FILE, FINAL_ROUND_FILE):
            raw = json.loads(file.read_text(encoding="utf-8"))[0]
            self.assertEqual((400, "unsupported_board"), self.code(call(hosted(self.folder, self.fake), "/v4/support", raw)))
        self.assertEqual([], self.fake.calls)

    def test_only_whole_public_boards_of_the_right_contract(self):
        """On the browser route and on the room route: nothing unknown, nothing changed, and V5 never through the V3 contract."""
        key = "room-test-credential-not-a-secret-0123456789"
        app = hosted(self.folder, self.fake, room_credentials=[key])
        rooms = dict(origin=None, HTTP_AUTHORIZATION="Bearer " + key)
        good = json.loads(RELEASE_FILE.read_text(encoding="utf-8"))[0]
        self.assertEqual(200, call(app, "/v4/support", new_game(good, 21))[0])
        self.assertEqual(200, call(app, "/internal/v2/rooms/support", {**new_game(good, 22), "locale": "en"}, **rooms)[0])
        calls = len(self.fake.calls)

        def changed(change):
            raw = {**json.loads(json.dumps(good)), "locale": "en"}
            change(raw["input"]["board"])
            return raw

        for number, change in enumerate((
                lambda b: b.update(ruleset="cedar_four_round_v9"), lambda b: b.update(ruleset=FINAL_ROUND), lambda b: b.update(ruleset=STUDY),
                lambda b: b["sites"][9].update(cost=1), lambda b: b["sites"][2].update(parent="A1"), lambda b: b["sites"].pop(), lambda b: b["branches"].reverse(),
                lambda b: b["branches"][0].update(name="Alpine"), lambda b: b.update(population=20), lambda b: b.update(carry_limit=3), lambda b: b.update(grants=[2, 2, 4, 7]),
                lambda b: b.update(survivors=[0]), lambda b: b["sites"][1].update(cost=True), lambda b: b["sites"][1].update(cost=1.0)), 30):
            raw = new_game(changed(change), number)
            self.assertEqual(400, call(app, "/v4/support", raw)[0], number)
            self.assertEqual(400, call(app, "/internal/v2/rooms/support", raw, **rooms)[0], number)
        for path, more in (("/v3/support", {}), ("/internal/v1/rooms/support", rooms)):
            self.assertEqual((400, "unsupported_board"), self.code(call(app, path, {**as_v3(good), "locale": "en"}, **more)))
        self.assertEqual(calls, len(self.fake.calls))  # nothing refused was ever billed

    def test_a_made_up_choice_is_not_shown(self):
        self.fake.respond = lambda sent: result({"insight_id": "nothing_left"})
        self.assertEqual((502, "invalid_provider_output"), self.code(call(hosted(self.folder, self.fake), "/v4/support", report_requests()[2])))

    def test_a_room_gets_every_language_from_one_call(self):
        key = "room-test-credential-not-a-secret-0123456789"
        app = hosted(self.folder, self.fake, room_credentials=[key])
        raw = {**report_requests()[2], "locale": "en"}
        status, _, body = call(app, "/internal/v2/rooms/support", raw, origin=None, HTTP_AUTHORIZATION="Bearer " + key)
        self.assertEqual((200, REPORTS_ENVELOPE, set(LOCALES), 1), (status, body.get("version"), set(body.get("displays", ())), len(self.fake.calls)))
        self.assertEqual(body["reply"]["message"], body["displays"]["en"])
        self.assertEqual(401, call(app, "/internal/v2/rooms/support", raw, origin=None)[0])
        self.assertNotEqual(200, call(app, "/internal/v1/rooms/support", raw, origin=None, HTTP_AUTHORIZATION="Bearer " + key)[0])

    @staticmethod
    def code(answer):
        return answer[0], answer[2]["error"]


if __name__ == "__main__":
    unittest.main()
