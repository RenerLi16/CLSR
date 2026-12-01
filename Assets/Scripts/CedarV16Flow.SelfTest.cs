#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CLSR.Simulation;
using UnityEngine;

// Development self-test for the alternative mode. Plays one whole v16 trial through the same
// action methods the buttons call (one action per frame, like real clicks), and checks: only the
// v16 controller exists; private turns start clean; votes spend nothing; aggregation; the support
// message; commit-once; scouting charge; day-by-day replay with no extra dispatch; final rescues
// against the reference. Start it from the Editor (Play Mode) with CedarV16Flow.RunSelfTest(...).
public sealed partial class CedarV16Flow
{
    public sealed class SelfTestVote
    {
        public string Tag;
        public bool Scout;
        public int Confidence = 60;
        public SelfTestVote(string tag, bool scout, int confidence = 60) { Tag = tag; Scout = scout; Confidence = confidence; }
    }

    public sealed class SelfTestScript
    {
        public string Name = "";
        public CedarV16Trial Trial;
        public int Seed = 7;
        public bool Shuffle = true;
        public int Condition = 2;
        public SelfTestVote[] Round1;
        public SelfTestVote[] Round2;
        /// <summary>Null: the captain confirms the second-round result.</summary>
        public bool? CaptainScout;
        public string CaptainTag;
        public int ExpectRescued;
        public string ExpectScheduleShort;
        public bool ExpectScout;
    }

    public static string SelfTestReport = "";
    public static bool SelfTestDone;
    public static int SelfTestFailures;
    private static SelfTestScript queuedScript;
    private readonly StringBuilder testLog = new StringBuilder();
    private int testFailures;

    /// <summary>Queues a scripted run; it starts as soon as the next v16 Cedar scene is ready.</summary>
    public static void RunSelfTest(SelfTestScript script)
    {
        queuedScript = script;
        SelfTestReport = "";
        SelfTestDone = false;
        SelfTestFailures = 0;
        Pending = new RunRequest
        {
            Trial = script.Trial, Seed = script.Seed, Shuffle = script.Shuffle,
            Condition = script.Condition, SkipTimers = true
        };
    }

    private void Update()
    {
        if (queuedScript != null && scenario != null && scenario.IsReady && step == Step.Setup)
        {
            SelfTestScript script = queuedScript;
            queuedScript = null;
            StartCoroutine(SelfTest(script));
        }
    }

    private void Expect(bool ok, string what)
    {
        if (!ok) testFailures++;
        testLog.AppendLine((ok ? "PASS " : "FAIL ") + what);
        if (ok) Debug.Log("[v16 self-test] PASS " + what); else Debug.LogWarning("[v16 self-test] FAIL " + what);
    }

    private IEnumerator SelfTest(SelfTestScript script)
    {
        testLog.Clear();
        testFailures = 0;
        testLog.AppendLine("== " + script.Name);
        yield return null;
        Expect(FindAnyObjectByType<ReviewStudyFlow>() == null, "no standard review flow / Lite dispatch board exists in this mode");
        Expect(GameModes.Current == GameMode.CedarV16, "mode carried into the Cedar scene");
        Expect(!scenario.Simulation.GameOver && scenario.Simulation.History.Count == 0, "fresh simulation before setup");

        BeginTrial();
        yield return null;
        Expect(step == Step.Brief, "setup -> brief");
        Expect(trial == script.Trial && deck.Count == (trial == CedarV16Trial.NeedProbe ? 3 : 2),
            "deterministic trial " + CedarV16.Code(trial) + " with " + deck.Count + " cards");
        Expect(scenario.Simulation.Pool == 6 && scenario.Spec.Reports.Count == 0 && scenario.Spec.DailyCap == 5 &&
               scenario.Spec.MaxExpeditions == 2, "v16 field: pool 6, cap 5, 2 expeditions, no day-1 report");
        testLog.AppendLine("     letters " + deck.Describe());
        Expect(!FinishBrief(), "cannot leave the brief before the budget check");
        AnswerBudget(11, 10);
        yield return null;
        Expect(FinishBrief(), "budget check answered -> observations");

        for (int r = 1; r <= 2; r++)
        {
            SelfTestVote[] plan = r == 1 ? script.Round1 : script.Round2;
            for (int p = 0; p < 3; p++)
            {
                Expect(step == Step.Handoff && player == p && round == r, "round " + r + ": hand-off to Player " + (p + 1));
                Expect(!MapVisible, "hand-off screen hides the map and every previous screen");
                TakeDevice();
                yield return null;
                if (r == 1)
                {
                    Expect(step == Step.Sighting || (Lookout == null && step == Step.Observation), "Player " + (p + 1) + " gets a private telescope look");
                    if (step == Step.Sighting)
                    {
                        Expect(sighting != null && sighting.IsActive && sighting.NodeId == ObservationFor(p).Site,
                            "sighting aimed at " + ObservationFor(p).Site);
                        yield return new WaitForSecondsRealtime(.5f);
                        SkipSighting();
                    }
                    yield return null;
                    Expect(step == Step.Observation, "private read shown after the look");
                    FinishObservation();
                    yield return null;
                }
                Expect(step == Step.Vote, "vote screen");
                Expect(draft != null && draft.Letter < 0 && draft.Scout == null && inspectLetter < 0,
                    "vote starts empty: no previous player's selection is visible");
                int poolBefore = scenario.Simulation.Pool;
                int letter = deck.LetterOfTag(plan[p].Tag);
                SetDraft(letter, plan[p].Scout, plan[p].Confidence);
                bool first = SubmitVote();
                bool repeat = SubmitVote();
                Expect(first && !repeat, "vote submitted once (repeat ignored)");
                Expect(scenario.Simulation.Pool == poolBefore && scenario.Simulation.History.Count == 0,
                    "a vote spends nothing and dispatches nobody");
                yield return null;
            }

            CedarV16Vote[] cast = r == 1 ? votes1 : votes2;
            CedarV16Tally tally = CedarV16.Aggregate(cast, deck.Count);
            if (r == 1)
            {
                Expect(step == Step.Tentative, "round 1 -> tentative decision");
                Expect(tally1.Letter == tally.Letter && tally1.Scout == tally.Scout, "tentative = reference aggregation");
                testLog.AppendLine("     tentative " + TallyLine(tally1) + " " + TallyCounts(tally1));
                Expect(ShowSupport(), "support message shown");
                string letterName = CedarV16Deck.LetterName(tally1.Letter);
                Expect(supportFlags.Count == 0, "support message passes the checks: " + string.Join(",", supportFlags));
                Expect(supportText.Contains("Plan " + letterName), "support message names the actual tentative card (Plan " + letterName + ")");
                Expect(!supportText.Contains("21") && !supportText.Contains("NEED") && !supportText.Contains("safe2") &&
                       !supportText.Contains("safe3") && !supportText.Contains("S14") && !supportText.Contains("S11"),
                    "no hidden total or internal labels in the message");
                testLog.AppendLine("     message [" + supportTitle + "] " + supportText);
                yield return null;
                Expect(FinishSupport(), "message closed -> discussion");
                yield return null;
                Expect(StartSecondVotes(), "discussion -> second votes");
                yield return null;
            }
            else
            {
                Expect(step == Step.Captain, "round 2 -> captain");
                Expect(captainLetter == tally.Letter && captainScout == tally.Scout, "captain screen prefilled with the second-round result");
            }
        }

        string captainTag = script.CaptainTag ?? deck.Card(tally2.Letter).Tag;
        SetCaptain(script.CaptainScout ?? tally2.Scout, deck.LetterOfTag(captainTag));
        Expect(ReviewConsequences() && step == Step.Confirm, "captain -> confirmation of consequences");
        Expect(scenario.Simulation.Pool == 6, "nothing charged before commit");
        bool committedOnce = Commit();
        bool committedTwice = Commit();
        Expect(committedOnce && !committedTwice, "final confirmation resolves exactly once");
        Expect(finalScout == script.ExpectScout, "final scouting choice " + finalScout);
        Expect(scenario.Simulation.Pool == (finalScout ? 5 : 6), "pool after commit: " + scenario.Simulation.Pool);
        Expect(CedarV16.Short(schedule) == script.ExpectScheduleShort, "executed schedule " + CedarV16.Short(schedule));
        if (!finalScout)
            Expect(ReferenceEquals(schedule, deck.Card(finalLetter).Days), "skip scouting runs the selected card's own allocations");
        yield return null;

        for (int day = 1; day <= 3; day++)
        {
            int before = scenario.Simulation.Pool;
            bool ran = RunNextDay();
            bool again = RunNextDay(); // same frame: a repeated click
            Expect(ran && !again && daysRun == day, "day " + day + " runs once per click");
            Expect(scenario.Simulation.Day == (day < 3 ? day + 1 : 3) && (day < 3 || scenario.Simulation.GameOver), "simulation advanced one day");
            int expectSpent = CedarV16.DayPoints(schedule[day - 1]);
            Expect(outcomes[day - 1].PointsSpent == expectSpent, "day " + day + " spent exactly the schedule's " + expectSpent + " points");
            Expect(scenario.Simulation.Pool == before - expectSpent + outcomes[day - 1].PointsArrived, "no scouting charge while advancing");
            yield return null;
        }
        Expect(!RunNextDay(), "no fourth day and no extra dispatch");
        Expect(ShowFinal() && step == Step.Final, "final result");
        Expect(finalRescued == script.ExpectRescued, "rescued " + finalRescued + " (expected " + script.ExpectRescued + ")");
        Expect(finalRescued == reference.Total, "scene replay matches the engine replay");
        Expect(FindAnyObjectByType<ReviewStudyFlow>() == null, "standard board never appeared");
        var types = new HashSet<string>(log.Entries.Select(e => e.Type));
        foreach (string type in new[] { "session_start", "budget_check", "vote", "tentative_decision", "support_shown",
                     "second_round_result", "final_decision", "executed_schedule", "day_resolved", "session_complete" })
            Expect(types.Contains(type), "event log has " + type);
        Expect(!log.ToJsonLines().Contains("\"21\"") && log.ToJsonLines().Contains(CedarV16.Code(trial)),
            "log carries the variant; no total-survivor field");
        testLog.AppendLine(testFailures == 0 ? "ALL PASSED" : testFailures + " FAILED");
        SelfTestFailures = testFailures;
        SelfTestReport = testLog.ToString();
        SelfTestDone = true;
    }
}
#endif
