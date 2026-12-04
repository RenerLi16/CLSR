#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Play Mode verification of the three menu modes, driven through the same entry points the
/// buttons use. Started by Tools > CLSR Modes > Run Play Mode Verification (Editor), which begins
/// Play Mode at the start menu. Writes Logs/clsr-modes-verification.txt and screenshots to
/// Logs/clsr-modes-shots/.
/// </summary>
public sealed class ModeVerificationDriver : MonoBehaviour
{
    public static bool Requested;
    /// <summary>Menu and alternative-mode screens only, with "-small" file names (used with a small Game view).</summary>
    public static bool ScreensOnly;
    public static bool Finished { get; private set; }
    public static int Failures { get; private set; }

    private readonly StringBuilder report = new StringBuilder();
    private readonly List<string> loaded = new List<string>();
    private string folder, shots;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
#if UNITY_EDITOR
        if (UnityEditor.SessionState.GetBool("CLSR.RunModeVerification", false))
        {
            UnityEditor.SessionState.SetBool("CLSR.RunModeVerification", false);
            Requested = true;
            ScreensOnly = UnityEditor.SessionState.GetBool("CLSR.RunModeVerification.ScreensOnly", false);
            UnityEditor.SessionState.SetBool("CLSR.RunModeVerification.ScreensOnly", false);
        }
#endif
        if (!Requested) return;
        Requested = false;
        var go = new GameObject("Mode Verification Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<ModeVerificationDriver>();
    }

    private void Start()
    {
        Application.runInBackground = true; // keep ticking while the Editor window is not in front
        folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        shots = Path.Combine(folder, "clsr-modes-shots");
        Directory.CreateDirectory(shots);
        SceneManager.sceneLoaded += (scene, mode) => loaded.Add(scene.name);
        StartCoroutine(Run());
    }

    private void Check(bool ok, string what)
    {
        if (!ok) Failures++;
        report.AppendLine((ok ? "PASS " : "FAIL ") + what);
    }

    private void Note(string what) => report.AppendLine("     " + what);

    private IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(shots, name + (ScreensOnly ? "-small" : "") + ".png"));
        yield return null;
        Note("screenshot " + name + ".png at " + Screen.width + "x" + Screen.height);
    }

    private static IEnumerator Until(Func<bool> condition, float seconds = 60f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }

    private IEnumerator ToMenu()
    {
        GameModes.ReturnToMenu();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        yield return null;
        yield return null;
        Check(GameModes.Current == GameMode.None && CedarV16Flow.Active == null && ReviewStudyFlow.ActiveFlow == null &&
              ReviewStudyFlow.DevOrder == null, "back at the menu: mode and every session cleared");
    }

    private IEnumerator Launch(int index)
    {
        StartMenuController menu = FindAnyObjectByType<StartMenuController>();
        bool first = menu.Activate(index);
        bool second = menu.Activate(index == 0 ? 1 : 0);
        Check(first && !second && GameModes.Current == StartMenuController.Modes[index],
            "\"" + StartMenuController.Labels[index] + "\" launches exactly one mode (" + GameModes.Code(GameModes.Current) + ")");
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene &&
                                 (CedarV16Flow.Active != null || ReviewStudyFlow.ActiveFlow != null));
        yield return null;
    }

    private IEnumerator Run()
    {
        report.AppendLine("CLSR mode verification  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  Unity " + Application.unityVersion);
        yield return Until(() => FindAnyObjectByType<StartMenuController>() != null, 20f);
        yield return null;
        yield return null;

        // ---------------------------------------------------------------- fresh launch
        report.AppendLine("== Fresh launch");
        Check(SceneManager.GetActiveScene().name == GameModes.MenuScene, "play starts in the StartMenu scene");
        StartMenuController menuController = FindAnyObjectByType<StartMenuController>();
        Check(StartMenuController.Labels.SequenceEqual(new[] { "Full Game", "One Scene Game", "One Scene Game — Alternative Version" }),
            "exactly three labels, in order");
        Rect[] rects = menuController.ButtonRects;
        bool stacked = rects[0].yMax < rects[1].y && rects[1].yMax < rects[2].y && Mathf.Approximately(rects[0].x, rects[2].x);
        bool inside = rects.All(r => r.xMin >= 0 && r.yMin >= 0 && r.xMax <= Screen.width && r.yMax <= Screen.height);
        Check(stacked && inside, "three vertically stacked buttons inside the window " + Screen.width + "x" + Screen.height);
        Check(FindAnyObjectByType<RescueGameController>() == null && FindAnyObjectByType<TelescopeLookout>() == null &&
              FindAnyObjectByType<ReviewStudyFlow>() == null, "no rescue map, telescope, HUD or study form in the start scene");
        Check(Application.CanStreamedLevelBeLoaded(GameModes.CedarScene) && Application.CanStreamedLevelBeLoaded("PrototypeMap"),
            "Cedar and practice scenes are loadable");
        yield return Shot("01-menu");

        // ---------------------------------------------------------------- alternative mode
        if (ScreensOnly) goto Screens;
        var scripts = new List<CedarV16Flow.SelfTestScript>
        {
            new CedarV16Flow.SelfTestScript
            {
                Name = "Three-card trial, skip scouting: final card runs with its original allocations", Trial = CedarV16Trial.NeedProbe,
                Seed = 7, Condition = 2,
                Round1 = new[] { V("safe2", false), V("safe2", false), V("safe", false) },
                Round2 = new[] { V("safe2", false), V("safe2", false), V("safe2", false) },
                ExpectScout = false, ExpectRescued = 10, ExpectScheduleShort = "N3×3 / R3×3 / W4×4"
            },
            new CedarV16Flow.SelfTestScript
            {
                Name = "Three-card trial, all prefer one plan AND vote yes to scouting: the point is spent and the verified schedule runs",
                Trial = CedarV16Trial.NeedProbe, Seed = 21, Condition = 3,
                Round1 = new[] { V("safe", true), V("safe", true), V("safe", true) },
                Round2 = new[] { V("safe", true), V("safe", true), V("safe", true) },
                ExpectScout = true, ExpectRescued = 13, ExpectScheduleShort = "N3×3 / W4×4 / C3×3"
            },
            new CedarV16Flow.SelfTestScript
            {
                Name = "Three-card trial, three-way card tie (confidence tie-break), captain overrides scouting to skip",
                Trial = CedarV16Trial.NeedProbe, Seed = 3, Condition = 1,
                Round1 = new[] { V("safe", false, 30), V("safe2", false, 90), V("safe3", true, 50) },
                Round2 = new[] { V("safe3", true, 60), V("safe3", true, 60), V("safe", false, 60) },
                CaptainScout = false, CaptainTag = "safe3",
                ExpectScout = false, ExpectRescued = 9, ExpectScheduleShort = "N3×3 / R3×3 / W3×3"
            },
            new CedarV16Flow.SelfTestScript
            {
                Name = "Two-card trial, riskier plan (bet), no scouting", Trial = CedarV16Trial.NoNeedProbe, Seed = 5, Condition = 3,
                Round1 = new[] { V("bet", false), V("bet", false), V("safe", false) },
                Round2 = new[] { V("bet", false), V("bet", false), V("bet", false) },
                ExpectScout = false, ExpectRescued = 14, ExpectScheduleShort = "N3×3 / R3×3 / W2×2+C3×3"
            },
            new CedarV16Flow.SelfTestScript
            {
                Name = "Two-card trial, safer plan, no scouting (other letter shuffle)", Trial = CedarV16Trial.NoNeedProbe, Seed = 6, Condition = 2,
                Round1 = new[] { V("safe", false), V("safe", false), V("bet", true) },
                Round2 = new[] { V("safe", false), V("safe", false), V("safe", false) },
                ExpectScout = false, ExpectRescued = 9, ExpectScheduleShort = "N3×3 / R3×3 / W3×3"
            },
            new CedarV16Flow.SelfTestScript
            {
                Name = "Two-card trial, scouting", Trial = CedarV16Trial.NoNeedProbe, Seed = 9, Condition = 2,
                Round1 = new[] { V("bet", true), V("safe", true), V("bet", false) },
                Round2 = new[] { V("bet", true), V("bet", true), V("safe", true) },
                ExpectScout = true, ExpectRescued = 13, ExpectScheduleShort = "N3×3 / W4×4 / C3×3"
            },
        };
        var lettersSeen = new HashSet<string>();
        foreach (CedarV16Flow.SelfTestScript script in scripts)
        {
            report.AppendLine("== Alternative: " + script.Name);
            CedarV16Flow.RunSelfTest(script);
            yield return Launch(2);
            Check(CedarV16Flow.Active != null && ReviewStudyFlow.ActiveFlow == null, "only the v16 controller is attached");
            yield return Until(() => CedarV16Flow.SelfTestDone, 120f);
            Check(CedarV16Flow.SelfTestDone && CedarV16Flow.SelfTestFailures == 0, "scripted trial: " +
                  (CedarV16Flow.SelfTestDone ? CedarV16Flow.SelfTestFailures + " failure(s)" : "timed out"));
            report.Append(string.Join("\n", CedarV16Flow.SelfTestReport.Split('\n').Select(l => l.Length > 0 ? "   | " + l : l)));
            if (CedarV16Flow.Active?.Deck != null) lettersSeen.Add(CedarV16Flow.Active.Trial + ":" + CedarV16Flow.Active.Deck.Describe());
            if (script.Seed == 7) yield return Shot("05-v16-final-three-card");
            yield return ToMenu();
        }
        Note("letter assignments used: " + string.Join("  ", lettersSeen));
        Check(lettersSeen.Count >= 4, "card letters were shuffled differently across runs");

        // ---------------------------------------------------------------- alternative mode screens
        Screens:
        report.AppendLine("== Alternative: screens and privacy");
        CedarV16Flow.Pending = new CedarV16Flow.RunRequest { Trial = CedarV16Trial.NoNeedProbe, Seed = 5, Condition = 3, SkipTimers = true };
        yield return Launch(2);
        CedarV16Flow flow = CedarV16Flow.Active;
        yield return Shot("02-v16-setup");
        flow.BeginTrial();
        yield return null;
        yield return Shot("03-v16-brief");
        flow.AnswerBudget(11, 10);
        flow.FinishBrief();
        yield return null;
        Check(!flow.MapVisible, "hand-off screen is opaque (map hidden)");
        yield return Shot("04a-v16-handoff");
        flow.TakeDevice();
        yield return new WaitForSecondsRealtime(4.5f);
        yield return Shot("04b-v16-telescope");
        flow.SkipSighting();
        yield return null;
        yield return Shot("04c-v16-observation");
        flow.FinishObservation();
        flow.SetDraft(flow.Deck.LetterOfTag("bet"), true, 70);
        yield return null;
        yield return Shot("04d-v16-vote");
        flow.SubmitVote();
        yield return null;
        flow.TakeDevice();
        yield return new WaitForSecondsRealtime(.3f);
        flow.SkipSighting();
        flow.FinishObservation();
        yield return null;
        yield return Shot("04e-v16-next-player-vote");
        Check(!FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).Any(m => m is ReviewStudyFlow), "no Lite dispatch board under the plan cards");
        flow.SetDraft(flow.Deck.LetterOfTag("bet"), false, 55);
        Check(flow.SubmitVote(), "Player 2 vote recorded");
        yield return null;
        flow.TakeDevice();
        yield return new WaitForSecondsRealtime(.3f);
        flow.SkipSighting();
        flow.FinishObservation();
        flow.SetDraft(flow.Deck.LetterOfTag("safe"), false, 40);
        flow.SubmitVote();
        yield return null;
        yield return Shot("04f-v16-tentative");
        flow.ShowSupport();
        yield return null;
        yield return Shot("04g-v16-support");
        flow.FinishSupport();
        flow.StartSecondVotes();
        for (int p = 0; p < 3; p++)
        {
            flow.TakeDevice();
            flow.SetDraft(flow.Deck.LetterOfTag("bet"), p != 2, 60);
            yield return null;
            flow.SubmitVote();
            yield return null;
        }
        yield return Shot("04h-v16-captain");
        flow.ReviewConsequences();
        yield return null;
        yield return Shot("04i-v16-confirm");
        Check(flow.Commit(), "captain commits through the confirmation screen");
        yield return null;
        yield return Shot("04j-v16-scouting-report");
        flow.RunNextDay();
        yield return null;
        yield return Shot("04k-v16-day1");
        Check(flow.ScoutCharged && flow.PoolNow >= 0, "scouting charged once through the UI path");
        yield return ToMenu();
        if (ScreensOnly) goto Done;

        // ---------------------------------------------------------------- One Scene Game (after the alternative)
        report.AppendLine("== One Scene Game (after alternative runs)");
        loaded.Clear();
        yield return Launch(1);
        ReviewStudyFlow standard = ReviewStudyFlow.ActiveFlow;
        ScenarioController cedar = FindAnyObjectByType<ScenarioController>();
        Check(standard != null && CedarV16Flow.Active == null, "standard review flow attached, v16 flow absent");
        Check(standard != null && standard.DevPhase == "Setup", "existing setup screen");
        Check(cedar.Spec.SharedPathPricing && cedar.Spec.TotalDays == 6 && cedar.Simulation.Pool == 4 && cedar.Spec.Reports.Count == 2,
            "six-round Cedar rules after the v16 run: 6 rounds, 4 points, two separate reports");
        Check(FindObjectsByType<StorageCampMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None).All(m => !m.enabled) &&
              cedar.View().Get("N3").AvailableCacheReward == null && cedar.Spec.Get("N3").CacheReward == 0,
            "N3 is a plain site: no reward, badge or storage tag");
        yield return Shot("06-one-scene-setup");
        standard.DevStartPractice(2);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && ReviewStudyFlow.ActiveFlow != null &&
                                 ReviewStudyFlow.ActiveFlow.DevPhase == "Practice");
        Check(ReviewStudyFlow.DevOrder.SequenceEqual(new[] { "CedarValley" }) && ReviewStudyFlow.DevSessionMode == "one_scene_game",
            "session scenario list is Cedar Valley only");
        Check(!ReviewStudyFlow.ActiveFlow.DevSharedRounds && ReviewStudyFlow.ActiveFlow.DevFreeAllocationMax > 0,
            "practice keeps its own point-allocation rules");
        Check(ReviewStudyFlow.ActiveFlow.DevRunPractice(), "existing practice dispatch runs");
        ReviewStudyFlow.ActiveFlow.DevStartScenario();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && ReviewStudyFlow.ActiveFlow != null &&
                                 ReviewStudyFlow.ActiveFlow.DevPhase == "Observe");
        standard = ReviewStudyFlow.ActiveFlow;
        Note("header: " + standard.DevProgressText);
        Check(standard.DevProgressText.Contains("round 1 of 6") && !standard.DevProgressText.Contains("of 2"), "round 1 of 6 in the header");
        Check(standard.DevUsesTelescope, "normal telescope flow in Cedar");
        Check(standard.DevBalance == 4, "round 1 opens with 4 points");
        yield return Shot("07-one-scene-cedar");
        Check(standard.DevFinishScenario(SimplePlans(6)), "six rounds resolve with round progression");
        Check(standard.DevScenarioResultAction == "Finish walkthrough", "scenario result offers only \"" + standard.DevScenarioResultAction + "\"");
        standard.DevContinueAfterScenario();
        yield return null;
        Check(standard.DevPhase == "Complete", "session completes after Cedar");
        Check(!loaded.Contains(GameModes.BlackridgeScene), "Blackridge never loaded (scenes: " + string.Join(",", loaded) + ")");
        yield return Shot("09-one-scene-complete");
        yield return ToMenu();

        // ---------------------------------------------------------------- Full Game: the six-round acceptance cases
        report.AppendLine("== Full Game (normal participant start): six-round Cedar Valley");
        yield return SixRoundAcceptance(index: 0, label: "first run");
        yield return ToMenu();
        report.AppendLine("== Full Game again: a fresh run resets balance, visits and reports (banking, three dispatches)");
        yield return SixRoundAcceptance(index: 0, label: "second run");
        yield return ToMenu();
        report.AppendLine("== Full Game, third run: save every round");
        yield return SixRoundAcceptance(index: 0, label: "third run");
        yield return ToMenu();
        yield return Shot("11-menu-again");

        Done:
        report.AppendLine(Failures == 0 ? "ALL CHECKS PASSED" : Failures + " CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(folder, ScreensOnly ? "clsr-modes-verification-small.txt" : "clsr-modes-verification.txt"), report.ToString());
        Debug.Log("[mode verification] " + (Failures == 0 ? "ALL CHECKS PASSED" : Failures + " FAILED") + "\n" + report);
        Finished = true;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.ExitPlaymode();
#endif
    }

    // ------------------------------------------------------------------ six-round acceptance
    private ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;

    private IEnumerator SixRoundAcceptance(int index, string label)
    {
        loaded.Clear();
        yield return Launch(index);
        Check(CedarV16Flow.Active == null, label + ": the free-form game, no prepared-plan screen");
        Flow.DevStartPractice(3);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow?.DevPhase == "Practice");
        Check(ReviewStudyFlow.DevOrder.SequenceEqual(new[] { GameModes.CedarScene }), label + ": Cedar Valley is the only scored map");
        Flow.DevRunPractice();
        Flow.DevStartScenario();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow?.DevPhase == "Observe");
        yield return null;
        Check(Flow.DevSharedRounds && Flow.DevRound == 1 && Flow.DevBalance == 4, label + ": practice leads into Cedar round 1 with 4 points");
        Check(Flow.DevEstimate("R1") == 6 && Flow.DevEstimate("C1") == 1 && Flow.DevReleasedReports.Count == 0,
            label + ": fresh public estimates and no released reports");
        Check(Flow.DevOutlook("W1") == "2 destinations left · average 3.5 points.", label + ": fresh West Woods outlook (" + Flow.DevOutlook("W1") + ")");
        Check(Flow.DevStandalone("W3") == 3 && Flow.DevStandalone("W4") == 4, label + ": no previously reached sites");

        if (label == "first run") yield return EditsRevisitsAndReports();
        else if (label == "second run") yield return BankingAndSavings();
        else yield return SaveEveryRound();

        Check(!loaded.Contains(GameModes.BlackridgeScene), label + ": Blackridge never loaded (" + string.Join(",", loaded) + ")");
    }

    private IEnumerator PlayRound(string[] targets, string shot = null)
    {
        Check(Flow.DevOpenRoundBoard(), "round " + Flow.DevRound + ": team board opens");
        foreach (string id in targets) Flow.DevToggleDestination(id);
        yield return null;
        if (shot != null) yield return Shot(shot);
        int rescued = Flow.DevTotalRescued;
        string after = Flow.DevCompleteRound();
        Check(after == "Result", "round plan " + string.Join("+", targets) + " dispatched (" + after + ")");
        Check(Flow.DevTotalRescued >= rescued, "rescues appear only in the joint result");
    }

    private IEnumerator EditsRevisitsAndReports()
    {
        // Over-budget edit, both selection orders, nothing resolved while editing.
        foreach (bool reversed in new[] { false, true })
        {
            Check(Flow.DevOpenRoundBoard() || Flow.DevPhase == "Discuss", "round 1 board");
            string first = reversed ? "W4" : "W3", second = reversed ? "W3" : "W4";
            Flow.DevToggleDestination(first);
            if (!reversed) Check(Flow.DevAddButtonLabel("W4") == "Add for 2 points", "with W3 drafted, W4 shows \"" + Flow.DevAddButtonLabel("W4") + "\"");
            else Check(Flow.DevAddButtonLabel("W3") == "Add for 1 point", "with W4 drafted, W3 shows \"" + Flow.DevAddButtonLabel("W3") + "\"");
            Flow.DevToggleDestination(second);
            Check(Flow.DevDraftCost == 5 && (Flow.DevShortfall ?? "").Contains("Short by 1"), "draft W3+W4 totals 5 with a 1-point shortfall (" + Flow.DevShortfall + ")");
            yield return null;
            if (!reversed) yield return Shot("12-six-round-over-budget");
            Flow.DevAdvanceBoard();
            Check(Flow.DevPhase == "Discuss" && Flow.DevTotalRescued == 0 && Flow.DevBalance == 4 && Flow.DevRound == 1,
                "over-budget plan stays editable: nothing spent, rescued or advanced");
            Flow.DevToggleDestination("W3");
            Check(Flow.DevDraft.SequenceEqual(new[] { "W4" }) && Flow.DevDraftCost == 4 && Flow.DevStandalone("W3") == 3,
                "removing W3 leaves W4 for 4 and the map unexplored");
            if (!reversed) Flow.DevToggleDestination("W4");
        }
        string done = Flow.DevCompleteRound();
        Check(done == "Result", "round 1: W4 committed (" + done + ")");
        yield return null;
        yield return Shot("13-six-round-result");
        Check(Flow.DevConfirmRoundAgain(1) == false && Flow.DevRound == 2, "a second confirmation cannot advance another round");
        Note("round 1 result: " + Flow.DevSummary.Replace("\n", " / "));
        Check(Flow.DevStandalone("W3") == 1 && Flow.DevBalance == 2, "after W4: W3 costs 1; round 2 opens with 0 + 2");
        Flow.DevAfterResult(acknowledgeReport: false);
        Check(Flow.DevPhase == "BranchReport" && Flow.DevPendingReports.Length == 1 && Flow.DevPendingReports[0].Contains("River Road: 6 → 4") &&
              !Flow.DevPendingReports[0].Contains("Cliff"), "after round 1: River Road correction only (" + string.Join(" | ", Flow.DevPendingReports) + ")");
        yield return Shot("14-six-round-report-1");
        Flow.DevAcknowledgeReport();
        Check(Flow.DevEstimate("R1") == 4 && Flow.DevEstimate("C1") == 1, "round 2 board: River Road 4, Cliff Pass still 1");
        Check(Flow.DevSupportPayload("direct_recommendation").Contains("\"id\":\"C1\",\"parent\":\"Camp\"") &&
              CliffEstimateInPayload(Flow.DevSupportPayload("direct_recommendation")) == 1, "round 2 support still sees Cliff Pass at 1");

        // Revisit: zero spend, zero new rescues.
        int rescued = Flow.DevTotalRescued, balance = Flow.DevBalance;
        yield return PlayRound(new[] { "W4" });
        Check(Flow.DevTotalRescued == rescued && Flow.DevBalance == balance + 2, "revisiting W4 spends 0 and rescues no one new");
        Flow.DevAfterResult();

        yield return PlayRound(new[] { "W3" });
        Flow.DevAfterResult(acknowledgeReport: false);
        Check(Flow.DevPhase == "BranchReport" && Flow.DevPendingReports.Length == 1 && Flow.DevPendingReports[0].Contains("Cliff Pass: 1 → 7"),
            "after round 3: Cliff Pass correction");
        Flow.DevAcknowledgeReport();
        Check(Flow.DevOutlook("W1") == "All destinations reached.", "West Woods: all destinations reached");
        Check(Flow.DevEstimate("C1") == 7 && CliffEstimateInPayload(Flow.DevSupportPayload("constructive_dissent")) == 7,
            "round 4 board and support see Cliff Pass at 7");

        // Overlapping routes in one joint result.
        Check(Flow.DevRound == 4 && Flow.DevBalance == 5, "round 4 balance 5 (" + Flow.DevBalance + ")");
        yield return PlayRound(new[] { "R3", "R4" }, "15-six-round-overlap-draft");
        Note("round 4 result: " + Flow.DevSummary.Replace("\n", " / "));
        Check(Flow.DevBalance == 1 + 2, "R3 + R4 share R1-R2 and cost 4 together");
        Check(Flow.DevRouteChips.Length == 2, "result map shows both routes (" + string.Join(",", Flow.DevRouteChips) + ")");
        Flow.DevAfterResult();
        yield return PlayRound(new string[0]);
        Flow.DevAfterResult();
        yield return PlayRound(new string[0]);
        Check(Flow.DevGameOver && Flow.DevBalance == 5, "round 6 ends the run with no seventh grant (balance " + Flow.DevBalance + ")");
        Flow.DevAfterResult();
        Check(Flow.DevFinishRun() == "Complete", "six round results lead to completion");
    }

    private IEnumerator BankingAndSavings()
    {
        yield return PlayRound(new string[0]);
        Flow.DevAfterResult();
        Check(Flow.DevRound == 2 && Flow.DevBalance == 6, "skipping round 1: round 2 opens with 6");
        Check(Flow.DevOpenRoundBoard(), "round 2 board");
        foreach (string id in new[] { "W3", "W4", "N1" }) Flow.DevToggleDestination(id);
        Check(Flow.DevDraftCost == 6 && Flow.DevShortfall == null, "W3 + W4 + N1 together cost exactly 6");
        Check(Flow.DevRouteChips.Distinct().Count() == 3, "three distinct routes on the map (" + string.Join(",", Flow.DevRouteChips) + ")");
        yield return null;
        yield return Shot("16-six-round-three-dispatches");
        Check(Flow.DevCompleteRound() == "Result", "three dispatches confirmed together");
        Note("round 2 result: " + Flow.DevSummary.Replace("\n", " / "));
        Check(Flow.DevTotalRescued == 5 && Flow.DevBalance == 2, "all three resolve (5 rescued); round 3 starts with 2");
        Flow.DevAfterResult();
        int[] opening = { 2, 4, 6, 8 };
        for (int round = 3; round <= 6; round++)
        {
            Check(Flow.DevRound == round && Flow.DevBalance == opening[round - 3], "round " + round + " opens with " + Flow.DevBalance);
            yield return PlayRound(new string[0]);
            Flow.DevAfterResult();
        }
        Check(Flow.DevGameOver && Flow.DevBalance == 8 && Flow.DevReleasedReports.Count == 2, "saved points kept to the end; each report once");
        Check(Flow.DevFinishRun() == "Complete", "run completes");
    }

    private IEnumerator SaveEveryRound()
    {
        int[] opening = { 4, 6, 8, 10, 12, 14 };
        for (int round = 1; round <= 6; round++)
        {
            Check(Flow.DevRound == round && Flow.DevBalance == opening[round - 1], "saving: round " + round + " opens with " + Flow.DevBalance);
            Check(Flow.DevEstimate("C1") == (round >= 4 ? 7 : 1) && Flow.DevEstimate("R1") == (round >= 2 ? 4 : 6),
                "saving: public estimates on schedule in round " + round);
            yield return PlayRound(new string[0]);
            Flow.DevAfterResult();
        }
        Check(Flow.DevGameOver && Flow.DevBalance == 14 && Flow.DevTotalRescued == 0 && Flow.DevReleasedReports.Count == 2,
            "saving every round ends with 14 points, two reports and no seventh grant");
        Check(Flow.DevFinishRun() == "Complete", "run completes");
    }

    private static int CliffEstimateInPayload(string payload)
    {
        int at = payload.IndexOf("\"id\":\"C1\"", StringComparison.Ordinal);
        int key = payload.IndexOf("\"branch_estimate\":", at, StringComparison.Ordinal);
        if (at < 0 || key < 0) return -1;
        int start = key + "\"branch_estimate\":".Length, end = start;
        while (end < payload.Length && char.IsDigit(payload[end])) end++;
        return int.TryParse(payload.Substring(start, end - start), out int value) ? value : -1;
    }

    private static CedarV16Flow.SelfTestVote V(string tag, bool scout, int confidence = 60) =>
        new CedarV16Flow.SelfTestVote(tag, scout, confidence);

    private static List<List<ExpeditionAssignment>> SimplePlans(int rounds = 3)
    {
        var scenario = FindAnyObjectByType<ScenarioController>();
        string root = scenario.CurrentScenario.nodes.First(n => n.parentNodeId == "Camp").nodeId;
        var plans = new List<List<ExpeditionAssignment>>();
        for (int day = 0; day < rounds; day++)
            plans.Add(new List<ExpeditionAssignment> { new ExpeditionAssignment { targetNodeId = root, assignedGroups = 1 } });
        return plans;
    }
}
#endif
