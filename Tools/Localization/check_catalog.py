#!/usr/bin/env python3
"""Checks every language catalog against the text in the game's code.

    python3 Tools/Localization/check_catalog.py            check every catalog
    python3 Tools/Localization/check_catalog.py --list     also print each key with its English

English lives in the code, next to the call that shows it: Loc.T("key", "English {0}", value).
Another language is one file, Assets/Resources/CLSRText/<code>.txt. This script reads both and
fails when a key is missing, a value slot was lost, or a key is given two different English texts.
It never changes a file.
"""
import argparse
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SCRIPTS = ROOT / "Assets" / "Scripts"
CATALOGS = ROOT / "Assets" / "Resources" / "CLSRText"
STRING = r'"((?:[^"\\]|\\.)*)"'
KEY = r'"([A-Za-z][\w-]*(?:\.[\w-]+)+)"'
# Loc.T / Loc.TryT / Loc.Template and the (key, English) pairs held in tables.
CALL = re.compile(r'(?:\bLoc\.(?:T|TryT|Template)|(?<![\w.])T)\(\s*' + KEY + r',\s*' + STRING)
PAIR = re.compile(r'[\(\{]\s*' + KEY + r',\s*' + STRING + r'\s*[\)\}]')
# The English of some calls is a constant elsewhere: Loc.T("form.475", CedarSurvey.PrivacyReminder)
NAMED = re.compile(r'\bLoc\.(?:T|TryT)\(\s*' + KEY + r',\s*([A-Za-z_][\w.]*)\s*[,)]')
CONSTANT = re.compile(r'const string (\w+)\s*=\s*' + STRING + r'\s*;')
AUTHORED = re.compile(r'\[' + STRING + r'\]\s*=\s*' + KEY)
ITEM = re.compile(r'Id = "([a-z_]+)"')
OPTION = re.compile(r'\(\s*"([a-z_]+)", ' + STRING)
# What players read instead of a recorded label: new SurveyOption("code", "label", …, screen: "text")
SCREEN = re.compile(r'\(\s*"([a-z_]+)", ' + STRING + r'[^()]*?screen: ' + STRING)
JOIN = re.compile(r'\s*\+\s*' + STRING)
SLOT = re.compile(r'\{(\w+)(?::[^{}]*)?\}')
# Values that only carry English grammar ("people were", "point"): a translation may leave them out.
GRAMMAR = {"practice.confirm.explanation": {"people", "need"}}
# Drawn nowhere: offered only up to cedar_short_v3 and kept so that old records stay readable.
RETIRED = {"proposal_reason.prefer_not_to_answer"}
# Older words for the resource and for the first round. No player reads them, in any language.
OLD_WORDS = re.compile(r"\bEP\b|\bcost(?:s|ing|ly)?\b|\bpractice\b|\b(?:expedition|logistics|available|unspent|unused) points?\b|\bpoints? (?:left|available)\b|\{\} points?\b", re.I)
OLD_CHINESE = re.compile(r"\bEP\b|费用|成本|花费|练习|(?<!地)点数|出动点|教程")
# Only for games of the earlier contracts (v5.* is what new games show), or part of the archived v16 mode.
NOT_DRAWN = re.compile(r"^(?:v2|v3|v4|direct|v16|v16ai|briefing|budget|scout|alternate|setupOld)\.")
FULL_WIDTH = re.compile(r'[０-９]')


def unescape(text):
    return text.replace("\\n", "\n").replace("\\t", "\t").replace('\\"', '"').replace("\\\\", "\\")


def read_catalog(path):
    entries, problems = {}, []
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        if not line.strip() or line.startswith("#"):
            continue
        key, tab, value = line.partition("\t")
        if not tab:
            problems.append(f"{path.name}:{number}: no tab between key and text")
        elif key in entries:
            problems.append(f"{path.name}:{number}: {key} appears twice")
        else:
            entries[key] = value.replace("\\n", "\n")
    return entries, problems


def english_in_code():
    found, problems = {}, []

    def add(key, text, where):
        text = unescape(text)
        if key in found and found[key][0] != text:
            problems.append(f"{where}: {key} has another English text than {found[key][1]}")
        found.setdefault(key, (text, where))

    for path in sorted(SCRIPTS.rglob("*.cs")):
        if path.parent.name == "Dev":
            continue  # drivers for the developer: nothing a player reads
        source = path.read_text(encoding="utf-8")
        where = str(path.relative_to(ROOT))
        for match in CALL.finditer(source):
            text, end = match[2], match.end()
            while more := JOIN.match(source, end):  # a template written over several lines
                text, end = text + more[1], more.end()
            add(match[1], text, where)
        if path.name == "AuthoredText.cs":
            # stored texts are keys; a few are shown in other words, which the (key, text) pairs of the same file hold
            shown = {match[1] for match in PAIR.finditer(source)}
            for match in AUTHORED.finditer(source):
                if match[2] not in shown:
                    add(match[2], match[1], where)
        for match in PAIR.finditer(source):
            if not source[:match.start()].endswith(("Loc.T", "Loc.TryT", "Loc.Template")):
                add(match[1], match[2], where)
    constants, named = {}, []
    for path in sorted(SCRIPTS.rglob("*.cs")):
        source = path.read_text(encoding="utf-8")
        constants.update((match[1], match[2]) for match in CONSTANT.finditer(source))
        named += [(match[1], match[2].split(".")[-1], str(path.relative_to(ROOT))) for match in NAMED.finditer(source)]
    for key, name, where in named:
        if name in constants:
            add(key, constants[name], where)
        else:
            problems.append(f"{where}: the English for {key} cannot be found ({name})")
    # Survey keys are the question and option codes, which are also what the CSV stores.
    where, item = "Assets/Scripts/Core/Questionnaire.cs", None
    source = (ROOT / where).read_text(encoding="utf-8")
    start = source.index("Items = new[]")
    for block in ITEM.split(source[start:source.index("PreviousPreview", start)])[1:]:
        if item is None:
            item = block
            continue
        text = re.search(r"Text = " + STRING, block)
        add(item, text[1], where)
        shown = {match[1]: match[3] for match in SCREEN.finditer(block)}
        for option in OPTION.finditer(block):
            if f"{item}.{option[1]}" not in RETIRED:
                add(f"{item}.{option[1]}", shown.get(option[1], option[2]), where)
        item = None
    support_text(add)
    return found, problems


def support_text(add):
    """The support messages: the game checks each one against these templates before it shows it."""
    resources = ROOT / "backend" / "stage5" / "resources"
    for prefix, name in (("v2", "catalog_v1.json"), ("v3", "catalog_v2.json")):
        data = json.loads((resources / name).read_text(encoding="utf-8"))
        for entry in data["questions"]:
            for wording in entry["phrasings"]:
                add(f"{prefix}.questions.{entry['id']}.{wording['id']}", wording["text"], name)
        for part in ("reasons", "limits"):
            for entry in data[part]:
                add(f"{prefix}.{part}.{entry['id']}", entry["text"], name)
    # cedar-catalog-3 and -4 are what the service still tells games that were made with the v4 contract.
    for name in ("catalog_v3.json", "catalog_v4.json"):
        data = json.loads((resources / name).read_text(encoding="utf-8"))
        for entry in data["insights"]:
            add(f"v4.reasons.{entry['id']}", entry["reason"], name)
            add(f"v4.questions.{entry['id']}", entry["question"], name)
        for entry in data["limits"]:
            add(f"v4.limits.{entry['id']}", entry["text"], name)
    # cedar-catalog-5: the game holds the same English in SupportText.cs, so a difference between the two is reported here.
    name = "catalog_v5.json"
    data = json.loads((resources / name).read_text(encoding="utf-8"))
    add("v5.open", "I recommend {targets} for {cost} LP.", "display.py")
    add("direct.open", "I recommend {targets} for {cost} {unit}.", "display.py")  # what the earlier catalogs still use
    for entry in data["insights"]:
        add(f"v5.reasons.{entry['id']}", entry["reason"], name)
        for wording, text in entry["questions"].items():
            add(f"v5.questions.{entry['id']}.{wording}", text, name)
    for entry in data["limits"]:
        add(f"v5.limits.{entry['id']}", entry["text"], name)


def check_service(code, entries, found):
    """The service and the game must hold the same text, or the game would refuse a correct message."""
    name = f"display_{code.replace('-', '_')}.json"
    path = ROOT / "backend" / "stage5" / "resources" / name
    if not path.exists():
        return [f"backend/stage5/resources/{name} is missing"]
    data, problems = json.loads(path.read_text(encoding="utf-8")), []

    def same(key, text):
        if entries.get(key) != text:
            problems.append(f"{name}: {key} differs from the game's catalog")

    for key in ("open", "none"):
        same("direct." + key, data["direct"][key])
    same("v5.open", data["catalogs"]["cedar-catalog-5"]["direct"]["open"])
    for key in ("pair", "list"):
        same("arg." + key, data["arg"][key])
    same("list.comma", data["comma"])
    keys = {english: key for key, (english, _) in found.items() if key.startswith(("branch.", "sight.", "setupOld."))}
    for english, text in data["branches"].items():
        same(keys.get(english, english), text)
    for prefix, catalog in (("v2", "cedar-catalog-1"), ("v3", "cedar-catalog-2"), ("v4", "cedar-catalog-3"), ("v4", "cedar-catalog-4"), ("v5", "cedar-catalog-5")):
        for part, texts in data["catalogs"][catalog].items():
            if part in ("extends", "direct"):
                continue
            for key, text in texts.items():
                same(f"{prefix}.{part}.{key}", text)
    return problems


def check(found, name, entries):
    problems = []
    for key, (english, where) in sorted(found.items()):
        if key not in entries:
            problems.append(f"{name}: {key} is missing ({where}): {english[:70]!r}")
            continue
        want, have = set(SLOT.findall(english)), set(SLOT.findall(entries[key]))
        if have - want:
            problems.append(f"{name}: {key} uses unknown value {sorted(have - want)}")
        if want - have - GRAMMAR.get(key, set()):
            problems.append(f"{name}: {key} drops value {sorted(want - have - GRAMMAR.get(key, set()))}")
        if english.count("**") != entries[key].count("**"):
            problems.append(f"{name}: {key} has different ** emphasis")
        if FULL_WIDTH.search(entries[key]):
            problems.append(f"{name}: {key} has full-width digits")
    return problems


def check_words(found, name, entries):
    """One word for the resource (LP) and one for the first round, in everything a player reads."""
    problems = []
    for key, (english, where) in sorted(found.items()):
        if NOT_DRAWN.match(key):
            continue
        if old := OLD_WORDS.search(SLOT.sub("{}", english)):
            problems.append(f"{where}: {key} still says {old[0]!r}: {english[:90]!r}")
        if old := OLD_CHINESE.search(SLOT.sub("{}", entries.get(key, ""))):
            problems.append(f"{name}: {key} still says {old[0]!r}: {entries[key][:60]!r}")
    return problems


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--list", action="store_true", help="print every key with its English text")
    parser.add_argument("--unused", action="store_true", help="print catalog entries that no code uses")
    options = parser.parse_args()
    found, problems = english_in_code()
    if options.list:
        for key, (english, _) in sorted(found.items()):
            print(key + "\t" + english.replace("\n", "\\n"))
        return 0
    catalogs = sorted(CATALOGS.glob("*.txt"))
    for path in catalogs:
        entries, bad = read_catalog(path)
        problems += bad + check(found, path.name, entries) + check_service(path.stem, entries, found) + check_words(found, path.name, entries)
        unused = sorted(entries.keys() - found.keys())
        print(f"{path.name}: {len(entries)} entries, {len(found)} used in code, {len(unused)} unused")
        if options.unused:
            print("\n".join("  unused " + key for key in unused))
    for problem in problems:
        print("PROBLEM " + problem)
    print("OK" if catalogs and not problems else f"{len(problems)} problems")
    return 0 if catalogs and not problems else 1


if __name__ == "__main__":
    sys.exit(main())
