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
/// Walks a team through every participant screen with scripted clicks at 960x600, 1280x720 and 1920x1080
/// and captures each one, together with the text that was really drawn on it (texts.txt). Two sessions per
/// size: a recorded one with AI messages up to a failed and retried save, and a preview without either.
/// Started by Tools > CLSR Modes > Run UI Cleanup Check. Output: Logs/CedarRefinement/08/TAG/tour.
/// All answers are invented.
/// </summary>
public sealed class UiCleanupDriver : MonoBehaviour
{
    private static readonly Vector2Int[] Sizes = { new(960, 600), new(1280, 720), new(1920, 1080) };
    private readonly StringBuilder report = new StringBuilder(), texts = new StringBuilder();
    private int failures;
    private string root, folder, data;

    private static ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!UnityEditor.SessionState.GetBool("CLSR.UiCleanup", false)) return;
        UnityEditor.SessionState.SetBool("CLSR.UiCleanup", false);
        var go = new GameObject("UI Cleanup Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<UiCleanupDriver>();
    }

    private void Start()
    {
        Application.runInBackground = true;
        root = CheckOutput.Folder("tour");
        data = Path.Combine(Application.temporaryCachePath, "clsr-ui-cleanup", DateTime.Now.ToString("MMdd-HHmmss"));
        Directory.CreateDirectory(data);
        ReviewStudyFlow.AutomatedResearchFolder = data;
        StartCoroutine(Run());
    }

    private void OnDestroy() => ReviewStudyFlow.AutomatedResearchFolder = null;

    private void Check(bool ok, string what)
    {
        if (!ok) failures++;
        report.AppendLine((ok ? "PASS " : "FAIL ") + what);
        Save();
    }

    private void Save()
    {
        File.WriteAllText(Path.Combine(root, "report.txt"), report.ToString());
        File.WriteAllText(Path.Combine(root, "texts.txt"), texts.ToString());
    }

    // ------------------------------------------------------------------ input
    private static IEnumerator Until(Func<bool> condition, float seconds = 30f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }

    private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
    private static IEnumerator Settled() { yield return new WaitForSecondsRealtime(.7f); } // new screens ignore the end of a click burst
    private static Rect Anchor(string key) => Flow.DevAnchor(key, out Rect rect) ? rect : default;
    private static Vector2 Ground => new(Screen.width * .55f, Screen.height * .97f);

    private IEnumerator Action()
    {
        yield return Settled();
        yield return GameViewInput.Click(Anchor("action").center);
        yield return Frames(2);
    }

    private IEnumerator PanelAction()
    {
        yield return Settled();
        yield return GameViewInput.Click(Flow.DevPanelAction.center);
        yield return Frames(2);
    }

    private IEnumerator Ready()
    {
        yield return Until(() => Flow.DevPhase == "Handoff", 8f);
        yield return Settled();
        yield return GameViewInput.Click(Flow.DevHandoffReady.center);
        yield return Until(() => Flow.DevPhase != "Handoff", 5f);
        yield return Frames(3);
    }

    private IEnumerator Marker(string site)
    {
        yield return GameViewInput.Click(Anchor("marker:" + site).center);
        yield return GameViewInput.MoveTo(Ground);
        yield return Frames(2);
    }

    private IEnumerator Press(string key)
    {
        yield return Settled();
        if (Flow.DevFormAnchor(key, out Rect rect)) yield return GameViewInput.Click(rect.center);
        else Check(false, "no target " + key);
        yield return Frames(2);
    }

    private IEnumerator Scroll(float notches)
    {
        Rect view = Flow.DevFormViewport;
        yield return GameViewInput.Wheel(new Vector2(view.xMax - 24f, view.center.y), notches);
        yield return Frames(3);
    }

    private IEnumerator Phase(string phase)
    {
        yield return Until(() => Flow != null && Flow.DevPhase == phase, 15f);
        if (Flow == null || Flow.DevPhase != phase) Check(false, "expected " + phase + ", at " + Flow?.DevPhase);
        yield return Frames(4);
    }

    // ------------------------------------------------------------------ captures
    private IEnumerator Shot(string name)
    {
        yield return Frames(3);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
        texts.AppendLine($"[{Screen.width}x{Screen.height}] {name}");
        string last = null;
        foreach (var (text, rect, size) in FrostUi.Drawn)
        {
            if (rect.xMax < 0f || rect.yMax < 0f || rect.x > Screen.width || rect.y > Screen.height) continue;
            string line = $"    {Mathf.RoundToInt(rect.x),5},{Mathf.RoundToInt(rect.y),5} {size,3}px  {text.Replace("\n", " / ")}";
            if (text == last) continue; // the soft shadow draws the same line first
            last = text;
            texts.AppendLine(line);
        }
        Save();
        yield return Frames(2);
        Inspect(name);
    }

    // ------------------------------------------------------------------ what every capture must satisfy
    /// <summary>Lines the cleanup removed. None of them may come back on any play screen (Help may explain them).</summary>
    private static readonly string[] Gone =
    {
        "CASCADE LAB", "FULL GAME", "BEFORE THE OUTCOME", "AFTER THE OUTCOME", "PRIVATE PROPOSAL", "question is optional", "· Round", "/ round ",
        "Look over", "Next, each player", "Only you can see this", "Your private proposal", ", private", "Choose sites on the map", "No destinations",
        "Choose one site", "marked blue", "is in range.", "last round.", "Pass the device", "Pass to", "look away", "You may skip", "PRIVATE ", "Scenario complete",
        "New intelligence report", "not ready yet", "carries over", "next round", "in round ", "for round ", "LP spent", "carried over", "unused", "Practice complete",
        "Cedar Valley begins", "No one will be sent", "Scroll for more", "THIS ROUND", "WHOLE GAME", "identifying details", "steps beyond",
    };
    private static readonly string[] GoneExactly = { "Map", "Result", "Final plan", "Destinations", "Final destinations", "CEDAR VALLEY", "Discussion", "Reconsider", "Practice points", "Practice points left" };

    private static List<(string text, Rect rect, int size)> Lines(Func<Rect, bool> where) =>
        FrostUi.Drawn.Where(line => where(line.rect) && line.rect.Overlaps(new Rect(0, 0, Screen.width, Screen.height))).ToList();

    private static string Join(IEnumerable<string> lines) => "[" + string.Join(" | ", lines) + "]";

    private void Inspect(string name)
    {
        string[] all = FrostUi.Drawn.Select(line => line.text).ToArray();
        bool helping = Flow != null && (Flow.DevHelpOpen || Flow.DevInPractice && Flow.DevGuideStep != "");
        string[] back = helping ? new string[0] : all.Where(t => GoneExactly.Contains(t) || Gone.Any(t.Contains)).Distinct().ToArray();
        Check(back.Length == 0, name + ": no removed line is back " + Join(back));
        if (all.Any(t => t.IndexOf("Cedar Valley", StringComparison.OrdinalIgnoreCase) >= 0)) Check(false, name + ": the scenario name is on screen");
        if (Flow == null) return;
        if (Flow.DevPhase != "Setup" && all.Any(t => t.Contains("made-up answers")) && !helping) Check(false, name + ": the recording notice belongs to setup");
        if (Flow.DevBadges.Count > 0 && Flow.DevPhase != "Handoff" && Flow.DevPhase != "TelescopeView" && !Flow.DevStopOpen) InspectBoard(name);
        if (Flow.DevStopOpen)
        {
            Check(all.Contains("End this session?") && all.Contains("Keep playing") && all.Contains("A player withdraws"), name + ": stop and withdrawal are there");
            return;
        }
        int player = Flow.DevPlayer + 1;
        switch (Flow.DevPhase)
        {
            case "PreOutcome":
            case "PostOutcome": InspectForm(name, player); break;
            case "Setup":
            case "ScenarioResult":
            case "Complete": InspectPanel(name); break;
            case "Observe":
                InspectPoints(name, Flow.DevBalance, 0, 0, "available");
                Check(Flow.DevColumn.width == 0f && !Flow.DevAnchor("column", out _) && !Flow.DevOverHud(new Vector2(Screen.width * .1f, Screen.height * .3f)),
                    name + ": no column, and the map is live where it was");
                break;
            case "Handoff":
                string[] cover = all.Except(new[] { "Ready", "Stop session", "Restart practice", "Skip (reviewer)" }).ToArray();
                Check(cover.SequenceEqual(new[] { "Player " + player, "Private judgments" }) && all.Count(t => t == "Ready") == 1, name + ": the card holds " + Join(cover) + " and Ready");
                break;
            case "TelescopeSelect":
                string chosen = Flow.DevSelectedSite;
                string[] named = all.Where(t => chosen != null && t != chosen && !t.StartsWith(chosen + "  ") && t.Contains(chosen)).ToArray();
                Check(all.Count(t => t.Contains("Player " + player)) <= 2 && (chosen == null || named.SequenceEqual(new[] { "Observe " + chosen })), // the header's shadow draws its line twice
                    name + ": the player once, a chosen site only on its action " + Join(named));
                break;
            case "TelescopeView":
                Check(all.Count(t => t.StartsWith("Player ")) == 1 && all.Any(t => t == "Aiming the telescope…") == !Flow.DevSightingViewing && all.Contains("FAR") &&
                      (!Flow.DevSightingViewing || all.Contains("Site cost") && all.Contains(":")), name + ": player, site, cost, clock and focus control");
                break;
            case "WaitForSupport":
                Check(all.Count(t => t.Contains("message")) == 1, name + ": one waiting line " + Join(all.Where(t => t.Contains("message"))));
                break;
            case "Intervention":
                Check(all.Contains(Flow.DevInterventionLabel) && all.Contains(Flow.DevMessage), name + ": the whole message under its own label " + Join(new[] { Flow.DevInterventionLabel }));
                break;
        }
    }

    /// <summary>The finished or current round's points: the numeral, its words, and icons in the right states.</summary>
    private void InspectPoints(string name, int left, int spent, int expired, string word)
    {
        var points = Flow.DevPoints;
        string[] all = FrostUi.Drawn.Select(l => l.text).ToArray();
        Check(points.left == left && points.spent == spent && points.expired == expired && points.draft == 0 && points.missing == 0 && all.Contains(left.ToString()) && all.Contains((left == 1 ? "point " : "points ") + word),
            $"{name}: {points.left} left, {points.spent} spent, {points.expired} expired (expected {left}, {spent}, {expired}), \"{left} {(left == 1 ? "point" : "points")} {word}\"");
    }

    /// <summary>Prices on every unpaid site, each badge right of its own marker, nothing on top of anything else, signs in branch order.</summary>
    private void InspectBoard(string name)
    {
        var problems = new List<string>();
        Dictionary<string, Rect> badges = Flow.DevBadges, signs = Flow.DevSigns;
        string[] all = FrostUi.Drawn.Select(l => l.text).ToArray();
        Rect Marker(string id) => Anchor("marker:" + id);
        foreach (var badge in badges)
        {
            Rect marker = Marker(badge.Key);
            string price = badge.Key + "  " + Flow.DevSceneDifficulty(badge.Key) + " LP";
            bool shown = badge.Key == Flow.DevPreviewSite || (Flow.DevReached(badge.Key) ? all.Contains(badge.Key) && !all.Contains(price) : all.Contains(price));
            if (!shown) problems.Add(badge.Key + " does not show " + (Flow.DevReached(badge.Key) ? "as reached" : price));
            if (badge.Value.x < marker.xMax - 1f || badge.Value.x > marker.xMax + 40f * FrostUi.S) problems.Add(badge.Key + " is not at the right of its marker");
            if (Mathf.Abs(badge.Value.center.y - marker.center.y) > 2.4f * badge.Value.height) problems.Add(badge.Key + " strays from its marker");
            foreach (var other in badges.Where(o => string.CompareOrdinal(o.Key, badge.Key) > 0)) if (Touch(badge.Value, other.Value)) problems.Add(badge.Key + "/" + other.Key);
            foreach (string id in badges.Keys) if (Touch(badge.Value, Marker(id))) problems.Add(badge.Key + " on marker " + id);
            foreach (var sign in signs) if (Touch(badge.Value, sign.Value)) problems.Add(badge.Key + "/sign " + sign.Key);
            if (Touch(badge.Value, Anchor("action")) || Touch(badge.Value, Anchor("zoom")) || Touch(badge.Value, Anchor("help"))) problems.Add(badge.Key + " on a control");
        }
        foreach (var sign in signs)
        {
            foreach (var other in signs.Where(o => string.CompareOrdinal(o.Key, sign.Key) > 0)) if (Touch(sign.Value, other.Value)) problems.Add("signs " + sign.Key + "/" + other.Key);
            foreach (string id in badges.Keys) if (Touch(sign.Value, Marker(id))) problems.Add("sign " + sign.Key + " on marker " + id);
            bool progress = FrostUi.Drawn.Any(l => l.text.EndsWith(" observed") && sign.Value.Contains(l.rect.position));
            if (progress == Flow.DevVerified(sign.Key)) problems.Add("sign " + sign.Key + (progress ? " still counts observations" : " lacks its progress"));
        }
        string[] order = signs.OrderBy(o => o.Value.center.x).Select(o => o.Key).ToArray();
        string[] want = signs.Keys.OrderBy(k => badges.Keys.Where(id => id[0] == k[0]).DefaultIfEmpty(k).Average(id => Marker(id).center.x)).ToArray();
        if (!Flow.DevInPractice && !order.SequenceEqual(want)) problems.Add("signs run " + Join(order) + ", branches " + Join(want));
        Check(problems.Count == 0, $"{name}: {badges.Count} site badges and {signs.Count} signs in place {Join(problems.Distinct())}");
    }

    private static bool Touch(Rect a, Rect b) => a.width > 0f && b.width > 0f &&
        Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.x, b.x) > 1f && Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.y, b.y) > 1f;

    private static string Places() => string.Join(";", Flow.DevBadges.Concat(Flow.DevSigns).OrderBy(p => p.Key).Select(p => p.Key + p.Value)) + Anchor("camp");

    /// <summary>Panel, body and action in order, inside the window, no taller than needed, and a scroll cue only when there is more.</summary>
    private void InspectPanel(string name)
    {
        Rect panel = Flow.DevPanelRect, body = Flow.DevPanelBody, action = Flow.DevPanelAction;
        float gap = FrostUi.Gap, pad = FrostUi.Pad;
        bool cue = Flow.DevMoreCue, more = Flow.DevPanelScrolls && Flow.DevPanelHidden >= 6f * FrostUi.S;
        Check(panel.x >= 0f && panel.yMax <= Screen.height - pad + 1f && body.y >= panel.y && action.y >= body.yMax && action.yMax <= panel.yMax && cue == more,
            $"{name}: panel {panel.height:0} px of {Screen.height - 2f * pad:0}, action in reach, {(more ? Flow.DevPanelHidden.ToString("0") + " px below the scroll cue" : "nothing hidden")}");
        Check(action.y - body.yMax <= gap + 2f || FrostUi.Drawn.Any(line => line.text == Flow.DevError), name + ": the action follows the content after one gap");
    }

    /// <summary>The fixed heading and nothing else above the first question.</summary>
    private void InspectForm(string name, int player)
    {
        InspectPanel(name);
        Rect panel = Flow.DevPanelRect, body = Flow.DevPanelBody;
        var above = Lines(r => r.x < panel.xMax && r.yMax <= body.y + 1f);
        var expected = new List<string> { "Player " + player };
        if (Flow.DevPhase == "PreOutcome") Check(Flow.DevFinalShown.OrderBy(id => id).SequenceEqual(Flow.DevFinalTargets.OrderBy(id => id)), name + ": the plan line names exactly the locked sites");
        if (Flow.DevPhase == "PreOutcome") expected.Add(Flow.DevFinalTargets.Length == 0 ? "No dispatch" : string.Join(", ", Flow.DevFinalShown) + " · " + Flow.DevFinalCost + " LP");
        Check(above.Select(l => l.text).SequenceEqual(expected), name + ": above the questions stands exactly " + Join(above.Select(l => l.text)));
        Check(above.Count > 0 && above[0].size == FrostUi.QuietTitle.fontSize && Mathf.Abs(above[0].rect.x - body.x) < 1.5f, name + ": in the large player font, left aligned");
        if (above.Count == 0 || Flow.DevScroll > .5f) return;
        var first = Lines(r => r.x < panel.xMax && r.y >= body.y - 1f).OrderBy(l => l.rect.y).First();
        float space = first.rect.y - above.Last().rect.yMax;
        string opening = Flow.DevQuestions.Select(CedarSurvey.Item).First(q => q.Kind == SurveyKind.Text == (Flow.DevFormPage == 1)).Text;
        Check(first.text == opening && space <= FrostUi.Gap + 2f && space >= FrostUi.Gap - 2f, $"{name}: one gap ({space:0} px), then \"{first.text}\"");
    }

    // ------------------------------------------------------------------ the last ratings page by hand
    /// <summary>Keyboard, resizing, Back and a press on empty panel space, on player 1's last ratings.</summary>
    private IEnumerator Interactions(Vector2Int size)
    {
        yield return Scroll(60f);
        Check(Flow.DevScroll < 1f, "the page scrolls back to the top");
        Rect heading = Lines(r => true).First(l => l.text == "Player 1").rect;
        int seen = 0, hidden = 0, count = Flow.DevFormAnchorKeys.Length;
        FrostUi.SetFocus(-1, false); // the last press left it on an answer near the end
        for (int i = 0; i < count; i++)
        {
            yield return GameViewInput.Key(KeyCode.Tab);
            yield return Frames(2);
            Rect at = FrostUi.FocusedRect, body = Flow.DevPanelBody;
            if (at.yMin >= body.yMin - 1f && at.yMax <= body.yMax + 1f) seen++; else hidden++;
        }
        Check(seen == count && hidden == 0, $"Tab keeps every one of {count} answers in view ({hidden} out of sight)");
        Check(Lines(r => true).First(l => l.text == "Player 1").rect == heading, "the player's name never moves");
        yield return GameViewInput.Key(KeyCode.Space);
        yield return Frames(2);
        Check(Flow.DevSelectedAnswer("ai_reliance") == "skip" && Flow.DevPhase == "PostOutcome", "Space chooses the last answer, Skip, and submits nothing");
        Rect panel = Flow.DevPanelRect;
        yield return GameViewInput.Click(new Vector2(panel.center.x, panel.y + 4f));
        Check(Flow.DevPhase == "PostOutcome" && Flow.DevFormPage == 0, "a press on the panel itself does nothing");

        yield return Resize(new Vector2Int(1600, 900));
        yield return Shot("44b-resized-1600x900");
        yield return Resize(size);
        yield return Shot("44c-resized-back");

        yield return PanelAction();
        Check(Flow.DevFormPage == 1, "on to the written page");
        Flow.DevWrite("last_round_reflection", "Made-up text.");
        yield return Settled();
        Rect back = Lines(r => true).First(l => l.text == "Back to ratings").rect;
        yield return GameViewInput.Click(back.center);
        yield return Frames(3);
        Check(Flow.DevFormPage == 0 && Flow.DevSelectedAnswer("ai_reliance") == "skip", "Back returns to the ratings with their answers");
        yield return Press("ai_reliance:relied_a_little");
        yield return PanelAction();
        Check(Flow.DevFormPage == 1 && Flow.DevTextAnswer("last_round_reflection") == "Made-up text.", "and the written text is still there");
    }

    // ------------------------------------------------------------------ the tour
    private IEnumerator Run()
    {
        uint width, height;
        UnityEditor.PlayModeWindow.GetRenderingResolution(out width, out height);
        yield return Until(() => FindAnyObjectByType<StartMenuController>() != null);
        foreach (Vector2Int size in Sizes)
        {
            yield return Resize(size);
            folder = Path.Combine(root, size.x + "x" + size.y);
            Directory.CreateDirectory(folder);
            report.AppendLine($"== {size.x}x{size.y} (Screen {Screen.width}x{Screen.height})");
            yield return Recorded(size);
            yield return Preview(size);
            yield return Branches();
        }
        report.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
        Save();
        Debug.Log("[ui cleanup] " + (failures == 0 ? "ALL CHECKS PASSED" : failures + " FAILED") + "\n" + report);
        yield return Resize(new Vector2Int((int)width, (int)height));
        UnityEditor.EditorApplication.ExitPlaymode();
    }

    private static IEnumerator Resize(Vector2Int size)
    {
        UnityEditor.PlayModeWindow.SetCustomRenderingResolution((uint)size.x, (uint)size.y, "CLSR " + size.x + "x" + size.y);
        yield return Frames(8);
    }

    private IEnumerator Setup()
    {
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        yield return Frames(4);
        FindAnyObjectByType<StartMenuController>().StartGame(true); // the researcher setup has the settings these checks press
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Setup");
        yield return Frames(6);
        yield return GameViewInput.MoveTo(Ground);
    }

    private IEnumerator Cedar()
    {
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Observe");
        yield return Frames(8);
    }

    private IEnumerator Leave()
    {
        GameModes.ReturnToMenu();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        yield return Frames(4);
    }

    /// <summary>Condition 3 with the research record on, to the end of the game.</summary>
    private IEnumerator Recorded(Vector2Int size)
    {
        yield return GameViewInput.MoveTo(new Vector2(4, 4));
        yield return Shot("01-menu");
        yield return Setup();
        yield return Shot("02-setup-preview");
        yield return Press("condition:3");
        yield return Press("toggle:research");
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("03-setup-recording");
        Flow.DevStartPractice(3, true, true, size.x == 1280);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null && Flow.DevPhase == "Observe");
        yield return Frames(8);
        yield return Shot("04-practice-overview");
        Flow.DevStartJudgments();
        yield return Shot("05-practice-telescope"); // one learner: no hand-off before the look
        Flow.DevReturnToObserve();
        yield return Frames(2);
        Flow.DevRunPractice();
        yield return Shot("06-practice-complete");
        Flow.DevStartScenario();
        yield return Cedar();

        // ----- round 1: one private turn in full, then the shared decision
        yield return Shot("10-overview-round-1");
        yield return Action();
        yield return Phase("Handoff");
        yield return Shot("11-handoff-player-1");
        yield return Ready();
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("12-telescope-choose");
        yield return Marker("W3");
        yield return Shot("13-telescope-out-of-range");
        yield return Marker("W2");
        yield return Shot("14-telescope-chosen");
        yield return Action();
        yield return new WaitForSecondsRealtime(.9f);
        yield return Shot("15-telescope-aiming");
        yield return Until(() => Flow.DevSightingViewing, 15f);
        yield return new WaitForSecondsRealtime(1f);
        yield return Shot("16-telescope-look");
        Flow.DevEndSighting();
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("17-proposal-empty");
        yield return Marker("W1");
        yield return Shot("18-proposal-plan");
        yield return Hover("marker:N1", "18b-proposal-hover-N1");
        yield return Hover("marker:W3", "18c-proposal-hover-W3");
        yield return Scroll(-60f);
        yield return Shot("19-proposal-last-question");
        Flow.DevFinishInitial();
        yield return Shot("20-handoff-player-2");
        for (int p = 1; p < 3; p++)
        {
            Flow.DevTelescopeReady();
            Flow.DevSkipSighting();
            Flow.DevFinishInitial();
            yield return null;
        }
        yield return Phase("Discuss");
        Flow.DevRestartClock();
        yield return Shot("21-discussion-empty");
        yield return Action();
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("22-send-no-one");
        yield return Marker("W1");
        yield return Marker("C1");
        yield return Shot("23-discussion-plan");
        yield return Marker("R1");
        yield return Shot("24-over-budget");
        yield return Marker("R1");
        Flow.DevHoldForSupport();
        yield return Shot("25-message-loading");
        Flow.DevDeliverSupport("Which site would change your plan most if it were empty?");
        yield return Shot("26-message-mock");
        yield return Action();
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("27-reconsider");
        yield return Marker("C1");
        yield return Action();
        yield return GameViewInput.MoveTo(Ground);
        yield return Phase("FinalPlan");
        yield return Shot("28-final-plan-changed");
        yield return Action();
        yield return Phase("Handoff");
        yield return Shot("29-handoff-before-outcome");
        yield return Ready();
        yield return PanelAction();
        yield return Ready();
        yield return Shot("30-player-2-before-outcome");
        yield return Scroll(-60f);
        yield return Shot("31-player-2-before-outcome-end");
        yield return PanelAction();
        yield return Ready();
        yield return PanelAction();
        yield return Phase("Result");
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("32-result-round-1");
        InspectPoints("result of round 1", 1, 1, 0, "left");
        yield return Hover("lp", "32b-result-round-1-points");
        yield return Action();
        yield return Phase("Handoff");
        yield return Shot("33-handoff-after-outcome");
        yield return Ready();
        yield return Shot("34-player-1-after-outcome-round-1");
        Flow.DevFinishPostOutcomes();
        yield return Phase("Observe");
        yield return Shot("35-overview-round-2");
        InspectPoints("round 2 opens", 3, 0, 0, "available");
        yield return Hover("lp", "35b-overview-round-2-points");

        // ----- round 2: a branch is confirmed, nobody is sent; round 3 is saved
        Flow.DevStartJudgments();
        foreach (string look in new[] { "C1", "C2", "W2" })
        {
            yield return null;
            Flow.DevTelescopeReady();
            Flow.DevSelectNode(look);
            Flow.DevBeginSighting(look);
            Flow.DevEndSighting();
            Flow.DevFinishInitial();
        }
        yield return Phase("Discuss");
        yield return Shot("36-discussion-confirmed");
        Flow.DevCompleteRound();
        yield return Phase("Result");
        yield return Shot("37-result-no-one-sent");
        InspectPoints("no dispatch with 3 points", 2, 0, 1, "left");
        yield return Hover("lp", "37a-result-no-one-sent-points");
        Flow.DevAfterResult();
        yield return Frames(4);
        InspectPoints("round 3 opens", 6, 0, 0, "available");
        Flow.DevOpenRoundBoard();
        Flow.DevAdvanceBoard();
        yield return Phase("Intervention");
        Flow.DevContinueIntervention();
        Flow.DevToFinalPlan();
        Flow.DevAdvanceBoard();
        yield return Ready();
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("37b-player-1-before-outcome-empty-plan");
        Flow.DevFinishPreOutcomes();
        yield return Phase("Result");
        Flow.DevAfterResult();

        // ----- round 4: the message is really shown, then all three last turns
        yield return Phase("Observe");
        yield return Shot("38-overview-round-4");
        Flow.DevOpenRoundBoard();
        yield return Frames(3);
        foreach (string site in new[] { "W3", "W4", "C1" }) Flow.DevToggleDestination(site);
        yield return Shot("39-discussion-three-routes");
        Flow.DevCompleteRound();
        yield return Phase("Result");
        yield return Shot("40-result-round-4");
        InspectPoints("last result with points to spare", 2, 6, 0, "left");
        yield return Hover("lp", "40a-result-round-4-points");
        yield return Action();
        yield return Phase("Handoff");
        yield return Shot("40b-handoff-round-4");
        yield return Ready();
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("41-player-1-after-outcome");
        yield return Scroll(-5f);
        yield return Shot("42-player-1-after-outcome-scrolled");
        yield return Scroll(-60f);
        yield return Shot("43-player-1-after-outcome-end");
        yield return Press("ai_reliance:relied_a_little");
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("44-player-1-last-question-answered");
        yield return Interactions(size);
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("45-player-1-written");
        yield return PanelAction();
        yield return Ready();
        yield return PanelAction();
        yield return PanelAction();
        yield return Ready();
        yield return Shot("46-player-3-after-outcome");
        yield return PanelAction();
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("47-player-3-written");
        Flow.DevWrite("decisive_choice", string.Concat(Enumerable.Repeat("Made-up answer that runs over several lines so that the field has to grow. ", 9)));
        yield return Shot("48-player-3-written-long");
        yield return Scroll(-60f);
        yield return Shot("49-player-3-written-end");

        // ----- the last submission saves the session: blocked once, then retried
        FileStream busy = new FileStream(Path.Combine(data, ".cedar_research.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        yield return PanelAction();
        yield return Phase("ScenarioResult");
        yield return Shot("50-scenario-save-failed");
        busy.Dispose();
        yield return Press("retry");
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("51-scenario-save-retried");
        Check(ReviewStudyFlow.DevUnsaved == 0, "the retried save succeeds");
        yield return PanelAction();
        yield return Phase("Complete");
        yield return Shot("52-complete-recorded");
        yield return Leave();
    }

    private IEnumerator Hover(string anchor, string name, Action expect = null)
    {
        yield return GameViewInput.MoveTo(Anchor(anchor).center);
        yield return Shot(name);
        expect?.Invoke();
        yield return GameViewInput.MoveTo(Ground);
        yield return Frames(2);
    }

    /// <summary>A fresh map: whole-route prices, a round that spends everything, and four sites observed on a branch that needs three.</summary>
    private IEnumerator Branches()
    {
        yield return Setup();
        Flow.DevStartPractice(1, true);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null);
        yield return Frames(3);
        Flow.DevSkipPractice();
        yield return Cedar();
        yield return Looks("W1", "W2", "C1");
        string rest = Places();
        bool Drawn(string text) => FrostUi.Drawn.Any(l => l.text == text);
        yield return Hover("marker:N1", "80-hover-N1", () => Check(Drawn("N1  +1 LP") && !FrostUi.Drawn.Any(l => l.text.StartsWith("Site ") && l.text.EndsWith("LP")) && Places() == rest, "N1: one line, +1 LP, and nothing moved"));
        yield return Hover("marker:W3", "81-hover-W3", () => Check(Drawn("W3  +4 LP") && Drawn("Site 2 LP + trail 2 LP") && Places() == rest, "W3 alone: +4 LP, 2 of them trail, and nothing moved"));
        yield return Hover("marker:W4", "81b-hover-W4", () => Check(Drawn("W4  +4 LP") && Places() == rest, "W4 alone: +4 LP"));
        yield return Marker("W3");
        yield return Hover("marker:W4", "82-hover-W4-with-W3", () => Check(Drawn("W4  +2 LP") && !FrostUi.Drawn.Any(l => l.text.StartsWith("Site ") && l.text.EndsWith("LP")) && Flow.DevDraftCost == 4 && Places() == rest, "with W3 drafted W4 adds 2 LP"));
        Flow.DevToggleDestination("W4");
        Check(Flow.DevDraftCost == 6, "W3 and W4 together cost 6 LP");
        Flow.DevToggleDestination("W4");
        foreach (string id in Flow.DevBadges.Keys.ToArray())
        {
            yield return GameViewInput.MoveTo(Flow.DevBadges[id].center);
            yield return Frames(2);
            if (Flow.DevPreviewSite != id || Places() != rest) Check(false, "pointing at the badge of " + id + " previews " + Flow.DevPreviewSite + (Places() != rest ? " and moves labels" : ""));
        }
        Check(Places() == rest, "pointing at all 16 badges selects their own sites and moves nothing");
        yield return Marker("W3");
        Flow.DevToggleDestination("W1");
        Flow.DevToggleDestination("C1");
        Flow.DevCompleteRound();
        yield return Phase("Result");
        yield return Shot("83-result-everything-spent");
        InspectPoints("everything spent", 0, 2, 0, "left");
        yield return Hover("lp", "83b-result-everything-spent-points");
        Flow.DevAfterResult();
        yield return Phase("Observe");
        yield return Looks("W3", "W4", "C2");
        yield return Shot("84-discussion-two-confirmed");
        yield return GameViewInput.Click(Anchor("branch:W1").center);
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("85-card-four-observed");
        Check(Flow.DevObserved("W1") == 4 && Flow.DevVerified("W1") && FrostUi.Drawn.Any(l => l.text == "Sites observed") && FrostUi.Drawn.Any(l => l.text == "4") && !FrostUi.Drawn.Any(l => l.text.StartsWith("4 /")), "West Woods: four different sites observed, shown as 4");
        foreach (string id in new[] { "W1", "W2", "W3", "W4" })
            if (Touch(Anchor("card:W1"), Anchor("marker:" + id))) Check(false, "the open card hides site " + id);
        string open = Places();
        yield return GameViewInput.Click(Anchor("branch:W1").center);
        yield return GameViewInput.MoveTo(Ground);
        yield return Frames(3);
        Check(Places() == open, "closing the card moves no label");
        yield return GameViewInput.Click(Anchor("branch:N1").center);
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("86-card-estimate");
        yield return Leave();
    }

    private IEnumerator Looks(params string[] sites)
    {
        Flow.DevStartJudgments();
        foreach (string site in sites)
        {
            yield return null;
            Flow.DevTelescopeReady();
            Flow.DevSelectNode(site);
            Flow.DevBeginSighting(site);
            Flow.DevEndSighting();
            Flow.DevFinishInitial();
        }
        yield return Phase("Discuss");
        yield return GameViewInput.MoveTo(Ground);
    }

    /// <summary>Nothing recorded: the other two conditions' messages, forms without AI questions, both end screens, help and a stopped session.</summary>
    private IEnumerator Preview(Vector2Int size)
    {
        yield return Setup();
        Flow.DevStartPractice(1, true);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null);
        yield return Frames(3);
        Flow.DevStartJudgments();
        Check(Flow.DevPhase == "TelescopeSelect", "practice goes straight to the telescope map (" + Flow.DevPhase + ")");
        yield return Shot("60-practice-telescope-preview");
        Flow.DevSkipPractice();
        yield return Cedar();
        Flow.DevStartJudgments();
        yield return Shot("61-handoff-preview");
        Flow.DevGoDiscuss();
        yield return Frames(3);
        yield return Marker("W1");
        yield return Action();
        yield return Phase("Intervention");
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("62-message-neutral");
        yield return GameViewInput.Click(Anchor("help").center);
        yield return Shot("63-help");
        yield return GameViewInput.Click(Anchor("help").center);
        yield return Action();
        yield return Action();
        yield return Action();
        yield return Phase("Handoff");
        Flow.DevFinishPreOutcomes();
        yield return Phase("Result");
        yield return Action();
        yield return Ready();
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("64-player-1-after-outcome-no-ai");
        Flow.DevFinishPostOutcomes();
        for (int guard = 0; guard < 4 && Flow.DevPhase == "Observe"; guard++)
        {
            Flow.DevOpenRoundBoard();
            Flow.DevCompleteRound();
            Flow.DevAfterResult();
            yield return Frames(2);
        }
        yield return Phase("ScenarioResult");
        yield return Shot("65-scenario-result-preview");
        yield return PanelAction();
        yield return Phase("Complete");
        yield return Shot("66-complete-preview");
        yield return Leave();

        yield return Setup();
        Flow.DevStartPractice(2, true, true);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null);
        yield return Frames(3);
        Flow.DevSkipPractice();
        yield return Cedar();
        Flow.DevGoDiscuss();
        yield return Frames(3);
        yield return Marker("C1");
        yield return Action();
        yield return Phase("Intervention");
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("67-message-recommendation");
        yield return Settled();
        yield return GameViewInput.Click(Anchor("help").center);
        yield return Frames(3);
        yield return Settled();
        yield return GameViewInput.Click(Anchor("helpstop").center);
        yield return Frames(3);
        yield return Shot("68-stop");
        Flow.DevStop("stopped");
        yield return Phase("Complete");
        yield return GameViewInput.MoveTo(Ground);
        yield return Shot("69-session-stopped");
        yield return Leave();
    }
}
#endif
