"""Offline checks of the Stage 5 service. No server, network or model."""

import copy
import json
import re
import unittest
from pathlib import Path

from backend.stage5.choices import Analysis, catalog, eligible_plans, eligible_questions, resolve, simulate
from backend.stage5.contract import SupportRequest
from backend.stage5.display import words
from backend.stage5.prompt import instructions, model_input
from backend.stage5.providers import SimulationProvider
from backend.stage5.server import SupportService
from backend.stage5.sessions import Refused
from backend.stage5.versions import ESTIMATES, LOCALES, OBSERVATION
from backend.support import DIRECT, DISSENT, InvalidSupport

EXAMPLES = Path(__file__).resolve().parents[1] / "stage5" / "examples"


def example(name="request_round2.json"):
    return json.loads((EXAMPLES / name).read_text(encoding="utf-8"))


def answer(raw):
    return SupportService(SimulationProvider()).answer(raw)


class Stage5(unittest.TestCase):
    def test_v2_records_stay_readable(self):
        raw = example()
        status, body = answer(raw)
        self.assertEqual((200, ESTIMATES.prompt_version), (status, body["prompt_version"]))
        self.assertEqual("cedar-v3.rules-1.roles-1.schema-1.cedar-catalog-1", ESTIMATES.prompt_version)
        self.assertEqual(example("reply_constructive_dissent.json"), body)
        self.assertEqual([4, 3], [b["start_estimate"] for b in model_input(Analysis(SupportRequest(raw)))["board"]["branches"]])

    def test_observation_board_has_no_estimate_anywhere(self):
        raw = example("request_round2_observation.json")
        for condition in (DISSENT, DIRECT):
            raw["condition"] = condition
            status, body = answer(raw)
            self.assertEqual((200, OBSERVATION.prompt_version), (status, body["prompt_version"]))
            text = instructions(condition, OBSERVATION.ruleset) + json.dumps(model_input(Analysis(SupportRequest(raw)))) + body["message"]
            for old in ("start_estimate", "even_spread", "estimate_before", "is still an estimate", " LP"):
                self.assertNotIn(old, text)
        unknown = model_input(Analysis(SupportRequest(raw)))["current_round"]["branches"][0]
        self.assertEqual(("unknown", None, None), (unknown["status"], unknown["total"], unknown["remaining"]))

    def test_an_unknown_total_must_be_null(self):
        for place in ("board", "state", "remaining", "release"):
            raw = copy.deepcopy(example("request_round2_observation.json"))
            data = raw["input"]
            if place == "board":
                data["board"]["branches"][0]["estimate"] = 0
            elif place == "release":
                data["history"][0]["released"]["confirmed"][0]["estimate_before"] = 0
            else:
                data["current"]["state"]["branches"][0]["total" if place == "state" else "remaining"] = 0
            with self.assertRaises(InvalidSupport, msg=place):
                SupportRequest(raw)
        raw = example()
        raw["input"]["board"]["branches"][0]["estimate"] = None  # and a V2 board still needs its number
        with self.assertRaises(InvalidSupport):
            SupportRequest(raw)

    def test_catalogs_differ_only_where_the_rules_do(self):
        old, new = catalog(ESTIMATES.ruleset), catalog(OBSERVATION.ruleset)
        self.assertEqual({"estimate_weight"}, old["questions"].keys() ^ new["questions"].keys())
        self.assertEqual({"estimated_people", "searches_unknown_branch"}, old["reasons"].keys() ^ new["reasons"].keys())
        self.assertEqual({"estimate_may_be_wrong", "total_unknown"}, old["limits"].keys() ^ new["limits"].keys())


EXAMPLE_REQUESTS = ("request_round2.json", "request_round2_observation.json", "request_cedar_v3_round1.json")


CEDAR = {ESTIMATES.ruleset: ("North Ridge", "West Woods", "River Road", "Cliff Pass"),
         OBSERVATION.ruleset: ("Alpine Ridge", "Birch Woods", "Creek Road", "Drift Pass")}


def cedar(name, **more):
    """An example with the branch names of Cedar Valley, as that ruleset shows them."""
    raw = example(name)
    real = dict(zip((b["name"] for b in raw["input"]["board"]["branches"]), CEDAR[raw["input"]["board"]["ruleset"]]))
    for branch in raw["input"]["board"]["branches"]:
        branch["name"] = real[branch["name"]]
    return {**raw, **more}


def every_reply(raw):
    """Each selection the service could be asked to show for one request."""
    for condition in (DIRECT, DISSENT):
        raw["condition"] = condition
        analysis = Analysis(SupportRequest(raw))
        if condition == DISSENT:
            for question in eligible_questions(analysis):
                yield resolve({"question_id": question}, analysis)
        else:
            for plan, ids in eligible_plans(analysis).items():
                for reason in ids["reason_ids"]:
                    for limit in ids["limit_ids"]:
                        yield resolve({"plan_id": plan, "reason_id": reason, "limit_id": limit}, analysis)


class Languages(unittest.TestCase):
    def test_a_request_without_a_language_keeps_the_earlier_reply(self):
        for name in EXAMPLE_REQUESTS:
            raw = example(name)
            plain = answer(copy.deepcopy(raw))[1]
            self.assertFalse({"locale", "display_message"} & plain.keys())
            english = answer({**raw, "locale": "en"})[1]
            self.assertEqual({**plain, "locale": "en", "display_message": plain["message"]}, english)

    def test_every_selection_has_one_chinese_text_with_the_same_facts(self):
        for name in EXAMPLE_REQUESTS:
            plain = list(every_reply(cedar(name)))
            shown = list(every_reply(cedar(name, locale="zh-Hans")))
            self.assertGreater(len(plain), 5)
            for before, after in zip(plain, shown, strict=True):
                text = after["display_message"]
                self.assertEqual(before, {key: value for key, value in after.items() if key not in ("locale", "display_message")})
                self.assertEqual("zh-Hans", after["locale"])
                self.assertNotRegex(text, r"[<>{}\n]|  |[a-z]|[０-９]")
                self.assertEqual("？" if after["question_id"] else "。", text[-1])
                sites = r"\b[A-Z][0-9]\b"
                self.assertEqual(set(re.findall(sites, before["message"])), set(re.findall(r"[A-Z][0-9]", text)))
                self.assertNotRegex(text, r"[\u4e00-\u9fff。，]  *[\u4e00-\u9fff]")  # no space inside a Chinese phrase
                for number in re.findall(r"(?<![A-Z])[0-9]+", before["message"]):
                    self.assertRegex(text, r"(?<![A-Z0-9])" + number + r"(?![0-9])")

    def test_the_model_never_learns_the_language(self):
        for condition in (DIRECT, DISSENT):
            raw = {**example("request_round2_observation.json"), "condition": condition}
            seen = [(json.dumps(model_input(Analysis(SupportRequest({**raw, "locale": locale})))),
                     simulate(Analysis(SupportRequest({**raw, "locale": locale})))) for locale in LOCALES]
            self.assertEqual(seen[0], seen[1])
            self.assertNotIn("zh-Hans", seen[1][0])
            self.assertEqual(seen[1][0], json.dumps(model_input(Analysis(SupportRequest(raw)))))

    def test_only_listed_languages_and_named_branches_are_accepted(self):
        for bad in ("fr", "zh", "zh-hans", "", None, 1, ["en"], "zh-Hans\n"):
            with self.assertRaises(InvalidSupport, msg=repr(bad)):
                SupportRequest({**example(), "locale": bad})
        raw = example()  # its branches are named for no real map
        self.assertEqual(200, answer(raw)[0])
        with self.assertRaises(InvalidSupport):  # refused before a provider is asked, never half translated
            answer({**raw, "locale": "zh-Hans"})

    def test_one_game_keeps_one_language(self):
        service, raw = SupportService(SimulationProvider()), cedar("request_round2.json", locale="zh-Hans")
        first = service.answer(raw)
        self.assertEqual(first, service.answer(raw))
        with self.assertRaises(Refused) as refused:
            service.answer({**raw, "locale": "en"})
        self.assertEqual((409, "game_changed"), (refused.exception.status, refused.exception.code))

    def test_every_text_is_checked_at_start(self):
        for ruleset in (ESTIMATES.ruleset, OBSERVATION.ruleset):
            for locale in LOCALES:
                self.assertIsNotNone(words(locale, ruleset))


if __name__ == "__main__":
    unittest.main()
