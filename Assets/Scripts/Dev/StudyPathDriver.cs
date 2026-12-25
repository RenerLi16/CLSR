#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The scored V3 path the way participants reach it: start menu, practice, four rounds, end. Scripted pointer and
/// key events go through the screens' own OnGUI. One session per condition. A listener on this computer stands in
/// for the Stage 5 service: it keeps each request and answers with the team's own plan, or a fixed question.
/// All answers are invented and nothing live is called.
/// Started by Tools > CLSR Modes > Run V3 Study Path Check. Output: Logs/CedarRefinement/11/study-path.
/// </summary>
public sealed class StudyPathDriver : MonoBehaviour
{
    private readonly StringBuilder report = new StringBuilder();
    private int failures, shot;
    private string root, tag;
    private Loopback service;
    private string previousProvider;

    private static ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;
    private static SiteNames Names => SiteNames.Cedar;
    private static string Id(string label) => Names.Id(label);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!UnityEditor.SessionState.GetBool("CLSR.StudyPath", false)) return;
        UnityEditor.SessionState.SetBool("CLSR.StudyPath", false);
        var go = new GameObject("Study Path Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<StudyPathDriver>();
    }

    private void Start()
    {
        previousProvider = UnityEditor.SessionState.GetString(ReviewStudyFlow.Stage5SettingKey, "");
        UnityEditor.SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, "");
        Application.runInBackground = true;
        root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "CedarRefinement", "11", "study-path"));
        Directory.CreateDirectory(root);
        Application.logMessageReceived += Console;
        StartCoroutine(Run());
    }

    private void OnDestroy()
    {
        Application.logMessageReceived -= Console;
        ReviewStudyFlow.AutomatedResearchFolder = null;
        if (previousProvider != null) UnityEditor.SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, previousProvider);
        service?.Dispose();
    }

    private int clips;

    private void Console(string text, string stack, LogType type)
    {
        // Unity's own remark about scripted events inside a scroll area; hardware events do not cause it
        if (text.StartsWith("GUI Error: You are pushing more GUIClips")) { clips++; return; }
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) Check(false, "console: " + text + "\n" + stack);
    }

    private bool Check(bool ok, string what)
    {
        if (!ok) failures++;
        report.AppendLine((ok ? "PASS " : "FAIL ") + what);
        File.WriteAllText(Path.Combine(root, "report.txt"), report.ToString());
        return ok;
    }

    private static IEnumerator Until(Func<bool> condition, float seconds = 30f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }
    private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
    private static IEnumerator Settled() { yield return new WaitForSecondsRealtime(.7f); }
    private static Rect Anchor(string key) => Flow.DevAnchor(key, out Rect rect) ? rect : default;
    private static bool Words(params string[] texts) => texts.All(text => FrostUi.Drawn.Any(line => line.text == text));
    private static string Screenful => string.Join(" | ", FrostUi.Drawn.Select(line => line.text));

    private IEnumerator Shot(string name)
    {
        yield return Frames(3);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(root, $"{tag}-{++shot:00}-{name}.png"));
        yield return Frames(2);
    }

    private IEnumerator Click(string anchor)
    {
        if (Anchor(anchor).width <= 0) { Check(false, "no target " + anchor + " in " + Flow.DevPhase + " " + Flow.DevGuideStep); yield break; }
        yield return GameViewInput.Click(Anchor(anchor).center);
        yield return Frames(2);
    }
    private IEnumerator Action() { yield return Settled(); yield return Click("action"); }
    private IEnumerator PanelAction() { yield return Settled(); yield return GameViewInput.Click(Flow.DevPanelAction.center); yield return Frames(2); }
    private IEnumerator Ready()
    {
        yield return Until(() => Flow.DevPhase == "Handoff", 8f);
        yield return Settled();
        yield return GameViewInput.Click(Flow.DevHandoffReady.center);
        yield return Until(() => Flow.DevPhase != "Handoff", 5f);
        yield return Frames(4);
    }

    /// <summary>Words that must never be on a screen of this version.</summary>
    private readonly HashSet<string> stray = new HashSet<string>();
    private void Update()
    {
        if (Flow == null || Flow.DevPhase == "Setup") return;
        foreach (var (text, _, _) in FrostUi.Drawn)
            if (Regex.IsMatch(text, @"\bLP\b|[Ee]stimat|\bEst\.|→|North Ridge|West Woods|River Road|Cliff Pass|\bN[1-4]\b|\bW[1-4]\b|\bR[1-5]\b") || !Flow.DevInPractice && Regex.IsMatch(text, "^Unknown$|^\\?$") && text != "?") stray.Add(text);
    }

    // ------------------------------------------------------------------ the run
    private IEnumerator Run()
    {
        yield return Until(() => FindAnyObjectByType<StartMenuController>() != null);
        service = new Loopback(8788);
        string data = Path.Combine(Application.temporaryCachePath, "clsr-study-path", DateTime.Now.ToString("MMdd-HHmmss"));
        Directory.CreateDirectory(data);

        if (!UnityEditor.SessionState.GetBool("CLSR.StudyPath.DissentOnly", false))
        {
            yield return Participant();
            yield return Researcher("direct", 2, new Vector2Int(1280, 720), data, false);
        }
        yield return Researcher("no-ai", 1, new Vector2Int(960, 600), null, false);
        yield return Researcher("dissent", 3, new Vector2Int(960, 600), null, true);

        Check(stray.Count == 0, "no earlier unit, estimate, site ID or branch name on any screen [" + string.Join(" | ", stray.Take(12)) + "]");
        File.WriteAllText(Path.Combine(root, "requests.json"), "[" + string.Join(",\n", service.Bodies) + "]");
        report.AppendLine("Scripted-event clip remarks from Unity: " + clips);
        string csv = Path.Combine(data, ResearchStore.DatasetName);
        if (!UnityEditor.SessionState.GetBool("CLSR.StudyPath.DissentOnly", false) && Check(File.Exists(csv), "the recorded session is saved")) File.Copy(csv, Path.Combine(root, "synthetic.csv"), true);
        report.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(root, "report.txt"), report.ToString());
        Debug.Log("[study path] " + (failures == 0 ? "ALL CHECKS PASSED" : failures + " FAILED"));
        UnityEditor.EditorApplication.ExitPlaymode();
    }

    private IEnumerator Size(Vector2Int size)
    {
        UnityEditor.PlayModeWindow.SetCustomRenderingResolution((uint)size.x, (uint)size.y, "CLSR " + size.x + "x" + size.y);
        yield return Frames(8);
    }

    // ----- players' own way in: random condition, whole practice, nothing skipped
    private IEnumerator Participant()
    {
        tag = "a-participant";
        report.AppendLine("== Participant path, 1280x720, assigned condition");
        yield return Size(new Vector2Int(1280, 720));
        var menu = FindAnyObjectByType<StartMenuController>();
        yield return Shot("menu");
        yield return GameViewInput.Click(menu.ButtonRect.center);
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Setup");
        yield return Frames(6);
        Check(!Regex.IsMatch(Screenful, "condition|Recommendation|Dissent|No AI|countdown|CSV"), "players see no condition, countdown or recording setting");
        yield return Shot("before-you-start");
        yield return PanelAction();
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null && Flow.DevGuideStep == "mission");
        Check(!ReviewStudyFlow.DevSkipTimers && ReviewStudyFlow.DevCondition is >= 1 and <= 3 && !ReviewStudyFlow.DevPreview, "a condition was assigned, clocks run, and this is no preview (condition " + ReviewStudyFlow.DevCondition + ")");
        yield return Practice(true);
        yield return Cedar();
        yield return Game(new[] { S("D1", "D2", "C1"), S("B1", "B2", "A1"), S("C2", "C3", "A2"), S("B3", null, null) }, true, true);
    }

    private IEnumerator Researcher(string name, int condition, Vector2Int size, string record, bool lesson)
    {
        tag = (record != null ? "b-" : lesson ? "d-" : "c-") + name;
        report.AppendLine($"== Researcher setup, {size.x}x{size.y}, condition {condition}" + (record != null ? ", recorded" : ""));
        yield return Size(size);
        ReviewStudyFlow.AutomatedResearchFolder = record;
        UnityEditor.SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, ReviewStudyFlow.Stage5Simulation);
        yield return GameViewInput.Click(FindAnyObjectByType<StartMenuController>().ResearcherRect.center);
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Setup");
        yield return Frames(6);
        yield return Press("condition:" + condition);
        yield return Press("toggle:skip");
        if (record != null) yield return Press("toggle:research");
        yield return Shot("setup");
        yield return PanelAction();
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null && Flow.DevGuideStep == "mission");
        yield return Frames(4);
        Check(ReviewStudyFlow.DevCondition == condition && ReviewStudyFlow.DevSkipTimers && ReviewStudyFlow.DevRecording == (record != null), "the researcher's settings reach the session");
        if (!lesson) { yield return Settled(); if (Flow.DevGuideButton("skip", out Rect rect)) yield return GameViewInput.Click(rect.center); }
        else yield return Practice(false); // the lesson again, in the small window
        yield return Cedar();
        if (record != null) yield return Game(new[] { S("D1", "D2", "C1"), S("B1", "B2", "A1"), S("C2", "C3", "A2"), S("B3", null, null) }, false, true);
        else yield return Game(new[] { S("B2", "B2", "B2"), S("B1", null, "A1"), S("D3", "C2", "C3"), S(null, null, null) }, false, false);
    }

    private IEnumerator Press(string key)
    {
        yield return Settled();
        if (Flow.DevFormAnchor(key, out Rect rect)) yield return GameViewInput.Click(rect.center); else Check(false, "no target " + key);
        yield return Frames(2);
    }

    // ----- practice, following whatever the guide lights
    private IEnumerator Practice(bool restart)
    {
        var seen = new List<string>();
        float end = Time.realtimeSinceStartup + 420f;
        while (Flow.DevPhase != "PracticeResult" && Time.realtimeSinceStartup < end)
        {
            string step = Flow.DevGuideStep;
            if (step == "" || Flow.DevPhase == "TelescopeView") { yield return Frames(5); continue; }
            if (!seen.Contains(step))
            {
                seen.Add(step);
                yield return Frames(6);
                Rect box = Flow.DevGuideBox;
                Check(box.width > 0 && box.xMin >= 0 && box.yMin >= 0 && box.xMax <= Screen.width && box.yMax <= Screen.height, $"  {Flow.DevGuideProgress} {step}: the card fits [{Flow.DevGuideTitle}] {Flow.DevGuideFigure}");
                if (step == "mission" || step == "unknown-B") Check(!Flow.DevPointsShown, "  no points counter before its own step");
                if (step == "points") Check(Flow.DevPointsShown && Words("4", "EP available"), "  the counter arrives with the first price");
                if (step == "unknown-A") Check(Flow.DevSign("A") == "0/2 observed" && Flow.DevSign("B") == "0/3 observed", "  signs start with progress only");
                if (step == "release-A") Check(Flow.DevGuideFigure == "2/2 observed" && Flow.DevSign("A") == "Confirmed 2 / 2 remaining" && Flow.DevObservedMark("A") && Flow.DevObservedMark("C") && !Flow.DevObservedMark("D"), "  2/2 confirms 2: " + Flow.DevSign("A"));
                if (step == "release-B") Check(Flow.DevSign("B") == "1/3 observed", "  Branch B stays unknown at 1/3");
                yield return Shot("practice-" + step);
            }
            if (step == "branch" || step == "branch-B" || step == "result") { yield return Settled(); yield return Click(step == "branch-B" ? "branch:B" : "branch:A"); }
            else if (step == "range-ask")
            {
                yield return Settled();
                yield return Click("marker:C");
                Check(Flow.DevGuideStep == "range-ask" && Flow.DevGuideHintText.Contains("A2"), "  a wrong answer is explained with labels: " + Flow.DevGuideHintText);
                yield return Settled();
                yield return Click("marker:G");
            }
            else if (step.StartsWith("choose-") || step.StartsWith("draft-")) { yield return Settled(); yield return Click("marker:" + step.Substring(step.Length - 1)); }
            else if (step == "note-A" && !Flow.DevNoteShown("A").HasValue)
            {
                yield return Settled();
                yield return Note("A", "0");
                Check(Flow.DevNoteShown("A") == 0 && Flow.DevDraft.Length == 0 && Flow.DevPhase == "Initial", "  a note of 0 is kept; nothing is planned or submitted");
                yield return Shot("practice-note-kept");
                if (!restart) continue;
                restart = false;
                yield return GuideButton("restart");
                yield return GuideButton("restart!");
                yield return Until(() => Flow != null && Flow.DevGuideStep == "mission", 10f);
                yield return Frames(4);
                Check(Flow.DevNoteKept(0, "A") == null && Flow.DevBalance == 4, "  restarting practice forgets the note");
            }
            else if (step == "unknown-B" && Flow.DevGuideButton("back", out Rect back))
            {
                yield return Settled();
                yield return GameViewInput.Click(back.center);
                yield return Frames(3);
                Check(Flow.DevGuideReviewing, "  Back re-reads an earlier card");
                for (int i = 0; i < 12 && Flow.DevGuideReviewing; i++) yield return GuideButton("next");
                yield return GuideButton("next");
            }
            else if (Flow.DevGuideButton("next", out _)) yield return GuideButton("next");
            else yield return Action();
            yield return Frames(2);
        }
        Check(Flow.DevPhase == "PracticeResult" && Flow.DevTotalRescued == 2 && Flow.DevLastOutcome?.Spent == 4, "practice ends with one dispatch: 2 rescued for 4 EP");
        yield return Shot("practice-ready");
        yield return Action();
    }

    private IEnumerator GuideButton(string id)
    {
        yield return Settled();
        if (Flow.DevGuideButton(id, out Rect rect)) yield return GameViewInput.Click(rect.center); else Check(false, "guide button " + id + " missing at " + Flow.DevGuideStep);
        yield return Frames(3);
    }

    private IEnumerator Note(string site, string digits)
    {
        yield return Click("label:" + site);
        if (!Check(Flow.DevNoteEditing == site, "  the label of " + site + " opens its note")) yield break;
        string log = ReviewStudyFlow.DevLog + ReviewStudyFlow.DevResearchCsv;
        foreach (char digit in digits) yield return Click("note:" + digit);
        yield return Click("note:done");
        Check(Flow.DevNoteEditing == "", "  the note closes");
        Check(ReviewStudyFlow.DevLog + ReviewStudyFlow.DevResearchCsv == log, "  writing it added nothing to the event log or the record");
    }

    private IEnumerator Cedar()
    {
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Observe");
        yield return Frames(8);
        Check(Flow.DevRulesetId == CedarBalance.Ruleset && !ReviewStudyFlow.DevPreview && ReviewStudyFlow.DevHasHistory && Flow.DevRound == 1 && Flow.DevBalance == 2, "the scored game runs V3 as a normal session with its history: 2 EP");
        Check(Names.Site("C1") == "D1" && new[] { "N1", "W1", "R1", "C1" }.All(r => Flow.DevSign(r) == $"0/{Flow.DevNeeded(r)} observed"), "every branch starts at zero progress and without a number");
        Check(Words("A1  3 EP", "D1  1 EP", "C3  2 EP", "Alpine Ridge", "Birch Woods", "Creek Road", "Drift Pass"), "labels show names and prices");
        CedarBalance preset = JsonUtility.FromJson<CedarBalance>(File.ReadAllText(Path.Combine(Application.dataPath, "../Tools/MapBalance/CedarFour/V3/preset.json")));
        bool same = true;
        for (int i = 0; i < preset.ids.Length; i++)
            same &= Flow.DevSceneDifficulty(preset.ids[i]) == preset.costs[i] && Flow.DevSceneSurvivorCount(preset.ids[i]) == preset.survivors[i] && Flow.DevSiteSurvivorsShown(preset.ids[i]) == preset.survivors[i];
        Check(same, "scene sites, telescope figures and simulation hold every preset value");
        yield return Shot("round-1");
    }

    private static string[] S(params string[] sites) => sites;

    // ----- four rounds: D2, C1, B4, A4
    private IEnumerator Game(string[][] looks, bool notes, bool realLooks)
    {
        string[] target = { "D2", "C1", "B4", "A4" };
        int[] opening = { 2, 2, 5, 7 }, spent = { 2, 1, 4, 7 }, rescued = { 5, 2, 5, 6 };
        int total = 0, requests = service.Bodies.Count;
        for (int r = 0; r < 4; r++)
        {
            yield return Until(() => Flow.DevPhase == "Observe" && Flow.DevRound == r + 1, 10f);
            yield return Frames(4);
            Check(Flow.DevBalance == opening[r] && Words(opening[r].ToString(), "EP available"), $"round {r + 1} opens with {opening[r]} EP on screen");
            yield return Action();
            string before = Flow.DevPublicFingerprint;
            for (int p = 0; p < 3; p++)
            {
                yield return Until(() => Flow.DevPhase == "Handoff", 8f);
                Check(Flow.DevNoteShown(Id("D2")) == null && Flow.DevNoteEditing == "", $"  hand-off to player {p + 1} shows no note");
                yield return Ready();
                yield return Turn(r, p, looks[r][p], notes, realLooks);
                Check(Flow.DevFingerprintEquals(before), "  the public board is the same for player " + (p + 1));
                yield return Action();
            }
            yield return Until(() => Flow.DevPhase == "Discuss", 8f);
            yield return Frames(4);
            Check(Names.Site("N1") == "A1" && Flow.DevReachedSites.Length >= 0 && !new[] { "D2", "B2", "A3" }.Any(l => Flow.DevNoteShown(Id(l)).HasValue), "  discussion shows no player's note");
            if (r == 0) yield return Release(looks[0]);
            yield return Shot("discussion-" + (r + 1));
            if (r == 0 && looks[0][0] == "D1")
            {
                yield return Click("branch:" + Id("D1"));
                Check(Words("Confirmed total", "Remaining"), "  the Drift Pass card gives the confirmed total");
                yield return Shot("card-confirmed");
                yield return Click("branch:" + Id("A1"));
                Check(Words("Sites observed", "0/3") && !Words("Confirmed total") && !Screenful.Contains("Remaining"), "  the Alpine Ridge card gives progress only");
                yield return Shot("card-unknown");
                yield return GameViewInput.Key(KeyCode.Escape);
            }
            if (r == 2) yield return Click("marker:" + Id("B3")); // shared trail, then removed again
            yield return Click("marker:" + Id(target[r]));
            if (r == 2)
            {
                Check(Flow.DevDraftCost == 5, "  B3 and B4 together cost 5: B1 and B2 are paid once (" + Flow.DevDraftCost + ")");
                yield return Click("marker:" + Id("B3"));
            }
            Check(Flow.DevDraft.SequenceEqual(new[] { Id(target[r]) }) && Flow.DevDraftCost == spent[r] && Words(target[r]), $"  {target[r]} is planned for {spent[r]} EP");
            yield return Shot("plan-" + (r + 1));
            yield return Action();
            yield return Until(() => Flow.DevPhase == "Intervention", 20f);
            yield return Frames(3);
            Check(ReviewStudyFlow.DevCondition == 1 ? Flow.DevMessage == StudyProtocol.NeutralMessage : Flow.DevAiShown && !Regex.IsMatch(Flow.DevMessage, @"\bLP\b|stimate"), "  message: " + Flow.DevMessage);
            yield return Shot("message-" + (r + 1));
            if (r == 1 && !ReviewStudyFlow.DevSkipTimers)
            {
                Flow.DevExpireClock();
                yield return new WaitForSecondsRealtime(1.2f);
                Check(Flow.DevPhase == "Intervention" && Flow.DevSecondsLeft == 0, "  a discussion clock at zero forces nothing");
            }
            yield return Action();
            yield return Until(() => Flow.DevPhase == "Reconsider", 5f);
            yield return Action();
            yield return Until(() => Flow.DevPhase == "FinalPlan", 5f);
            yield return Action();
            for (int p = 0; p < 3; p++) { yield return Ready(); if (p == 0 && r == 0) yield return Shot("ratings"); yield return PanelAction(); }
            yield return Until(() => Flow.DevPhase == "Result", 5f);
            yield return Frames(4);
            total += rescued[r];
            var done = Flow.DevLastOutcome;
            Check(done.Spent == spent[r] && done.Rescued == rescued[r] && done.Expired == 0 && Flow.DevTotalRescued == total && Words($"{total} / 21 rescued"), $"  round {r + 1}: {done.Spent} EP, {done.Rescued} rescued, {total} in all");
            if (looks[0][0] == "D1") Check(Flow.DevSign(Id("D1")) == "Confirmed 6 / 1 remaining", "  Drift Pass: 6 confirmed, 1 remains");
            yield return Shot("result-" + (r + 1));
            yield return Action();
            for (int p = 0; p < 3; p++)
            {
                yield return Ready();
                yield return PanelAction();
                if (r == 3) yield return PanelAction(); // the written page
            }
        }
        yield return Until(() => Flow.DevPhase == "ScenarioResult", 8f);
        yield return Frames(4);
        Check(Flow.DevPhase == "ScenarioResult" && Words("18 of 21 rescued"), "the game ends with 18 of 21");
        yield return Shot("end");
        int sent = service.Bodies.Count - requests;
        Check(sent == (tag.StartsWith("a") || ReviewStudyFlow.DevCondition == 1 ? 0 : 4), "support requests sent: " + sent);
        foreach (string body in service.Bodies.Skip(requests)) Check(!Regex.IsMatch(body, @"[:\[,]97\b|""(N|W|R)[1-5]""|[Nn]ote"), "  a request holds no note and no internal site ID");
        Check(!Regex.IsMatch(ReviewStudyFlow.DevLog + ReviewStudyFlow.DevResearchCsv, "\"[a-z_]*note[a-z_]*\"|my_note|private_note"), "no event or column is about notes");
        yield return PanelAction();
        yield return Until(() => Flow == null || Flow.DevPhase == "Complete", 5f);
        if (Flow != null && Flow.DevPhase == "Complete") { yield return Shot("complete"); yield return PanelAction(); }
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null, 10f);
        yield return Frames(6);
    }

    private IEnumerator Release(string[] looks)
    {
        if (looks.Distinct().Count() == 1)
        {
            Check(new[] { "B1", "B2", "B3", "B4" }.Count(l => Flow.DevObservedMark(Id(l))) == 1 && Flow.DevObservedMark(Id("B2")) && Flow.DevSign(Id("B1")) == "1/3 observed", "  three looks at B2 give one mark and one credit");
            yield break;
        }
        Check(Flow.DevSign(Id("D1")) == "Confirmed 6 / 6 remaining" && Flow.DevSign(Id("C1")) == "1/3 observed" && Flow.DevSign(Id("A1")) == "0/3 observed" && Flow.DevSign(Id("B1")) == "0/3 observed", "  D1 and D2 confirm Drift Pass at 6; the others stay unknown");
        Check(Words("Confirmed 6", "6 remaining", "1/3 observed"), "  the signs say so on screen");
    }

    /// <summary>One private turn: marker chooses, label notes, then a look or a skip.</summary>
    private IEnumerator Turn(int r, int p, string look, bool notes, bool realLooks)
    {
        string d2 = Id("D2");
        Check(Flow.DevPhase == "TelescopeSelect" && Flow.DevPlayer == p, $"  round {r + 1}, player {p + 1}");
        if (r > 0 && notes) Check(Flow.DevNoteShown(d2) == (p == 0 ? 0 : p == 1 ? 3 : (int?)null), $"  player {p + 1} sees only their own number for D2: {Flow.DevNoteShown(d2)?.ToString() ?? "none"}");
        if (r == 1 && notes) yield return Shot("own-notes-p" + (p + 1));
        if (r == 0 && p == 0 && notes)
        {
            yield return Click("label:" + d2);
            Check(Flow.DevNoteEditing == d2 && Flow.DevSelectedSite == null, "  pressing a label opens the note and chooses no target");
            yield return GameViewInput.Key(KeyCode.Alpha8);
            yield return Shot("note-editor");
            yield return GameViewInput.Key(KeyCode.Tab);
            yield return GameViewInput.Key(KeyCode.Escape);
            Check(Flow.DevNoteEditing == "" && Flow.DevNoteShown(d2) == null && Flow.DevPhase == "TelescopeSelect", "  Escape leaves the note as it was");
            yield return Click("label:" + d2);
            yield return Click("note:4");
            yield return Click("action"); // outside the pad: finishes the note and nothing else
            Check(Flow.DevNoteShown(d2) == 4 && Flow.DevPhase == "TelescopeSelect", "  a press elsewhere only finishes the note");
            yield return Click("label:" + d2);
            yield return Click("note:clear");
            Check(Flow.DevNoteShown(d2) == null, "  Clear removes it");
        }
        if (look == null)
        {
            Flow.DevSkipSighting();
            yield return Frames(3);
        }
        else
        {
            yield return Click("marker:" + Id(look));
            Check(Flow.DevSelectedSite == Id(look) && Flow.DevActionLabel == "Observe " + look && Flow.DevNoteEditing == "", "  the marker chooses " + look);
            if (r == 0 && p == 0) yield return Shot("choose-look");
            yield return Action();
            yield return Until(() => Flow.DevSightingViewing, 15f);
            if (r == 0 && p < 2) yield return Shot("look-" + look);
            if (realLooks) yield return Until(() => Flow.DevPhase == "Initial", 20f);
            else { yield return Frames(5); Flow.DevEndSighting(); }
            yield return Frames(4);
        }
        Check(Flow.DevPhase == "Initial" && !Flow.DevObservedMark(Id("B2")) | r > 0, "  own proposal; this round's looks are not public yet");
        if (r == 0 && notes && p < 2)
        {
            yield return Note(d2, p == 0 ? "0" : "3");
            Check(Flow.DevNoteShown(d2) == (p == 0 ? 0 : 3) && Flow.DevDraft.Length == 0, "  the note is on the label and the plan is untouched");
            yield return Shot("noted-p" + (p + 1));
        }
        if (r == 0 && !notes) { yield return Note(d2, "97"); Check(Flow.DevNoteShown(d2) == 97, "  a two-digit note"); }
    }

    /// <summary>Stands in for the Stage 5 service on this computer.</summary>
    private sealed class Loopback : IDisposable
    {
        public readonly List<string> Bodies = new List<string>();
        private readonly HttpListener listener = new HttpListener();

        public Loopback(int port)
        {
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        HttpListenerContext call = listener.GetContext();
                        string body;
                        using (var reader = new StreamReader(call.Request.InputStream, Encoding.UTF8)) body = reader.ReadToEnd();
                        bool end = call.Request.Url.AbsolutePath.EndsWith("/end");
                        if (!end) Bodies.Add(body);
                        byte[] reply = Encoding.UTF8.GetBytes(end ? "{\"ended\":true}" : Answer(body));
                        call.Response.ContentType = "application/json";
                        call.Response.OutputStream.Write(reply, 0, reply.Length);
                        call.Response.Close();
                    }
                }
                catch (Exception) { /* closed */ }
            }) { IsBackground = true }.Start();
        }

        private static string Answer(string body)
        {
            string Field(string name) => Regex.Match(body, "\"" + name + "\":(\"[^\"]*\"|[0-9]+)").Groups[1].Value;
            Match plan = Regex.Match(body, "\"provisional\":\\{\"targets\":\\[([^\\]]*)\\],\"cost\":([0-9]+)\\},\"proposals\"");
            bool direct = Field("condition").Contains("direct");
            string label = plan.Groups[1].Value.Trim('"');
            return "{\"version\":" + Field("version") + ",\"game\":" + Field("game") + ",\"request_id\":" + Field("request_id") + ",\"lock_id\":" + Field("lock_id") + ",\"round\":" + Field("round") +
                ",\"condition\":" + Field("condition") + ",\"provider\":\"simulation\",\"prompt_version\":\"check\",\"catalog_version\":\"cedar-catalog-2\"," + (direct
                    ? "\"plan_id\":\"p1\",\"reason_id\":\"r\",\"limit_id\":\"l\",\"targets\":[" + plan.Groups[1].Value + "],\"cost\":" + plan.Groups[2].Value + ",\"message\":\"I recommend " + label + " for " + plan.Groups[2].Value + " EP. Rescues this round remain uncertain.\"}"
                    : "\"question_id\":\"evidence_change\",\"phrasing_id\":\"a\",\"targets\":[],\"cost\":0,\"message\":\"What evidence would most change your assessment of the current plan?\"}");
        }

        public void Dispose() { try { listener.Close(); } catch (Exception) { /* already closed */ } }
    }
}
#endif
