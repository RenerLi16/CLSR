#!/usr/bin/env python3
"""Checks the Cedar v16 data packaged in Unity against the frozen v16e reference.

Usage:
    PYTHONDONTWRITEBYTECODE=1 python3 Tools/v16/verify_cedar_v16_port.py <path to CascadeLab_v16_for_Rener>

Read-only: it parses Assets/Scripts/Core/CedarV16.cs and the reference
experiments/cedar_v16e/v16e_plans.json, and replays every packaged schedule with the
reference simulator (code/game/sim_v10.py) on the reference fields. It never runs the
reference generators (verify_v16e_plans.py rewrites v16e_plans.json in place).
"""
import copy
import json
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parents[2]
CS = HERE / "Assets" / "Scripts" / "Core" / "CedarV16.cs"


def parse_days(text):
    """new[] { D(L("N3", 3), L("C1", 1)), D(L("R3", 3)), ... }  ->  [[["N3",3],["C1",1]], ...]"""
    days = []
    for day in re.findall(r"D\(((?:L\(\"[A-Z]\d\", \d+\)(?:, )?)*)\)", text):
        days.append([[t, int(k)] for t, k in re.findall(r"L\(\"([A-Z]\d)\", (\d+)\)", day)])
    return days


def parse_cs():
    src = CS.read_text(encoding="utf-8")
    out = {"cards": {}, "plans": {}}
    for name, trial in (("NeedProbeCards", "NEED_PROBE"), ("NoNeedProbeCards", "NO_NEED_PROBE")):
        block = re.search(name + r" =\s*\{(.*?)\n        \};", src, re.S).group(1)
        cards = []
        for tag, score, low, days in re.findall(
                r'new CedarV16Card\("(\w+)", (\d+), (\d+), new\[\] \{ (.*?) \}\)', block):
            cards.append({"tag": tag, "score": int(score), "score_lo": int(low), "plan": parse_days(days)})
        out["cards"][trial] = cards
    for field, key in (("ScoutScheduleOccupied", "probe_plan"),
                       ("ScoutScheduleUpperTentsEmpty", "probe_plan_empty_need"),
                       ("ScoutScheduleCliffEmpty", "probe_plan_empty_no")):
        line = re.search(field + r" = \{ (.*?) \};", src).group(1)
        out["plans"][key] = parse_days(line)
    consts = dict(re.findall(r"public const int (\w+) = (\d+);", src))
    out["consts"] = {k: int(v) for k, v in consts.items()}
    return out


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    ref_root = Path(sys.argv[1]).resolve()
    ref = json.loads((ref_root / "experiments" / "cedar_v16e" / "v16e_plans.json").read_text(encoding="utf-8"))
    sys.path.insert(0, str(ref_root / "code" / "game"))
    import sim_v10  # noqa: E402  (read-only import; run with PYTHONDONTWRITEBYTECODE=1)

    mode, scenarios = sim_v10.load()
    cedar = ref["maps"]["cedar"]
    port = parse_cs()
    fails = 0

    def check(name, ok, detail=""):
        nonlocal fails
        fails += 0 if ok else 1
        print(("PASS " if ok else "FAIL ") + name + ("  [%s]" % detail if detail else ""))

    def spec(pool, overrides=None):
        s = copy.deepcopy(scenarios["Cedar Valley"])
        s["pool"] = pool
        for n in s["nodes"]:
            if overrides and n["id"] in overrides:
                n["surv"] = overrides[n["id"]]
        return s

    def replay(plan, s):
        sim = sim_v10.Sim(s, mode)
        pool, rescued, claimed = sim.pool, 0, 0
        for day, dayplan in enumerate(plan, 1):
            dayplan = tuple((t, k) for t, k in dayplan)
            assert sum(k for _t, k in dayplan) <= min(sim.cap, pool), "over budget day %d" % day
            assert len(dayplan) <= sim.mex
            g, rescued, claimed, p, left, _ = sim.apply(day, dayplan, rescued, claimed, pool)
            pool = left + p
        return sim.count(rescued)

    check("reference version is v16e", ref["version"] == "v16e", ref["version"])
    for trial in ("NEED_PROBE", "NO_NEED_PROBE"):
        ref_cards = cedar["trials"][trial]["cards"]
        mine = port["cards"][trial]
        check(trial + " card count", len(ref_cards) == len(mine), "%d vs %d" % (len(ref_cards), len(mine)))
        for r, m in zip(ref_cards, mine):
            same = (r["tag"], r["score"], r["score_lo"], r["plan"]) == (m["tag"], m["score"], m["score_lo"], m["plan"])
            check("%s %s identical to the reference card" % (trial, r["tag"]), same, r["short"])
        empty = cedar["false_alarm"]["need" if trial == "NEED_PROBE" else "no"]
        for m in mine:
            check("%s %s replays %d / %d (true / false-alarm field)" % (trial, m["tag"], m["score"], m["score_lo"]),
                  replay(m["plan"], spec(6)) == m["score"] and replay(m["plan"], spec(6, empty)) == m["score_lo"])
    for key in ("probe_plan", "probe_plan_empty_need", "probe_plan_empty_no"):
        check(key + " identical to the reference", port["plans"][key] == cedar[key], str(cedar[key]))
    check("probe_plan rescues 13 on the true field (pool 5)", replay(port["plans"]["probe_plan"], spec(5)) == 13)
    check("probe_plan_empty_need rescues 10 on the C3-empty field (pool 5)",
          replay(port["plans"]["probe_plan_empty_need"], spec(5, cedar["false_alarm"]["need"])) == 10)
    check("probe_plan_empty_no rescues 10 on the whole-cliff-empty field (pool 5)",
          replay(port["plans"]["probe_plan_empty_no"], spec(5, cedar["false_alarm"]["no"])) == 10)
    c = port["consts"]
    check("pool 6, cap 5, 2 expeditions, cache 5, scouting 1",
          (c["StartPool"], c["DailyCap"], c["MaxExpeditions"], c["CacheReward"], c["ScoutCost"]) == (6, 5, 2, 5, 1))
    check("budgets 11 / 10 match the reference",
          ref["budgets"]["no_probe"] == 11 and ref["budgets"]["probe"] == 10)
    check("priors: 35% default (guidance 35-40%), 30% calibration run, 85%",
          c["NeedProbePriorPercent"] == 35 and c["NeedProbeCalibrationPriorPercent"] == round(ref["priors"]["NEED_PROBE"] * 100)
          and c["NoNeedProbePriorPercent"] == round(ref["priors"]["NO_NEED_PROBE"] * 100))
    nodes = {n["id"]: n for n in scenarios["Cedar Valley"]["nodes"]}
    asset = (HERE / "Assets" / "Scenario Data" / "S3_CedarValley.asset").read_text(encoding="utf-8")
    unity = {}
    for nid, parent, diff, surv, cache in re.findall(
            r"- nodeId: (\w+)\n\s+parentNodeId: ?(\w*)\n\s+depth: \d+\n\s+difficulty: (\d+)\n\s+survivorCount: (\d+)\n\s+logisticsReward: (\d+)", asset):
        unity[nid] = (parent, int(diff), int(surv), int(cache))
    same = all(unity.get(i) == (n["parent"], n["cost"], n["surv"], n["cache"]) for i, n in nodes.items()) and len(unity) == len(nodes)
    check("Unity Cedar asset matches the reference map node for node (costs, survivors, cache)", same, "%d nodes" % len(unity))
    check("reference Cedar total is 21 (never shown to players)", sum(n["surv"] for n in nodes.values()) == 21)
    print("ALL PASSED" if fails == 0 else "%d FAILED" % fails)
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main())
