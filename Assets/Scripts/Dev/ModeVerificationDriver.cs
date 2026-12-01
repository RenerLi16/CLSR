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
        Check(Application.CanStreamedLevelBeLoaded(GameModes.CedarScene) && Application.CanStreamedLevelBeLoaded(GameModes.BlackridgeScene) &&
              Application.CanStreamedLevelBeLoaded("PrototypeMap"), "Cedar, Blackridge and practice scenes are loadable");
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
        Check(cedar.Spec.TotalPoints == 10 && cedar.Spec.Reports.Count == 1 && cedar.Simulation.Pool == 10,
            "standard Cedar resources restored: pool 10, day-1 intelligence update present");
        yield return Shot("06-one-scene-setup");
        standard.DevStartPractice(2);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && ReviewStudyFlow.ActiveFlow != null &&
                                 ReviewStudyFlow.ActiveFlow.DevPhase == "Practice");
        Check(ReviewStudyFlow.DevOrder.SequenceEqual(new[] { "CedarValley" }) && ReviewStudyFlow.DevSessionMode == "one_scene_game",
            "session scenario list is Cedar Valley only");
        Check(ReviewStudyFlow.ActiveFlow.DevRunPractice(), "existing practice dispatch runs");
        ReviewStudyFlow.ActiveFlow.DevStartScenario();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && ReviewStudyFlow.ActiveFlow != null &&
                                 ReviewStudyFlow.ActiveFlow.DevPhase == "Observe");
        standard = ReviewStudyFlow.ActiveFlow;
        Note("header: " + standard.DevProgressText);
        Check(standard.DevProgressText.Contains("scored scenario") && !standard.DevProgressText.Contains("of 2"), "no \"of 2\" text");
        Check(standard.DevUsesTelescope, "normal telescope flow in Cedar");
        Check(FindAnyObjectByType<RescueGameController>().LogisticsRemaining == 10, "original 10 LP pool");
        yield return Shot("07-one-scene-cedar");
        int free = standard.DevOpenDiscussBoard();
        Check(free == 5, "free allocation available on the standard board (" + free + " LP assignable today)");
        yield return null;
        yield return Shot("08-one-scene-free-allocation");
        Check(standard.DevFinishScenario(SimplePlans()), "three daily dispatches resolve with daily progression");
        Check(standard.DevScenarioResultAction == "Finish walkthrough", "scenario result offers only \"" + standard.DevScenarioResultAction + "\"");
        standard.DevContinueAfterScenario();
        yield return null;
        Check(standard.DevPhase == "Complete", "session completes after Cedar");
        Check(!loaded.Contains(GameModes.BlackridgeScene), "Blackridge never loaded (scenes: " + string.Join(",", loaded) + ")");
        yield return Shot("09-one-scene-complete");
        yield return ToMenu();

        // ---------------------------------------------------------------- Full Game
        report.AppendLine("== Full Game");
        loaded.Clear();
        yield return Launch(0);
        standard = ReviewStudyFlow.ActiveFlow;
        standard.DevStartPractice(3);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && ReviewStudyFlow.ActiveFlow?.DevPhase == "Practice");
        string[] order = ReviewStudyFlow.DevOrder;
        Note("scenario order: " + string.Join(",", order));
        Check(order.Length == 2 && order.Contains("CedarValley") && order.Contains("BlackridgeStorm"), "both scored scenarios in the session");
        ReviewStudyFlow.ActiveFlow.DevRunPractice();
        ReviewStudyFlow.ActiveFlow.DevStartScenario();
        for (int i = 0; i < 2; i++)
        {
            string expected = order[i];
            yield return Until(() => SceneManager.GetActiveScene().name == expected && ReviewStudyFlow.ActiveFlow?.DevPhase == "Observe");
            standard = ReviewStudyFlow.ActiveFlow;
            Note("header: " + standard.DevProgressText);
            Check(standard != null && standard.DevProgressText.Contains("scenario " + (i + 1) + " of 2"), expected + " reached as scenario " + (i + 1) + " of 2");
            if (i == 0) yield return Shot("10-full-game-first-scenario");
            Check(standard.DevFinishScenario(SimplePlans()), expected + " plays its three days");
            Check(standard.DevScenarioResultAction == (i == 0 ? "Start the next scenario" : "Finish walkthrough"), "result button: " + standard.DevScenarioResultAction);
            standard.DevContinueAfterScenario();
        }
        yield return null;
        Check(ReviewStudyFlow.ActiveFlow?.DevPhase == "Complete", "Full Game completes after both scenarios");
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

    private static CedarV16Flow.SelfTestVote V(string tag, bool scout, int confidence = 60) =>
        new CedarV16Flow.SelfTestVote(tag, scout, confidence);

    private static List<List<ExpeditionAssignment>> SimplePlans()
    {
        var scenario = FindAnyObjectByType<ScenarioController>();
        string root = scenario.CurrentScenario.nodes.First(n => n.parentNodeId == "Camp").nodeId;
        var plans = new List<List<ExpeditionAssignment>>();
        for (int day = 0; day < 3; day++)
            plans.Add(new List<ExpeditionAssignment> { new ExpeditionAssignment { targetNodeId = root, assignedGroups = 1 } });
        return plans;
    }
}
#endif
