"""Offline checks of the support for games where every completed look has an answer, a count or Unsure (rescue-support-v5).
Positions are legal games from Camp (cedar_game.py). No server, network, key or model."""

import json
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from itertools import permutations, product
from pathlib import Path

from cedar_game import DIRECT, DISSENT, RELEASE, UNSURE, Game
from hosted_support import ANSWERS, ANSWERS_RELEASE, FINAL_ROUND_PLAYS, RELEASE as OLD_RELEASE_FILE, FakeOpenAI, as_game, call, hosted, new_game, report_requests, result

from backend.stage5 import insights
from backend.stage5.contract import SupportRequest
from backend.stage5.insights import DIVERGENCE, ReportsAnalysis, model_input, resolve
from backend.stage5.providers import SimulationProvider
from backend.stage5.rooms import ENVELOPE
from backend.stage5.server import SupportService
from backend.stage5.versions import ANSWER_PROFILES, ANSWERS_CONTRACT, LOCALES
from backend.support import InvalidSupport

ROOT = Path(__file__).resolve().parents[2]
PRESET = json.loads((ROOT / "Tools/MapBalance/CedarFour/V5Dev/preset.json").read_text(encoding="utf-8"))
SITES = ("A1", "A2", "A3", "A4", "B1", "B2", "B3", "B4", "C1", "C2", "C3", "C4", "C5", "D1", "D2", "D3")
PEOPLE = dict(zip(SITES, PRESET["survivors"]))


def game():
    return Game(RELEASE, PEOPLE, answers=True)


def third():
    """The worked example: C1, then A1, then looks at A3, A4 and D1. 4 LP to spend; C5 costs 8 next round."""
    played = game().look(("A1", 2), ("A2", 3), ("C1", 1)).send(["C1"])
    return played.look(("C2", 4), ("C3", 0), ("C4", 2)).send(["A1"]).look(("A3", 2), ("A4", 2), ("D1", 0))


def every_request():
    for file in (ANSWERS, ANSWERS_RELEASE):
        yield from json.loads(file.read_text(encoding="utf-8"))


def messages(analysis):
    return {name: resolve({"insight_id": name}, analysis) for name in analysis.insights}


def evidence(played, site, draft=()):
    return next(item for item in model_input(played.analysis(list(draft)))["current_round"]["reports"] if item["site"] == site)


class Answers(unittest.TestCase):
    def test_every_combination_is_told_apart(self):
        """values, unsure answers -> counts_differ, any_unsure, has_conflict_or_unsure. Each site is one observed site."""
        for answers, wanted in (((0,), (False, False, False)), ((4,), (False, False, False)), ((UNSURE,), (False, True, True)),
                                ((UNSURE, UNSURE), (False, True, True)), ((2, UNSURE), (False, True, True)), ((2, 2), (False, False, False)),
                                ((1, 4), (True, False, True)), ((1, 4, UNSURE), (True, True, True))):
            played = game().look(*(("B2", answer) for answer in answers))
            seen = evidence(played, "B2")
            self.assertEqual(wanted, (seen["counts_differ"], seen["any_unsure"], seen["has_conflict_or_unsure"]), answers)
            self.assertEqual([{"round": 1, "values": sorted(a for a in answers if a != UNSURE), "unsure_count": answers.count(UNSURE)}], seen["by_round"])
            self.assertEqual(1, played.state.observed["B1"], "one distinct site, whatever was answered")

    def test_rounds_count_together_and_a_visit_settles_it(self):
        played = game().look(("B2", 1)).send().look(("B2", 4))
        self.assertEqual((True, False, True), tuple(evidence(played, "B2")[k] for k in ("counts_differ", "any_unsure", "has_conflict_or_unsure")))
        self.assertEqual(1, played.state.observed["B1"])
        played = game().look(("C1", UNSURE), ("C2", UNSURE)).send(["C1"]).look(("A1", 1))
        self.assertEqual({"C2", "A1"}, {item["site"] for item in model_input(played.analysis([]))["current_round"]["reports"]}, "a reached site has a result, not a report")

    def test_both_roles_and_languages_get_the_same_evidence(self):
        played = third()
        views = [json.dumps(model_input(played.analysis(["A3"], condition, locale=locale))) for condition in (DIRECT, DISSENT) for locale in LOCALES]
        self.assertEqual(1, len(set(views)))

    def test_only_an_answer_counts_as_one(self):
        good = third().request(["A3"])
        SupportRequest(good)
        site = lambda raw: raw["input"]["current"]["released"]["sites"][0]
        for name, change in {
                "no unsure_count": lambda s: s.pop("unsure_count"), "a look without an answer": lambda s: s.update(values=[], unsure_count=0),
                "negative": lambda s: s.update(unsure_count=-1), "four players": lambda s: s.update(unsure_count=3),
                "text": lambda s: s.update(unsure_count="1"), "true": lambda s: s.update(unsure_count=True), "null": lambda s: s.update(values=[None]),
                "the client's own verdict": lambda s: s.update(has_conflict_or_unsure=False), "a count of 5": lambda s: s.update(values=[5])}.items():
            raw = json.loads(json.dumps(good))
            change(site(raw))
            with self.assertRaises(InvalidSupport, msg=name):
                SupportRequest(raw)

    def test_a_skipped_count_never_becomes_an_unsure(self):
        """The earlier contract keeps its meaning, on its own route, and neither is read as the other."""
        old, new = json.loads(OLD_RELEASE_FILE.read_text(encoding="utf-8"))[0], json.loads(ANSWERS_RELEASE.read_text(encoding="utf-8"))[0]
        service = SupportService(SimulationProvider())
        for raw, take in ((old, service.answer_answers), (new, service.answer_reports), ({**old, "version": ANSWERS_CONTRACT}, service.answer_answers)):
            with self.assertRaises(InvalidSupport):
                take({**raw, "provider": "simulation"})
        skipped = Game(RELEASE, PEOPLE).look(("B2", None))
        self.assertNotIn("unsure", json.dumps(model_input(skipped.analysis([]))))

    def test_a_number_beside_an_unsure_is_no_empty_report(self):
        for answers in ((UNSURE,), (0, UNSURE)):
            played = game().look(*(("C1", answer) for answer in answers))
            for condition in (DIRECT, DISSENT):
                for reply in messages(played.analysis(["C1"], condition)).values():
                    self.assertNotIn("reported empty", reply["message"])


class Divergence(unittest.TestCase):
    SEARCH, KEEP = (["A3", "A4"], "access"), (["A3"], "access")

    def found(self, draft, proposals, played=None, condition=DISSENT):
        analysis = (played or third()).analysis(draft, condition, proposals=proposals)
        return {name for name in analysis.insights if name in DIVERGENCE}, analysis

    def test_a_real_difference_is_named_and_nothing_else_is(self):
        self.assertEqual({"proposal_divergence_access"}, self.found(["A3"], [self.SEARCH, self.KEEP, self.KEEP])[0])
        for name, proposals in {
                "equal": [self.KEEP] * 3, "equal but for the reason": [self.KEEP, (["A3"], None), (["A3"], "other")],
                "nobody proposes anything": [((), None)] * 3, "a reached site on the way": [self.KEEP, (["A1", "A3"], None), (["C1", "A3"], None)],
                "both keep C5": [self.KEEP, (["A4"], None), ((), None)]}.items():
            self.assertEqual(set(), self.found(["A3"], proposals)[0], name)

    def test_an_unaffordable_draft_is_no_strategy(self):
        too_much = (["C5"], None)
        self.assertGreater(third().state.quote(["C5"]), third().balance)
        self.assertEqual(set(), self.found(["A3"], [self.KEEP, too_much, self.KEEP])[0])

    def test_player_and_destination_order_change_nothing(self):
        proposals = [self.SEARCH, self.KEEP, ((), None)]
        seen = set()
        for order in permutations(proposals):
            for flip in (False, True):
                raw = third().request(["A3"], DISSENT, proposals=[(tuple(reversed(targets)) if flip else targets, reason) for targets, reason in order])
                seen.add(json.dumps([SupportRequest(raw).shown, messages(ReportsAnalysis(SupportRequest(raw)))]))
        self.assertEqual(1, len(seen))

    def test_a_private_site_is_never_named(self):
        """C5 is worth naming until somebody's private draft has it: then it could be that player's idea."""
        for condition, proposals in product((DIRECT, DISSENT), ([self.SEARCH, self.KEEP, (["D1"], None)], [self.SEARCH, self.KEEP, (["C5"], None)], [(["A3", "D1"], None), self.KEEP, (["B1"], None)])):
            found, analysis = self.found(["A3"], proposals, condition=condition)
            private = {site for targets, _ in proposals for site in analysis.state.new_sites(targets)} - set(analysis.draft.sites)
            for name in found:
                facts = json.dumps([analysis.insights[name].reason, analysis.insights[name].question])
                self.assertFalse([site for site in private if site in facts], name)

    def test_the_text_says_nothing_of_players_or_votes(self):
        for name in DIVERGENCE:
            entry = insights.texts("cedar-catalog-5")["insights"][name]
            for text in (entry["reason"], *entry["questions"].values()):
                self.assertNotRegex(text.lower(), r"propos|player|vote|majority|disagree|agree|most of you|everyone|someone|private|draft")

    def test_one_remark_about_one_route(self):
        """A4 gives C5 up. The planner already says so, with the prices, and the general remark is not added to it."""
        found, analysis = self.found(["A3", "A4"], [self.SEARCH, self.KEEP, self.KEEP])
        self.assertEqual((set(), True), (found, "route_vs_search" in analysis.insights))
        found, analysis = self.found(["A3"], [self.SEARCH, self.KEEP, self.KEEP])
        self.assertNotIn("keeps_points", analysis.insights)

    def test_never_in_the_last_round(self):
        played = third().send(["A3"]).look(("B1", 0))
        self.assertEqual(set(), self.found(["C5"], [(["C5"], None), (["A4", "B1"], None), ((), None)], played)[0])


class Schema(unittest.TestCase):
    """The provider may return exactly what this decision offers."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder, self.fake = Path(folder.name), FakeOpenAI()

    @staticmethod
    def allowed(sent):
        return sent["text"]["format"]["schema"]["properties"]["insight_id"]["enum"]

    @staticmethod
    def offered(sent):
        return [item["insight_id"] for item in json.loads(sent["input"])["insights"]]

    def test_it_equals_the_offered_ids_in_their_order(self):
        app, sizes = hosted(self.folder, self.fake), set()
        for number, raw in enumerate(json.loads(ANSWERS_RELEASE.read_text(encoding="utf-8")), 1):
            self.assertEqual(200, call(app, "/v5/support", new_game(raw, number))[0])
            sent = self.fake.calls[-1]["body"]
            self.assertEqual(self.offered(sent), self.allowed(sent))
            self.assertEqual(list(ReportsAnalysis(SupportRequest(raw)).insights), self.allowed(sent))
            sizes.add(len(self.allowed(sent)))
        self.assertTrue(1 in sizes and max(sizes) > 1, "one and several")

    def test_rooms_at_the_same_time_and_rounds_after_each_other_share_nothing(self):
        app = hosted(self.folder, self.fake, active=8)
        rows = [as_game(raw, number) for number, raw in enumerate(json.loads(ANSWERS_RELEASE.read_text(encoding="utf-8")), 1)]
        with ThreadPoolExecutor(8) as pool:
            self.assertEqual({200}, {answer[0] for answer in pool.map(lambda raw: call(app, "/v5/support", raw), rows)})
        self.assertEqual(len(rows), len(self.fake.calls))
        for sent in (made["body"] for made in self.fake.calls):
            self.assertEqual(self.offered(sent), self.allowed(sent))
        first = insights.response_format(DISSENT, ["keeps_points"])
        first["schema"]["properties"]["insight_id"]["enum"].append("spoiled")
        self.assertEqual(["keeps_points"], self.allowed({"text": {"format": insights.response_format(DISSENT, ["keeps_points"])}}))

    def test_nothing_offered_asks_no_provider(self):
        for offered in ([], ["keeps_points", "keeps_points"]):
            with self.assertRaises(ValueError):
                insights.response_format(DIRECT, offered)
        kept, insights.RULES = insights.RULES, ()
        try:
            raw = game().look(("A1", 2)).request([], DISSENT, proposals=[((), None)] * 3, provider="openai")
            self.assertEqual({}, ReportsAnalysis(SupportRequest(raw)).insights)
            app = hosted(self.folder, self.fake)
            status, _, body = call(app, "/v5/support", raw)
            self.assertEqual((422, "no_supported_choice", 0), (status, body["error"], len(self.fake.calls)))
            self.assertEqual(422, call(app, "/v5/support", raw)[0])
            self.assertEqual(0, len(self.fake.calls))
        finally:
            insights.RULES = kept

    def test_the_answer_is_still_checked_and_never_asked_for_twice(self):
        """A model that ignores the schema: refused, one attempt, and the replay is the same refusal."""
        raw = report_requests("worked", DISSENT, ANSWERS_RELEASE)[2]
        for number, chosen in enumerate(({"insight_id": "keeps_points"}, {"insight_id": "invented"}, {"insight_id": "route_vs_search", "cost": 1}, {}), 1):
            fake = FakeOpenAI(lambda sent, chosen=chosen: result(chosen))
            app = hosted(self.folder, fake)
            for _ in range(2):
                status, _, body = call(app, "/v5/support", new_game(raw, number))
                self.assertEqual((502, "invalid_provider_output", 1), (status, body["error"], len(fake.calls)), chosen)


class Wordings(unittest.TestCase):
    TOPICS = {"route_vs_empty", "route_vs_search", "advance_route", "route_elsewhere", "reports_conflict", "conflict_avoided", "relies_on_report",
              "unsure_site", "unsure_avoided", "mixed_report", *DIVERGENCE}

    def test_the_recurring_topics_have_paired_wordings(self):
        entries = insights.texts("cedar-catalog-5")["insights"]
        shown = json.loads((ROOT / "backend/stage5/resources/display_zh_Hans.json").read_text(encoding="utf-8"))["catalogs"]["cedar-catalog-5"]
        chinese = json.dumps(shown, ensure_ascii=False)
        for name in self.TOPICS:
            self.assertGreaterEqual(len(entries[name]["questions"]), 2, name)
            for wording in entries[name]["questions"]:
                self.assertIn(f'"{name}.{wording}"', chinese)

    def test_a_repeat_changes_the_words_and_nothing_else(self):
        seen = {}
        for shown in ([], ["route_vs_search"], ["route_vs_search"] * 2, ["keeps_points"]):
            for locale in LOCALES:
                raw = third().request(["A3", "A4"], DISSENT, locale=locale)
                raw["shown"] = shown
                again = [resolve({"insight_id": "route_vs_search"}, ReportsAnalysis(SupportRequest(raw))) for _ in range(2)]
                self.assertEqual(again[0], again[1])
                seen[len(shown), shown[:1] == ["route_vs_search"], locale] = again[0]
        for locale in LOCALES:
            first, second, later, other = (seen[key] for key in ((0, False, locale), (1, True, locale), (2, True, locale), (1, False, locale)))
            self.assertEqual(("a", "b", "a", "a"), tuple(reply["phrasing_id"] for reply in (first, second, later, other)))
            self.assertNotEqual(first["display_message"], second["display_message"])
            self.assertEqual(first["message"], later["message"])
        self.assertEqual({item["name"]: item for item in seen[0, False, "en"]["values"]}["goal"], {item["name"]: item for item in seen[1, True, "en"]["values"]}["goal"])

    def test_a_recommendation_has_one_wording(self):
        for reply in messages(third().analysis(["A3", "A4"], DIRECT)).values():
            self.assertIsNone(reply["phrasing_id"])

    def test_every_message_fits_the_screen_and_its_role(self):
        for raw in every_request():
            for locale in LOCALES:
                for reply in messages(ReportsAnalysis(SupportRequest({**raw, "locale": locale}))).values():
                    self.assertLessEqual(len(reply["message"]), 240)
                    self.assertNotIn(" EP", reply["message"] + reply["display_message"])
                    self.assertEqual(raw["condition"] == DISSENT, reply["message"].endswith("?"))
                    self.assertNotRegex(reply["message"].lower(), r"optimal|best plan|score|\bcost\b")


class Hosted(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = Path(folder.name)

    def test_the_worked_example_in_both_roles(self):
        """After the draft A3 + A4 next round opens with 7 LP. C5 needs 8. Nothing is said about who is at C5."""
        direct, dissent = (messages(third().analysis(["A3", "A4"], condition))["route_vs_search"] for condition in (DIRECT, DISSENT))
        self.assertEqual((["A3"], 2), (direct["targets"], direct["cost"]))
        self.assertIn("keeps C5 within reach", direct["message"])
        self.assertIn("How many people are at C5 is unknown", direct["message"])
        self.assertIn("7 LP, and C5 would require 8 LP", dissent["message"])
        self.assertEqual(([], 0), (dissent["targets"], dissent["cost"]))

    def test_whole_games_one_call_per_lock(self):
        """Eight games, each with its own tokens and its own ledger. The service restarts before every replay."""
        for number, (play, condition) in enumerate(product(FINAL_ROUND_PLAYS, (DIRECT, DISSENT)), 1):
            fake, folder = FakeOpenAI(), tempfile.TemporaryDirectory(dir=self.folder)
            self.addCleanup(folder.cleanup)
            pins, shown = {"prompt_version": None, "model": None}, []
            for raw in report_requests(play, condition, ANSWERS_RELEASE):
                raw = {**as_game(raw, number), "pins": pins, "shown": list(shown), "locale": "zh-Hans"}
                status, _, body = call(hosted(folder.name, fake), "/v5/support", raw)
                self.assertEqual((200, "cedar-catalog-5", ANSWER_PROFILES[RELEASE].prompt_version), (status, body.get("catalog_version"), body.get("prompt_version")))
                self.assertEqual((409, "round_already_used"), self.code(call(hosted(folder.name, fake), "/v5/support", raw)), "a second process never pays again")
                self.assertRegex(body["display_message"], "[\u4e00-\u9fff]")
                pins = {name: body[name] for name in pins}
                shown.append(body["insight_id"])  # repeats stay: they choose the next wording
            self.assertEqual(4, len(fake.calls))

    def test_the_routes_keep_to_their_contracts(self):
        key = "room-test-credential-not-a-secret-0123456789"
        fake = FakeOpenAI()
        app = hosted(self.folder, fake, room_credentials=[key])
        rooms = dict(origin=None, HTTP_AUTHORIZATION="Bearer " + key)
        old, new = json.loads(OLD_RELEASE_FILE.read_text(encoding="utf-8"))[2], {**report_requests("worked", DISSENT, ANSWERS_RELEASE)[2], "locale": "en"}
        for path, raw, more in (("/v4/support", new, {}), ("/v5/support", old, {}), ("/v3/support", new, {}), ("/internal/v2/rooms/support", new, rooms), ("/internal/v3/rooms/support", {**old, "locale": "en"}, rooms)):
            self.assertEqual(400, call(app, path, raw, **more)[0], path)
        self.assertEqual("unsupported_board", self.code(call(app, "/v5/support", json.loads(ANSWERS.read_text(encoding="utf-8"))[0]))[1], "new games play the release board only")
        self.assertEqual(0, len(fake.calls))
        status, _, body = call(app, "/internal/v3/rooms/support", new, **rooms)
        self.assertEqual((200, ENVELOPE, set(LOCALES), 1), (status, body["version"], set(body["displays"]), len(fake.calls)))
        self.assertEqual(401, call(app, "/internal/v3/rooms/support", new, origin=None)[0])
        self.assertEqual(200, call(app, "/v4/support", new_game(old, 9))[0], "the earlier build is still answered")

    @staticmethod
    def code(answer):
        return answer[0], answer[2]["error"]


if __name__ == "__main__":
    unittest.main()
