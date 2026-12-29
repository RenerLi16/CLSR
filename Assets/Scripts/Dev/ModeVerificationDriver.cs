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
/// Play Mode verification of the participant start screen and development modes. Started by Tools > CLSR Modes > Run Play Mode Verification (Editor), which begins
/// Play Mode at the start menu. Writes its report and screenshots to
/// Logs/CedarRefinement/08/TAG/modes.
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
        folder = CheckOutput.Folder("modes");
        shots = Path.Combine(folder, "shots");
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

    private IEnumerator Launch(GameMode mode)
    {
        if (mode == GameMode.FullGame)
        {
            var menu = FindAnyObjectByType<StartMenuController>();
            bool started = menu.StartGame();
            Check(started && !menu.StartGame() && GameModes.Current == GameMode.FullGame,
                "Start Game launches the participant run once");
        }
        else GameModes.Start(mode);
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
        Rect button = menuController.ButtonRect;
        Check(StartMenuController.ButtonLabel == "Start Game" && button.width > 0 && button.height > 0 &&
              button.xMin >= 0 && button.yMin >= 0 && button.xMax <= Screen.width && button.yMax <= Screen.height,
            "Start Game button is visible inside the window");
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
            yield return Launch(GameMode.CedarV16);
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
        yield return Launch(GameMode.CedarV16);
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
        yield return Launch(GameMode.OneScene);
        ReviewStudyFlow standard = ReviewStudyFlow.ActiveFlow;
        ScenarioController cedar = FindAnyObjectByType<ScenarioController>();
        Check(standard != null && CedarV16Flow.Active == null, "standard review flow attached, v16 flow absent");
        Check(standard != null && standard.DevPhase == "Setup", "existing setup screen");
        Check(cedar.Spec.SharedPathPricing && cedar.Spec.TotalDays == 4 && cedar.Simulation.Pool == 2 && cedar.Spec.Reports.Count == 0 &&
              cedar.Spec.TelescopeVerification && cedar.Spec.CarryLimit == 2 && cedar.Spec.RulesetId == StudyProtocol.StandardRuleset,
            "four-round Cedar rules after the v16 run: 4 rounds, 2 points, carry 2, telescope verification, no reports");
        Check(cedar.Spec.Get("C3").Survivors == 4 && cedar.Spec.Get("W3").Difficulty == 2 && cedar.Spec.FindBranch("W1").ReportedSurvivors == 8,
            "standard run uses its own overrides, not the base map's values");
        CheckPresetParity(cedar);
        Check(FindObjectsByType<StorageCampMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None).All(m => !m.enabled) &&
              cedar.View().Get("N3").AvailableCacheReward == null && cedar.Spec.Get("N3").CacheReward == 0,
            "N3 is a plain site: no reward, badge or storage tag");
        yield return Shot("06-one-scene-setup");
        standard.DevStartPractice(2);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && ReviewStudyFlow.ActiveFlow != null &&
                                 ReviewStudyFlow.ActiveFlow.DevPhase == "Observe");
        Check(ReviewStudyFlow.DevOrder.SequenceEqual(new[] { "CedarValley" }) && ReviewStudyFlow.DevSessionMode == "one_scene_game",
            "session scenario list is Cedar Valley only");
        Check(ReviewStudyFlow.ActiveFlow.DevInPractice && ReviewStudyFlow.ActiveFlow.DevRulesetId == PracticeRun.RulesetId && ReviewStudyFlow.ActiveFlow.DevBalance == PracticeRun.Allowance,
            "practice runs its own four-point round");
        Check(ReviewStudyFlow.ActiveFlow.DevRunPractice() && ReviewStudyFlow.ActiveFlow.DevTotalRescued == 2, "reviewer fast path resolves the practice plan");
        ReviewStudyFlow.ActiveFlow.DevStartScenario();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && ReviewStudyFlow.ActiveFlow != null &&
                                 ReviewStudyFlow.ActiveFlow.DevPhase == "Observe");
        standard = ReviewStudyFlow.ActiveFlow;
        Check(standard.DevRoundHeading == "Round 1 / 4", "the map header reads \"" + standard.DevRoundHeading + "\"");
        Check(standard.DevUsesTelescope && standard.DevFourRounds, "telescope flow with four-round rules in Cedar");
        Check(standard.DevBalance == 2, "round 1 opens with 2 points");
        yield return Shot("07-one-scene-cedar");
        Check(standard.DevFinishScenario(SimplePlans(4)), "four rounds resolve with round progression");
        Check(standard.DevScenarioResultAction == "Finish", "scenario result offers only \"" + standard.DevScenarioResultAction + "\"");
        standard.DevContinueAfterScenario();
        yield return null;
        Check(standard.DevPhase == "Complete", "session completes after Cedar");
        Check(!loaded.Contains(GameModes.BlackridgeScene), "Blackridge never loaded (scenes: " + string.Join(",", loaded) + ")");
        yield return Shot("09-one-scene-complete");
        yield return ToMenu();

        // ---------------------------------------------------------------- Full Game: the four-round acceptance cases
        report.AppendLine("== Full Game (normal participant start): mandatory walkthrough through the telescope screens");
        yield return FourRoundAcceptance("walkthrough");
        yield return ToMenu();
        report.AppendLine("== Full Game again: fresh run, shared pricing edits, expiry, four routes in one plan");
        yield return FourRoundAcceptance("pricing");
        yield return ToMenu();
        report.AppendLine("== Full Game, third run: the same four routes in reverse order");
        yield return FourRoundAcceptance("reverse");
        yield return ToMenu();
        report.AppendLine("== Full Game, fourth run: skip every round");
        yield return FourRoundAcceptance("skip");
        yield return ToMenu();
        report.AppendLine("== Full Game, fifth run: revisit, telescope range after a visit, interrupted looks");
        yield return FourRoundAcceptance("revisit");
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

    // ------------------------------------------------------------------ four-round acceptance
    private ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;

    /// <summary>Editor only: the runtime standard-run spec equals the designer preset.</summary>
    private void CheckPresetParity(ScenarioController cedar)
    {
#if UNITY_EDITOR
        string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "MapBalance", "CedarFour", "balanced.json"));
        if (!File.Exists(path)) { Note("preset not found: " + path); return; }
        string json = File.ReadAllText(path);
        int[] Ints(string key) => System.Text.RegularExpressions.Regex.Match(json, "\"" + key + "\":\\s*\\[([^\\]]*)\\]").Groups[1].Value
            .Split(',').Select(v => int.Parse(v.Trim())).ToArray();
        string[] ids = System.Text.RegularExpressions.Regex.Match(json, "\"ids\":\\s*\\[([^\\]]*)\\]").Groups[1].Value
            .Split(',').Select(v => v.Trim().Trim('"')).ToArray();
        int[] costs = Ints("costs"), survivors = Ints("survivors"), grants = Ints("grants"), estimates = Ints("estimates");
        bool same = cedar.Spec.RoundGrants.SequenceEqual(grants) &&
                    cedar.Spec.Branches.Select(b => b.ReportedSurvivors).SequenceEqual(estimates) &&
                    ids.Select((id, i) => cedar.Spec.Get(id).Difficulty == costs[i] && cedar.Spec.Get(id).Survivors == survivors[i]).All(x => x);
        bool scene = ids.All(id => cedar.TryGetSceneNode(id, out RescueNode node) &&
                                   node.survivorCount == cedar.Spec.Get(id).Survivors && node.difficulty == cedar.Spec.Get(id).Difficulty);
        Check(same, "runtime standard-run spec matches Tools/MapBalance/CedarFour/balanced.json");
        Check(scene, "scene sites mirror the run's costs and people (no stale base-map values)");
        Check(cedar.Simulation.TelescopeSites != null && ids.All(id => cedar.Simulation.TelescopeSites.Contains(id)),
            "every site has a telescope marker");
#endif
    }

    private IEnumerator FourRoundAcceptance(string label)
    {
        loaded.Clear();
        yield return Launch(GameMode.FullGame);
        Check(CedarV16Flow.Active == null, label + ": the free-form game, no prepared-plan screen");
        Flow.DevStartPractice(label == "walkthrough" ? 2 : label == "pricing" ? 3 : 1);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow?.DevPhase == "Observe");
        Check(ReviewStudyFlow.DevOrder.SequenceEqual(new[] { GameModes.CedarScene }), label + ": Cedar Valley is the only scored map");
        Check(Flow.DevInPractice && Flow.DevRulesetId == PracticeRun.RulesetId, label + ": practice keeps its own rules");
        Flow.DevRunPractice();
        Flow.DevStartScenario();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow?.DevPhase == "Observe");
        yield return null;
        Check(!Flow.DevInPractice && Flow.DevFourRounds && Flow.DevRound == 1 && Flow.DevBalance == 2 && Flow.DevRulesetId == StudyProtocol.StandardRuleset,
            label + ": practice leads into Cedar round 1 of 4 with 2 points");
        Check(Flow.DevEstimate("N1") == 5 && Flow.DevEstimate("W1") == 8 && Flow.DevEstimate("R1") == 6 && Flow.DevEstimate("C1") == 2 &&
              new[] { "N1", "W1", "R1", "C1" }.All(r => !Flow.DevVerified(r) && Flow.DevObserved(r) == 0) && Flow.DevReleasedReports.Count == 0,
            label + ": fresh estimates, no sightings, no confirmations, no reports");
        Check(Flow.DevOutlook("N1") == "2 destinations left · average 3.5 LP." && Flow.DevOutlook("W1") == "2 destinations left · average 4 LP." &&
              Flow.DevOutlook("R1") == "2 destinations left · average 4 LP." && Flow.DevOutlook("C1") == "1 destination left · 3 LP.",
            label + ": branch averages North 3.5, West 4, River 4, Cliff 3");
        Check(Flow.DevStandalone("W3") == 4 && Flow.DevStandalone("W4") == 4 && Flow.DevTotalRescued == 0, label + ": no previously reached sites");
        Check(string.Join(",", Flow.DevLegalTargets) == "N1,N2,W1,W2,R1,R2,C1,C2", label + ": telescope range from Camp (" + string.Join(",", Flow.DevLegalTargets) + ")");

        if (label == "walkthrough") yield return Walkthrough();
        else if (label == "pricing") yield return PricingAndFourRoutes(false);
        else if (label == "reverse") yield return PricingAndFourRoutes(true);
        else if (label == "skip") yield return SkipEveryRound();
        else yield return RevisitAndLostLooks();

        Check(!loaded.Contains(GameModes.BlackridgeScene), label + ": Blackridge never loaded (" + string.Join(",", loaded) + ")");
    }

    /// <summary>The three private turns through the telescope screens. Null target: a look that is cut short.</summary>
    private IEnumerator PrivateTurns(string[] looks, string tag = null)
    {
        string fingerprint = Flow.DevPublicFingerprint;
        Flow.DevStartJudgments();
        for (int p = 0; p < 3; p++)
        {
            yield return null;
            Check(Flow.DevPhase == "Handoff" && Flow.DevPlayer == p, "  player " + (p + 1) + ": private hand-off");
            Flow.DevTelescopeReady();
            yield return null;
            Check(Flow.DevFingerprintEquals(fingerprint), "  player " + (p + 1) + " sees the same public information as player 1");
            if (looks[p] == null)
            {
                Flow.DevLoseLook();
                Check(Flow.DevPhase == "Handoff", "  player " + (p + 1) + " loses the look; nothing is asked");
            }
            else
            {
                Flow.DevSelectNode(looks[p]);
                yield return null;
                Check(Flow.DevTelescopeBlockReason(looks[p]) == null, "  " + looks[p] + " is in telescope range");
                if (tag != null && p == 0) yield return Shot(tag + "-telescope-select");
                Flow.DevBeginSighting(looks[p]);
                Check(Flow.DevPhase == "TelescopeView", "  player " + (p + 1) + " looks at " + looks[p]);
                Flow.DevEndSighting();
                Check(Flow.DevPhase == "TelescopeReport" && Flow.DevReportSite == looks[p], "  the count prompt belongs to " + looks[p]);
                Flow.DevReport(p); // any number: it is never checked
            }
        }
        string released = Flow.DevPublicFingerprint;
        for (int p = 0; p < 3; p++)
        {
            yield return null;
            Check(Flow.DevPhase == "Handoff" && Flow.DevPlayer == p, "  player " + (p + 1) + ": hand-off to the private proposal");
            Flow.DevOpenForm();
            Check(Flow.DevPhase == "Initial" && Flow.DevFingerprintEquals(released), "  every player proposes on the same released map");
            Flow.DevFinishInitial();
        }
        yield return null;
        Check(Flow.DevPhase == "Discuss", "  discussion follows the third private turn");
    }

    private IEnumerator Dispatch(string[] targets, int spent, int rescued, int total, string shot = null)
    {
        foreach (string id in targets) Flow.DevToggleDestination(id);
        Check(Flow.DevDraftCost == spent && Flow.DevShortfall == null, "  plan " + string.Join("+", targets) + " costs " + spent + " (" + Flow.DevDraftCost + ")");
        yield return null;
        if (shot != null) yield return Shot(shot);
        int round = Flow.DevRound;
        string after = Flow.DevCompleteRound();
        Check(after == "Result", "  round " + round + " dispatched (" + after + ")");
        var outcome = Flow.DevLastOutcome;
        Check(outcome != null && outcome.Round == round && outcome.Spent == spent && outcome.Rescued == rescued && Flow.DevTotalRescued == total,
            $"  round {round}: spent {outcome?.Spent}, rescued {outcome?.Rescued}, total {Flow.DevTotalRescued} (expected {spent}/{rescued}/{total})");
        Check(Flow.DevConfirmRoundAgain(round) == false, "  a second confirmation of round " + round + " changes nothing");
    }

    private IEnumerator Walkthrough()
    {
        string[][] looks = { new[] { "C1", "W2", "N2" }, new[] { "C2", "W3", "W4" }, new[] { "R2", "R4", "N1" }, new[] { "R3", "R5", "C3" } };
        string[][] targets = { new[] { "W1", "C1" }, new[] { "C2", "R1" }, new[] { "W3", "R2" }, new[] { "N2", "R5", "C3" } };
        int[] spent = { 2, 2, 4, 6 }, rescued = { 1, 1, 4, 12 }, total = { 1, 2, 6, 18 };
        for (int r = 0; r < 4; r++)
        {
            Check(Flow.DevPhase == "Observe" && Flow.DevRound == r + 1 && Flow.DevBalance == spent[r], "round " + (r + 1) + " opens with " + Flow.DevBalance);
            if (r == 0)
            {
                // An out-of-range site is shown as unavailable with a reason, and cannot be observed.
                Flow.DevStartJudgments();
                yield return null;
                Flow.DevTelescopeReady();
                Flow.DevSelectNode("W3");
                yield return null;
                string reason = Flow.DevTelescopeBlockReason("W3") ?? "";
                Check(reason.Contains("Out of range"), "  W3 is refused with a reason (" + reason + ")");
                Flow.DevBeginSighting("W3");
                Check(Flow.DevPhase == "TelescopeSelect", "  refusing W3 keeps the player on the site browser");
                yield return Shot("20-four-round-telescope-out-of-range");
                Flow.DevReturnToObserve();
            }
            yield return PrivateTurns(looks[r], r == 0 ? "21-four-round" : null);
            if (r == 0)
                Check(Flow.DevObserved("C1") == 1 && Flow.DevObserved("W1") == 1 && Flow.DevObserved("N1") == 1 && !Flow.DevVerified("C1"),
                    "  round 1 discussion: one sighting each in Cliff, West and North");
            if (r == 1)
            {
                Check(Flow.DevEstimate("C1") == 5 && Flow.DevEstimate("W1") == 5 && Flow.DevVerified("C1") && Flow.DevVerified("W1"),
                    "  round 2 discussion: Cliff 2 → 5 and West 8 → 5 before the provisional plan");
                Check(Flow.DevBranchRemaining("W1") == 4 && Flow.DevBranchRemaining("C1") == 5, "  West 4 remaining (W1 yielded one), Cliff 5");
                string summary = Flow.DevReleaseSummary ?? "";
                Check(summary.Contains("Cliff Pass confirmed at 5 (estimate was 2)") && summary.Contains("West Woods confirmed at 5 (estimate was 8)"),
                    "  release summary: " + summary);
                Check(!Flow.DevBranchLine("C1").Contains("C3") && !Flow.DevPublicFingerprint.Contains("\"rescued_here\":4"),
                    "  nothing states that C3 holds four people");
                yield return Shot("22-four-round-confirmed");
            }
            if (r == 3) Check(Flow.DevVerified("R1") && Flow.DevEstimate("R1") == 6 && !Flow.DevVerified("N1"), "  River confirmed at 6; North still an estimate");
            yield return Dispatch(targets[r], spent[r], rescued[r], total[r], r == 3 ? "23-four-round-final-plan" : null);
            if (r == 3) yield return Shot("24-four-round-final-result");
            Flow.DevAfterResult();
        }
        Check(Flow.DevGameOver && Flow.DevTotalRescued == 18, "walkthrough: 18 rescued");
        Check(Flow.DevFinishRun() == "Complete", "four round results lead to completion");
        Check(ReviewStudyFlow.DevScores.LastOrDefault() == "Cedar Valley: 18/21", "results show 18 of 21 (" + ReviewStudyFlow.DevScores.LastOrDefault() + ")");
        yield return Shot("25-four-round-complete");
    }

    private IEnumerator PricingAndFourRoutes(bool reverse)
    {
        if (!reverse)
        {
            Check(Flow.DevOpenRoundBoard(), "round 1 board");
            Flow.DevToggleDestination("W3");
            Check(Flow.DevTogglePrice("W4") == "+2 LP" && Flow.DevTogglePrice("W3") == "−4 LP",
                "with W3 drafted, W4 previews " + Flow.DevTogglePrice("W4") + " and removing W3 previews " + Flow.DevTogglePrice("W3"));
            Check(Flow.DevDraftCost == 4 && Flow.DevBalance == 2 && Flow.DevDraft.Length == 1 && Flow.DevReachedSites.Length == 0,
                "previews change nothing: W3 alone in the draft, 2 LP still unspent");
            Flow.DevToggleDestination("W4");
            Check(Flow.DevTogglePrice("W3") == "−2 LP" && Flow.DevActionBlock == "4 LP short", "both drafted: removing W3 saves 2; lock is blocked (" + Flow.DevActionBlock + ")");
            Check(Flow.DevDraftCost == 6 && (Flow.DevShortfall ?? "").Contains("Short by 4"), "W3 + W4 total 6, 4 over budget (" + Flow.DevShortfall + ")");
            yield return null;
            yield return Shot("26-four-round-over-budget");
            Flow.DevAdvanceBoard();
            Check(Flow.DevPhase == "Discuss" && Flow.DevTotalRescued == 0 && Flow.DevBalance == 2 && Flow.DevRound == 1,
                "over-budget plan stays editable: nothing spent, rescued or advanced");
            Flow.DevToggleDestination("W3");
            Check(Flow.DevDraft.SequenceEqual(new[] { "W4" }) && Flow.DevDraftCost == 4 && Flow.DevStandalone("W3") == 4,
                "removing W3 leaves a 4-point draft and zero visits");
            Flow.DevToggleDestination("W4");
            Check(Flow.DevCarryPreview == 2 && Flow.DevExpirePreview == 0, "empty plan keeps 2, nothing expires");
            Check(Flow.DevCompleteRound() == "Result", "round 1 saved");
            Flow.DevAfterResult();
        }
        else yield return SkipRound(1, 2, 0);
        yield return SkipRound(2, 4, 2);
        Check(Flow.DevOpenRoundBoard(), "round 3 board");
        Flow.DevToggleDestination("W3");
        Flow.DevToggleDestination("W4");
        Check(Flow.DevDraftCost == 6 && Flow.DevShortfall == null, "after waiting twice the pair is affordable in round 3");
        Flow.DevToggleDestination("W3");
        Flow.DevToggleDestination("W4");
        Check(Flow.DevCarryPreview == 2 && Flow.DevExpirePreview == 4, "saving in round 3 would expire 4");
        Check(Flow.DevCompleteRound() == "Result" && Flow.DevLastOutcome.Expired == 4, "round 3 saved; 4 expired");
        Flow.DevAfterResult();
        Check(Flow.DevRound == 4 && Flow.DevBalance == 8, "round 4 opens with 8");
        Check(Flow.DevOpenRoundBoard(), "round 4 board");
        string[] four = reverse ? new[] { "C1", "N1", "W4", "W3" } : new[] { "W3", "W4", "N1", "C1" };
        yield return null;
        yield return Dispatch(four, 8, 5, 5, reverse ? null : "27-four-round-four-routes");
        Check(Flow.DevRouteChips.Length == 4, "the result map shows four routes (" + string.Join(",", Flow.DevRouteChips) + ")");
        Check(Flow.DevGameOver && Flow.DevLastOutcome.Unused == 0, "all 8 spent; the run ends");
        Flow.DevAfterResult();
        Check(Flow.DevFinishRun() == "Complete", "run completes");
    }

    private IEnumerator SkipRound(int round, int opening, int expire)
    {
        Check(Flow.DevRound == round && Flow.DevBalance == opening, "round " + round + " opens with " + Flow.DevBalance + " (expected " + opening + ")");
        Check(Flow.DevOpenRoundBoard(), "round " + round + " board");
        Check(round == 4 ? Flow.DevExpirePreview == 0 : Flow.DevExpirePreview == expire, "round " + round + ": " + Flow.DevExpirePreview + " would expire");
        string after = Flow.DevCompleteRound();
        Check(after == "Result", "round " + round + " saved");
        var outcome = Flow.DevLastOutcome;
        if (round < 4) Check(outcome.Expired == expire && outcome.Carried == Mathf.Min(2, opening), "round " + round + ": " + outcome.Expired + " expired, " + outcome.Carried + " carried");
        yield return null;
        Flow.DevAfterResult();
    }

    private IEnumerator SkipEveryRound()
    {
        int[] opening = { 2, 4, 6, 8 }, expired = { 0, 2, 4, 0 };
        for (int round = 1; round <= 4; round++) yield return SkipRound(round, opening[round - 1], expired[round - 1]);
        var last = Flow.DevLastOutcome;
        Check(Flow.DevGameOver && Flow.DevTotalRescued == 0 && last.Unused == 8 && last.Granted == 0 && Flow.DevBalance == 8,
            "skipping every round: zero rescues, 8 unused and no fifth grant");
        Check(Flow.DevFinishRun() == "Complete", "run completes");
        Check(ReviewStudyFlow.DevScores.LastOrDefault() == "Cedar Valley: 0/21", "results show 0 of 21");
    }

    private IEnumerator RevisitAndLostLooks()
    {
        yield return PrivateTurns(new string[] { null, null, null });
        Check((Flow.DevReleaseSummary ?? "").Contains("No telescope sightings"), "three interrupted looks add no progress (" + Flow.DevReleaseSummary + ")");
        Check(new[] { "N1", "W1", "R1", "C1" }.All(r => Flow.DevObserved(r) == 0), "no branch progress after them");
        yield return Dispatch(new[] { "W1" }, 1, 1, 1);
        Flow.DevAfterResult();
        Check(string.Join(",", Flow.DevLegalTargets) == "N1,N2,W2,W3,W4,R1,R2,C1,C2", "reaching W1 brings W3 and W4 into range (" + string.Join(",", Flow.DevLegalTargets) + ")");
        Check((Flow.DevTelescopeBlockReason("W1") ?? "").Contains("already reached"), "a reached site is not a telescope target");
        Check(Flow.DevOpenRoundBoard(), "round 2 board");
        Check(Flow.DevStandalone("W1") == 0, "W1 is free once reached");
        int balance = Flow.DevBalance;
        yield return Dispatch(new[] { "W1" }, 0, 0, 1);
        Check(Flow.DevLastOutcome.Spent == 0 && Flow.DevBalance == Mathf.Min(2, balance) + 4, "revisiting W1 spends 0 and rescues no one");
        Flow.DevAfterResult();
        yield return SkipRound(3, Flow.DevBalance, Mathf.Max(0, Flow.DevBalance - 2));
        yield return SkipRound(4, Flow.DevBalance, 0);
        Check(Flow.DevGameOver && Flow.DevFinishRun() == "Complete", "run completes");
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
