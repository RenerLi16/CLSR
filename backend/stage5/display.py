"""The words of a support message in each language of the screen.

English is the reviewed text in catalog_*.json. Another language is one file, display_CODE.json
("zh-Hans" is display_zh_Hans.json), with a
template for the same IDs. Both are filled from the same typed values, after the model's choice was
checked. Nothing here reaches a prompt, and nothing falls back to another language: a missing template
or branch name is an error before the first request, or a refused request before any model call."""

import functools
import json
import re
from collections import namedtuple
from pathlib import Path

from .versions import ANSWER_PROFILES, LOCALES, PROFILES, REPORT_PROFILES, SOURCE_LOCALE


RESOURCES = Path(__file__).resolve().parent / "resources"
SLOT = re.compile(r"\{([a-z_]+)\}")


class Slot(namedtuple("Slot", "kind values")):
    """One value of a sentence: what it is and the facts it states, before any language."""

    def __new__(cls, kind, *values):
        return super().__new__(cls, kind, values)


class English:
    question_mark, next_round = "?", "next round"

    def _text(self, profile, part, name):
        from .choices import catalog
        return catalog(profile.ruleset)[part][name]

    def names(self, *names):
        return names[0] if len(names) == 1 else ", ".join(names[:-1]) + " and " + names[-1]

    def branch(self, name):
        return name

    def searched(self, covered, unreached):
        return "every unreached site" if covered == unreached else f"{covered} of the {unreached} unreached sites"

    def opens(self, number):
        return f"{number} more sites"

    def confirmed(self, number):
        return "1 confirmed person remains" if number == 1 else f"{number} confirmed people remain"

    def estimated(self, number):
        return "an estimated 1 person remains" if number == 1 else f"an estimated {number} people remain"

    def left(self, number):
        return "1 site" if number == 1 else f"{number} sites"

    def _fill(self, template, values):
        return template.format(**{name: getattr(self, value.kind)(*value.values) if type(value) is Slot else value
                                  for name, value in values.items()})

    def question(self, profile, question_id, phrasing_id, targets):
        wording = next(w for w in self._text(profile, "questions", question_id)["phrasings"] if w["id"] == phrasing_id)
        return self._fill(wording["text"], {"plan_sites": self.names(*targets) if targets else ""})

    def advice(self, unit, targets, cost, reason, limit):
        opening = f"I recommend {self.names(*targets)} for {cost} {unit}." if targets else "I recommend sending no one this round."
        return " ".join((opening, reason, limit))

    def recommendation(self, profile, targets, cost, reason_id, reason, limit_id, limit):
        opening = (f"I recommend {self.names(*targets)} for {cost} {profile.points}." if targets
                   else "I recommend sending no one this round.")
        return " ".join((opening, self._fill(self._text(profile, "reasons", reason_id)["text"], reason),
                         self._fill(self._text(profile, "limits", limit_id)["text"], limit)))


class Translated(English):
    """A language that comes whole from its display file."""

    def __init__(self, data):
        self._data, self._arg = data, data["arg"]
        self.question_mark, self.next_round = data["question_mark"], data["next_round"]

    def names(self, *names):
        if len(names) == 1:
            return names[0]
        if len(names) == 2:
            return self._arg["pair"].format(a=names[0], b=names[1])
        return self._arg["list"].format(first=names[0], middle=self._data["comma"].join(names[1:-1]), last=names[-1])

    def branch(self, name):
        return self._data["branches"][name]

    def searched(self, covered, unreached):
        return self._arg["all"] if covered == unreached else self._arg["part"].format(covered=covered, unreached=unreached)

    def opens(self, number):
        return self._arg["opens"].format(count=number)

    def _count(self, name, number):
        return self._arg[name + (".one" if number == 1 else ".many")].format(n=number)

    def confirmed(self, number):
        return self._count("people", number)

    def estimated(self, number):
        return self._count("estimate", number)

    def left(self, number):
        return self._count("left", number)

    def question(self, profile, question_id, phrasing_id, targets):
        template = self._data["catalogs"][profile.catalog]["questions"][f"{question_id}.{phrasing_id}"]
        return self._fill(template, {"plan_sites": self.names(*targets) if targets else ""})

    def advice(self, unit, targets, cost, reason, limit):
        direct = self._data["direct"]
        opening = direct["open"].format(targets=self.names(*targets), cost=cost, unit=unit) if targets else direct["none"]
        return self._data["joint"].join((opening, reason, limit))

    def recommendation(self, profile, targets, cost, reason_id, reason, limit_id, limit):
        direct, texts = self._data["direct"], self._data["catalogs"][profile.catalog]
        opening = (direct["open"].format(targets=self.names(*targets), cost=cost, unit=profile.points) if targets
                   else direct["none"])
        return self._data["joint"].join((opening, self._fill(texts["reasons"][reason_id], reason),
                                         self._fill(texts["limits"][limit_id], limit)))


ENGLISH = English()
ARGUMENTS = {"opens": {"count"}, "all": set(), "part": {"covered", "unreached"}, "people.one": set(), "people.many": {"n"},
             "estimate.one": set(), "estimate.many": {"n"}, "left.one": set(), "left.many": {"n"},
             "pair": {"a", "b"}, "list": {"first", "middle", "last"}}
DIRECT_SLOTS = {"open": {"targets", "cost", "unit"}, "none": set()}


def _check(name, found, wanted):
    """Every template is there, and none lost or gained a value."""
    if found.keys() != wanted.keys():
        raise RuntimeError(f"{name}: these entries differ from the English: {sorted(found.keys() ^ wanted.keys())}")
    for key, slots in wanted.items():
        text = found[key]
        if type(text) is not str or not text.strip() or set(SLOT.findall(text)) != slots or re.search(r"[<>\n]", text) \
                or "{" in SLOT.sub("", text) or "}" in SLOT.sub("", text):
            raise RuntimeError(f"{name}: the template {key} is not usable")


@functools.lru_cache(maxsize=None)
def words(locale, ruleset):
    """The checked words of one language for one ruleset."""
    if locale == SOURCE_LOCALE:
        return ENGLISH
    from .choices import catalog
    name = f"display_{locale.replace('-', '_')}.json"
    data = json.loads((RESOURCES / name).read_text(encoding="utf-8"))
    profile = PROFILES[ruleset]
    if data["locale"] != locale or profile.catalog not in data["catalogs"]:
        raise RuntimeError(f"{name} does not match versions.py")
    _check(name, data["arg"], ARGUMENTS)
    _check(name, data["direct"], DIRECT_SLOTS)
    english, shown = catalog(ruleset), data["catalogs"][profile.catalog]
    for part in ("reasons", "limits"):
        _check(name, shown[part], {key: set(SLOT.findall(entry["text"])) for key, entry in english[part].items()})
    wordings = {f"{key}.{w['id']}": w["text"] for key, entry in english["questions"].items() for w in entry["phrasings"]}
    _check(name, shown["questions"], {key: set(SLOT.findall(text)) for key, text in wordings.items()})
    for key, text in shown["questions"].items():
        if not text.endswith(data["question_mark"]) or text.count(data["question_mark"]) != 1 or \
                (data["next_round"] in text) != ("next round" in wordings[key]):
            raise RuntimeError(f"{name}: the question {key} is not usable")
    return Translated(data)


class ReportWords:
    """The words of the v4 and v5 messages in one language: the same three pieces, filled from the same typed values."""

    def __init__(self, language, reasons, questions, limits):
        self._language, self._reasons, self._questions, self._limits = language, reasons, questions, limits

    def message(self, request, insight, picked):
        language, board = self._language, request.board
        values = {}
        for slot in picked["values"]:
            name, sites = slot["name"], slot["sites"]
            values[name] = (slot["number"] if slot["number"] >= 0 else
                            language.branch(board.name[sites[0]]) if name == "branch" else language.names(*sites))
        if picked["limit_id"] is None:
            wording = picked.get("phrasing_id")
            return self._questions[insight.id if wording is None else f"{insight.id}.{wording}"].format(**values)
        return language.advice(request.profile.points, picked["targets"], picked["cost"],
                               self._reasons[insight.id].format(**values), self._limits[picked["limit_id"]].format(**values))


def _whole(catalogs, name):
    """A catalog together with the one it extends."""
    own = catalogs[name]
    earlier = _whole(catalogs, own["extends"]) if "extends" in own else {}
    return {part: {**earlier.get(part, {}), **own[part]} for part in ("reasons", "questions", "limits")}


@functools.lru_cache(maxsize=None)
def report_words(locale, catalog):
    """The checked words of one language and one catalog, v4 or v5."""
    from .insights import question_texts, texts
    insights, limits = texts(catalog)["insights"], texts(catalog)["limits"]
    english = {"reasons": {name: entry["reason"] for name, entry in insights.items()},
               "questions": question_texts(insights), "limits": limits}
    if locale == SOURCE_LOCALE:
        return ReportWords(ENGLISH, **english)
    name = f"display_{locale.replace('-', '_')}.json"
    data = json.loads((RESOURCES / name).read_text(encoding="utf-8"))
    shown = _whole(data["catalogs"], catalog)
    # A catalog may open a recommendation in words of its own. The earlier ones keep the sentence that their games compare.
    data["direct"] = {**data["direct"], **data["catalogs"][catalog].get("direct", {})}
    _check(name, data["arg"], ARGUMENTS)
    unit = DIRECT_SLOTS["open"] if "{unit}" in data["direct"]["open"] else DIRECT_SLOTS["open"] - {"unit"}
    _check(name, data["direct"], {**DIRECT_SLOTS, "open": unit})
    for part, texts_of in english.items():
        _check(name, shown[part], {key: set(SLOT.findall(text)) for key, text in texts_of.items()})
    for key, text in shown["questions"].items():
        if not text.endswith(data["question_mark"]) or text.count(data["question_mark"]) != 1 or \
                (data["next_round"] in text) != ("next round" in english["questions"][key]):
            raise RuntimeError(f"{name}: the question {key} is not usable")
    return ReportWords(Translated(data), **shown)


def can_name(locale, ruleset, branches):
    """Whether a language has a name for each of these branches."""
    if locale == SOURCE_LOCALE:
        return True
    known = report_words(locale, REPORT_PROFILES[ruleset].catalog)._language if ruleset in REPORT_PROFILES and ruleset not in PROFILES else words(locale, ruleset)
    return set(branches) <= known._data["branches"].keys()


def check_all(rulesets, report_rulesets, answer_rulesets):
    """Loads every language once, so a damaged or missing file stops the start and not a game."""
    for locale in LOCALES:
        for ruleset in rulesets:
            words(locale, ruleset)
        for ruleset in report_rulesets:
            report_words(locale, REPORT_PROFILES[ruleset].catalog)
        for ruleset in answer_rulesets:
            report_words(locale, ANSWER_PROFILES[ruleset].catalog)
