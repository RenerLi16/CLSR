using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The spotlight: dims the screen except for the control or map target that matters now, outlines it
// and explains it in a small box beside it. Highlights are read every frame from the live rectangles
// the interface publishes (TryGetAnchor), so they follow scaling, panning, scrolling and resizing.
// Used by the guided practice round (ReviewStudyFlow.Practice) and by "Show me on this screen" in the
// scored game's help, which only points at public controls and lets nothing through to the game.
public sealed partial class ReviewStudyFlow
{
    /// <summary>One moment: what is lit, what it says, and what finishes it.</summary>
    private sealed class GuideStep
    {
        /// <summary>Words between double asterisks in a body or hint are emphasised (FrostUi.GuideText).</summary>
        public string Id, Title, Body;
        /// <summary>A body whose figures are read from the public state while it is on screen.</summary>
        public Func<string> LiveBody;
        public string BodyText => LiveBody?.Invoke() ?? Body;
        public int Moment;
        public Phase Phase;
        public int Player = -1;
        public Func<string[]> Focus;
        /// <summary>The game state that completes an action step. Null: an explanation with Next.</summary>
        public Func<bool> Done;
        /// <summary>The part of a lit area that takes the press; null when all of it does.</summary>
        public Func<string[]> Live;
        /// <summary>One detail inside the lit area that the words are about.</summary>
        public string Point;
        /// <summary>Practice drawings over the map, and the branch outlined while the step is on screen.</summary>
        public Lesson Lesson;
        public string Branch;
        /// <summary>One short sum in larger type, and a short list of what a number counts.</summary>
        public Func<string> Figure;
        /// <summary>The figure only supports the words: a small line under them, with this sign.</summary>
        public FactSign? FigureSign;
        public Fact[] Facts;
        /// <summary>A picture of the points a later scored round adds, under its own caption. Never the practice balance.</summary>
        public int GrantRound, Grant;
        public string ExampleCaption;
        /// <summary>The worked example around that picture: one line before it and one after.</summary>
        public string[] Sums;
        /// <summary>Sites that may be pointed at in answer to a question. They are answers, never selections.</summary>
        public Action<string> Pick;
        public string NextLabel;
        /// <summary>The keyboard equivalent of the lit control.</summary>
        public Action Perform;
        /// <summary>Everything on screen stays usable (a private form, an editable plan).</summary>
        public bool Free;
        /// <summary>The only site that may be chosen or toggled during the step.</summary>
        public string Site;
        public string Hint = Loc.T("guide.130", "Select the highlighted button to continue.");
        public Func<string> LiveHint;
        public string HintText => LiveHint?.Invoke() ?? Hint;
        public string[] Beside;
        /// <summary>A title that depends on the result, and a small sign before the title.</summary>
        public Func<string> LiveTitle;
        public string TitleText => LiveTitle?.Invoke() ?? Title;
        public FactSign? Icon;
        /// <summary>The area the box stands on, instead of beside a lit one.</summary>
        public string Over;
        /// <summary>What Next does to the game, once, after the step is finished.</summary>
        public Action Commit;
        /// <summary>The corner help button works during the step.</summary>
        public bool HelpLive;
        /// <summary>Not offered by Back at all, or only until the observations are released.</summary>
        public bool NoReview, BeforeRelease;
    }

    private sealed class GuideButton
    {
        public string Id, Label;
        public Rect Rect;
        public bool Primary;
        public Action Act;
    }

    private List<GuideStep> guideSteps;
    private int guideIndex, guideReview = -1, guideFrame = -1, guideKey, guideSpot = -1;
    private bool guideConfirming, guideKeyVisible, guideShown;
    private float guideSince, guideHintUntil, guideMissingSince = -1f;
    private string guidePressed;
    private Vector2 lastPress;
    private float lastPressAt = -10f;
    private bool pressBurst;

    /// <summary>Notes whether this press repeats the previous one: same spot, moments later (every screen).</summary>
    private void NotePress()
    {
        Event input = Event.current;
        if (input.type != EventType.MouseDown) return;
        pressBurst = Time.unscaledTime - lastPressAt < StepSettle && (input.mousePosition - lastPress).magnitude < 40f * FrostUi.S;
        lastPress = input.mousePosition;
        lastPressAt = Time.unscaledTime;
    }
    private Action guidePending;
    private Rect guideBox;
    private readonly List<Rect> guideCutouts = new List<Rect>(), guideLive = new List<Rect>();
    private readonly List<GuideButton> guideButtons = new List<GuideButton>();

    // ----- the optional tour of the current public screen (scored game help)
    private List<GuideStep> tourSteps;
    private int tourIndex;
    private Phase tourPhase;

    private bool InPractice => session != null && session.ScenarioIndex < 0;
    private bool TourOpen => tourSteps != null;

    private GuideStep CurrentGuide
    {
        get
        {
            if (TourOpen) return tourSteps[tourIndex];
            if (!InPractice || guideSteps == null || guideIndex >= guideSteps.Count) return null;
            GuideStep step = guideSteps[guideIndex];
            return step.Phase == phase && (step.Player < 0 || step.Player == player) ? step : null;
        }
    }

    private bool GuideReviewing => !TourOpen && guideReview >= 0;
    /// <summary>The lit control is live: an unfinished action step that is not being re-read or restarted.</summary>
    private bool GuideLive => !TourOpen && !GuideReviewing && !guideConfirming && CurrentGuide is GuideStep step && step.Done != null;
    /// <summary>Everything outside the lit controls is shielded. Lifts if a target cannot be found, so nobody gets stuck.</summary>
    private bool GuideGuards => !helpOpen && CurrentGuide is GuideStep step && (!step.Free || GuideReviewing || guideConfirming || TourOpen) &&
        !(GuideLive && guideMissingSince >= 0f && Time.unscaledTime - guideMissingSince > 2.5f);

    private bool IsPointerGuarded(Vector2 pointer) => CurrentGuide != null && guideBox.Contains(pointer) || GuideGuards && !GuideLit(pointer);

    private bool GuideLit(Vector2 pointer)
    {
        if (!GuideLive) return false;
        foreach (Rect target in guideLive) if (target.Contains(pointer)) return true;
        return false;
    }

    /// <summary>During a step about one site, any other site is refused with a short reason.</summary>
    private bool GuideRefuses(string id)
    {
        GuideStep step = InPractice ? CurrentGuide : null;
        if (step == null || step.Site == null || step.Site == id) return false;
        ShowGuideHint();
        return true;
    }

    private void ShowGuideHint() => guideHintUntil = Time.unscaledTime + 3.5f;

    // ------------------------------------------------------------------ progress
    /// <summary>
    /// Once per frame, at the first layout pass: runs at most one queued box action or one advance, and
    /// only when the game itself has reached the state the step asks for.
    /// </summary>
    private void TickGuide()
    {
        if (Event.current.type != EventType.Layout || guideFrame == Time.frameCount) return;
        guideFrame = Time.frameCount;
        if (TourOpen && phase != tourPhase) CloseTour();
        if (guidePending != null)
        {
            Action act = guidePending;
            guidePending = null;
            act();
            return;
        }
        if (!InPractice) return;
        guideSteps ??= BuildPracticeSteps();
        if (ShownGuide != null && ShownGuide.Id.StartsWith("release")) releaseCueUntil = Mathf.Max(releaseCueUntil, Time.unscaledTime + 1.5f); // the change stays visible while it is explained
        if (guideIndex >= guideSteps.Count || GuideReviewing || guideConfirming) return;
        GuideStep step = guideSteps[guideIndex];
        guideShown |= CurrentGuide != null; // a step can only be finished once it has been on screen
        if (step.Done != null && guideShown && step.Done())
        {
            AdvanceGuide();
            return;
        }
        if (CurrentGuide != null) return;
        // The screen moved on by another path (a reviewer hook): rejoin at the step that fits it.
        int fit = guideSteps.FindIndex(guideIndex, s => s.Phase == phase && (s.Player < 0 || s.Player == player));
        if (fit > guideIndex) { guideIndex = fit; guideShown = false; EnterGuideStep(); }
    }

    private void AdvanceGuide()
    {
        if (guideSteps[guideIndex].Id.StartsWith("branch") || guideSteps[guideIndex].Id == "result") ExpandBranch(null, false); // the steps that follow outline it themselves
        guideIndex++;
        guideShown = false;
        EnterGuideStep();
    }

    private void EnterGuideStep()
    {
        guideReview = -1;
        guideConfirming = false;
        guideKey = 0;
        guideSpot = -1;
        guideSince = Time.unscaledTime;
        guideHintUntil = 0f;
        guideMissingSince = -1f;
        guidePressed = null;
        columnScroll = Vector2.zero;
        previewSite = null;
    }

    private void GuideNext()
    {
        if (TourOpen)
        {
            if (++tourIndex >= tourSteps.Count) CloseTour();
            else EnterGuideStep();
            return;
        }
        if (GuideReviewing)
        {
            // forward again, ending on the live step exactly as it was left
            int next = NextExplained(guideReview, 1);
            guideReview = next >= 0 && next < guideIndex ? next : -1;
            rangeMissed = null;
            guideSpot = -1;
            guideSince = Time.unscaledTime;
            return;
        }
        GuideStep step = CurrentGuide;
        if (step == null || step.Done != null) return;
        AdvanceGuide();
        step.Commit?.Invoke();
    }

    /// <summary>Back re-reads an earlier explanation. It never undoes, repeats or charges anything.</summary>
    private void GuideBack()
    {
        if (TourOpen) { if (tourIndex > 0) { tourIndex--; EnterGuideStep(); } return; }
        int previous = NextExplained(GuideReviewing ? guideReview : guideIndex, -1);
        if (previous < 0) return;
        guideReview = previous;
        rangeMissed = null; // feedback on the last answer ends when the player leaves the question
        guideSpot = -1;
        guideSince = Time.unscaledTime;
    }

    private int NextExplained(int from, int direction)
    {
        for (int i = from + direction; i >= 0 && i < guideSteps.Count; i += direction)
            if (Reviewable(guideSteps[i])) return i;
        return -1;
    }

    /// <summary>Explanations only: an action is done once, where it belongs. Nothing the map no longer shows is read back.</summary>
    private bool Reviewable(GuideStep step) => step.Done == null && !step.NoReview && UsesHud &&
        (phase == Phase.Result || phase == Phase.PracticeResult ? step.Moment == PracticeSections :
            !step.BeforeRelease || phase == Phase.Observe || phase == Phase.TelescopeSelect || phase == Phase.TelescopeReport);

    // ------------------------------------------------------------------ input
    /// <summary>Call before the screen draws: stray clicks, drags, wheel and keys never reach what is underneath.</summary>
    private void GuardGuideInput()
    {
        if (CurrentGuide == null) return;
        Event input = Event.current;
        bool guards = GuideGuards;
        if (input.isMouse || input.type == EventType.ScrollWheel)
        {
            if (PressGuideButton(input) || guideBox.Contains(input.mousePosition)) { input.Use(); return; }
            if (input.type == EventType.MouseDown)
            {
                // the rest of a click burst lands where the last step was finished: ignore it there, and only there
                if (EndOfBurst) { input.Use(); return; }
            }
            if (!guards) return;
            bool lit = GuideLit(input.mousePosition);
            if (input.type == EventType.ScrollWheel) input.Use();
            else if (input.type == EventType.MouseDown && !(lit && input.button == 0))
            {
                if (GuideLive) ShowGuideHint();
                input.Use();
            }
            else if (!lit && GUIUtility.hotControl == 0) input.Use(); // a press that began on the lit control may finish anywhere
            return;
        }
    }

    private void GuardGuideKeys()
    {
        Event input = Event.current;
        if (input.type != EventType.KeyDown || CurrentGuide == null || !GuideGuards) return;
        if (input.keyCode != KeyCode.None) GuideKeys(input);
        input.Use();
    }

    /// <summary>This press belongs to a double click that already finished the last step at the same spot.</summary>
    private bool EndOfBurst => pressBurst && Time.unscaledTime - guideSince < StepSettle;

    private bool PressGuideButton(Event input)
    {
        if (input.type != EventType.MouseDown && input.type != EventType.MouseUp || input.button != 0) return false;
        GuideButton hit = guideButtons.Find(b => b.Rect.Contains(input.mousePosition));
        if (input.type == EventType.MouseDown)
        {
            guidePressed = EndOfBurst ? null : hit?.Id; // nor does it skip an explanation that has just appeared
            guideKeyVisible = false;
            return hit != null;
        }
        string pressed = guidePressed;
        guidePressed = null;
        if (pressed == null) return false;
        if (hit != null && hit.Id == pressed) QueueGuide(hit.Act);
        return true;
    }

    /// <summary>One box action per press, and none in the instant after the box changed (double clicks).</summary>
    private void QueueGuide(Action act)
    {
        if (guidePending == null && Time.unscaledTime - guideSince > .2f) guidePending = act;
    }

    /// <summary>1 while the lit control has the first keyboard stop. A question has none: its sites are stops of their own.</summary>
    private int GuideKeyBase => GuideLive && CurrentGuide.Pick == null ? 1 : 0;

    // Tab moves between the lit control and the box's buttons; Enter or Space uses the one in focus.
    private void GuideKeys(Event input)
    {
        int count = guideButtons.Count + GuideKeyBase + 1; // the last stop is 文/A
        switch (input.keyCode)
        {
            case KeyCode.Tab:
            case KeyCode.RightArrow:
            case KeyCode.DownArrow:
                guideKey = (guideKey + (input.shift ? count - 1 : 1)) % Mathf.Max(1, count);
                guideKeyVisible = true;
                break;
            case KeyCode.LeftArrow:
            case KeyCode.UpArrow:
                guideKey = (guideKey + count - 1) % Mathf.Max(1, count);
                guideKeyVisible = true;
                break;
            case KeyCode.Escape when TourOpen:
                QueueGuide(CloseTour);
                break;
            case KeyCode.Escape when guideConfirming:
                guideConfirming = false;
                break;
            case KeyCode.Return:
            case KeyCode.KeypadEnter:
            case KeyCode.Space:
                guideKeyVisible = true;
                if (GuideAtLanguage) { LanguagePicker.OpenByKeyboard(); break; }
                if (Time.unscaledTime - guideSince < StepSettle) break; // a held or repeated key finishes one step only
                if (GuideKeyBase == 1 && guideKey == 0) { if (CurrentGuide.Perform != null) QueueGuide(CurrentGuide.Perform); else ShowGuideHint(); }
                else
                {
                    int index = guideKey - GuideKeyBase;
                    if (index >= 0 && index < guideButtons.Count) QueueGuide(guideButtons[index].Act);
                }
                break;
        }
    }

    // ------------------------------------------------------------------ drawing
    private void DrawGuide()
    {
        GuideStep live = CurrentGuide;
        if (Event.current.type != EventType.Repaint)
        {
            if (live != null && !GuideGuards) FreeGuideKeys();
            return;
        }
        guideCutouts.Clear();
        guideLive.Clear();
        guideButtons.Clear();
        guideBox = default;
        if (live == null || helpOpen && !GuideGuards) return;
        FrostUi.EnsureHud();
        GuideStep shown = ShownGuide;

        // ----- what is lit, from this frame's rectangles
        bool missing = false;
        float pad = Mathf.Round(8f * FrostUi.S);
        var screen = new Rect(0, 0, Screen.width, Screen.height);
        void Light(IEnumerable<string> keys, List<Rect> into)
        {
            foreach (string key in keys ?? Array.Empty<string>())
            {
                if (!GuideAnchor(key, out Rect rect) || rect.width < 2f || !rect.Overlaps(screen)) { missing = true; continue; }
                // whole pixels, so the shade meets the opening without a seam
                into.Add(Rect.MinMaxRect(Mathf.Round(Mathf.Max(3f, rect.x - pad)), Mathf.Round(Mathf.Max(3f, rect.y - pad)),
                    Mathf.Round(Mathf.Min(Screen.width - 3f, rect.xMax + pad)), Mathf.Round(Mathf.Min(Screen.height - 3f, rect.yMax + pad))));
            }
        }
        Light(shown.Focus?.Invoke(), guideCutouts);
        if (shown.Live != null) Light(shown.Live(), guideLive);
        else if (shown.Pick == null) guideLive.AddRange(guideCutouts);
        RecoverTarget(missing && !GuideReviewing);

        bool dims = GuideGuards;
        guideDimmed.Clear();
        if (dims)
        {
            var shade = new Color(.035f, .055f, .08f, .60f);
            DrawScrim(shade);
            DimCutLabels(shade);
        }
        bool ring = guideKeyVisible && GuideKeyBase == 1 && guideKey == 0;
        if (dims || GuideReviewing)
        {
            bool part = shown.Live != null || shown.Pick != null; // the press belongs to one place inside a wider lit view
            foreach (Rect cutout in guideCutouts)
                if (part && !guideLive.Contains(cutout)) FrostUi.Border(cutout, new Color(FrostUi.Enamel.r, FrostUi.Enamel.g, FrostUi.Enamel.b, .45f), 1f);
                else Outline(cutout, ring);
            if (part && !GuideReviewing) foreach (Rect target in guideLive)
                    if (!guideCutouts.Contains(target))
                    {
                        FrostUi.Border(Grown(target, Mathf.Max(2f, 2f * FrostUi.S)), FrostUiTheme.Coal, Mathf.Max(6f, 6f * FrostUi.S)); // a dark edge, so it stands out on lit snow
                        Outline(target, ring);
                    }
            if (shown.Point != null) foreach (string point in shown.Point.Split(','))
                    if (TryGetAnchor(point, out Rect detail)) FrostUi.Border(Grown(detail, 1f), FrostUi.Amber, Mathf.Max(2f, 2f * FrostUi.S));
        }
        else if (shown.Free && shown.Point != null && TryGetAnchor(shown.Point, out Rect spot)) Outline(Grown(spot, 2f * FrostUi.S), false);
        DrawGuideBox(shown);
        if (shown.HelpLive && !GuideReviewing && !guideConfirming && TryGetAnchor("help", out Rect help))
        {
            Outline(Grown(help, pad), false);
            guideButtons.Add(new GuideButton { Id = "help", Label = Loc.T("help.127", "Help"), Rect = Grown(help, pad), Act = ToggleHelp });
            if (guideKeyVisible && guideKey == guideButtons.Count - 1 + GuideKeyBase) FrostUi.FocusRing(help);
        }
        if (shown.Pick != null && !GuideReviewing && !guideConfirming) DrawPicks(shown);
        if (!dims) RegisterFreeGuideButtons();
    }

    /// <summary>
    /// Every site answers a press, a tap or the keyboard while a question is open. The targets belong to the
    /// guide: the map underneath never sees the press.
    /// </summary>
    private void DrawPicks(GuideStep step)
    {
        Vector2 pointer = frostPopupPointer ?? new Vector2(-1f, -1f);
        foreach (PublicNode node in HudView.Nodes)
        {
            if (!TryGetAnchor("site:" + node.Id, out Rect rect)) continue;
            string id = node.Id;
            var button = new GuideButton { Id = "pick:" + id, Label = id, Rect = Grown(rect, 3f * FrostUi.S), Act = () => step.Pick(id) };
            guideButtons.Add(button);
            if (guideKeyVisible && guideKey == guideButtons.Count - 1 + GuideKeyBase) FrostUi.FocusRing(button.Rect);
            else if (button.Rect.Contains(pointer) && !guideBox.Contains(pointer)) FrostUi.Border(button.Rect, FrostUi.Enamel, Mathf.Max(1.5f, 1.5f * FrostUi.S));
        }
    }

    /// <summary>Takes in the labels its edge would otherwise cut through.</summary>
    private Rect WithWholeLabels(Rect rect)
    {
        Rect all = rect;
        for (int pass = 0; pass < 4; pass++) // a label taken in can move the edge onto the next one
        {
            Rect edge = Grown(all, 9f * FrostUi.S), before = all;
            foreach (Rect label in siteBadges.Values.Concat(branchLabels.Values)) if (Overlap(edge, label) > 0f) all = Joined(all, label);
            if (all == before) break;
        }
        return all;
    }

    private static Rect Joining(Rect all, Rect next) => all.width <= 0f ? next : Joined(all, next);

    private bool GuideAnchor(string key, out Rect rect)
    {
        if (key == "board")
        {
            // camp, every site, the signs and whatever a lesson adds, as one group
            rect = default;
            foreach (var anchor in hudAnchors)
                if (anchor.Key == "camp" || anchor.Key.StartsWith("marker:") || anchor.Key.StartsWith("site:") || anchor.Key.StartsWith("branch:") || anchor.Key.StartsWith("lesson:"))
                    rect = Joining(rect, anchor.Value);
            if (rect.width > 0f) foreach (Rect ring in lessonRings) rect = Joined(rect, ring);
            return rect.width > 0f;
        }
        if (key.StartsWith("route:"))
        {
            // Camp, every site on the way to these destinations with its price, and the trail between them
            rect = default;
            if (!TryGetAnchor("camp", out Rect camp)) return false;
            rect = camp;
            foreach (PublicNode node in key.Substring(6).Split(',').SelectMany(id => HudView.PathFromCamp(id)))
            {
                if (!TryGetAnchor("site:" + node.Id, out Rect site)) return false;
                rect = Joined(rect, site);
            }
            foreach (Rect tag in lessonTags.Concat(lessonRings)) rect = Joined(rect, tag);
            rect = WithWholeLabels(rect);
            return true;
        }
        if (key == "signs")
        {
            rect = default;
            foreach (var anchor in hudAnchors) if (anchor.Key.StartsWith("branch:")) rect = Joining(rect, anchor.Value);
            return rect.width > 0f;
        }
        if (key.StartsWith("whole:"))
        {
            // the outlined branch with its sign and every price on it, as one view
            string root = key.Substring(6);
            if (groupRoot != root || groupBounds.width <= 0f || !TryGetAnchor("branch:" + root, out Rect sign)) { rect = default; return false; }
            rect = Joined(groupBounds, sign);
            foreach (string id in BranchMembers(HudView, root)) if (TryGetAnchor("site:" + id, out Rect site)) rect = Joined(rect, site);
            foreach (Rect ring in lessonRings) rect = Joined(rect, ring);
            return true;
        }
        if (key.StartsWith("group:"))
        {
            // the whole outlined branch
            rect = groupBounds;
            return groupRoot == key.Substring(6) && rect.width > 0f;
        }
        if (key == "map") { rect = HudMapRect; return true; }
        if (key == "panel") { rect = panelRect; return true; }
        return TryGetAnchor(key, out rect);
    }

    /// <summary>A target that is off screen comes back with the whole map; if it still cannot be shown the shield lifts.</summary>
    private void RecoverTarget(bool missing)
    {
        if (!missing) { guideMissingSince = -1f; return; }
        if (guideMissingSince < 0f) guideMissingSince = Time.unscaledTime;
        else if (Time.unscaledTime - guideMissingSince is > .4f and < .8f)
        {
            GetMapCamera()?.ResetView();
            columnScroll = Vector2.zero;
        }
    }

    private static readonly List<float> cutX = new List<float>(), cutY = new List<float>();

    /// <summary>One even tone over everything but the cutouts, however many there are and wherever they overlap.</summary>
    private void DrawScrim(Color color)
    {
        cutX.Clear(); cutY.Clear();
        cutX.Add(0f); cutX.Add(Screen.width); cutY.Add(0f); cutY.Add(Screen.height);
        foreach (Rect c in guideCutouts) { cutX.Add(c.x); cutX.Add(c.xMax); cutY.Add(c.y); cutY.Add(c.yMax); }
        cutX.Sort(); cutY.Sort();
        for (int j = 0; j + 1 < cutY.Count; j++)
        {
            float start = -1f;
            for (int i = 0; i + 1 < cutX.Count; i++)
            {
                var at = new Vector2((cutX[i] + cutX[i + 1]) * .5f, (cutY[j] + cutY[j + 1]) * .5f);
                bool open = cutX[i + 1] - cutX[i] > .01f && guideCutouts.Exists(c => c.Contains(at));
                if (!open && start < 0f) start = cutX[i];
                if (open && start >= 0f) { FrostUi.Fill(Rect.MinMaxRect(start, cutY[j], cutX[i], cutY[j + 1]), color); start = -1f; }
            }
            if (start >= 0f) FrostUi.Fill(Rect.MinMaxRect(start, cutY[j], Screen.width, cutY[j + 1]), color);
        }
    }

    private readonly List<string> guideDimmed = new List<string>();

    /// <summary>A neighbour's sign or price that the edge of the light runs through is shaded as a whole, never half lit.</summary>
    private void DimCutLabels(Color shade)
    {
        foreach (var label in siteBadges.Concat(branchLabels))
        {
            Rect all = label.Value;
            if (guideCutouts.Exists(c => c.xMin <= all.xMin && c.yMin <= all.yMin && c.xMax >= all.xMax && c.yMax >= all.yMax)) continue;
            foreach (Rect lit in guideCutouts)
            {
                if (Overlap(lit, all) <= 0f) continue;
                FrostUi.Fill(Rect.MinMaxRect(Mathf.Max(lit.xMin, all.xMin), Mathf.Max(lit.yMin, all.yMin), Mathf.Min(lit.xMax, all.xMax), Mathf.Min(lit.yMax, all.yMax)), shade);
                guideDimmed.Add(label.Key);
                break;
            }
        }
    }

    private static void Outline(Rect rect, bool keyboard)
    {
        float s = FrostUi.S, w = Mathf.Max(2f, 2f * s);
        Color ink = keyboard ? FrostUi.Enamel : FrostUi.Amber;
        for (int i = 3; i >= 1; i--) // a soft falloff outside the line
        {
            float o = i * w;
            FrostUi.Border(new Rect(rect.x - o, rect.y - o, rect.width + 2f * o, rect.height + 2f * o), new Color(ink.r, ink.g, ink.b, .22f / i), w);
        }
        FrostUi.Border(rect, ink, keyboard ? w * 1.6f : w);
    }

    private GUIStyle guideTitle, guideBody, guideSmall;
    private float guideStyleScale = -1f;
    private int guideStyleLanguage = -1;

    private void EnsureGuideStyles()
    {
        if (guideTitle != null && Mathf.Approximately(guideStyleScale, FrostUi.S) && guideStyleLanguage == Loc.Revision) return;
        guideStyleScale = FrostUi.S;
        guideStyleLanguage = Loc.Revision;
        guideTitle = new GUIStyle(FrostUi.HudStrong) { fontSize = Mathf.Max(17, Mathf.RoundToInt(16f * FrostUi.S)), wordWrap = true };
        guideBody = new GUIStyle(FrostUi.HudText) { fontSize = Mathf.Max(15, Mathf.RoundToInt(13f * FrostUi.S)), wordWrap = true };
        guideSmall = new GUIStyle(FrostUi.HudSmall) { fontSize = Mathf.Max(12, Mathf.RoundToInt(10.6f * FrostUi.S)), wordWrap = false };
    }

    private void DrawGuideBox(GuideStep step)
    {
        EnsureGuideStyles();
        float s = FrostUi.S, pad = Mathf.Round(15f * s), width = Mathf.Min(Mathf.Max(270f, (step.Sums != null ? 350f : 296f) * s), Screen.width - 24f), inner = width - 2f * pad;
        string title = step.TitleText, body = step.BodyText, figure = step.Figure?.Invoke();
        Fact[] facts = step.Facts ?? Array.Empty<Fact>();
        if (guideConfirming) { title = Loc.T("guide.131", "Restart tutorial?"); body = Loc.T("guide.132", "You’ll return to the **beginning of the tutorial**."); figure = null; facts = Array.Empty<Fact>(); }
        bool example = step.Grant > 0 && !guideConfirming, aside = figure != null && step.FigureSign.HasValue;
        string count = TourOpen ? Loc.T("guide.133", "{0} of {1}", tourIndex + 1, tourSteps.Count) : PracticeProgress(step);
        // a question keeps the explanation of the last answer until the next one: three people read it together
        bool hint = (Time.unscaledTime < guideHintUntil || step.Pick != null && !GuideReviewing && rangeMissed != null) && !guideConfirming;

        // ----- buttons
        bool next = TourOpen || GuideReviewing || step.Done == null;
        var row = new List<GuideButton>();
        var links = new List<GuideButton>();
        if (guideConfirming)
        {
            row.Add(new GuideButton { Id = "keep", Label = Loc.T("guide.134", "Keep going"), Act = () => { guideConfirming = false; guideKey = 0; guideSince = Time.unscaledTime; } });
            row.Add(new GuideButton { Id = "restart!", Label = Loc.T("guide.136", "Restart"), Primary = true, Act = RestartPractice });
        }
        else
        {
            if (next)
            {
                string label = TourOpen && tourIndex == tourSteps.Count - 1 ? Loc.T("guide.137", "Done") : GuideReviewing && NextExplained(guideReview, 1) is int n && (n < 0 || n >= guideIndex) ? Loc.T("guide.138", "Return") : GuideReviewing ? Loc.T("guide.139", "Next") : step.NextLabel ?? Loc.T("guide.139", "Next");
                row.Add(new GuideButton { Id = "next", Label = label, Primary = true, Act = GuideNext });
            }
            else if (step.Pick != null) row.Add(new GuideButton { Id = "show", Label = Loc.T("guide.140", "Show me"), Act = () => rangeAnswered = true });
            bool back = TourOpen ? tourIndex > 0 : NextExplained(GuideReviewing ? guideReview : guideIndex, -1) >= 0;
            if (back) links.Add(new GuideButton { Id = "back", Label = Loc.T("guide.141", "Back"), Act = GuideBack });
            if (TourOpen) links.Add(new GuideButton { Id = "close", Label = Loc.T("guide.142", "Close"), Act = CloseTour });
            else
            {
                links.Add(new GuideButton { Id = "restart", Label = Loc.T("guide.143", "Restart tutorial"), Act = () => { guideConfirming = true; guideKey = 0; guideSince = Time.unscaledTime; } });
                if (session.SkipTimers && step.Phase != Phase.PracticeResult) links.Add(new GuideButton { Id = "skip", Label = Loc.T("guide.144", "Skip (reviewer)"), Act = NextScenario });
            }
        }

        float small = guideSmall.fontSize * 1.5f, line = Mathf.Max(34f, Mathf.Round(34f * s)), link = Mathf.Max(26f, Mathf.Round(24f * s));
        float mark = step.Icon.HasValue && !guideConfirming ? Mathf.Round(guideTitle.fontSize * 1.3f) : 0f, titleX = mark > 0f ? mark + 8f * s : 0f;
        float titleH = string.IsNullOrEmpty(title) ? 0f : FrostUi.Height(title, guideTitle, inner - titleX), bodyH = FrostUi.GuideHeight(body, guideBody, inner);
        float titleGap = titleH > 0f ? 6f * s : 0f;
        float hintH = hint ? FrostUi.GuideHeight(step.HintText, guideBody, inner - 10f * s) + 12f * s : 0f;
        // the sum and the list stand between the title and its sentence, one row each; a supporting figure stands under it
        float icon = Mathf.Round(guideBody.fontSize * 1.25f), lead = 0f, factsH = 0f;
        float figureH = figure == null ? 0f : aside ? icon + 8f * s : FrostUi.HudCount.fontSize * 1.9f;
        foreach (Fact fact in facts) lead = Mathf.Max(lead, FrostUi.Measure(fact.Lead, FrostUi.HudStrong).x);
        float factX = icon + 9f * s + (lead > 0f ? lead + 9f * s : 0f);
        float FactHeight(Fact fact) => Mathf.Max(icon, FrostUi.Height(fact.Text, guideBody, inner - factX)) + 5f * s;
        foreach (Fact fact in facts) factsH += FactHeight(fact);
        if (factsH > 0f) factsH += 5f * s;
        float core = small + titleH + titleGap + figureH + factsH + bodyH, around = pad + (hint ? hintH + 8f * s : 0f) + (row.Count > 0 ? 12f * s + line : 0f) + (links.Count > 0 ? 9f * s + link : 0f) + pad * .8f;
        // the example stands beside the words where there is room for both, else straight under them
        Vector2 grant = example ? GrantExampleSize(step.GrantRound, step.Grant) : default;
        float exampleH = example ? ExampleHeight(step, inner, grant.y) : 0f, exampleGap = 12f * s;
        bool beside = false;
        if (example && step.Sums == null && width + exampleGap + grant.x <= Screen.width * .5f)
        {
            int spot = guideSpot;
            Rect wide = PlaceGuideBox(width + exampleGap + grant.x, around + Mathf.Max(core, small + exampleH), step);
            beside = !guideCutouts.Exists(lit => Overlap(lit, wide) > 1f);
            if (beside) guideBox = wide;
            else guideSpot = spot;
        }
        if (!beside) guideBox = PlaceGuideBox(width, around + core + (example ? exampleGap + exampleH : 0f), step);

        Color surface = new Color32(20, 29, 36, 250);
        FrostUi.Fill(new Rect(guideBox.x + 3f * s, guideBox.y + 4f * s, guideBox.width, guideBox.height), new Color(0, 0, 0, .28f));
        FrostUi.Fill(guideBox, surface);
        FrostUi.Fill(new Rect(guideBox.x, guideBox.y, guideBox.width, Mathf.Max(3f, 3f * s)), FrostUi.Amber);
        float x = guideBox.x + pad, y = guideBox.y + pad;
        FrostUi.Text(new Rect(x, y, inner, small), count, guideSmall, FrostUi.Frost);
        y += small;
        if (mark > 0f) DrawFactSign(new Rect(x, y, mark, mark), step.Icon.Value);
        if (titleH > 0f) FrostUi.Text(new Rect(x + titleX, y, inner - titleX, titleH), title, guideTitle);
        y += titleH + titleGap;
        if (figure != null && !aside)
        {
            FrostUi.Text(new Rect(x, y, inner, figureH), figure, new GUIStyle(FrostUi.HudCount) { alignment = TextAnchor.MiddleLeft, wordWrap = false }, FrostUi.Amber);
            y += figureH;
        }
        foreach (Fact fact in facts)
        {
            DrawFactSign(new Rect(x, y, icon, icon), fact.Sign);
            if (fact.Lead.Length > 0) FrostUi.Text(new Rect(x + icon + 9f * s, y, lead + 4f, icon), fact.Lead, new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleRight, wordWrap = false });
            float row1 = FactHeight(fact);
            FrostUi.Text(new Rect(x + factX, y + (icon - guideBody.fontSize * 1.36f) * .5f, inner - factX + 2f, row1), fact.Text, guideBody);
            y += row1;
        }
        if (factsH > 0f) y += 5f * s;
        FrostUi.GuideText(new Rect(x, y, inner, bodyH + 2f), body, guideBody);
        y += bodyH;
        if (aside)
        {
            y += 8f * s;
            DrawFactSign(new Rect(x, y, icon, icon), step.FigureSign.Value);
            FrostUi.Text(new Rect(x + icon + 9f * s, y, inner - icon - 9f * s, icon), figure, new GUIStyle(guideBody) { alignment = TextAnchor.MiddleLeft, wordWrap = false });
            y += icon;
        }
        if (beside)
        {
            float top = guideBox.y + pad + small;
            DrawExample(step, new Rect(x + inner + exampleGap, top, grant.x, exampleH), grant);
            y = Mathf.Max(y, top + exampleH);
        }
        else if (example)
        {
            y += exampleGap;
            DrawExample(step, new Rect(x, y, inner, exampleH), grant);
            y += exampleH;
        }
        if (hint)
        {
            y += 8f * s;
            Rect note = new(x, y, inner, hintH);
            FrostUi.Fill(note, FrostUi.SurfaceSelected);
            FrostUi.GuideText(new Rect(x + 8f * s, y + 6f * s, inner - 10f * s, hintH), step.HintText, guideBody, FrostUi.Amber);
            y += hintH;
        }
        Vector2 pointer = frostPopupPointer ?? new Vector2(-1f, -1f);
        int focusBase = GuideKeyBase;
        void Draw(GuideButton button, bool filled)
        {
            guideButtons.Add(button);
            bool hover = button.Rect.Contains(pointer), focus = guideKeyVisible && GuideGuards && guideKey == focusBase + guideButtons.Count - 1;
            if (filled)
            {
                Color fill = button.Primary ? hover ? new Color32(246, 197, 128, 255) : (Color)FrostUi.Amber : hover ? FrostUi.SurfaceHover : FrostUi.SurfaceRaised;
                FrostUi.Fill(button.Rect, fill);
                FrostUi.Text(button.Rect, button.Label, new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false },
                    button.Primary ? (Color)FrostUiTheme.Coal : FrostUi.Enamel);
            }
            else
            {
                FrostUi.Text(button.Rect, button.Label, new GUIStyle(guideSmall) { alignment = TextAnchor.MiddleLeft }, hover ? FrostUi.Enamel : FrostUi.Frost);
                if (hover) FrostUi.Fill(new Rect(button.Rect.x, button.Rect.center.y + guideSmall.fontSize * .65f, FrostUi.Measure(button.Label, guideSmall).x, 1f), FrostUi.Enamel);
            }
            if (focus) FrostUi.FocusRing(button.Rect);
        }
        if (row.Count > 0)
        {
            y += 12f * s;
            float gap = 8f * s, each = row.Count == 1 ? Mathf.Min(inner, 118f * s) : (inner - gap) * .5f, bx = guideBox.xMax - pad - (each * row.Count + gap * (row.Count - 1));
            foreach (GuideButton button in row) { button.Rect = new Rect(bx, y, each, line); Draw(button, true); bx += each + gap; }
            y += line;
        }
        if (links.Count > 0)
        {
            y += 9f * s;
            float lx = x;
            foreach (GuideButton button in links)
            {
                float w = FrostUi.Measure(button.Label, guideSmall).x + 4f * s;
                button.Rect = new Rect(lx, y, w, link);
                Draw(button, false);
                lx += w + 14f * s;
            }
        }
    }

    private float ExampleHeight(GuideStep step, float width, float picture)
    {
        float s = FrostUi.S, sum = guideSmall.fontSize * 1.6f + picture;
        foreach (string line in step.Sums ?? Array.Empty<string>()) sum += FrostUi.GuideHeight(line, guideBody, width) + 7f * s;
        return sum;
    }

    /// <summary>The captioned picture of a later round's points, between the two lines of its worked example if it has them.</summary>
    private void DrawExample(GuideStep step, Rect area, Vector2 picture)
    {
        float s = FrostUi.S, y = area.y;
        FrostUi.Text(new Rect(area.x, y, area.width, guideSmall.fontSize * 1.6f), step.ExampleCaption, guideSmall, FrostUi.Frost);
        y += guideSmall.fontSize * 1.6f;
        void Line(int index, float before, float after)
        {
            if (step.Sums == null || index >= step.Sums.Length) return;
            float height = FrostUi.GuideHeight(step.Sums[index], guideBody, area.width);
            FrostUi.GuideText(new Rect(area.x, y + before, area.width, height), step.Sums[index], guideBody);
            y += before + height + after;
        }
        Line(0, 0f, 7f * s);
        DrawGrantExample(new Rect(area.x, y, picture.x, picture.y), step.GrantRound, step.Grant);
        y += picture.y;
        Line(1, 7f * s, 0f);
    }

    /// <summary>Beside the lit area, flipped and clamped at the edges, and never over something the step needs.</summary>
    private Rect PlaceGuideBox(float w, float h, GuideStep step)
    {
        float s = FrostUi.S, gap = 16f * s, m = 10f * s;
        if (step.Over != null && GuideAnchor(step.Over, out Rect under) && under.xMax > w)
            return new Rect(Mathf.Round(Mathf.Clamp(under.center.x - w * .5f, m, Screen.width - m - w)), Mathf.Round(Mathf.Clamp(under.center.y - h * .5f, m, Mathf.Max(m, Screen.height - m - h))), w, h);
        var avoid = new List<Rect>(guideCutouts);
        Rect near = default;
        IEnumerable<Rect> around = guideCutouts;
        if (step.Beside != null && !GuideReviewing)
        {
            around = step.Beside.Select(key => GuideAnchor(key, out Rect r) ? r : default).Where(r => r.width > 1f).ToList();
            avoid = around.ToList();
        }
        if (step.Free && UsesHud) // the map is in use: keep clear of its sites and labels too
            foreach (var anchor in hudAnchors)
                if (anchor.Key == "camp" || anchor.Key == "column" || anchor.Key == "notice" || anchor.Key.StartsWith("site:") || anchor.Key.StartsWith("branch:")) avoid.Add(anchor.Value);
        // "Practice · not scored" and the clock stay readable beside any card
        if (UsesHud) foreach (string key in new[] { "round", "timer" }) if (TryGetAnchor(key, out Rect head)) avoid.Add(head);
        if (UsesHud) avoid.Add(LanguagePicker.Rect);
        foreach (Rect r in around)
            near = near.width <= 0f ? r : Rect.MinMaxRect(Mathf.Min(near.x, r.x), Mathf.Min(near.y, r.y), Mathf.Max(near.xMax, r.xMax), Mathf.Max(near.yMax, r.yMax));
        if (near.width <= 0f) return new Rect((Screen.width - w) * .5f, (Screen.height - h) * .5f, w, h);
        // the prompt a step asks the player to answer: the card may never lie on it, also where it stood a moment ago
        Rect press = GuideAnchor("report", out Rect prompt) ? Grown(prompt, 6f * s) : default;
        var spots = new List<Vector2>
        {
            new(near.xMax + gap, near.center.y - h * .5f), new(near.x - gap - w, near.center.y - h * .5f),
            new(near.center.x - w * .5f, near.yMax + gap), new(near.center.x - w * .5f, near.y - gap - h),
            new(near.xMax + gap, near.y), new(near.x - gap - w, near.y), new(near.xMax - w, near.y - gap - h), new(near.x, near.yMax + gap),
            new(m, Screen.height - m - h), new(Screen.width - m - w, Screen.height - m - h), new(m, HudTop), new(Screen.width - m - w, HudTop),
            new(HudMapRect.x + m, HudActionRect.y - gap - h), new(HudMapRect.x + m, Screen.height - m - h), new(HudMapRect.x + m, HudTop + m), new(HudMapRect.center.x - w * .5f, HudMapRect.center.y - h * .5f),
            new((Screen.width - w) * .5f, Screen.height - m - h), new((Screen.width - w) * .5f, (Screen.height - h) * .5f),
        };
        Rect At(int i) => new(Mathf.Round(Mathf.Clamp(spots[i].x, m, Mathf.Max(m, Screen.width - m - w))), Mathf.Round(Mathf.Clamp(spots[i].y, m, Mathf.Max(m, Screen.height - m - h))), w, h);
        float Score(int i)
        {
            Rect r = At(i);
            float cover = 0f;
            foreach (Rect a in avoid) cover += Overlap(r, a);
            if (press.width > 0f && Overlap(r, press) > 0f) cover += 1e6f;
            return cover * 20f + Vector2.Distance(r.center, near.center) + i * 2f;
        }
        int best = 0;
        float bestScore = float.MaxValue;
        for (int i = 0; i < spots.Count; i++)
        {
            float score = Score(i);
            if (score < bestScore) { best = i; bestScore = score; }
        }
        if (guideSpot >= 0 && guideSpot < spots.Count && Score(guideSpot) < bestScore + 60f * s) best = guideSpot; // stay put while it still works
        guideSpot = best;
        return At(best);
    }

    // On free steps the interface keeps its own keyboard order; the box's buttons come after it.
    private void RegisterFreeGuideButtons()
    {
        foreach (GuideButton button in guideButtons)
            if (FrostUi.KeyTarget(button.Rect, true, out bool focused) | focused) FrostUi.FocusRing(button.Rect);
    }

    private void FreeGuideKeys()
    {
        foreach (GuideButton button in guideButtons)
            if (FrostUi.KeyTarget(button.Rect, true, out _)) QueueGuide(button.Act);
    }

    // ------------------------------------------------------------------ the scored game's tour
    private bool CanTour => !InPractice && UsesHud && (phase == Phase.Observe || phase == Phase.Discuss || phase == Phase.Intervention ||
        phase == Phase.Reconsider || phase == Phase.FinalPlan || phase == Phase.Result);

    /// <summary>Points at the public controls of the current screen. Read-only: no input reaches the game while it is open.</summary>
    private void OpenTour()
    {
        if (!CanTour) return;
        SetHelp(false, "button");
        tourSteps = BuildTour();
        tourIndex = 0;
        tourPhase = phase;
        guideKeyVisible = false;
        EnterGuideStep();
    }

    private List<GuideStep> BuildTour()
    {
        var steps = new List<GuideStep>();
        void Stop(string anchor, string title, string body) =>
            steps.Add(new GuideStep { Id = anchor, Phase = phase, Title = title, Body = body, Focus = () => new[] { anchor } });
        if (phase == Phase.Result) Stop("lp", Loc.T("guide.145", "LP this round"), Loc.T("guide.146", "These icons show how many **LP** you used this round and **how many you had left**."));
        else Stop("lp", Loc.T("practice.038", "LP"), Loc.T("guide.147", "Each icon represents **{0}**. The **amber icons** show how much your current plan would use.", Lp(1)));
        string root = scenario.CurrentScenario.branches.Select(b => b.rootNodeId).FirstOrDefault(id => hudAnchors.ContainsKey("branch:" + id));
        if (root != null && HudView.Get(root).BranchVerified) Stop("branch:" + root, Loc.T("guide.148", "Confirmed branch"), Loc.T("guide.149", "The sign shows the **original total** and how many people **remain**. Select it for details."));
        else if (root != null) Stop("branch:" + root, Loc.T("guide.150", "Branch progress"), Loc.T("guide.151", "The sign counts the **different sites** your team has observed. The number of people appears once your team has observed **more than half** the sites. Select the sign for details."));
        if (phase == Phase.Result) Stop("column", Loc.T("guide.152", "Result"), Loc.T("guide.153", "This panel shows **how many people** your team rescued this round."));
        else if (phase == Phase.Intervention) Stop("column", Loc.T("guide.154", "Message"), Loc.T("guide.155", "Your team can **still change the plan** after reviewing this message."));
        else if (WatchesTeamPlan) Stop("column", Loc.T("online.teamPlan", "Team plan"), OnlineRoleText);
        else if (IsHudPlanning) Stop("column", Loc.T("guide.156", "Draft"), Loc.T("guide.157", "Select a site to **add it to your plan or remove it**. You can change your plan until you select **Lock final plan**."));
        if (HasAdvisoryClock) Stop("timer", Loc.T("practice.081", "Time to discuss"), TimingText);
        if (WatchesTeamPlan) Stop("action", Loc.T("online.waitOwner", "Waiting for Player 1"), OnlineRoleText);
        else Stop("action", Loc.T("guide.158", "Main action"), Loc.T("guide.159", "Select **{0}** when you’re ready.", HudActionLabel));
        return steps;
    }

    private void CloseTour()
    {
        tourSteps = null;
        tourIndex = 0;
        guideBox = default;
        guideCutouts.Clear();
        guideLive.Clear();
        guideButtons.Clear();
        EnterGuideStep();
    }
}
