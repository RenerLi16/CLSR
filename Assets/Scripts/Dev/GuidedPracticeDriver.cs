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
/// Plays the complete solo tutorial the way one learner does (normal path, real clocks, one real 10-second
/// look) with scripted pointer and key events through the screens' own OnGUI, at three window sizes and one
/// study condition each, then checks the first scored view. Every card is compared with the approved script.
/// Counted throughout: one real look, one proposal, two example observations, one release, no survey answer
/// and one dispatch. Also: every wrong range answer, Back over every card, rapid and stray clicks, attempts
/// to answer the greyed-out surveys, restarts, resizing, Help, a lost target and one run by keyboard alone.
/// One size runs at a modelled reading pace; its times are an estimate, not a playtest.
/// Started by Tools > CLSR Modes > Run Guided Practice Check. Output: Logs/CedarRefinement/08/TAG/practice.
/// </summary>
public sealed class GuidedPracticeDriver : MonoBehaviour
{
    private static readonly Vector2Int[] Sizes = { new(1280, 720), new(1920, 1080), new(960, 600) };
    private static readonly int[] ConditionOf = { 2, 1, 3 };
    private readonly StringBuilder report = new StringBuilder(), times = new StringBuilder();
    private int failures, session;
    private bool paced, stop;
    private string root, folder;

    /// <summary>The approved script (Prompts/Cedar_08): section, heading and text of every card, in order.</summary>
    private static readonly (string id, int section, string title, string body)[] Script =
    {
        ("mission", 1, "Your mission", "Your team has four rounds to rescue as many people as possible. Use the telescope to look for survivors and decide together where to send help."),
        ("route", 1, "Rescue routes", "You have 4 logistics points (LP) for practice. Each marker is a site. Your team starts at Camp and rescues everyone it finds along the route."),
        ("price", 1, "The whole route costs 3 LP", "To reach C, your team has to pass through A. That’s why the route costs 1 LP for A plus 2 LP for C."),
        ("branch", 2, "Open Branch A", "Each trail out of Camp forms a branch. Select the Branch A sign to see all the sites along that trail and its forks."),
        ("sites-A", 2, "Sites in Branch A", ""),
        ("estimate-A", 2, "How many people need help?", "“Est. 3” means we think 3 people need help somewhere in Branch A. The actual number could be higher or lower."),
        ("observed-A", 2, "How to confirm the total", "Your team needs to observe 2 different sites to find out exactly how many people need help in Branch A."),
        ("branch-B", 2, "What about Branch B?", "Select the Branch B sign to see how many sites your team needs to observe."),
        ("sites-B", 2, "Why Branch B needs 3 observations", "Your team must observe more than half the sites in a branch. Since Branch B has 4 sites, you need to observe 3 of them."),
        ("looks", 3, "Which sites can you observe?", "Blue rings show the sites you can observe. Each player can observe one site for 10 seconds per round."),
        ("range-now", 3, "How far can you see?", "You can observe sites up to 2 trail steps from Camp or from a site your rescue team has reached. G is 3 steps from Camp, so it’s out of range."),
        ("range-ask", 3, "What if your team reached B?", "Which new site could you observe next round? Select it on the map."),
        ("range-answer", 3, "G would be in range", "Once your team reaches B, G is just two steps away through E. Looking at B through the telescope alone won’t extend your range."),
        ("private", 4, "Private judgment", "You’ll make your own rescue plan first. Once everyone has a plan, you’ll discuss your ideas with your teammates."),
        ("choose-A", 4, "Observe site A", "Select A for this practice round. In the game, you can choose any site with a blue ring or skip the observation."),
        ("look-A", 4, "Using the telescope", "Select “Observe A” to start. You’ll have 10 seconds to count the people you see. Drag the wheel or scroll to focus."),
        ("propose-A", 4, "Your proposal", "Select the sites you’d like your team to visit. You can leave your plan empty to suggest sending no one. Your teammates will each make their own plan."),
        ("teammates", 5, "Your teammates’ observations", "You observed A. In this example, one teammate observed C and the other observed B."),
        ("release-A", 5, "Observations confirm 2 survivors in Branch A", "The original estimate was 3. Observing A and C gave your team enough information to confirm the actual total."),
        ("release-B", 5, "Branch B still shows an estimate", "Your team has observed one site here. You can confirm the total by observing two other sites, even in later rounds."),
        ("discuss", 5, "Discuss your observations", "In the game, your teammates can’t see what you saw through the telescope. Compare what each of you saw before you decide where to send help."),
        ("draft-C", 6, "Plan a route to C", "In the game, you’ll choose a plan together. For practice, select C on the map."),
        ("draft-D", 6, "The route to C costs 3 LP", "You have 1 LP left. Select D to see how much it adds to the plan."),
        ("remove-D", 6, "Both routes pass through A", "You only pay for A once, so adding D costs 1 LP. Select D again to remove it."),
        ("return-D", 6, "You have 1 LP left again", "Select D again to include both destinations in your plan."),
        ("lock", 7, "Review your plan", "Select “Lock plan” to save your team’s first choice. You can still change it before you send the rescue teams."),
        ("pause", 7, "Time to discuss", "The timer suggests how long to spend discussing the plan. Select “Continue” whenever you’re ready."),
        ("reconsider", 7, "Make any final changes", "You can add or remove sites here. For this example, keep C and D in your plan."),
        ("final", 7, "Send the rescue teams", "Select “Lock final plan” to send the rescue teams to C and D for 4 LP."),
        ("after", 7, "", "In the game, you’ll see a short survey after your team agrees on a final plan."),
        ("result", 8, "You rescued 2 people for 4 LP", "The Branch A sign still shows the original total of 2 people. Select the sign to see how many still need help."),
        ("safe", 8, "Everyone in Branch A is safe", "The card shows 0 remaining because your team rescued both people."),
        ("reached", 8, "Sites you’ve reached", "In later rounds, your team can cross these sites for free."),
        ("ready", 8, "You’re ready to play", "Select “Start game” to begin your first round. During the game, use the “?” button to review the rules or get help with the current screen."),
    };
    private const string SurveyNote = "During the game, you’ll see this survey when you propose a plan. You can skip any question.";
    private const string PauseMessage = "In the game, a message may appear here before your team makes its final decision.";

    private static ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!UnityEditor.SessionState.GetBool("CLSR.Practice", false)) return;
        UnityEditor.SessionState.SetBool("CLSR.Practice", false);
        var go = new GameObject("Guided Practice Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<GuidedPracticeDriver>();
    }

    private void Start()
    {
        Application.runInBackground = true;
        root = CheckOutput.Folder("practice");
        Directory.CreateDirectory(root);
        StartCoroutine(Run());
    }

    // ------------------------------------------------------------------ what the whole tutorial must never do
    private readonly HashSet<string> phases = new HashSet<string>(), forbidden = new HashSet<string>();
    private readonly List<string> publicStates = new List<string>();
    private int realLooks;
    private bool openForm, answered, wasViewing;

    /// <summary>Watched in every frame of practice: the phases visited, the words drawn, the public counts and any open form.</summary>
    private void Update()
    {
        if (Flow == null || !Flow.DevInPractice) return;
        phases.Add(Flow.DevPhase);
        openForm |= Flow.DevSurveyOpen;
        answered |= Flow.DevAnswerCount > 0 || Flow.DevInitialResponses > 0;
        bool viewing = Flow.DevPhase == "TelescopeView" && Flow.DevSightingViewing;
        if (viewing && !wasViewing) realLooks++;
        wasViewing = viewing;
        string state = Flow.DevObserved("A") + "/" + Flow.DevObserved("B");
        if (publicStates.Count == 0 || publicStates[publicStates.Count - 1] != state) publicStates.Add(state);
        foreach (var (text, _, _) in FrostUi.Drawn)
            if (text == "Ready" || text.StartsWith("Player ") || text.StartsWith("Submit ratings") || text.StartsWith("Submit answers") || text.Contains("Cedar Valley") ||
                text.Contains("Waiting") || text.Contains("Pass the device") && !Flow.DevHelpOpen || text.StartsWith("Practice ") && text.Contains(" of ") || text == "Earlier") forbidden.Add(text);
    }

    private void StartWatch()
    {
        phases.Clear();
        forbidden.Clear();
        publicStates.Clear();
        realLooks = 0;
        openForm = answered = wasViewing = false;
    }

    private void EndWatch(string which)
    {
        Check(realLooks == 1, which + ": one real look (" + realLooks + ")");
        Check(string.Join(" ", publicStates) == "0/0 2/1", which + ": the three observations become public once, together (A/B observed: " + string.Join(" ", publicStates) + ")");
        Check(!openForm && !answered, which + ": no form was ever open and no answer or proposal was kept");
        Check(!phases.Contains("Handoff") && !phases.Contains("PostOutcome"), which + ": no hand-off and no second survey (" + string.Join(", ", phases) + ")");
        Check(forbidden.Count == 0, which + ": no player number, wait, submission or scenario name on screen [" + string.Join(" | ", forbidden) + "]");
    }

    private void Check(bool ok, string what)
    {
        if (!ok) failures++;
        report.AppendLine((ok ? "PASS " : "FAIL ") + what);
        Save();
    }

    private void Save() => File.WriteAllText(Path.Combine(root, "practice.txt"), report.ToString());

    private static IEnumerator Until(Func<bool> condition, float seconds = 40f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }

    private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
    private static IEnumerator Settled() { yield return new WaitForSecondsRealtime(.65f); } // a new step ignores the end of a click burst

    private IEnumerator Shot(string name)
    {
        yield return Frames(2);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
        yield return Frames(2);
    }

    private static Rect Anchor(string key) => Flow.DevAnchor(key, out Rect rect) ? rect : default;
    private static bool Inside(Rect r) => r.width > 0 && r.xMin >= -1 && r.yMin >= -1 && r.xMax <= Screen.width + 1 && r.yMax <= Screen.height + 1;
    private static float Overlap(Rect a, Rect b) =>
        Mathf.Max(0, Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.x, b.x)) * Mathf.Max(0, Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.y, b.y));
    private static bool Words(params string[] texts) => texts.All(text => FrostUi.Drawn.Any(line => line.text == text));
    private static Rect Drawn(string text) => FrostUi.Drawn.Where(line => line.text == text).Select(line => line.rect).FirstOrDefault();

    private IEnumerator Click(Vector2 at) { yield return GameViewInput.Click(at); yield return Frames(2); }
    private IEnumerator ClickAnchor(string key)
    {
        yield return Settled();
        yield return Click(Anchor(key).center);
    }

    private IEnumerator Rapid(Vector2 at)
    {
        yield return Settled();
        yield return GameViewInput.RapidClicks(at, 3);
        yield return Frames(3);
    }

    private IEnumerator Button(string id)
    {
        yield return Until(() => Flow != null && Flow.DevGuideButton(id, out _), 5f);
        yield return Settled();
        if (Flow.DevGuideButton(id, out Rect rect)) yield return Click(rect.center);
        else { Check(false, "guide button " + id + " missing at step " + Flow.DevGuideStep); stop = true; }
    }

    private IEnumerator Enter()
    {
        yield return Settled();
        yield return GameViewInput.Key(KeyCode.Return);
        yield return Frames(4);
    }

    // ------------------------------------------------------------------ one card
    private float startedAt, sectionAt;
    private int section;

    /// <summary>Waits for a card, compares it with the script and the live rectangles, reads at a normal pace in the timed run.</summary>
    private IEnumerator Step(string id, string shot = null, params string[] lit)
    {
        yield return Until(() => Flow != null && Flow.DevGuideStep == id, 12f);
        yield return Frames(3);
        bool here = Flow != null && Flow.DevGuideStep == id;
        Check(here, "step " + id + (here ? "" : " expected, at " + Flow?.DevGuideStep + " / " + Flow?.DevPhase));
        if (!here) { stop = true; yield break; }
        var card = Script.First(s => s.id == id);
        Check(Flow.DevGuideTitle == card.title && Flow.DevShownText == card.body && Flow.DevGuideProgress == card.section + "/8" && Words(card.section + "/8") &&
              (card.title == "" || Words(card.title)) && (card.body == "" || Words(card.body)),
            "  the card reads as approved, " + Flow.DevGuideProgress + (Flow.DevGuideTitle == card.title && Flow.DevShownText == card.body ? "" : ": " + Flow.DevGuideTitle + " / " + Flow.DevShownText));
        Rect box = Flow.DevGuideBox;
        var problems = new List<string>();
        if (!Inside(box)) problems.Add("box outside the window");
        if (Flow.DevAnchor("round", out Rect heading) && Flow.DevPhase != "PreOutcome" && Overlap(box, heading) > 1f) problems.Add("box over the Practice heading");
        foreach (string key in lit)
        {
            Rect target = Anchor(key);
            if (target.width <= 0 || !Flow.DevGuideCutouts.Any(c => c.xMin <= target.xMin + 1 && c.yMin <= target.yMin + 1 && c.xMax >= Mathf.Min(target.xMax, Screen.width - 4) - 1 && c.yMax >= Mathf.Min(target.yMax, Screen.height - 4) - 1)) problems.Add(key + " not lit");
            if (Overlap(box, target) >= 1f) problems.Add("box over " + key);
        }
        Check(problems.Count == 0, "  spotlight matches " + (lit.Length == 0 ? "its area" : string.Join(", ", lit)) + "; box inside the window and clear of it [" + string.Join(", ", problems) + "]");
        Edges(id);
        Drawing(id);
        if (shot != null) yield return Shot(shot);
        if (card.section != section) CloseSection(card.section);
        if (paced)
        {
            string words = string.Join(" ", card.title, card.body, Flow.DevGuideFigure, string.Join(" ", Flow.DevGuideFacts), id == "propose-A" ? SurveyNote : id == "pause" ? PauseMessage : "");
            yield return new WaitForSecondsRealtime(1f + words.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length / 3.33f); // about 200 words a minute
        }
    }

    private void CloseSection(int next)
    {
        float now = Time.realtimeSinceStartup;
        if (section > 0) times.AppendLine($"{now - sectionAt,7:0.0} s  section {section}/8");
        section = next;
        sectionAt = now;
    }

    /// <summary>No sign or price is half lit: the edge of the light leaves it out, or it is shaded as a whole.</summary>
    private void Edges(string step)
    {
        if (!Flow.DevGuideGuards) return;
        var cut = new List<string>();
        foreach (var label in Flow.DevBadges.Concat(Flow.DevSigns))
            foreach (Rect lit in Flow.DevGuideCutouts)
            {
                if (lit.width * lit.height < Screen.width * Screen.height * .04f) continue; // a single control, not a view
                float shared = Overlap(lit, label.Value), whole = label.Value.width * label.Value.height;
                if (shared > 2f * FrostUi.S * label.Value.width && shared < whole * .98f && !Flow.DevGuideDimmed.Contains(label.Key) && !Flow.DevGuideCutouts.Any(o => Overlap(o, label.Value) >= whole * .98f)) cut.Add(label.Key);
            }
        Check(cut.Count == 0, "  the light at " + step + " leaves no sign or price half lit [" + string.Join(", ", cut.Distinct()) + "]");
    }

    /// <summary>Whatever a lesson writes on the map: in the light, clear of the box, of every price and sign, and of other words.</summary>
    private void Drawing(string step)
    {
        Rect[] tags = Flow.DevLessonTags;
        if (tags.Length == 0) return;
        var problems = new List<string>();
        for (int i = 0; i < tags.Length; i++)
        {
            Rect tag = tags[i];
            if (!Inside(tag)) problems.Add("off screen");
            if (Overlap(tag, Flow.DevGuideBox) > 1f) problems.Add("under the box");
            if (!Flow.DevGuideCutouts.Any(c => Overlap(c, tag) > tag.width * tag.height * .98f)) problems.Add("in the shade");
            foreach (var badge in Flow.DevBadges) if (Overlap(tag, badge.Value) > 2f) problems.Add("on the price of " + badge.Key);
            foreach (var sign in Flow.DevSigns) if (Overlap(tag, sign.Value) > 2f) problems.Add("on sign " + sign.Key);
            if (Flow.DevLesson != "Sites") foreach (string id in Flow.DevBadges.Keys) if (Overlap(tag, Anchor("marker:" + id)) > 2f) problems.Add("on marker " + id);
            for (int k = i + 1; k < tags.Length; k++) if (Overlap(tag, tags[k]) > 2f) problems.Add("on another tag");
        }
        Check(problems.Count == 0, $"  {tags.Length} added marks at {step} are clear and lit [{string.Join(", ", problems.Distinct())}]");
    }

    /// <summary>Everything an explanation must leave alone.</summary>
    private static string RoundState() => string.Join("|", Flow.DevBalance, Flow.DevTotalRescued, Flow.DevReachedSites.Length, Flow.DevDraft.Length, Flow.DevSelectedSite ?? "-",
        Flow.DevObserved("A"), Flow.DevObserved("B"), Flow.DevInitialResponses, string.Join(",", Flow.DevInRange), Flow.DevPhase);
    private const string FreshRound = "4|0|0|0|-|0|0|0|A,B,C,D,E,F|Observe";

    // ------------------------------------------------------------------ the sessions
    private IEnumerator Run()
    {
        yield return Until(() => FindAnyObjectByType<StartMenuController>() != null);
        for (int i = 0; i < Sizes.Length && !stop; i++)
        {
            session = i;
            yield return Resize(Sizes[i]);
            folder = Path.Combine(root, Sizes[i].x + "x" + Sizes[i].y);
            Directory.CreateDirectory(folder);
            report.AppendLine($"== {Sizes[i].x}x{Sizes[i].y}, condition {ConditionOf[i]} (Screen {Screen.width}x{Screen.height})");
            yield return Open(ConditionOf[i]);
            if (i == 0) yield return Interruptions();
            if (stop) break;
            paced = i == 1; // one run at a reading pace gives the timing estimate
            yield return Exercise(ConditionOf[i]);
            paced = false;
            yield return Menu();
        }
        report.AppendLine(failures == 0 && !stop ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED" + (stop ? " (stopped early)" : ""));
        Save();
        File.WriteAllText(Path.Combine(root, "timing.txt"), "Scripted estimates, not a human playtest. Reading is modelled at about 200 words a minute plus one second a card.\n" + times);
        Debug.Log("[guided practice] " + (failures == 0 && !stop ? "ALL CHECKS PASSED" : failures + " FAILED") + "\n" + report);
        UnityEditor.EditorApplication.ExitPlaymode();
    }

    private static IEnumerator Resize(Vector2Int size)
    {
        UnityEditor.PlayModeWindow.SetCustomRenderingResolution((uint)size.x, (uint)size.y, "CLSR " + size.x + "x" + size.y);
        yield return Frames(6);
    }

    /// <summary>To 1600x900 and back while a card is open: the same card, drawn for the window it is in.</summary>
    private IEnumerator Resized(string id, string shot, params string[] lit)
    {
        yield return Resize(new Vector2Int(1600, 900));
        yield return new WaitForSecondsRealtime(1f);
        yield return Step(id, shot, lit);
        yield return Resize(Sizes[session]);
        yield return new WaitForSecondsRealtime(1f);
    }

    private static IEnumerator Menu()
    {
        GameModes.ReturnToMenu();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        yield return Frames(3);
    }

    private IEnumerator Open(int condition)
    {
        FindAnyObjectByType<StartMenuController>().StartGame();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Setup");
        yield return Frames(3);
        Flow.DevStartPractice(condition, false); // the ordinary participant path: nothing skipped
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null && Flow.DevGuideStep == "mission");
        yield return Frames(4);
        Check(Flow.DevInPractice && Flow.DevRulesetId == PracticeRun.RulesetId && Flow.DevBalance == 4 && Flow.DevRound == 1, "practice opens on its own 4-point round");
        Check(!Flow.DevGuideButton("skip", out _), "participants see no skip");
        StartWatch();
    }

    /// <summary>Plays on to a step with ordinary clicks, or with the keyboard alone.</summary>
    private IEnumerator Walk(string to, bool keys = false)
    {
        float end = Time.realtimeSinceStartup + 240f;
        while (Flow.DevGuideStep != to && Time.realtimeSinceStartup < end)
        {
            string step = Flow.DevGuideStep;
            if (step == "" || Flow.DevPhase == "TelescopeView") { yield return Frames(5); continue; }
            if (keys && (step == "propose-A" || step == "reconsider"))
            {
                yield return Settled();
                for (int i = 0; i < 40 && (i == 0 || Overlap(FrostUi.FocusedRect, Anchor("action")) < 10f); i++) { yield return GameViewInput.Key(KeyCode.Tab); yield return Frames(2); }
                yield return GameViewInput.Key(KeyCode.Return);
            }
            else if (step == "count-A" && keys) yield return GameViewInput.Key(KeyCode.Alpha0);
            else if (step == "count-A") yield return ClickAnchor("report:0");
            else if (keys) yield return Enter(); // the lit control, or the card's own button
            else if (step == "branch" || step == "result") yield return ClickAnchor("branch:A");
            else if (step == "branch-B") yield return ClickAnchor("branch:B");
            else if (step == "range-ask") yield return Button("show");
            else if (step == "choose-A") yield return ClickAnchor("marker:A");
            else if (step == "draft-C") yield return ClickAnchor("marker:C");
            else if (step.EndsWith("-D")) yield return ClickAnchor("marker:D");
            else if (Flow.DevGuideButton("next", out _)) yield return Button("next");
            else yield return ClickAnchor("action");
            yield return Until(() => Flow == null || Flow.DevGuideStep != step, 3f);
            if (Flow.DevGuideStep == step) { Check(false, (keys ? "the keyboard" : "a click") + " did not finish step " + step); stop = true; yield break; }
        }
        yield return Frames(3);
        if (Flow.DevGuideStep != to) { Check(false, "could not reach " + to + ", at " + Flow.DevGuideStep); stop = true; }
    }

    private IEnumerator Restart(string where, int count)
    {
        yield return Button("restart");
        Check(Flow.DevGuideConfirming && Words("Restart practice?", "You’ll return to the beginning of the tutorial."), "restart asks first " + where);
        yield return Button("restart!");
        yield return Until(() => Flow != null && Flow.DevGuideStep == "mission");
        yield return Frames(4);
        Check(Flow.DevGuideStep == "mission" && RoundState() == FreshRound && Flow.DevLesson == "None" && Flow.DevGuideHintText == "" && Flow.DevOutlined == "" && !Flow.DevSurveyOpen && ReviewStudyFlow.DevPracticeRestarts == count,
            "restart " + where + ": first card, untouched round (" + RoundState() + ")");
        StartWatch();
    }

    /// <summary>Leaving and restarting at awkward moments, then the whole tutorial by keyboard; always back to a clean first card.</summary>
    private IEnumerator Interruptions()
    {
        yield return Walk("branch");
        yield return Button("restart");
        yield return Button("keep");
        Check(!Flow.DevGuideConfirming && Flow.DevGuideStep == "branch", "Keep going returns to the same step");
        yield return Walk("range-ask");
        yield return ClickAnchor("marker:E");
        yield return Restart("inside the range example", 1);
        yield return Walk("propose-A");
        yield return ClickAnchor("marker:B");
        Check(Flow.DevDraft.SequenceEqual(new[] { "B" }), "private draft before the restart");
        yield return Restart("during the proposal", 2);
        yield return Walk("after");
        yield return Settled();
        Check(Flow.DevTotalRescued == 0 && Flow.DevPhase == "PreOutcome", "nobody is sent before the survey preview is read");
        yield return Restart("from the survey preview, after the final lock", 3);
        yield return Walk("safe");
        yield return Restart("after the result", 4);

        // the main menu in the middle, then a new session played with the keyboard alone
        yield return Walk("propose-A");
        yield return Menu();
        Check(Flow == null, "the main menu from the proposal leaves no study screen");
        yield return Open(3);
        yield return Walk("ready", true);
        if (stop) yield break;
        Check(Flow.DevTotalRescued == 2 && Flow.DevLastOutcome.Spent == 4, "the whole tutorial works with Enter and Tab alone");
        EndWatch("keyboard run");
        yield return Enter();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Observe", 15f);
        yield return Frames(8);
        FirstScoredView(3);
        yield return Menu();
        yield return Open(2);
    }

    /// <summary>The question about an imagined rescue at B, answered in a different way in each session.</summary>
    private IEnumerator RangeQuestion()
    {
        yield return Step("range-now", "11-range-now", "camp", "site:B", "site:E", "site:G");
        if (stop) yield break;
        Check(Flow.DevIllustratedRange(null).SequenceEqual(Flow.DevInRange) && string.Join("", Flow.DevInRange) == "ABCDEF", "the picture of the present matches the game's own range: " + string.Join(",", Flow.DevInRange));
        Check(Words("1", "2", "3", "Start here", "Out of range", "NOW"), "it counts 1, 2, 3 from Camp and marks G out of range in words");
        if (session == 0) yield return Resized("range-now", "11b-range-now-1600x900", "camp", "site:B", "site:E", "site:G");
        yield return Button("next");
        yield return Step("range-ask", "12-range-ask", "camp", "site:B", "site:G");
        Check(Words("EXAMPLE", "Count from B") && !Words("In range next round") && Flow.DevGuideButton("show", out _) && !Flow.DevGuideButton("next", out _), "the example is labelled, the answer is not given away, Show me is there at once");
        if (!paced)
        {
            yield return Click(new Vector2(Screen.width * .5f, Screen.height - 6f));
            yield return Click(Anchor("action").center);
            Check(Flow.DevGuideStep == "range-ask" && RoundState() == FreshRound, "stray clicks do nothing during the question");
            Check(Words("Select a site on the map."), "and the cue says what to do");
        }
        if (session != 1)
        {
            foreach (var (site, says) in new[]
            {
                ("E", "You can already see E from Camp. Which site is two steps from B but three steps from Camp?"), ("F", "You can already see F from Camp. Which site is two steps from B but three steps from Camp?"),
                ("B", "Your team would already be at B. Which new site would be two steps farther along the trail?"), ("A", "A is on the other branch. Follow the trail from B and count two steps."),
                ("C", "C is on the other branch. Follow the trail from B and count two steps."), ("D", "D is on the other branch. Follow the trail from B and count two steps."),
            })
            {
                yield return ClickAnchor("marker:" + site);
                Check(Flow.DevGuideStep == "range-ask" && Words(says) && Inside(Flow.DevGuideBox) && RoundState() == FreshRound, $"  {site} is explained as approved and changes nothing: {Flow.DevRangeHint}");
                Drawing("range-ask with the answer to " + site);
                if (site != "E") continue;
                yield return Shot("12b-range-wrong");
                yield return new WaitForSecondsRealtime(4.5f);
                Check(Words(says), "  the explanation stays until the next answer");
            }
            yield return Button("back");
            Check(Flow.DevGuideReviewing && Flow.DevLesson == "RangeNow" && !Words(Flow.DevRangeHint), "Back shows the present again");
            yield return ClickAnchor("marker:G");
            Check(Flow.DevGuideReviewing, "nothing can be answered while re-reading");
            yield return Button("next");
            Check(!Flow.DevGuideReviewing && Flow.DevGuideStep == "range-ask", "and returns to the open question");
        }
        if (session == 0) yield return Rapid(Anchor("marker:G").center);
        else if (session == 1)
        {
            int stops = Flow.DevGuideButtonIds.ToList().IndexOf("pick:G");
            yield return Settled();
            for (int i = 0; i < stops; i++) yield return GameViewInput.Key(KeyCode.Tab);
            yield return Enter();
        }
        else
        {
            Flow.DevGuideButton("show", out Rect show);
            yield return Rapid(show.center);
        }
        yield return Step("range-answer", "13-range-answer", "camp", "site:B", "site:E", "site:G");
        if (stop) yield break;
        Check(string.Join("", Flow.DevIllustratedRange("B")) == "ACDEFG", "with B imagined as reached, G comes in, B drops out and branch A keeps its range: " + string.Join(",", Flow.DevIllustratedRange("B")));
        Check(Words("1", "2", "Count from B", "In range next round", "EXAMPLE", "End example") && !Words("3"), "it counts 1, 2 from B");
        yield return Button("next");
        yield return Frames(3);
        Check(Flow.DevLesson == "None" && Flow.DevLessonTags.Length == 0 && Flow.DevOutlined == "" && RoundState() == FreshRound, "the real map is back: 4 LP, no visit, no observation, G out of range (" + RoundState() + ")");
    }

    /// <summary>Back through every card it offers and forward again; nothing in the round may move.</summary>
    private IEnumerator ReadBack(string live, string[] expected)
    {
        string before = RoundState();
        var seen = new List<string>();
        var words = true;
        for (int guard = 0; guard < 40 && Flow.DevGuideButton("back", out _); guard++)
        {
            yield return Button("back");
            seen.Insert(0, Flow.DevShownGuide);
            var card = Script.First(s => s.id == Flow.DevShownGuide);
            words &= Flow.DevGuideTitle == card.title && Flow.DevShownText == card.body && Flow.DevGuideProgress == card.section + "/8" && Inside(Flow.DevGuideBox);
        }
        Check(seen.SequenceEqual(expected), "Back from " + live + " offers exactly " + string.Join(", ", seen));
        Check(words, "  each with its own words and section number");
        string label = "";
        for (int guard = 0; guard < 40 && Flow.DevGuideReviewing; guard++)
        {
            label = Words("Return") ? "Return" : "Next";
            yield return Button("next");
        }
        Check(label == "Return" && Flow.DevGuideStep == live && RoundState() == before, "Return ends on " + live + " with the round as it was (" + RoundState() + ")");
    }

    /// <summary>Presses, touches of the wheel and keys on the greyed-out questions: nothing may be selected, focused or sent.</summary>
    private IEnumerator TryToAnswer(string phase, params string[] questions)
    {
        string before = RoundState();
        string[] keys = Flow.DevFormAnchorKeys;
        string[] wanted = questions.SelectMany(q => CedarSurvey.Item(q).Options.Select(o => q + ":" + o.Code).Append(q + ":skip")).ToArray();
        Check(wanted.All(keys.Contains) && keys.Length == wanted.Length && questions.All(q => FrostUi.Drawn.Any(l => l.text == CedarSurvey.Item(q).Text)), $"  the preview draws the real form: {questions.Length} questions, {keys.Length} answers");
        int pressed = 0;
        foreach (string key in wanted)
        {
            if (!Flow.DevFormAnchor(key, out Rect at) || !new Rect(0, 0, Screen.width, Screen.height).Contains(at.center) || Flow.DevGuideBox.Contains(at.center)) continue;
            yield return GameViewInput.Click(at.center);
            pressed++;
            if (Flow.DevPhase != phase || Flow.DevSurveyOpen) break;
        }
        FrostUi.SetFocus(-1, false);
        bool focused = false;
        for (int i = 0; i < 30; i++)
        {
            yield return GameViewInput.Key(KeyCode.Tab);
            yield return Frames(1);
            Rect at = FrostUi.FocusedRect;
            focused |= at.width > 0 && wanted.Any(k => Flow.DevFormAnchor(k, out Rect r) && Overlap(r, at) > r.width * r.height * .9f && r.width * r.height > at.width * at.height * .9f);
        }
        foreach (KeyCode key in new[] { KeyCode.Alpha1, KeyCode.Alpha3, KeyCode.DownArrow, KeyCode.S }) yield return GameViewInput.Key(key);
        FrostUi.SetFocus(-1, false);
        yield return Frames(3);
        Check(pressed > 0 && !focused && !Flow.DevSurveyOpen && Flow.DevAnswerCount == 0 && Flow.DevPhase == phase && RoundState() == before && questions.All(q => Flow.DevSelectedAnswer(q) == ""),
            $"  {pressed} pressed answers and the keyboard select, focus and send nothing (" + RoundState() + ")");
    }

    private IEnumerator Proposal()
    {
        yield return Step("propose-A", "17-proposal");
        if (stop) yield break;
        Check(!Flow.DevGuideGuards && Flow.DevActionBlock == null && Flow.DevActionLabel == "Propose no dispatch" && Flow.DevDraft.Length == 0, "  the map and draft are fully usable; sending no one is a choice (" + Flow.DevActionLabel + ")");
        Rect note = Anchor("surveynote"), column = Flow.DevColumn;
        Check(Words(SurveyNote) && note.xMin >= column.xMin && note.xMax <= column.xMax && note.yMin >= column.yMin && note.yMax <= column.yMax && Overlap(note, Flow.DevGuideBox) < 1f, "  the note stands over the questions only, in full");
        Check(new[] { "A", "B", "C", "D", "E", "F", "G" }.All(id => Overlap(Flow.DevGuideBox, Anchor("marker:" + id)) < 1f && Overlap(note, Anchor("marker:" + id)) < 1f), "  neither box covers a site");
        if (session != 1)
        {
            yield return TryToAnswer("Initial", "proposal_confidence", "proposal_reason");
            // the map stays in use behind it: zoom, whole map, wheel, draft and Undo
            var framing = Camera.main.GetComponent<GraphCameraFraming>();
            Rect zoom = Anchor("zoom");
            yield return Click(new Vector2(zoom.center.x, zoom.y + zoom.width * .5f));
            yield return new WaitForSecondsRealtime(.6f);
            Check(!framing.IsDefaultView, "  the zoom buttons work beside the preview");
            float level = framing.ZoomLevel;
            yield return GameViewInput.Wheel(new Vector2(column.center.x, column.yMax - 60f), -3f);
            yield return Frames(4);
            Check(Mathf.Approximately(framing.ZoomLevel, level) && Words(SurveyNote), "  scrolling over the questions moves neither the map nor the note away");
            yield return Click(zoom.center);
            yield return new WaitForSecondsRealtime(1f);
            Check(framing.IsDefaultView, "  and the whole map comes back");
            yield return GameViewInput.Wheel(new Vector2(column.center.x, column.yMax - 60f), 12f);
            yield return ClickAnchor("marker:B");
            yield return Settled();
            yield return Click(Drawn("Undo").center);
            Check(Flow.DevDraft.Length == 0, "  Undo takes the last site out again");
        }
        if (session == 0)
        {
            yield return PracticeHelp();
            yield return Resized("propose-A", "17b-proposal-1600x900");
        }
        string[] plan = session == 0 ? new[] { "E" } : session == 1 ? new string[0] : new[] { "C", "D" }; // empty once, and once the very plan of the later exercise
        foreach (string site in plan) yield return ClickAnchor("marker:" + site);
        Check(Flow.DevDraft.SequenceEqual(plan) && Flow.DevActionLabel == (plan.Length > 0 ? "Submit proposal" : "Propose no dispatch") && Flow.DevActionBlock == null, "  own proposal: " + (plan.Length > 0 ? string.Join(", ", plan) : "no one") + " (" + Flow.DevActionLabel + ")");
        if (plan.Length > 0) yield return Shot("17c-proposal-plan");
        if (paced) yield return new WaitForSecondsRealtime(10f); // choosing sites
        if (paced) yield return ClickAnchor("action"); else yield return Rapid(Anchor("action").center);
        yield return Step("discuss", "21-discuss");
        Check(Flow.DevPhase == "Discuss" && Flow.DevDraft.Length == 0 && Flow.DevBalance == 4 && Flow.DevTotalRescued == 0 && Flow.DevReachedSites.Length == 0 && Flow.DevInitialResponses == 0 && !Flow.DevSurveyOpen,
            "one press submits: the proposal is dropped, nothing is spent or sent, no one is waited for");
    }

    private IEnumerator Exercise(int condition)
    {
        startedAt = Time.realtimeSinceStartup;
        section = 0;
        times.AppendLine($"== {Screen.width}x{Screen.height}, condition {condition}" + (paced ? ", at a modelled reading pace" : ", no reading pauses, with the extra checks"));

        // ----- 1/8 the map
        yield return Step("mission", "01-mission", "camp", "site:A", "site:G");
        if (stop) yield break;
        if (!paced)
        {
            float level = Camera.main.GetComponent<GraphCameraFraming>().ZoomLevel;
            yield return Click(new Vector2(Screen.width * .5f, Screen.height - 6f));
            yield return Click(Anchor("action").center);
            yield return Click(Anchor("help").center);
            yield return GameViewInput.Wheel(Anchor("camp").center, 3f);
            Check(Flow.DevPhase == "Observe" && Flow.DevGuideStep == "mission" && !Flow.DevHelpOpen && Mathf.Approximately(Camera.main.GetComponent<GraphCameraFraming>().ZoomLevel, level), "stray clicks and the wheel on the shade reach nothing");
            Flow.DevGuideButton("next", out Rect next);
            yield return Rapid(next.center);
            Check(Flow.DevGuideStep == "route", "rapid clicks on Next move one card (" + Flow.DevGuideStep + ")");
        }
        else yield return Button("next");
        yield return Step("route", null, "camp", "site:A", "site:C", "lp");
        if (!paced) yield return new WaitForSecondsRealtime(1.9f); // the trace runs from Camp to C
        yield return Shot("02-route");
        yield return Button("next");
        yield return Step("price", "03-price", "lp", "site:A", "site:C");
        Check(Flow.DevGuideFigure == "A 1 + C 2 = 3 LP" && Words("A 1 + C 2 = 3 LP") && Flow.DevDraft.Length == 0 && Flow.DevBalance == 4, "the route price is worked out without a draft: " + Flow.DevGuideFigure);
        yield return Button("next");

        // ----- 2/8 branch signs
        yield return Step("branch", "04-branch", "branch:A");
        if (!paced)
        {
            Vector2 wrong = new[] { "marker:F", "marker:B", "marker:E", "marker:C" }.Select(k => Anchor(k).center).First(v => !Flow.DevGuideBox.Contains(v));
            yield return Click(wrong);
            Check(Flow.DevExpandedBranch == null && Words("Select the highlighted Branch A sign."), "a wrong click changes nothing and is explained: " + Flow.DevGuideHintText);
            yield return Rapid(Anchor("branch:A").center);
        }
        else yield return ClickAnchor("branch:A");
        yield return Branch("A", new[] { "A", "C", "D" }, "05-sites-A");
        Check(Flow.DevGuideFacts.SequenceEqual(new[] { "3 sites · A, C and D" }) && Words("3", "sites · A, C and D"), "three sites are counted on the map");
        yield return Button("next");
        yield return Step("estimate-A", "06-estimate-A", "branch:A", "estimate:A");
        yield return Button("next");
        yield return Step("observed-A", "07-observed-A", "branch:A", "observed:A");
        Check(Flow.DevGuideFacts.SequenceEqual(new[] { "0 of 2 sites observed" }) && Flow.DevNeeded("A") == 2, "with the binocular sign: " + string.Join(" / ", Flow.DevGuideFacts));
        yield return Button("next");
        yield return Step("branch-B", "08-branch-B", "branch:B");
        if (!paced)
        {
            yield return Settled();
            yield return Click(new[] { "branch:A", "marker:A", "marker:C", "marker:F" }.Select(k => Anchor(k).center).First(v => !Flow.DevGuideBox.Contains(v)));
            Check(Flow.DevExpandedBranch == null && Words("Select the highlighted Branch B sign."), "anything but the lit sign is refused: " + Flow.DevGuideHintText);
        }
        yield return ClickAnchor("branch:B");
        yield return Branch("B", new[] { "B", "E", "F", "G" }, "09-sites-B");
        Check(Flow.DevGuideFacts.SequenceEqual(new[] { "4 sites", "2 people estimated", "3 sites to observe" }) && Flow.DevNeeded("B") == 3 && Flow.DevEstimate("B") == 2, "4 sites, 2 people and 3 looks stand apart: " + string.Join(" / ", Flow.DevGuideFacts));
        yield return Button("next");

        // ----- 3/8 telescope range
        yield return Step("looks", "10-looks", "site:A", "site:F", "site:G");
        Check(Words("Out of range") && Flow.DevInRange.Length == 6, "six ringed sites, G marked out of range in words");
        yield return Button("next");
        yield return RangeQuestion();
        if (stop) yield break;

        // ----- 4/8 one private judgment
        yield return Step("private", "14-private", "action");
        Check(Flow.DevActionLabel == "Begin", "the practice action reads " + Flow.DevActionLabel);
        if (session == 0) yield return ReadBack("private", new[] { "mission", "route", "price", "sites-A", "estimate-A", "observed-A", "sites-B", "looks", "range-now", "range-answer" });
        if (paced) yield return ClickAnchor("action"); else yield return Rapid(Anchor("action").center);
        yield return Step("choose-A", "15-choose-A", "site:A");
        if (stop) yield break;
        Check(Flow.DevPhase == "TelescopeSelect" && Flow.DevSelectedSite == null, "straight to the telescope map, nothing chosen");
        if (!paced)
        {
            foreach (string other in new[] { "C", "B" })
            {
                yield return Settled();
                yield return Click(Anchor("marker:" + other).center);
                Check(Flow.DevSelectedSite == null && Words("Select A for this example."), "  " + other + " is not accepted: " + Flow.DevGuideHintText);
            }
            Check(Drawn("Skip my look").width <= 0 && Flow.DevPhase == "TelescopeSelect" && Flow.DevSelectedSite == null, "  and nothing on the screen passes the look");
        }
        yield return ClickAnchor("marker:A");
        yield return Step("look-A", "16-look-A", "action");
        Check(Flow.DevActionLabel == "Observe A", "the action names the site");
        if (paced) yield return ClickAnchor("action"); else yield return Rapid(Anchor("action").center);
        yield return Until(() => Flow.DevSightingViewing, 12f);
        float began = Time.realtimeSinceStartup;
        yield return Frames(3);
        Check(Flow.DevPhase == "TelescopeView" && Flow.DevGuideStep == "" && Words("Site A", "Drag the wheel or scroll to focus."), "nothing covers the view; the plate names the site and the short focus hint is there");
        Rect dial = Flow.DevDial;
        yield return GameViewInput.Drag(dial.center, dial.center + new Vector2(0, -dial.height * .25f), 6);
        yield return Shot("16b-telescope");
        yield return Until(() => !Flow.DevSightingViewing, 20f);
        float looked = Time.realtimeSinceStartup - began;
        yield return Until(() => Flow.DevPhase != "TelescopeView", 5f);
        Check(Flow.DevPhase == "TelescopeReport" && Flow.DevGuideStep == "count-A" && Mathf.Abs(looked - 10f) < .4f, $"the real look lasted {looked:0.0} s");
        Check(Flow.DevObserved("A") == 0 && !Flow.DevVerified("A"), "the look is private: no count changes yet");
        yield return Rapid(Anchor("report:0").center); // a double tap is still one answer
        yield return Step("teammates", "18-teammates", "marker:A", "marker:C", "marker:B");
        Check(Flow.DevPhase == "Initial" && Flow.DevSeen("A") == "Seen 0" && Flow.DevSeen("C") == "Seen 1" && Flow.DevSeen("B") == "Seen ?" && Flow.DevObservedMark("B"), "one tap answers; the reports appear together, B as unsure");

        // ----- what the observations changed, before the own proposal
        Check(Flow.DevVerified("A") && Flow.DevObserved("A") == 2 && Flow.DevEstimate("A") == 2, "A: two different sites confirm 2 (the estimate was 3)");
        Check(!Flow.DevVerified("B") && Flow.DevObserved("B") == 1 && Flow.DevNeeded("B") == 3 && Flow.DevEstimate("B") == 2, "B: 1 of 3, still an estimate");
        Check(Words("You", "Example teammate 1", "Example teammate 2"), "the three pointers name the learner and two example teammates");
        if (session == 0) yield return ReadBack("teammates", new[] { "mission", "route", "price", "sites-A", "sites-B", "looks", "range-now", "range-answer", });
        yield return Button("next");
        yield return Step("release-A", "19-release-A", "branch:A", "site:A", "site:C");
        Check(Words("3 → 2") && Flow.DevTotalRescued == 0, "the sign itself shows the change being explained");
        yield return Button("next");
        yield return Step("release-B", "20-release-B", "branch:B", "site:B", "site:G");
        Check(Words("1 / 3 observed") && Flow.DevGroupMembers.Length == 4, "and B's open count, with its four sites outlined");
        yield return Button("next");
        yield return Proposal(); // on the released map; it ends at the discussion card
        if (stop) yield break;
        Check(Flow.DevLessonTags.Length == 0, "the example pointers are gone");
        yield return Button("next");

        // ----- 6/8 the shared plan
        yield return Step("draft-C", "22-draft-C", "site:C", "site:A", "site:D", "camp", "lp");
        if (!paced)
        {
            yield return Settled();
            yield return Click(Anchor("marker:D").center);
            Check(Flow.DevDraft.Length == 0 && Words("Select site C on the map."), "a lit neighbour is not taken for C: " + Flow.DevGuideHintText);
        }
        if (session == 2)
        {
            Camera.main.GetComponent<GraphCameraFraming>().ZoomTo(6f, new Vector2(Screen.width - 5f, 5f)); // the target leaves the screen
            yield return new WaitForSecondsRealtime(3.2f);
            Check(Flow.DevAnchor("site:C", out _) && Flow.DevGuideCutouts.Length > 0, "a target that left the screen is brought back");
        }
        if (session == 0) yield return Resized("draft-C", "22b-draft-C-1600x900", "site:C", "lp");
        if (paced) yield return ClickAnchor("marker:C"); else yield return Rapid(Anchor("marker:C").center);
        Check(Flow.DevDraft.SequenceEqual(new[] { "C" }) && Flow.DevDraftCost == 3, "C reserves 3 points");
        yield return Step("draft-D", "23-draft-D", "site:D", "site:A", "site:C", "lp", "plan");
        Check(Flow.DevGuideFigure == "A 1 + C 2 = 3 LP" && Flow.DevPoints.draft == 3 && Flow.DevPoints.left == 1, "3 of 4 reserved: " + Flow.DevGuideFigure);
        Check(Flow.DevTogglePrice("D") == "+1 LP", "D is offered for one more point");
        yield return ClickAnchor("marker:D");
        Check(Flow.DevDraftCost == 4, "C and D together cost 4");
        yield return Step("remove-D", "24-remove-D", "site:D", "site:A", "site:C", "lp", "plan");
        Check(Flow.DevGuideFigure == "A 1 + C 2 + D 1 = 4 LP" && Words("Paid once") && Flow.DevPoints.draft == 4, "A stands in the sum once: " + Flow.DevGuideFigure);
        yield return ClickAnchor("marker:D");
        Check(Flow.DevDraftCost == 3 && Flow.DevDraft.SequenceEqual(new[] { "C" }), "taking D out returns one point");
        yield return Step("return-D", "25-return-D", "site:D", "lp", "plan");
        Check(Flow.DevGuideFigure == "A 1 + C 2 = 3 LP" && !Words("Paid once") && Flow.DevPoints.draft == 3, "4 → 3 in the sum and the points");
        yield return ClickAnchor("marker:D");
        Check(Flow.DevDraftCost == 4, "and D goes back: 3 → 4 → 3 → 4 LP");

        // ----- 7/8 first choice, pause, final decision
        yield return Step("lock", "26-lock", "action", "lp", "site:A");
        if (session == 0) yield return ReadBack("lock", new[] { "mission", "route", "price", "sites-A", "sites-B", "looks", "range-now", "range-answer", "teammates", "release-A", "release-B", "discuss" });
        if (paced) yield return ClickAnchor("action"); else yield return Rapid(Anchor("action").center);
        Check(Flow.DevPhase == "Intervention" && Flow.DevTotalRescued == 0 && Flow.DevBalance == 4, "the plan is locked once; nobody is sent");
        yield return Step("pause", "27-pause", "column", "action", "timer");
        Check(Flow.DevInterventionLabel == "Practice message" && Flow.DevMessage == PauseMessage && Words(PauseMessage) && !Flow.DevAiShown, "the same neutral practice message in condition " + ReviewStudyFlow.DevCondition);
        Check(Flow.DevSecondsLeft > 0 && Flow.DevActionBlock == null, "Continue is available while the clock is still running");
        if (session == 0)
        {
            Flow.DevExpireClock();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(Flow.DevPhase == "Intervention" && Flow.DevGuideStep == "pause", "at zero nothing happens by itself");
        }
        yield return ClickAnchor("action");
        yield return Step("reconsider", "28-reconsider");
        if (!paced)
        {
            yield return Settled();
            if (Flow.DevAnchor("chip:C", out Rect chip)) yield return Click(new Vector2(chip.xMax - chip.height * .5f, chip.center.y));
            Check(Flow.DevDraft.SequenceEqual(new[] { "D" }) && Flow.DevActionBlock == "Select only C and D to finish practice." && Words("Select only C and D to finish practice."), "really editable; the example plan must be restored first (" + Flow.DevActionBlock + ")");
            yield return ClickAnchor("action");
            Check(Flow.DevPhase == "Reconsider", "Continue waits for it");
            yield return ClickAnchor("marker:C");
            Check(Flow.DevActionBlock == null && Flow.DevDraftCost == 4, "C and D restored");
        }
        yield return ClickAnchor("action");
        yield return Step("final", "29-final", "action");
        yield return ClickAnchor("marker:D");
        Check(Flow.DevDraftCost == 4, "a stray click does not change the final plan");
        if (paced) yield return ClickAnchor("action"); else yield return Rapid(Anchor("action").center);
        yield return Step("after", "30-after");
        if (stop) yield break;
        Check(Flow.DevPhase == "PreOutcome" && Flow.DevTotalRescued == 0 && !Words("Submit ratings") && !Flow.DevGuideButton("back", out _), "the survey is only shown: nothing to submit, nobody sent yet");
        if (session != 1) yield return TryToAnswer("PreOutcome", "concerns_addressed", "team_confidence");
        if (session == 0) yield return Resized("after", "30b-after-1600x900");
        Flow.DevGuideButton("next", out Rect on);
        if (paced) yield return Button("next"); else yield return Rapid(on.center);

        // ----- 8/8 result and transition
        yield return Step("result", "31-result", "lp", "column", "site:A", "site:C", "site:D", "branch:A");
        if (stop) yield break;
        var outcome = Flow.DevLastOutcome;
        Check(outcome.Spent == 4 && outcome.Rescued == 2 && Flow.DevTotalRescued == 2 && Flow.DevGameOver, $"practice result: {outcome.Rescued} people for {outcome.Spent} LP; A charged once");
        Check(!Flow.DevConfirmRoundAgain(1) && Flow.DevTotalRescued == 2, "exactly one practice dispatch");
        Check(Flow.DevReachedSites.OrderBy(v => v).SequenceEqual(new[] { "A", "C", "D" }), "A, C and D are reached");
        if (!paced)
        {
            yield return Settled();
            yield return Click(Anchor("marker:C").center);
            Check(Flow.DevGuideStep == "result" && Words("Select the highlighted Branch A sign."), "a click beside the sign is explained");
        }
        if (paced) yield return ClickAnchor("branch:A"); else yield return Rapid(Anchor("branch:A").center);
        yield return Step("safe", "32-safe", "card:A", "card:A:rescued", "card:A:remaining");
        bool Row(string name, string value) => Drawn(name) is Rect at && at.width > 0 && FrostUi.Drawn.Any(l => l.text == value && Mathf.Abs(l.rect.y - at.y) < 6f * FrostUi.S && l.rect.Overlaps(Anchor("card:A")));
        Check(Row("Rescued", "2") && Row("Remaining", "0") && Flow.DevBranchRemaining("A") == 0, "the real card shows Rescued 2 and Remaining 0");
        yield return Button("next");
        yield return Step("reached", "33-reached", "site:A", "site:C", "site:D");
        Check(Anchor("card:A").width == 0, "the card is closed again");
        if (session == 0) yield return ReadBack("reached", new[] { "safe" });
        yield return Button("next");
        yield return Step("ready", "34-ready", "action", "help");
        Check(Flow.DevPhase == "PracticeResult" && Flow.DevActionLabel == "Start game" && Words("Start game") && !Flow.DevGuideButton("next", out _), "Start game is the only way on");
        if (!paced)
        {
            yield return ClickAnchor("help");
            Check(Flow.DevHelpOpen, "? works while it is explained");
            yield return Shot("34b-ready-help");
            yield return ClickAnchor("help");
            Check(!Flow.DevHelpOpen && Flow.DevGuideStep == "ready", "and closes back to the same card");
        }
        Check(Flow.DevLessonTags.Length == 0 && Flow.DevOutlined == "", "no practice drawing is left");
        EndWatch(Screen.width + "x" + Screen.height);
        if (paced) yield return ClickAnchor("action"); else yield return Rapid(Anchor("action").center);
        CloseSection(0);
        float total = Time.realtimeSinceStartup - startedAt;
        times.AppendLine($"{total,7:0.0} s  total");
        report.AppendLine($"     the tutorial took {total:0} s" + (paced ? " including modelled reading time" : " with no reading pauses and the extra checks"));
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null);
        yield return Frames(8);
        Check(Flow.DevPhase == "Observe", "extra presses on Start game reach nothing in the game (" + Flow.DevPhase + ")");
        FirstScoredView(condition);
        yield return Shot("35-round-1");
        if (session == 1) yield return Help();
    }

    /// <summary>A branch opened by its label: outlined with exactly its sites, every one numbered and lit.</summary>
    private IEnumerator Branch(string root, string[] members, string shot)
    {
        yield return Step("sites-" + root, shot, members.Select(id => "site:" + id).Append("branch:" + root).ToArray());
        string[] sites = { "A", "B", "C", "D", "E", "F", "G" };
        Check(Flow.DevOutlined == root && Flow.DevExpandedBranch == null, "branch " + root + " opens and stays outlined for its explanation");
        Check(Flow.DevGroupMembers.OrderBy(v => v).SequenceEqual(members) && sites.All(v => Flow.DevGroupContains(Anchor("marker:" + v).center) == members.Contains(v)),
            "the outline holds " + string.Join(", ", members) + " and no other site (" + string.Join(",", Flow.DevGroupMembers) + ")");
        Check(members.All(v => Flow.DevGuideCutouts.Any(c => c.Contains(Anchor("marker:" + v).center))) && Overlap(Flow.DevGuideBox, Flow.DevGroupBounds) < 1f && Flow.DevLessonTags.Length == members.Length,
            "the guide lights the whole group, numbers " + Flow.DevLessonTags.Length + " sites and stays clear of them");
    }

    private void FirstScoredView(int condition)
    {
        string[] roots = { "N1", "W1", "R1", "C1" };
        Check(!Flow.DevInPractice && Flow.DevRound == 1 && Flow.DevBalance == 2 && Flow.DevRulesetId == StudyProtocol.StandardRuleset && Words("Round 1 / 4", "0 / 21 rescued"), "the game opens at Round 1 of 4 with exactly 2 LP and 0 of 21 rescued");
        Check(Flow.DevReachedSites.Length == 0 && Flow.DevTotalRescued == 0 && !Flow.DevGameOver, "no visits or rescues");
        var spec = FindAnyObjectByType<ScenarioController>().Spec;
        Check(spec.TotalDays == 4 && roots.Select(r => Flow.DevObserved(r) + "/" + spec.VerificationThreshold(r)).SequenceEqual(new[] { "0/3", "0/3", "0/3", "0/2" }), "observation progress 0/3, 0/3, 0/3, 0/2");
        Check(roots.Select(r => Flow.DevEstimate(r) ?? -1).SequenceEqual(new[] { 5, 8, 6, 2 }) && roots.All(r => !Flow.DevVerified(r)), "original estimates 5, 8, 6, 2");
        Check(Flow.DevAnswerCount == 0 && !Flow.DevSurveyOpen && Flow.DevInitialResponses == 0 && Flow.DevDraft.Length == 0 && Flow.DevMessage == "" && Flow.DevSelectedSite == null, "no answers, drafts, message or selection from practice");
        Check(ReviewStudyFlow.DevCondition == condition && Flow.DevGuideStep == "" && !ReviewStudyFlow.DevSkipTimers, "only the study condition and settings carry over (condition " + condition + ")");
        Check(ReviewStudyFlow.DevScores.Length == 0, "practice adds no score");
        Check(Flow.DevLessonTags.Length == 0 && Flow.DevLesson == "None" && Flow.DevOutlined == "" && !FrostUi.Drawn.Any(l => l.text.Contains("Cedar Valley")), "no practice drawing, outline or scenario name on the scored map");
        Check(spec.TotalDays == PracticeRun.ScoredRounds && spec.Nodes.Count - 1 == PracticeRun.ScoredSites && Flow.DevInRange.Length == PracticeRun.ScoredSitesInRange, $"{spec.TotalDays} rounds, {spec.Nodes.Count - 1} sites, {Flow.DevInRange.Length} in range");
        string[] log = ReviewStudyFlow.DevLog.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        int from = Array.FindIndex(log, l => l.Contains("practice_start")), to = Array.FindLastIndex(log, l => l.Contains("practice_complete"));
        Check(from >= 0 && to > from && log.Skip(from).Take(to - from + 1).All(l => l.Contains("practice_start") || l.Contains("practice_complete")), "the log holds only practice start and completion (" + (to - from + 1) + " lines)");
        Check(log.Count(l => l.Contains("\"practice_complete\"")) == 1 && log[to].Contains("\"skipped\":false"), "completion is recorded once, not as a skip");
        Check(!log.Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, "\"(telescope_(skip|observation|complete|release)|branch_verified|intervention_\\w+|day_resolved|provisional_plan_locked|final_plan_locked|form_\\w+|advisory_timer)\"")), "no practice sighting, decision, exposure, form or rescue in the scored record");
    }

    // ------------------------------------------------------------------ Help and the tour, word for word
    private const string Costs = "Each site shows its own cost. Add the costs of the new sites along your route. If two routes share a site, you pay for it once. You can cross sites you reached in earlier rounds for free.",
        Telescope = "Each round, you have 10 seconds to observe one site. Blue rings mark sites within two trail steps of Camp or a site your team has reached. Drag the wheel or scroll to focus. Only you can see the view.",
        Confirming = "The sign shows an estimate of how many people need help. Once your team has observed more than half the sites in that branch, the sign shows the confirmed original total. Select the sign to see how many people still need help.",
        Progress = "Your team’s progress carries over between rounds. Each new site you observe adds to that progress, even if you see nobody there. Sending a rescue team to a site doesn’t count as a telescope observation.",
        Locking = "Select a site to add it to your plan. Select it again to remove it. “Lock plan” saves your first choice for review. “Lock final plan” sends the rescue teams and spends the points.",
        Carry = "You can keep up to 2 unused points for the next round. If you have 3 left, you keep 2 and lose 1.", Grants = "The four rounds give you 2, 2, 4 and 6 new points, respectively.",
        PracticePrivate = "You’ll practice making one proposal. In the game, all three players make their own proposals before discussing a team plan.",
        ScoredPrivate = "When your player number appears, make your choices privately. When you finish, pass the device to the next player shown on the screen. You can skip any survey question.",
        Writing = "The first written question is about the last round. The remaining questions are about the whole game. Please leave out names and identifying details.";

    private IEnumerator Topics(string where, string shots, params (string tab, string[] says, string[] never)[] topics)
    {
        foreach (var (tab, says, never) in topics)
        {
            Rect panel = Anchor("helppanel"); // the scored map has a button with the same words as one tab
            yield return Click(FrostUi.Drawn.First(l => l.text == tab && panel.Contains(l.rect.center)).rect.center);
            yield return Frames(3);
            string all = string.Join("\n", FrostUi.Drawn.Select(l => l.text));
            Check(says.All(all.Contains) && !never.Any(all.Contains) && Inside(Anchor("helppanel")), where + " Help, " + tab + ": the approved words");
            if (shots != null) yield return Shot(shots + "-" + tab.ToLowerInvariant().Replace(' ', '-'));
        }
    }

    private IEnumerator PracticeHelp()
    {
        yield return ClickAnchor("marker:F");
        yield return ClickAnchor("help");
        Check(Flow.DevHelpOpen && !Flow.DevAnchor("helptour", out _), "  Help opens in the proposal, without a tour");
        yield return Topics("practice", "17h-help", ("Costs", new[] { Costs }, new string[0]), ("Telescope", new[] { Telescope }, new string[0]), ("Confirming", new[] { Confirming, Progress }, new string[0]),
            ("Locking", new[] { Locking }, new string[0]), ("Carry over", new[] { Carry }, new[] { "new points" }), ("Private turns", new[] { PracticePrivate }, new[] { "pass the device", "Cedar Valley" }));
        yield return ClickAnchor("help");
        Check(!Flow.DevHelpOpen && Flow.DevGuideStep == "propose-A" && Flow.DevDraft.SequenceEqual(new[] { "F" }), "  and closes with the draft as it was");
        yield return ClickAnchor("marker:F");
    }

    /// <summary>Corner help in the scored game: topics, then the tour of each public screen, with no effect on the round.</summary>
    private IEnumerator Help()
    {
        string before = Flow.DevPublicFingerprint;
        int lines = ReviewStudyFlow.DevLog.Split('\n').Length;
        yield return ClickAnchor("help");
        Check(Flow.DevHelpOpen && Flow.DevAnchor("helptour", out _), "help offers a tour of this public screen");
        yield return Topics("scored", "36-help", ("Costs", new[] { Costs }, new string[0]), ("Telescope", new[] { Telescope }, new string[0]), ("Confirming", new[] { Confirming, Progress }, new string[0]),
            ("Locking", new[] { Locking }, new string[0]), ("Carry over", new[] { Carry + " " + Grants }, new string[0]), ("Private turns", new[] { ScoredPrivate, Writing }, new[] { "Cedar Valley" }));
        yield return Click(Anchor("helptour").center);
        yield return Frames(3);
        Check(Flow.DevTourOpen && !Flow.DevHelpOpen, "the tour opens");
        yield return Click(Anchor("action").center);
        Check(Flow.DevPhase == "Observe" && Flow.DevTourOpen, "nothing underneath reacts during the tour");
        const string Points = "Each icon represents 1 LP. The amber icons show how many points your current plan would use.",
            Estimate = "Select the sign to see which sites belong to this branch and how close you are to confirming the estimate.", Sure = "The sign shows the original total. Select it to see how many people still need help.",
            Draft = "Select a site to add it to your plan or remove it. You can change your plan until you select “Lock final plan.”", Timer = "The timer suggests how long to spend on this step. You can continue before or after it reaches zero.";
        yield return Tour("37-tour-observe", ("Available points", Points), ("Branch estimate", Estimate), ("Main action", "Select Private turns when you’re ready."));
        Check(Flow.DevPhase == "Observe" && Flow.DevFingerprintEquals(before) && ReviewStudyFlow.DevLog.Split('\n').Length == lines, "it closes with the round, view and log unchanged");
        // private steps: topics only
        yield return ClickAnchor("action");
        yield return Settled();
        yield return Click(Flow.DevHandoffReady.center);
        yield return Until(() => Flow.DevPhase == "TelescopeSelect", 5f);
        yield return Frames(3);
        yield return ClickAnchor("help");
        Check(Flow.DevHelpOpen && !Flow.DevAnchor("helptour", out _) && Flow.DevPhase == "TelescopeSelect", "in a private step help stays generic and keeps the step");
        yield return ClickAnchor("help");
        Flow.DevReturnToObserve();
        yield return Frames(3);

        // ----- every other public screen, then the same discussion once the first branch is confirmed
        ReviewStudyFlow.DevSkipTimers = true;
        yield return Looks("N1", "N2", "C1");
        yield return OpenTour();
        yield return Tour("38-tour-discuss", ("Available points", Points), ("Branch estimate", Estimate), ("Draft", Draft), ("Discussion timer", Timer), ("Main action", "Select Lock plan when you’re ready."));
        yield return ClickAnchor("marker:N1");
        yield return ClickAnchor("action");
        yield return Until(() => Flow.DevPhase == "Intervention", 5f);
        yield return OpenTour();
        yield return Tour("39-tour-message", ("Available points", Points), (null, null), ("Message", "Your team can still change the plan after reviewing this message."), ("Discussion timer", Timer), ("Main action", "Select Continue when you’re ready."));
        yield return ClickAnchor("action");
        yield return Until(() => Flow.DevPhase == "Reconsider", 5f);
        yield return OpenTour();
        yield return Tour(null, ("Available points", Points), (null, null), ("Draft", Draft), ("Discussion timer", Timer), ("Main action", "Select Continue when you’re ready."));
        yield return ClickAnchor("action");
        yield return Until(() => Flow.DevPhase == "FinalPlan", 5f);
        yield return OpenTour();
        yield return Tour(null, ("Available points", Points), (null, null), ("Draft", Draft), ("Main action", "Select Lock final plan when you’re ready."));
        yield return ClickAnchor("action");
        Flow.DevFinishPreOutcomes();
        yield return Until(() => Flow.DevPhase == "Result", 5f);
        yield return Frames(4);
        yield return OpenTour();
        yield return Tour("40-tour-result", ("Result points", "These icons show how many points you spent this round and how many you had left."), (null, null), ("Result", "This panel shows how many people your team rescued this round."), ("Main action", "Select Continue when you’re ready."));
        Flow.DevAfterResult();
        yield return Frames(4);
        yield return Looks("N3", "C1", "C2");
        Check(Flow.DevVerified("N1"), "the first branch is confirmed in round 2");
        yield return OpenTour();
        yield return Tour("41-tour-confirmed", ("Available points", Points), ("Confirmed branch", Sure), ("Draft", Draft), ("Discussion timer", Timer), ("Main action", "Select Lock plan when you’re ready."));
    }

    private IEnumerator Looks(params string[] sites)
    {
        Flow.DevStartJudgments();
        foreach (string look in sites)
        {
            yield return null;
            Flow.DevObserve(look);
        }
        for (int p = 0; p < 3; p++) { yield return null; Flow.DevPropose(); }
        yield return Until(() => Flow.DevPhase == "Discuss", 5f);
        yield return Frames(4);
    }

    private IEnumerator OpenTour()
    {
        yield return Frames(4);
        yield return ClickAnchor("help");
        yield return Click(Anchor("helptour").center);
        yield return Frames(3);
    }

    /// <summary>One stop after another; a null title accepts either wording of the branch stop, matched to its real state.</summary>
    private IEnumerator Tour(string shot, params (string title, string body)[] stops)
    {
        string phase = Flow.DevPhase;
        for (int i = 0; i < stops.Length; i++)
        {
            var (title, body) = stops[i];
            bool right = title != null ? Words(title, body) : Words(Flow.DevVerified("N1") ? "Confirmed branch" : "Branch estimate");
            Check(Flow.DevTourOpen && right && Words((i + 1) + " of " + stops.Length) && Inside(Flow.DevGuideBox), phase + " tour " + (i + 1) + " of " + stops.Length + ": " + (title ?? "the branch as it stands"));
            if (shot != null) yield return Shot(shot + "-" + (i + 1));
            yield return Button("next");
            yield return Frames(3);
        }
        Check(!Flow.DevTourOpen && Flow.DevPhase == phase, phase + " tour ends on the same screen");
    }
}
#endif
