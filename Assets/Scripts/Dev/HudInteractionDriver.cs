#if UNITY_EDITOR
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
/// Plays the live map interface with real pointer and key events at 960x600, 1280x720 and 1920x1080:
/// hover previews, click toggles, chips, branch cards, help, zoom, drags, the action button, advisory
/// clocks, budget rejection, a delayed support reply and the empty-plan confirmation. Started by
/// Tools > CLSR Modes > Run Map Interaction Check. Report and captures: Logs/CedarRefinement/08/TAG/map.
/// </summary>
public sealed class HudInteractionDriver : MonoBehaviour
{
    private static readonly Vector2Int[] Sizes = { new(1920, 1080), new(1280, 720), new(960, 600) };
    private readonly StringBuilder report = new StringBuilder();
    private int failures;
    private bool aborted;
    private string root, folder;

    private static ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!UnityEditor.SessionState.GetBool("CLSR.HudInteraction", false)) return;
        UnityEditor.SessionState.SetBool("CLSR.HudInteraction", false);
        var go = new GameObject("HUD Interaction Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<HudInteractionDriver>();
    }

    private void Start()
    {
        Application.runInBackground = true;
        root = CheckOutput.Folder("map");
        Directory.CreateDirectory(root);
        StartCoroutine(Run());
    }

    private void Check(bool ok, string what)
    {
        if (!ok) failures++;
        report.AppendLine((ok ? "PASS " : "FAIL ") + what);
    }

    private static IEnumerator Until(Func<bool> condition, float seconds = 30f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }

    private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

    private IEnumerator Shot(string name)
    {
        yield return Frames(3);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
        yield return Frames(2);
    }

    private static Rect Anchor(string key) => Flow.DevAnchor(key, out Rect rect) ? rect : default;
    private static Vector2 Marker(string id) => Anchor("marker:" + id).center;

    private IEnumerator ClickAnchor(string key)
    {
        if (key == "action") yield return new WaitForSecondsRealtime(.65f); // a new step ignores the end of a click burst
        yield return GameViewInput.Click(Anchor(key).center);
    }

    /// <summary>Tab until a control's rectangle has keyboard focus (drawing order), then press Enter.</summary>
    private IEnumerator TabToAction()
    {
        yield return new WaitForSecondsRealtime(.65f);
        yield return GameViewInput.Key(KeyCode.Tab, true); // the action button is the last control
    }

    private IEnumerator Calibrate()
    {
        Vector2 at = new(Screen.width * .5f, Screen.height * .5f);
        yield return GameViewInput.MoveTo(at);
        if ((Flow.DevPointer - at).magnitude < 1f) yield break;
        Check(false, "pointer events do not reach the screen: sent " + at + ", saw " + Flow.DevPointer);
        aborted = true;
    }

    private IEnumerator Run()
    {
        yield return Until(() => FindAnyObjectByType<StartMenuController>() != null);
        for (int i = 0; i < Sizes.Length; i++)
        {
            Vector2Int size = Sizes[i];
            UnityEditor.PlayModeWindow.SetCustomRenderingResolution((uint)size.x, (uint)size.y, "CLSR " + size.x + "x" + size.y);
            yield return Frames(6);
            folder = Path.Combine(root, size.x + "x" + size.y);
            Directory.CreateDirectory(folder);
            report.AppendLine("== " + size.x + "x" + size.y + " (Screen " + Screen.width + "x" + Screen.height + ")");
            yield return Session(i);
            if (aborted) break;
            GameModes.ReturnToMenu();
            yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        }
        report.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(root, "interaction.txt"), report.ToString());
        Debug.Log("[map interaction] " + (failures == 0 ? "ALL CHECKS PASSED" : failures + " FAILED") + "\n" + report);
        ReviewStudyFlow.AutomatedResearchFolder = null;
        UnityEditor.EditorApplication.ExitPlaymode();
    }

    private IEnumerator Session(int index)
    {
        GameModes.Start(GameMode.FullGame);
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null);
        yield return Frames(3);
        ReviewStudyFlow.AutomatedResearchFolder = Path.Combine(Application.temporaryCachePath, "clsr-map-check", DateTime.Now.ToString("HHmmss"));
        Flow.DevStartPractice(index + 1, true, true); // one condition per size, with the research record on
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null);
        Flow.DevSkipPractice();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow?.DevPhase == "Observe");
        yield return Frames(8);
        ReviewStudyFlow.DevSkipTimers = false; // real clocks from here on
        yield return Calibrate();
        if (aborted) yield break;
        yield return Shot("01-observe");
        CheckLabels("overview");

        // ----- private proposal: the same toggle, then nothing left for the next player
        yield return ClickAnchor("action");
        Check(Flow.DevPhase == "Handoff", "action starts the private turns (" + Flow.DevPhase + ")");
        Flow.DevTelescopeReady();
        yield return Frames(4);
        yield return GameViewInput.Click(Marker("W3"));
        Check(Flow.DevSelectedSite == "W3" && Flow.DevActionBlock != null && Flow.DevDraft.Length == 0, "W3 can be picked but not observed: " + Flow.DevActionBlock);
        yield return GameViewInput.Click(Marker("W2"));
        Check(Flow.DevSelectedSite == "W2" && Flow.DevActionBlock == null && Flow.DevDraft.Length == 0, "telescope choice never becomes a route");
        yield return Shot("02-telescope-select");
        Flow.DevBeginSighting("W2");
        Flow.DevInterruptLook();
        for (int p = 1; p < 3; p++) Flow.DevLoseLook();
        Check(Flow.DevPhase == "Handoff" && Flow.DevPlayer == 0, "after the third observation the proposals start with player 1");
        Flow.DevOpenForm();
        yield return Frames(4);
        yield return GameViewInput.Click(Marker("R1"));
        Check(Flow.DevPhase == "Initial" && Flow.DevDraft.SequenceEqual(new[] { "R1" }), "private proposal toggles on the map");
        Check(Flow.DevActionLabel == "Submit proposal", "one destination: " + Flow.DevActionLabel);
        yield return Shot("03-private-proposal");
        yield return GameViewInput.Click(Marker("R1"));
        Check(Flow.DevDraft.Length == 0 && Flow.DevActionBlock == null && Flow.DevActionLabel == "Propose saving LP", "none in round 1: " + Flow.DevActionLabel);
        yield return Shot("03b-private-empty");
        Flow.DevFinishInitial();
        Check(Flow.DevDraft.Length == 0 && Flow.DevPreviewSite == null, "draft and preview cleared at the handoff");
        Flow.DevGoDiscuss();
        Flow.DevRestartClock();
        yield return Frames(6);

        // ----- hover preview and one toggle per click
        yield return GameViewInput.MoveTo(Marker("W3"));
        Check(Flow.DevPreviewSite == "W3" && Flow.DevTogglePrice("W3") == "+4 LP", "hover previews W3 " + Flow.DevTogglePrice("W3") + " (" + Flow.DevPreviewSite + ")");
        Check(Flow.DevDraft.Length == 0 && Flow.DevDraftCost == 0 && Flow.DevBalance == 2, "hover changes nothing");
        yield return Shot("04-preview-w3");
        yield return GameViewInput.Click(Marker("W3"));
        Check(Flow.DevDraft.SequenceEqual(new[] { "W3" }), "one click, one toggle: " + string.Join(",", Flow.DevDraft));
        yield return GameViewInput.MoveTo(Marker("W4"));
        Check(Flow.DevPreviewSite == "W4" && Flow.DevTogglePrice("W4") == "+2 LP", "with W3 drafted, W4 previews " + Flow.DevTogglePrice("W4"));
        yield return Shot("05-preview-w4");
        yield return GameViewInput.Click(Marker("W4"));
        Check(Flow.DevDraftCost == 6 && Flow.DevShortfallPoints == 4, "W3 + W4 cost 6, 4 LP short");
        yield return GameViewInput.MoveTo(new Vector2(Screen.width * .55f, Screen.height * .97f));
        yield return Shot("06-over-budget");
        yield return ClickAnchor("action");
        Check(Flow.DevPhase == "Discuss" && Flow.DevBalance == 2 && Flow.DevReachedSites.Length == 0, "an unaffordable draft cannot be locked");
        Rect chip = Anchor("chip:W3");
        yield return GameViewInput.Click(new Vector2(chip.xMax - chip.height * .5f, chip.center.y));
        Check(Flow.DevDraft.SequenceEqual(new[] { "W4" }) && Flow.DevDraftCost == 4, "removing the W3 chip leaves W4 at 4");
        yield return Shot("07-w3-removed");
        if (Flow.DevDraft.Length != 1) { aborted = true; yield break; }
        yield return GameViewInput.Click(Marker("W4"));
        Check(Flow.DevDraft.Length == 0, "clicking a drafted site removes it");

        // ----- labels are targets of their own site, and stay where they are
        string places = Places();
        foreach (string id in Flow.DevBadges.Keys.ToArray())
        {
            yield return GameViewInput.Click(Flow.DevBadges[id].center);
            if (!Flow.DevDraft.SequenceEqual(new[] { id }) || Places() != places) Check(false, "the badge of " + id + " gives " + string.Join(",", Flow.DevDraft) + (Places() != places ? " and moves labels" : ""));
            yield return GameViewInput.Click(Flow.DevBadges[id].center);
        }
        Check(Flow.DevDraft.Length == 0 && Places() == places, "each of the " + Flow.DevBadges.Count + " badges adds and removes its own site, and no label moves");
        yield return GameViewInput.MoveTo(new Vector2(Screen.width * .55f, Screen.height * .97f));

        // ----- a camera drag over a site never toggles it
        yield return GameViewInput.Drag(Marker("W2"), Marker("W2") + new Vector2(60, 24));
        Check(Flow.DevDraft.Length == 0, "releasing a drag that began on a site toggles nothing");
        yield return GameViewInput.Click(Anchor("zoom").center);
        yield return Frames(20);

        // ----- branch label opens a card, Escape closes it
        yield return GameViewInput.MoveTo(Anchor("branch:W1").center);
        yield return Frames(2);
        Check(Flow.DevExpandedBranch == "W1", "hover opens the West card");
        yield return Shot("08-branch-card");
        yield return GameViewInput.Click(Anchor("branch:W1").center);
        yield return GameViewInput.Key(KeyCode.Escape);
        yield return GameViewInput.MoveTo(new Vector2(Screen.width * .55f, Screen.height * .97f));
        yield return Frames(2);
        Check(Flow.DevExpandedBranch == null && Flow.DevDraft.Length == 0, "Escape and leaving close the card; nothing toggled");

        yield return Branches();
        Flow.DevRestartClock(); // the branch tour takes most of a real minute

        // ----- help is read-only and keeps the clock
        int before = Flow.DevSecondsLeft;
        yield return ClickAnchor("help");
        Check(Flow.DevHelpOpen, "help opens");
        yield return Shot("09-help");
        Check(OnScreen("N3") && !Anchor("helppanel").Contains(Marker("N3")), "N3 is in view beside the help panel");
        yield return GameViewInput.Click(Marker("N3")); // would plan a route if the press reached the map
        Check(!Flow.DevHelpOpen && Flow.DevDraft.Length == 0, "a press outside only closes help");
        Check(Flow.DevSecondsLeft <= before && Flow.DevPhase == "Discuss", "help leaves the clock running");

        // ----- wheel zoom over the map, not over the column
        yield return GameViewInput.Wheel(Marker("R2"), 3f);
        yield return Frames(30);
        yield return Shot("10-zoomed");
        CheckLabels("zoomed");
        for (int k = 0; k < 14; k++) yield return GameViewInput.Wheel(new Vector2(Screen.width * .6f, Screen.height * .55f), 3f);
        yield return Frames(40);
        yield return Shot("11-zoom-closest");
        CheckLabels("closest zoom");
        yield return GameViewInput.Click(Anchor("zoom").center);
        yield return Frames(30);

        // ----- resting strokes are not rebuilt
        yield return GameViewInput.Click(Marker("W1"));
        yield return GameViewInput.Click(Marker("C1"));
        yield return GameViewInput.MoveTo(new Vector2(Screen.width * .55f, Screen.height * .97f));
        yield return Frames(20);
        int built = Flow.DevStrokeRebuilds;
        yield return Frames(30);
        Check(Flow.DevStrokeRebuilds == built, "routes at rest: no mesh rebuild in 30 frames");
        yield return Shot("12-plan");

        // ----- the three advisory clocks: early by mouse, early by keyboard, late
        Check(Flow.DevSecondsLeft > 0, "discussion clock still running: " + Flow.DevSecondsLeft);
        yield return ClickAnchor("action");
        yield return Until(() => Flow.DevPhase == "Intervention", 8f);
        Check(Flow.DevPhase == "Intervention" && Flow.DevSecondsLeft > 10, "lock works before the clock ends, by mouse; pause shows " + Flow.DevSecondsLeft);
        yield return Shot("13-decision-pause");
        yield return TabToAction();
        yield return GameViewInput.Key(KeyCode.Return);
        Check(Flow.DevPhase == "Reconsider" && Flow.DevSecondsLeft > 35, "the pause continues early, by keyboard");
        yield return Shot("14-reconsider");
        yield return ClickAnchor("action");
        Check(Flow.DevPhase == "FinalPlan", "reconsider continues early");
        yield return Shot("15-final-plan");
        int balance = Flow.DevBalance;
        yield return TabToAction();
        yield return GameViewInput.Key(KeyCode.Return);
        Check((Flow.DevPhase == "Handoff" || Flow.DevPhase == "PreOutcome") && Flow.DevBalance == balance, "locking the final plan spends nothing yet");
        Flow.DevFinishPreOutcomes();
        yield return Frames(5);
        Check(Flow.DevPhase == "Result" && Flow.DevTotalRescued == 1 && Flow.DevBalance == 2, "dispatch resolves once (1 rescued)");
        yield return Shot("16-result");
        yield return ClickAnchor("action");
        Flow.DevFinishPostOutcomes();
        yield return Frames(3);

        // ----- round 2: confirmed branch, late continue, delayed support, empty plan
        Flow.DevStartJudgments();
        foreach (string look in new[] { "C2", "C3", "W2" })
        {
            yield return null;
            Flow.DevObserve(look);
        }
        for (int p = 0; p < 3; p++) { yield return null; Flow.DevPropose(); }
        yield return Frames(8);
        Check(Flow.DevVerified("C1") && Flow.DevEstimate("C1") == 5, "Cliff confirmed by the release before the proposals");
        yield return Shot("17-release-cue");
        Flow.DevExpireClock();
        yield return Frames(3);
        Check(Flow.DevSecondsLeft == 0 && Flow.DevPhase == "Discuss", "at 00:00 nothing happens by itself");
        yield return Shot("18-clock-zero");
        yield return GameViewInput.Click(Marker("W1"));
        Check(Flow.DevDraft.Length == 0 && Flow.DevError != null, "a reached site shows its result instead of joining the plan: " + Flow.DevError);
        yield return ClickAnchor("action");
        Check(Flow.DevPhase == "Discuss" && Flow.DevActionLabel == "Send no one", "an empty plan asks once more");
        yield return Shot("19-empty-confirm");
        yield return GameViewInput.Click(Marker("R1"));
        Check(Flow.DevActionLabel == "Lock plan" && Flow.DevDraft.Length == 1, "choosing a site withdraws the empty-plan prompt");
        Flow.DevHoldForSupport();
        yield return Frames(3);
        yield return ClickAnchor("action");
        yield return TabToAction();
        yield return GameViewInput.Key(KeyCode.Return);
        Check(Flow.DevPhase == "WaitForSupport" && Flow.DevActionBlock != null, "a pending support reply still blocks, by mouse and keyboard");
        Flow.DevDeliverSupport("Which site would change your plan most if it were empty?");
        yield return Frames(3);
        Check(Flow.DevPhase == "Intervention" && Flow.DevActionBlock == null, "the delayed reply opens the pause, ready at once");
        yield return ClickAnchor("action");
        Check(Flow.DevPhase == "Reconsider", "pause continues");

        // ----- keyboard only: a site can be focused and toggled
        int start = Flow.DevDraft.Length;
        bool focusedSite = false;
        for (int k = 0; k < 40 && !focusedSite; k++)
        {
            yield return GameViewInput.Key(KeyCode.Tab);
            yield return GameViewInput.MoveTo(new Vector2(Screen.width * .55f, Screen.height * .97f));
            focusedSite = Flow.DevPreviewSite != null;
        }
        string site = Flow.DevPreviewSite;
        yield return Shot("20-keyboard-focus");
        yield return GameViewInput.Key(KeyCode.Return);
        Check(focusedSite && site != null && Flow.DevDraft.Length == start + (Flow.DevDraft.Contains(site) ? 1 : -1), "Tab reaches " + site + " and Enter toggles it once");

        Recorded();
        string log = ReviewStudyFlow.DevLog;
        Check(log.Contains("\"pacing\":\"advisory_timers_v1\""), "session metadata names the pacing mode");
        Check(log.Split('\n').Count(l => l.Contains("\"type\":\"advisory_timer\"") && l.Contains("\"continued_early\":true")) >= 3 &&
              log.Split('\n').Any(l => l.Contains("\"type\":\"advisory_timer\"") && l.Contains("\"continued_early\"")), "early continues are recorded with real durations");
    }

    /// <summary>What was just done with the map, help and refused presses is in the private record, and only there.</summary>
    private void Recorded()
    {
        List<ResearchRow> rows = ResearchCsv.Read(ReviewStudyFlow.DevResearchCsv);
        int Count(string type, string column, string value) => rows.Count(r => r["event_type"] == type && r[column] == value);
        Check(Count("branch_card", "action", "pin") >= 3 && Count("branch_card", "action", "switch") == 3 && Count("branch_card", "action", "close") >= 3, "branch signs recorded: opened, switched and closed");
        Check(Count("help", "action", "open") == 1 && Count("help", "action", "close") == 1, "help recorded once open, once closed");
        Check(Count("map_view", "action", "pan") >= 1 && Count("map_view", "action", "zoom_in") >= 1 && Count("map_view", "action", "fit") >= 1, "pan, zoom and fit recorded as gestures (" + rows.Count(r => r["event_type"] == "map_view") + ")");
        Check(Count("plan_reject", "reason_code", "over_budget") == 1, "the unaffordable lock is recorded as refused");
        Check(rows.Count(r => r["event_type"] == "plan_reject" && r["site_id"] == "W1") == 1, "so is the reached site");
        Check(Count("action_blocked", "reason_code", "message_pending") >= 1, "and the press while the message was on its way");
        Check(rows.Where(r => r["event_type"] == "plan_reject").All(r => r["targets_before"] == r["targets_after"]), "a refusal never changes the recorded plan");
        Check(rows.Any(r => r["event_type"] == "plan_edit" && r["event_source"] == "keyboard") && rows.Any(r => r["event_type"] == "plan_edit" && r["event_source"] == "chip") && rows.Any(r => r["event_type"] == "plan_edit" && r["event_source"] == "map"),
            "edits keep their source: map, plan list and keyboard");
        Check(!ReviewStudyFlow.DevLog.Contains("branch_card") && !ReviewStudyFlow.DevLog.Contains("survey_item"), "none of it is in the diagnostic log");
    }

    /// <summary>Written out here on purpose: the check must not learn the members from the code it checks.</summary>
    private static readonly Dictionary<string, string[]> Members = new()
    {
        ["N1"] = new[] { "N1", "N2", "N3", "N4" }, ["W1"] = new[] { "W1", "W2", "W3", "W4" },
        ["R1"] = new[] { "R1", "R2", "R3", "R4", "R5" }, ["C1"] = new[] { "C1", "C2", "C3" },
    };

    private IEnumerator Branches()
    {
        string[] all = Members.Values.SelectMany(v => v).ToArray();
        Vector2 ground = new(Screen.width * .55f, Screen.height * .97f);
        foreach (string root in Members.Keys)
        {
            yield return GameViewInput.Click(Anchor("branch:" + root).center);
            yield return GameViewInput.MoveTo(ground);
            yield return Frames(3);
            string[] inside = all.Where(v => Flow.DevGroupContains(Marker(v))).ToArray();
            Check(Flow.DevPinned && Flow.DevExpandedBranch == root && inside.SequenceEqual(Members[root]) && Flow.DevGroupMembers.OrderBy(v => v).SequenceEqual(Members[root]),
                root + " pinned: its outline holds " + string.Join(",", inside) + " (" + Flow.DevGroupLoops + " loop)");
            CheckLabels(root + " open");
            yield return Shot("08-group-" + root);
        }
        Check(Flow.DevExpandedBranch == "C1", "opening another branch replaces the first");
        yield return GameViewInput.Click(Anchor("branch:C1").center);
        yield return GameViewInput.MoveTo(ground);
        yield return Frames(3);
        Check(Flow.DevExpandedBranch == null && Flow.DevGroupLoops == 0, "a second press closes it");
        yield return GameViewInput.Click(Anchor("branch:W1").center);
        yield return GameViewInput.Click(ground);
        yield return Frames(3);
        Check(Flow.DevExpandedBranch == null && Flow.DevDraft.Length == 0, "a press on empty ground closes it and plans nothing");
        yield return GameViewInput.Click(Anchor("branch:R1").center);
        yield return GameViewInput.Wheel(Marker("R3"), 3f);
        yield return GameViewInput.Wheel(Marker("R3"), 3f);
        yield return GameViewInput.MoveTo(ground);
        yield return Frames(30);
        Check(Members["R1"].Where(OnScreen).All(v => Flow.DevGroupContains(Marker(v))) && all.Except(Members["R1"]).Where(OnScreen).All(v => !Flow.DevGroupContains(Marker(v))), "zoomed in, the River outline still separates its sites");
        yield return Shot("08-group-R1-zoom");
        yield return GameViewInput.Key(KeyCode.Escape);
        yield return GameViewInput.Click(Anchor("zoom").center);
        yield return Frames(30);
    }

    private static string Places() => string.Join(";", Flow.DevBadges.Concat(Flow.DevSigns).OrderBy(p => p.Key).Select(p => p.Key + p.Value));

    private static bool OnScreen(string id) => Flow.DevAnchor("marker:" + id, out Rect r) && r.width > 0f && new Rect(0, 0, Screen.width, Screen.height).Contains(r.center);

    /// <summary>No label may cover another label, a control or a site marker.</summary>
    private void CheckLabels(string view)
    {
        string[] keys = Flow.DevAnchorKeys;
        var labels = keys.Where(k => k.StartsWith("branch:") || k == "camp").Select(k => (k, Anchor(k))).ToList();
        var badges = Flow.DevBadges;
        foreach (var b in badges) labels.Add(("badge " + b.Key, b.Value));
        var controls = new[] { "zoom", "help", "action", "column", "lp", "round", "timer" }.Select(k => (k, Anchor(k))).Where(p => p.Item2.width > 0f).ToList();
        var problems = new List<string>();
        for (int i = 0; i < labels.Count; i++)
        {
            for (int j = i + 1; j < labels.Count; j++)
                if (Bad(labels[i].Item2, labels[j].Item2)) problems.Add(labels[i].Item1 + "/" + labels[j].Item1);
            foreach (var c in controls) if (Bad(labels[i].Item2, c.Item2)) problems.Add(labels[i].Item1 + "/" + c.Item1);
        }
        foreach (string k in keys.Where(k => k.StartsWith("marker:")))
            foreach (var label in labels)
                if (label.Item2.Contains(Anchor(k).center)) problems.Add(label.Item1 + " covers " + k);
        if (view == "overview")
            foreach (var b in badges) if (b.Value.x < Anchor("marker:" + b.Key).xMax) problems.Add(b.Key + " is not at the right of its marker");
        for (int i = 0; i < controls.Count; i++)
            for (int j = i + 1; j < controls.Count; j++)
                if (Bad(controls[i].Item2, controls[j].Item2)) problems.Add(controls[i].Item1 + "/" + controls[j].Item1);
        Check(problems.Count == 0, view + ": no overlapping labels or controls " + string.Join(", ", problems));
    }

    private static bool Bad(Rect a, Rect b) =>
        Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.x, b.x) > 3f && Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.y, b.y) > 3f;
}
#endif
