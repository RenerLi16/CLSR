#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Screen tour for the UI pass: walks every mode through representative screens (menu, setup,
/// practice, observation, handoff, telescope, private forms, dispatch with a destination selected,
/// support message, results, three-dispatch board, every v16 step) at several window sizes, using the same
/// actions the buttons call. Started by Tools > CLSR Modes > Capture UI Tour (Editor).
/// Output: Logs/clsr-ui-&lt;tag&gt;/&lt;W&gt;x&lt;H&gt;/NN-name.png plus a log of what was shown.
/// </summary>
public sealed class UiCaptureDriver : MonoBehaviour
{
    private static readonly Vector2Int[] Sizes = { new(960, 600), new(1280, 720), new(1920, 1080) };
    private string root, folder, tag;
    private readonly List<string> log = new List<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
#if UNITY_EDITOR
        string requested = UnityEditor.SessionState.GetString("CLSR.UiCapture.Tag", "");
        if (string.IsNullOrEmpty(requested)) return;
        UnityEditor.SessionState.EraseString("CLSR.UiCapture.Tag");
        var go = new GameObject("UI Capture Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<UiCaptureDriver>().tag = requested;
#endif
    }

    private void Start()
    {
        Application.runInBackground = true; // keep ticking while the Editor window is not in front
        root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "clsr-ui-" + tag));
        StartCoroutine(Run());
    }

    private static IEnumerator Until(Func<bool> condition, float seconds = 30f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }

    private IEnumerator Frames(int n = 3)
    {
        for (int i = 0; i < n; i++) yield return null;
    }

    private IEnumerator Shot(string name)
    {
        yield return Frames(3);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
        yield return null;
        string state = ReviewStudyFlow.ActiveFlow != null ? "standard:" + ReviewStudyFlow.ActiveFlow.DevPhase :
            CedarV16Flow.Active != null ? "v16:" + CedarV16Flow.Active.StepName : SceneManager.GetActiveScene().name;
        log.Add(name + "  [" + state + "]");
    }

    private IEnumerator ToMenu()
    {
        GameModes.ReturnToMenu();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        yield return Frames(2);
    }

    private IEnumerator Launch(GameMode mode)
    {
        if (mode == GameMode.FullGame) FindAnyObjectByType<StartMenuController>().StartGame(true); // the researcher setup has the settings these checks press
        else GameModes.Start(mode);
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene &&
                                 (CedarV16Flow.Active != null || ReviewStudyFlow.ActiveFlow != null));
        yield return Frames(4);
    }

    private static ReviewStudyFlow Std => ReviewStudyFlow.ActiveFlow;

    private IEnumerator WaitPhase(string phase, string scene = null) =>
        Until(() => Std != null && Std.DevPhase == phase && (scene == null || SceneManager.GetActiveScene().name == scene));

    private IEnumerator Run()
    {
        yield return Until(() => FindAnyObjectByType<StartMenuController>() != null);
        foreach (Vector2Int size in Sizes)
        {
#if UNITY_EDITOR
            UnityEditor.PlayModeWindow.SetCustomRenderingResolution((uint)size.x, (uint)size.y, "CLSR " + size.x + "x" + size.y);
#endif
            yield return Frames(6);
            folder = Path.Combine(root, size.x + "x" + size.y);
            Directory.CreateDirectory(folder);
            log.Add("== " + size.x + "x" + size.y + " (Screen " + Screen.width + "x" + Screen.height + ")");
            yield return Tour();
        }
        File.WriteAllLines(Path.Combine(root, "tour.txt"), log);
        Debug.Log("[ui capture] done: " + root);
#if UNITY_EDITOR
        UnityEditor.EditorApplication.ExitPlaymode();
#endif
    }

    private IEnumerator Tour()
    {
        yield return Shot("01-menu");

        // ---------------- Full Game setup
        yield return Launch(GameMode.FullGame);
        yield return Shot("02-full-game-setup");
        yield return ToMenu();

        // ---------------- One Scene Game: the whole standard path
        yield return Launch(GameMode.OneScene);
        yield return Shot("03-standard-setup");
        Std.DevStartPractice(2);
        yield return WaitPhase("Observe", "PrototypeMap");
        yield return Shot("04-practice-board");
        Std.DevRunPractice();
        yield return Shot("06-practice-result");
        Std.DevStartScenario();
        yield return WaitPhase("Observe", GameModes.CedarScene);
        yield return Shot("07-cedar-observe");
        Std.DevStartJudgments();
        yield return Shot("08-telescope-handoff");
        Std.DevTelescopeReady();
        Std.DevSelectNode("W2");
        yield return Shot("09-telescope-select");
        Std.DevBeginSighting("W2");
        yield return WaitViewing(() => Std.DevSightingViewing);
        yield return Shot("10-telescope-view");
        Std.DevEndSighting();
        yield return Shot("11a-count-prompt");
        Std.DevReport(1);
        Std.DevLoseLook();
        Std.DevLoseLook();
        Std.DevOpenForm();
        yield return Shot("11-private-form");
        Std.DevFillInitial("R3");
        yield return Shot("12-private-form-answered");
        Std.DevGoDiscuss();
        yield return Shot("13-discuss-board");
        Std.DevSelectDestination("W3");
        Std.DevToggleDestination("W3");
        Std.DevSelectDestination("W4");
        yield return Shot("14-dispatch-destination");   // W4 adds 2 to the W3 draft: over the round-1 balance
        Std.DevToggleDestination("W3");                 // four-round run: a plan that fits round 1's 2 points
        Std.DevToggleDestination("W1");
        Std.DevToggleDestination("C1");
        yield return Shot("15-dispatch-saved");
        Std.DevAdvanceBoard();
        yield return Until(() => Std.DevPhase == "Intervention");
        yield return Shot("16-support-message");
        Std.DevContinueIntervention();
        yield return Shot("17-reconsider");
        Std.DevToFinalPlan();
        yield return Shot("18-final-plan");
        Std.DevAdvanceBoard();
        yield return Shot("19-form-handoff");
        Std.DevOpenForm();
        yield return Shot("20-pre-outcome-form");
        Std.DevFinishPreOutcomes();
        yield return Shot("21-day-result");
        Std.DevAdvanceBoard();
        Std.DevOpenForm();
        Std.DevFillPostOutcome();
        yield return Shot("22-post-outcome-form");
        Std.DevFinishPostOutcomes();
        yield return Shot("23-after-day-1");
        Std.DevFinishScenario(SimplePlans());
        yield return Shot("24-scenario-result");
        Std.DevContinueAfterScenario();
        yield return Shot("25-standard-complete");
        yield return ToMenu();

        // ---------------- Full Game: three dispatches in one round (Blackridge is no longer a participant map)
        yield return Launch(GameMode.FullGame);
        Std.DevStartPractice(3);
        yield return WaitPhase("Observe", "PrototypeMap");
        Std.DevRunPractice();
        Std.DevStartScenario();
        yield return WaitPhase("Observe", GameModes.CedarScene);
        Std.DevGoDiscuss();
        foreach (string id in new[] { "W3", "R3", "C2" }) Std.DevToggleDestination(id);
        yield return Shot("26-three-dispatch-board");
        Std.DevSelectDestination("W4");
        yield return Shot("27-inspector-marginal");
        yield return ToMenu();

        // ---------------- Alternative, three cards, Constructive Dissent
        CedarV16Flow.Pending = new CedarV16Flow.RunRequest { Trial = CedarV16Trial.NeedProbe, Seed = 7, Condition = 3, SkipTimers = true };
        yield return Launch(GameMode.CedarV16);
        CedarV16Flow flow = CedarV16Flow.Active;
        yield return Shot("30-v16-setup");
        flow.BeginTrial();
        yield return Shot("31-v16-brief");
        flow.AnswerBudget(11, 10);
        flow.FinishBrief();
        yield return Shot("32-v16-handoff");
        flow.TakeDevice();
        yield return WaitViewing(() => flow.DevSightingViewing);
        yield return Shot("33-v16-telescope");
        flow.SkipSighting();
        yield return Shot("34-v16-observation");
        flow.FinishObservation();
        yield return Shot("35-v16-vote-3card-empty");
        int safe = flow.Deck.LetterOfTag("safe");
        flow.SetDraft(safe, null, 50);
        yield return Shot("36-v16-vote-3card-plan-only");
        flow.SetDraft(safe, false, 70);
        yield return Shot("37-v16-vote-3card-complete");
        flow.SubmitVote();
        for (int p = 1; p < 3; p++)
        {
            yield return null;
            flow.TakeDevice();
            yield return new WaitForSecondsRealtime(.3f);
            flow.SkipSighting();
            flow.FinishObservation();
            flow.SetDraft(flow.Deck.LetterOfTag(p == 1 ? "safe" : "safe2"), p == 2, 60);
            yield return null;
            flow.SubmitVote();
        }
        yield return Shot("38-v16-tentative");
        flow.ShowSupport();
        yield return Shot("39-v16-support-dissent");
        flow.FinishSupport();
        yield return Shot("40-v16-discussion");
        flow.StartSecondVotes();
        yield return Shot("41-v16-handoff-round2");
        for (int p = 0; p < 3; p++)
        {
            flow.TakeDevice();
            flow.SetDraft(safe, p < 2, 60);
            yield return null;
            if (p == 0) yield return Shot("42-v16-second-vote");
            flow.SubmitVote();
            yield return null;
        }
        yield return Shot("43-v16-captain");
        flow.SetCaptain(true, safe);
        flow.ReviewConsequences();
        yield return Shot("44-v16-confirm-scout");
        flow.BackToCaptain();
        flow.SetCaptain(false, safe);
        flow.ReviewConsequences();
        yield return Shot("45-v16-confirm-skip");
        flow.Commit();
        yield return Shot("46-v16-schedule");
        flow.RunNextDay();
        yield return Shot("47-v16-day1");
        flow.RunNextDay();
        yield return null;
        flow.RunNextDay();
        yield return Shot("48-v16-day3");
        flow.ShowFinal();
        yield return Shot("49-v16-final");
        yield return ToMenu();

        // ---------------- Alternative, two cards, No AI (equal prominence of the neutral recap)
        CedarV16Flow.Pending = new CedarV16Flow.RunRequest { Trial = CedarV16Trial.NoNeedProbe, Seed = 5, Condition = 1, SkipTimers = true };
        yield return Launch(GameMode.CedarV16);
        flow = CedarV16Flow.Active;
        flow.BeginTrial();
        flow.AnswerBudget(11, 10);
        flow.FinishBrief();
        for (int p = 0; p < 3; p++)
        {
            yield return null;
            flow.TakeDevice();
            yield return new WaitForSecondsRealtime(.3f);
            flow.SkipSighting();
            flow.FinishObservation();
            flow.SetDraft(flow.Deck.LetterOfTag("bet"), p == 0, 65);
            yield return null;
            if (p == 0) yield return Shot("50-v16-vote-2card");
            flow.SubmitVote();
        }
        yield return null;
        flow.ShowSupport();
        yield return Shot("51-v16-support-noai");
        yield return ToMenu();
    }

    private static List<List<ExpeditionAssignment>> SimplePlans()
    {
        var scenario = FindAnyObjectByType<ScenarioController>();
        string node = scenario.CurrentScenario.nodes.First(n => n.parentNodeId == "Camp").nodeId;
        var plans = new List<List<ExpeditionAssignment>>();
        for (int day = 0; day < scenario.Spec.TotalDays; day++)
            plans.Add(new List<ExpeditionAssignment> { new ExpeditionAssignment { targetNodeId = node, assignedGroups = 1 } });
        return plans;
    }

    // wait until the sighting reaches its viewing stage so the clock and focus instruction are on screen
    private static System.Collections.IEnumerator WaitViewing(System.Func<bool> viewing)
    {
        float until = Time.realtimeSinceStartup + 12f;
        while (!viewing() && Time.realtimeSinceStartup < until) yield return null;
        yield return new WaitForSecondsRealtime(1.2f);
    }
}
#endif
