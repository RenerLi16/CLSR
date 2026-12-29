using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The map-first interface for shared-path rounds: the map is the planning surface. An unframed
// header holds the points, the round and the advisory clock; a content-sized column on the left holds
// only the current question, message or chosen destinations, and is gone when there are none; one directional button at the lower right
// performs the current step. Clicking a site toggles it in the draft. Every price comes from the
// committed PublicView, the rule the simulation charges with; nothing here changes the game.
public sealed partial class ReviewStudyFlow
{
    /// <summary>One name for the resource on every screen. Records and requests keep their own words.</summary>
    private const string LpUnit = " LP";
    private static string Lp(int points) => points + LpUnit;
    private static string Signed(int points) => (points > 0 ? "+" : points < 0 ? "−" : "") + Mathf.Abs(points) + LpUnit;

    /// <summary>Screens drawn as map + header + column (shared-path rules only).</summary>
    private bool UsesHud => session != null && SharedRounds && (phase == Phase.Observe || phase == Phase.TelescopeSelect || phase == Phase.TelescopeReport ||
        phase == Phase.Initial || phase == Phase.WaitForSupport || phase == Phase.Intervention || phase == Phase.Discuss ||
        phase == Phase.Reconsider || phase == Phase.FinalPlan || phase == Phase.Result || phase == Phase.PracticeResult || phase == Phase.Waiting);
    /// <summary>The draft can be edited on the map (private proposals and shared planning alike).</summary>
    private bool IsHudPlanning => SharedRounds && (phase == Phase.Initial || phase == Phase.Discuss ||
        phase == Phase.Reconsider || phase == Phase.FinalPlan);

    // ------------------------------------------------------------------ layout
    private static float HudPad => Mathf.Round(14f * FrostUi.S);
    private static float HudTop => Mathf.Round(82f * FrostUi.S);
    private static float HudColumnWidth => Mathf.Round(Mathf.Max(280f, 286f * FrostUi.S));
    /// <summary>Kept free at the right of the framed map. The branch posts in the frame already leave most of the room an outer price needs.</summary>
    private static float LabelGutter => Mathf.Round(12f * FrostUi.S);
    private static float HudIcon => Mathf.Max(34f, Mathf.Round(34f * FrostUi.S));
    private static float HudActionHeight => Mathf.Max(46f, Mathf.Round(50f * FrostUi.S));
    private static Rect HudMapRect => Rect.MinMaxRect(HudPad + HudColumnWidth + HudPad, HudTop,
        Screen.width - 2f * HudPad - HudIcon, Screen.height - HudPad - HudActionHeight * .55f);
    private static Rect HudZoomRect
    {
        get
        {
            float gap = Mathf.Round(8f * FrostUi.S), h = 3f * HudIcon + 2f * gap;
            return new Rect(Screen.width - HudPad - HudIcon, HudTop + (Screen.height - HudTop - HudActionHeight - h) * .42f, HudIcon, h);
        }
    }
    private static Rect HudHelpRect
    {
        get
        {
            Rect zoom = HudZoomRect;
            return new Rect(zoom.x, zoom.yMax + Mathf.Round(26f * FrostUi.S), HudIcon, HudIcon);
        }
    }
    private static Rect HudActionRect
    {
        get
        {
            float w = Mathf.Max(212f, Mathf.Round(222f * FrostUi.S)); // fits "Propose saving LP"
            return new Rect(Screen.width - HudPad - w, Screen.height - HudPad - HudActionHeight, w, HudActionHeight);
        }
    }

    private readonly Dictionary<Phase, float> columnHeights = new Dictionary<Phase, float>();
    private Rect hudColumn;
    private Vector2 columnScroll;

    // ------------------------------------------------------------------ live anchors
    private readonly Dictionary<string, Rect> hudAnchors = new Dictionary<string, Rect>();

    /// <summary>
    /// The visible rectangle (GUI pixels) of a live control or map element on this frame: lp, round,
    /// timer, column, plan, action, zoom, help, camp, branch:ROOT, site:ID, chip:ID.
    /// </summary>
    internal bool TryGetAnchor(string key, out Rect rect) => hudAnchors.TryGetValue(key, out rect);

    private void Anchor(string key, Rect rect)
    {
        if (Event.current.type == EventType.Repaint) hudAnchors[key] = rect;
    }

    private PublicView hudView;
    private int hudViewFrame = -1;
    private PublicView HudView
    {
        get
        {
            if (hudView != null && hudViewFrame == Time.frameCount) return hudView;
            hudViewFrame = Time.frameCount;
            return hudView = scenario.View();
        }
    }

    // ------------------------------------------------------------------ preview state (never the draft)
    private string previewSite, listHoverSite, focusedSite;
    /// <summary>The pointed or focused site on any map screen: only its released counts are spelled out.</summary>
    private string detailSite;
    private bool confirmEmptyPlan;
    private readonly List<string> draftUndo = new List<string>();

    private void ClearHudInteraction()
    {
        previewSite = listHoverSite = focusedSite = detailSite = null;
        confirmEmptyPlan = false;
        draftUndo.Clear();
        ExpandBranch(null, false);
        columnScroll = Vector2.zero;
    }

    private bool InDraft(string id) => draft.Any(leg => leg.targetNodeId == id);

    /// <summary>What toggling a site would do to the draft's price (negative: the saving).</summary>
    private int ToggleDelta(PublicView view, string id) =>
        InDraft(id) ? -RemovalSaving(view, id) : view.MarginalPrice(DraftTargets, id);

    /// <summary>The one draft interaction: a click, tap, key press or list row toggles a destination.</summary>
    private void ToggleOnMap(string id, string source)
    {
        if (!IsHudPlanning || id == null || !CanEditDraft || GuideRefuses(id)) return; // teammates may look at any price
        PublicNode node = scenario.View().Get(id);
        if (node == null) return;
        if (node.IsReached && !InDraft(id))
        {
            Tell(() => Loc.T("hud.176", "Your team has already reached {0}.", Shown(id)));
            RecordPlanRefused("add", "already_reached", source, id);
            return;
        }
        ChangeDraft(id, false, source);
        draftUndo.Add(id);
    }

    private void UndoToggle(string source)
    {
        if (draftUndo.Count == 0 || !CanEditDraft) return;
        string id = draftUndo[draftUndo.Count - 1];
        draftUndo.RemoveAt(draftUndo.Count - 1);
        ChangeDraft(id, true, source);
    }

    /// <summary>Every real change to a draft goes through here once, however it was made.</summary>
    private void ChangeDraft(string id, bool undo, string source)
    {
        List<string> before = DraftTargets.ToList();
        ToggleDestination(id);
        if (OnlineScored && TeamPlanStep) Room.SetDraft(DraftTargets.ToArray());
        RecordPlanEdit((undo ? "undo_" : "") + (InDraft(id) ? "add" : "remove"), id, before, source);
        if (!confirmEmptyPlan) return;
        confirmEmptyPlan = false;
        RecordEmptyPrompt("withdrawn", source);
    }

    // ------------------------------------------------------------------ screen
    private void DrawMapHud()
    {
        FrostUi.EnsureHud();
        EnsureLiteStyles();
        Event input = Event.current;
        if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape && !helpOpen && expandedBranch != null)
        {
            CloseBranch("keyboard");
            input.Use();
        }
        if (input.type == EventType.Repaint)
        {
            hudAnchors.Clear();
            UpdatePreview();
            TrackZoom();
        }
        DrawBranchGroup();
        DrawHudRoutes();
        DrawLessonPaths();
        DrawMapLabels(HudMapRect, true);
        DrawLessonMarks();
        FrostUi.TopScrim(HudTop * 1.25f);
        DrawHudHeader();
        DrawHudColumn();
        if (pointsDetail != null && Event.current.type == EventType.Repaint) Anchor("lp:detail", DrawTag(pointsDetailAt, pointsDetail, null)); // above the column
        DrawHudNavigation();
        DrawHudAction();
        DrawExpandedBranch(HudMapRect);
        DrawReportPicker();
        DrawHelp();
        ApplyPendingBoardAction();
    }

    private void UpdatePreview()
    {
        string id = null, source = "map";
        detailSite = null;
        if (!helpOpen && !mapDragging)
        {
            if (listHoverSite != null) { id = listHoverSite; source = "list"; }
            else if (frostPopupPointer is Vector2 pointer && IsPointerOverMap(pointer)) id = SiteAt(pointer);
            if (id == null && focusedSite != null) { id = focusedSite; source = "keyboard"; }
        }
        // the practice sum explains the draft as it is: a pointer still resting on the last site must not preview the next change
        if (ShownLesson == Lesson.Plan) id = null;
        detailSite = id;
        previewSite = IsHudPlanning ? id : null;
        NotePreview(previewSite, source);
        listHoverSite = null;
    }

    /// <summary>The site under a pointer: its marker, or the badge that names it.</summary>
    private string SiteAt(Vector2 pointer)
    {
        // in a guided step the whole lit area stands for its site, a comfortable target for touch
        if (GuideLive && !string.IsNullOrEmpty(CurrentGuide.Site) && GuideLit(pointer) && hudAnchors.TryGetValue("site:" + CurrentGuide.Site, out Rect lit) &&
            Rect.MinMaxRect(lit.x - 12f, lit.y - 12f, lit.xMax + 12f, lit.yMax + 12f).Contains(pointer)) return CurrentGuide.Site;
        if (BadgeAt(pointer) is string label) return label; // a label always means its own site
        RescueNode node = GetNodeAt(pointer);
        return node != null && node.nodeId != ScenarioSpec_CampId ? node.nodeId : null;
    }

    // ------------------------------------------------------------------ header
    private string RoundHeading => InPractice ? Loc.T("hud.177", "Tutorial Round") : Loc.T("hud.178", "Round {0} / {1}", Mathf.Min(DisplayRound, game.TotalDays), game.TotalDays);

    private void DrawHudHeader()
    {
        PublicView view = HudView;
        float s = FrostUi.S, p = HudPad, y = Mathf.Round(8f * s);

        // round, centre
        string heading = RoundHeading;
        float headingWidth = FrostUi.Measure(heading, FrostUi.HudNumber).x;
        Rect roundRect = new((Screen.width - headingWidth) * .5f, y, headingWidth + 4f, FrostUi.HudNumber.fontSize * 1.25f);
        FrostUi.Shadowed(roundRect, heading, FrostUi.HudNumber);
        string rescued = InPractice ? Loc.T("hud.179", "{0} rescued · not scored", game.TotalRescued) : Loc.T("hud.180", "{0} / {1} rescued", game.TotalRescued, ScoreOutOf);
        Vector2 rescuedSize = FrostUi.Measure(rescued, FrostUi.HudText);
        FrostUi.Shadowed(new Rect((Screen.width - rescuedSize.x) * .5f, roundRect.yMax - 1f * s, rescuedSize.x + 4f, rescuedSize.y), rescued, FrostUi.HudText);
        float headingGroup = Mathf.Max(roundRect.width, rescuedSize.x);
        Anchor("round", new Rect((Screen.width - headingGroup) * .5f, roundRect.y, headingGroup, roundRect.height + rescuedSize.y));

        if (!HidesPoints) DrawHudPoints(view, new Rect(p, y, (Screen.width - Mathf.Max(headingWidth, rescuedSize.x)) * .5f - p - 18f * s, HudTop - y));
        DrawHudClock(y);
    }

    private bool ShowsRoundResult => (phase == Phase.Result || phase == Phase.PracticeResult) && game.LastOutcome != null;

    /// <summary>
    /// The points of the round on screen, by state. A result shows the finished round's own figures: the
    /// simulation has already credited the next grant by then, and that belongs to the next round's screen.
    /// </summary>
    private (int left, int draft, int missing, int spent, int expired) RoundPoints(PublicView view)
    {
        if (ShowsRoundResult)
        {
            DayOutcome done = game.LastOutcome;
            return (done.GameOver ? done.UnusedAtEnd : done.BalanceAfterDispatch - done.PointsExpired, 0, 0, done.PointsSpent, done.PointsExpired);
        }
        int balance = game.LogisticsRemaining;
        var targets = IsHudPlanning ? DraftTargets.ToList() : new List<string>();
        if (previewSite != null && !targets.Remove(previewSite)) targets.Add(previewSite);
        int cost = view.Quote(targets).Total, reserved = Mathf.Min(cost, balance);
        return (balance - reserved, reserved, cost - reserved, 0, 0);
    }

    /// <summary>A number of points and its label, as the header sets them. Returns where the row of icons starts.</summary>
    private static Vector2 DrawPointsNumber(Vector2 at, string number, string label)
    {
        float s = FrostUi.S, width = FrostUi.Measure(number, FrostUi.HudNumber).x, x = at.x + width + 12f * s;
        FrostUi.Shadowed(new Rect(at.x, at.y, width + 4f, FrostUi.HudNumber.fontSize * 1.25f), number, FrostUi.HudNumber);
        FrostUi.Shadowed(new Rect(x, at.y + 1f * s, 260f * s, 24f * s), label, FrostUi.HudText);
        return new Vector2(x, at.y + 1f * s + FrostUi.HudText.fontSize * 1.45f);
    }

    /// <summary>One icon per point. Returns where the next one would stand.</summary>
    private static float DrawPointIcons(float x, float y, int count, float step, float size, FrostUi.Lp state)
    {
        for (int i = 0; i < count; i++, x += step) FrostUi.LpIcon(new Rect(x, y, size, size), state);
        return x;
    }

    private static float PointStep => 21f * FrostUi.S;
    private static float PointSize => 18.5f * FrostUi.S;
    private static float GrantPad => Mathf.Round(10f * FrostUi.S);

    private static Vector2 GrantExampleSize(int round, int gain)
    {
        float s = FrostUi.S;
        float points = FrostUi.Measure("+" + gain, FrostUi.HudNumber).x + 12f * s + Mathf.Max(FrostUi.Measure("LP", FrostUi.HudText).x, gain * PointStep);
        float height = FrostUi.HudStrong.fontSize * 1.5f + Mathf.Max(FrostUi.HudNumber.fontSize * 1.25f, 1f * s + FrostUi.HudText.fontSize * 1.45f + PointSize);
        return new Vector2(Mathf.Ceil(Mathf.Max(points, FrostUi.Measure(Loc.T("hud.182", "Round {0}", round), FrostUi.HudStrong).x) + 2f * GrantPad), Mathf.Ceil(height + 2f * GrantPad));
    }

    /// <summary>
    /// A picture for the tutorial: the points a later round adds, drawn by the header's own routines. The header
    /// itself shows a balance only, so the signed gain appears here and never counts towards anything.
    /// </summary>
    private static void DrawGrantExample(Rect box, int round, int gain)
    {
        float pad = GrantPad, line = FrostUi.HudStrong.fontSize * 1.5f;
        FrostUi.Fill(box, new Color(.055f, .08f, .10f, 1f)); // the dark of the header's own backdrop
        FrostUi.Border(box, FrostUi.Line);
        FrostUi.Shadowed(new Rect(box.x + pad, box.y + pad, box.width - pad, line), Loc.T("hud.182", "Round {0}", round), FrostUi.HudStrong);
        Vector2 icons = DrawPointsNumber(new Vector2(box.x + pad, box.y + pad + line), "+" + gain, "LP");
        DrawPointIcons(icons.x, icons.y, gain, PointStep, PointSize, FrostUi.Lp.Left);
    }

    private void DrawHudPoints(PublicView view, Rect area)
    {
        float s = FrostUi.S;
        var (left, reserved, missing, spent, expired) = RoundPoints(view);
        int lead = left + reserved; // a draft reserves points, it does not take them yet
        string label = ShowsRoundResult ? Loc.T("hud.left", "LP left") : Loc.T("hud.available", "LP available");
        Vector2 icons = DrawPointsNumber(area.position, lead.ToString(), label);
        float x = icons.x, rowY = icons.y;

        // one icon per point of this round
        int shownMissing = Mathf.Min(missing, 8), count = lead + shownMissing + spent + expired;
        float step = Mathf.Min(PointStep, (area.xMax - x) / Mathf.Max(1, count)), size = Mathf.Min(PointSize, step * .92f);
        float ix = x;
        void Icons(int n, FrostUi.Lp state) => ix = DrawPointIcons(ix, rowY, n, step, size, state);
        Icons(left, FrostUi.Lp.Left);
        Icons(reserved, FrostUi.Lp.Draft);
        Icons(shownMissing, FrostUi.Lp.Short);
        Icons(spent, FrostUi.Lp.Spent);
        Icons(expired, FrostUi.Lp.Expired);

        // key: only when there is more than one state to tell apart
        float lx = x, ly = rowY + Mathf.Max(size, 14f) + 3f * s;
        int states = (left > 0 ? 1 : 0) + (reserved > 0 ? 1 : 0) + (missing > 0 ? 1 : 0) + (spent > 0 ? 1 : 0) + (expired > 0 ? 1 : 0);
        void Key(int n, FrostUi.Lp state, string text)
        {
            if (n == 0 || states < 2) return;
            float icon = Mathf.Round(FrostUi.HudSmall.fontSize * .95f), w = FrostUi.Measure(text, FrostUi.HudSmall).x;
            FrostUi.LpIcon(new Rect(lx, ly + 2f, icon, icon), state);
            FrostUi.Shadowed(new Rect(lx + icon + 4f * s, ly, w + 4f, 20f * s), text, FrostUi.HudSmall);
            lx += icon + w + 14f * s;
        }
        Key(left, FrostUi.Lp.Left, Loc.T("hud.key.left", "left"));
        Key(reserved, FrostUi.Lp.Draft, Loc.T("hud.key.draft", "in draft"));
        Key(missing, FrostUi.Lp.Short, Loc.T("hud.key.short", "short"));
        Key(spent, FrostUi.Lp.Spent, Loc.T("hud.key.spent", "spent"));
        Key(expired, FrostUi.Lp.Expired, Loc.T("hud.key.expired", "expired"));

        float bottom = states < 2 ? rowY + size + 3f * s : ly + FrostUi.HudSmall.fontSize * 1.5f;
        Rect group = Rect.MinMaxRect(area.x - 4f * s, area.y - 2f * s, Mathf.Max(x + FrostUi.Measure(label, FrostUi.HudText).x, Mathf.Max(ix, lx)) + 2f * s, bottom);
        Anchor("lp", group);
        Anchor("lp:draft", new Rect(x - 4f * s, rowY - 4f * s, Mathf.Max(step, ix - x) + 6f * s, size + 8f * s));
        FrostUi.KeyTarget(group, true, out bool focused);
        if (Event.current.type != EventType.Repaint) return;
        pointsDetail = null;
        if (focused) FrostUi.FocusRing(group);
        if (!focused && !(frostPopupPointer is Vector2 at && group.Contains(at)) || helpOpen) return;
        // exact numbers of this round on demand
        string detail;
        if (ShowsRoundResult) detail = Loc.T("hud.185", "{0} at the start · {1} spent", game.LastOutcome.OpeningBalance, spent) + (expired > 0 ? Loc.T("hud.186", " · {0} expired", expired) : "") + Loc.T("hud.187", " · {0} left", left);
        else
        {
            detail = Loc.T("hud.188", "{0} available", lead);
            if (IsHudPlanning)
            {
                int cost = reserved + missing, expires = view.ExpiringAfter(cost);
                detail += Loc.T("hud.189", " · {0} in draft · ", cost) + (missing > 0 ? Loc.T("hud.190", "{0} short", missing) : Loc.T("hud.191", "{0} left", left)) +
                    (expires > 0 ? Loc.T("hud.192", " · {0} would expire", expires) : "");
            }
        }
        pointsDetail = detail;
        // beside the points where there is room before the round, else just below them
        float wide = FrostUi.Measure(detail, FrostUi.HudText).x + 18f * s;
        pointsDetailAt = group.xMax + 8f * s + wide < area.xMax ? new Vector2(group.xMax + 8f * s, group.y + 2f * s) : new Vector2(group.x + 4f * s, group.yMax + 4f * s);
    }

    private string pointsDetail;
    private Vector2 pointsDetailAt;

    /// <summary>A small flat note over the map (exact values, previews).</summary>
    private static Rect DrawTag(Vector2 at, string text, Color? accent)
    {
        float s = FrostUi.S, pad = 9f * s;
        Vector2 size = FrostUi.Measure(text, FrostUi.HudText);
        Rect box = new(at.x, at.y, size.x + 2f * pad, size.y + 1.2f * pad);
        FrostUi.Fill(box, FrostUi.SurfaceHover);
        if (accent.HasValue) FrostUi.Fill(new Rect(box.x, box.y, Mathf.Max(3f, 3f * s), box.height), accent.Value);
        FrostUi.Text(new Rect(box.x + pad, box.y + .6f * pad, size.x + 4f, size.y), text, FrostUi.HudText);
        return box;
    }

    private bool HasAdvisoryClock => phase == Phase.Discuss || phase == Phase.Intervention || phase == Phase.Reconsider;

    /// <summary>Upper right: the clock of a shared step, or whose private turn it is. The action names the step.</summary>
    private void DrawHudClock(float y)
    {
        float s = FrostUi.S, right = LanguagePicker.Rect.x - Mathf.Round(14f * s); // beside the picker, which keeps its corner on every screen
        if (!InPractice && (phase == Phase.TelescopeSelect || phase == Phase.TelescopeReport || phase == Phase.Initial))
        {
            string name = FrostUi.PlayerName(player + 1);
            Vector2 size = FrostUi.Measure(name, FrostUi.HudCount);
            FrostUi.Shadowed(new Rect(right - size.x, y, size.x + 4f, size.y), name, FrostUi.HudCount);
        }
        if (!HasAdvisoryClock) return;
        // fixed cells, so the digits never shift as they count down
        int seconds = LiteSecondsRemaining;
        string clock = $"{seconds / 60:00}:{seconds % 60:00}";
        float cell = Mathf.Ceil(FrostUi.Measure("0", FrostUi.HudTimer).x + 1f * s), colon = Mathf.Ceil(cell * 1.1f);
        float x = right - 4f * cell - colon, h = FrostUi.HudTimer.fontSize * 1.25f;
        Anchor("timer", new Rect(x, y, right - x, h));
        foreach (char c in clock)
        {
            float w = c == ':' ? colon : cell;
            FrostUi.Shadowed(new Rect(x, y, w, h), c.ToString(), FrostUi.HudTimer);
            x += w;
        }
    }

    // ------------------------------------------------------------------ left column
    private void DrawHudColumn()
    {
        if (phase == Phase.Observe && !OnlineScored || phase == Phase.PracticeResult || phase == Phase.TelescopeReport)
        {
            // nothing to say beside the map: no surface, no anchor and no hit area
            hudColumn = default;
            columnScroll = Vector2.zero;
            return;
        }
        float s = FrostUi.S, pad = Mathf.Round(12f * s), width = HudColumnWidth;
        columnHeights.TryGetValue(phase, out float content);
        float most = Screen.height - HudTop - HudPad;
        float height = Mathf.Min(most, content + 2f * pad);
        hudColumn = content < 2f ? new Rect(HudPad, HudTop, width, 0f) : new Rect(HudPad, HudTop, width, height);
        bool scrolls = content + 2f * pad > most + 1f;
        if (hudColumn.height > 0f) FrostUi.Fill(hudColumn, FrostUi.QuietSurface);
        Anchor("column", hudColumn);

        float inner = width - 2f * pad - (scrolls ? 12f : 0f);
        FrostUi.Column(inner);
        GUILayout.BeginArea(new Rect(HudPad + pad, HudTop + pad, width - 2f * pad + (scrolls ? 6f : 0f), most - 2f * pad));
#if UNITY_EDITOR
        GameViewInput.ClippedWheel(hudColumn, ref columnScroll);
#endif
        columnScroll = GUILayout.BeginScrollView(columnScroll, false, false, GUIStyle.none, scrolls ? GUI.skin.verticalScrollbar : GUIStyle.none, GUIStyle.none);
        columnOrigin = new Vector2(HudPad + pad, HudTop + pad) - columnScroll;
        GUILayout.BeginVertical(GUILayout.Width(inner));
        int first = FrostUi.ControlCount;
        leadsGroup = false;
        DrawHudColumnContent();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint)
        {
            float measured = GUILayoutUtility.GetLastRect().height;
            columnHeights[phase] = measured;
        }
        GUILayout.EndScrollView();
        GUILayout.EndArea();
        if (ShowsSurveyPreview) DrawSurveyNote();
        RevealMissing(hudColumn, ref columnScroll);
        if (!scrolls) return;
        RevealFocus(first, hudColumn, ref columnScroll);
        MoreBelow(hudColumn, content - columnScroll.y - (most - 2f * pad));
    }

    private static Texture2D moreShade;
    private static int moreCueFrame = -1;

    /// <summary>The foot of a scrolling form fades out under a small arrow while there is more to read or answer.</summary>
    private static void MoreBelow(Rect panel, float hidden)
    {
        if (hidden < 6f * FrostUi.S || Event.current.type != EventType.Repaint) return;
        moreCueFrame = Time.frameCount;
        if (moreShade == null) moreShade = LiteMask(1, 32, (x, y) => (byte)Mathf.RoundToInt(255f * Mathf.SmoothStep(1f, 0f, y / 31f)));
        float s = FrostUi.S, h = Mathf.Round(34f * s), arm = 6f * s;
        TintLiteTexture(new Rect(panel.x, panel.yMax - h, panel.width, h), moreShade, new Color32(17, 24, 30, 250));
        var tip = new Vector2(panel.center.x, panel.yMax - 5f * s);
        FrostUi.LineSegment(tip + new Vector2(-arm, -arm * .7f), tip, FrostUi.Amber, Mathf.Max(2f, 2f * s));
        FrostUi.LineSegment(tip, tip + new Vector2(arm, -arm * .7f), FrostUi.Amber, Mathf.Max(2f, 2f * s));
    }

    private Vector2 columnOrigin;
    private Rect FromColumn(Rect local) => new(local.position + columnOrigin, local.size);

    private static void HudCaption(string text) => FrostUi.Label(text, FrostUi.HudText);
    private static void HudHeading(string text)
    {
        FrostUi.Label(text, FrostUi.HudStrong);
        GUILayout.Space(FrostUi.Gap * .5f);
    }
    private static void HudFact(string text, Color? color = null)
    {
        Rect rect = GUILayoutUtility.GetRect(1f, FrostUi.Height(text, FrostUi.HudText, FrostUi.ContentWidth), GUILayout.ExpandWidth(true));
        FrostUi.Text(rect, text, FrostUi.HudText, color ?? FrostUi.Frost);
        GUILayout.Space(FrostUi.Gap * .5f);
    }

    private void DrawHudColumnContent()
    {
        PublicView view = HudView;
        switch (phase)
        {
            case Phase.Observe: // online only: nobody hands a device on
                HudRich(Loc.T("online.individual", "All three players observe and propose plans **at the same time** on their own screens."));
                break;
            case Phase.Waiting:
                DrawWaiting();
                break;
            case Phase.TelescopeSelect:
                DrawHudTelescopeSelect();
                break;
            case Phase.Initial:
                DrawDraftEditor(view);
                if (!InPractice) DrawSurvey(true);
                else if (ShowsSurveyPreview) DrawSurveyPreview(SurveyForm.Proposal, true);
                break;
            case Phase.WaitForSupport:
                HudHeading(Loc.T("round.195", "Preparing the message…"));
                break;
            case Phase.Intervention:
                HudCaption(interventionLabel);
                GUILayout.Space(FrostUi.Gap * .5f);
                SupportMessage(message);
                if (OnlineScored && !helpOpen && Event.current.type == EventType.Repaint && Time.unscaledTime - phaseEnteredAt > .2f && seenMessage != RoomView.message.id) // really on this screen
                {
                    seenMessage = RoomView.message.id;
                    seenLocale = Loc.Code;
                }
                break;
            case Phase.Discuss:
            case Phase.Reconsider:
            case Phase.FinalPlan:
                DrawTeamPlanRole();
                if (phase == Phase.Reconsider && !string.IsNullOrEmpty(message)) SupportMessage(message);
                DrawDraftEditor(view);
                if (phase == Phase.FinalPlan && provisional != null && !SameTargets(provisional, draft))
                    HudFact(provisional.Count == 0 ? Loc.T("hud.earlierPlan", "Earlier plan: no one sent") :
                        Loc.T("hud.early", "Earlier plan: {plan}", Loc.Joined(Targets(provisional).Select(Shown))));
                break;
            case Phase.Result:
                DrawHudResult();
                break;
        }
    }

    private static bool SameTargets(List<ExpeditionAssignment> a, List<ExpeditionAssignment> b) =>
        a.Count == b.Count && a.All(leg => b.Any(other => other.targetNodeId == leg.targetNodeId));

    /// <summary>Route chips with remove, undo, and the full destination list (keyboard and small targets).</summary>
    private void DrawDraftEditor(PublicView view)
    {
        float s = FrostUi.S, rowHeight = Mathf.Max(32f, Mathf.Round(32f * s)), gap = Mathf.Round(4f * s);
        Rect plan = default;
        foreach (var leg in draft.OrderBy(l => LiteSlot(l.targetNodeId)).ToList())
        {
            string id = leg.targetNodeId;
            Rect row = GUILayoutUtility.GetRect(1f, rowHeight, GUILayout.ExpandWidth(true));
            Rect remove = new(row.xMax - rowHeight, row.y, rowHeight, rowHeight), body = new(row.x, row.y, CanEditDraft ? row.width - rowHeight - gap : row.width, rowHeight);
            FrostUi.Fill(body, FrostUi.SurfaceRaised);
            FrostUi.Fill(new Rect(body.x, body.y, Mathf.Max(4f, 4f * s), body.height), LiteRouteColor(LiteSlot(id)));
            FrostUi.Text(new Rect(body.x + 14f * s, body.y, body.width - 18f * s, body.height), Shown(id),
                new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleLeft, wordWrap = false });
            string branch = BranchNameOf(id);
            if (branch != null)
                FrostUi.Text(new Rect(body.x + 46f * s, body.y, body.width - 52f * s, body.height), branch,
                    new GUIStyle(FrostUi.HudText) { alignment = TextAnchor.MiddleLeft, wordWrap = false }, FrostUi.Frost);
            if (CanEditDraft && FrostUi.IconButton(remove, FrostUi.Glyph.Close, true)) { string by = FrostUi.ByKeyboard ? "keyboard" : "chip"; pendingBoardAction = () => ToggleOnMap(id, by); }
            if (Event.current.type == EventType.Repaint && row.Contains(Event.current.mousePosition)) listHoverSite = id;
            if (Event.current.type == EventType.Repaint)
            {
                Rect shown = FromColumn(row);
                hudAnchors["chip:" + id] = shown;
                plan = plan.width <= 0f ? shown : Rect.MinMaxRect(plan.x, plan.y, plan.xMax, shown.yMax);
            }
            GUILayout.Space(gap);
        }
        if (plan.width > 0f) hudAnchors["plan"] = plan;

        Rect tools = GUILayoutUtility.GetRect(1f, rowHeight, GUILayout.ExpandWidth(true));
        float half = (tools.width - gap) * .5f;
        if (FrostUi.FlatButton(new Rect(tools.x, tools.y, half, rowHeight), showDestinations ? Loc.T("round.198", "Hide list") : Loc.T("round.199", "Site list"), true, out _))
            ToggleSiteList();
        if (FrostUi.FlatButton(new Rect(tools.x + half + gap, tools.y, half, rowHeight), Loc.T("round.200", "Undo"), draftUndo.Count > 0 && CanEditDraft, out _))
        {
            string by = Pressed;
            pendingBoardAction = () => UndoToggle(by);
        }
        GUILayout.Space(gap);
        if (!showDestinations) return;
        DrawSiteList(rowHeight, gap, node => !node.IsReached && CanEditDraft, node => Signed(ToggleDelta(view, node.Id)), InDraft, ToggleOnMap);
    }

    /// <summary>Two-column list of sites; hovering or focusing a row previews it on the map.</summary>
    private void DrawSiteList(float rowHeight, float gap, Func<PublicNode, bool> enabled, Func<PublicNode, string> detail,
        Func<string, bool> selected, Action<string, string> choose)
    {
        List<PublicNode> nodes = HudView.Nodes;
        for (int i = 0; i < nodes.Count; i += 2)
        {
            Rect row = GUILayoutUtility.GetRect(1f, rowHeight, GUILayout.ExpandWidth(true));
            float half = (row.width - gap) * .5f;
            for (int k = 0; k < 2 && i + k < nodes.Count; k++)
            {
                PublicNode node = nodes[i + k];
                bool usable = enabled(node);
                if (FrostUi.FlatButton(new Rect(row.x + k * (half + gap), row.y, half, rowHeight), Shown(node.Id), usable, out bool hot,
                        null, selected(node.Id), TextAnchor.MiddleLeft, node.IsReached ? Loc.T("hud.reached", "reached") : detail(node)))
                {
                    string id = node.Id, by = FrostUi.ByKeyboard ? "keyboard" : "list";
                    pendingBoardAction = () => choose(id, by);
                }
                if (hot && Event.current.type == EventType.Repaint) listHoverSite = node.Id;
            }
            GUILayout.Space(gap);
        }
    }

    private string BranchNameOf(string id)
    {
        string root = scenario.Spec.BranchRootOf(id);
        return root == null ? null : Loc.Branch(scenario.CurrentScenario.branches.Find(b => b.rootNodeId == root)?.branchName);
    }

    private void DrawHudTelescopeSelect()
    {
        float s = FrostUi.S, rowHeight = Mathf.Max(32f, Mathf.Round(32f * s)), gap = Mathf.Round(4f * s);
        string id = SelectedSite, blocked = id != null ? TelescopeBlockReason(id) : null;
        Rect tools = GUILayoutUtility.GetRect(1f, rowHeight, GUILayout.ExpandWidth(true));
        if (FrostUi.FlatButton(tools, showDestinations ? Loc.T("round.198", "Hide list") : Loc.T("round.199", "Site list"), true, out _))
            ToggleSiteList();
        GUILayout.Space(gap);
        // only a problem gets a line: the rings mark what is in range, and the map and the button name the site
        string problem = !HasLegalTelescopeTarget ? Loc.T("round.202", "No site in range") : blocked;
        if (problem != null) HudFact(problem, WarningInk);
        if (showDestinations)
            DrawSiteList(rowHeight, gap, node => TelescopeBlockReason(node.Id) == null, node => TelescopeBlockReason(node.Id) == null ? Loc.T("round.203", "in range") : Loc.T("round.far", "far"),
                site => site == id, ChooseTelescopeSite);
    }

    private static string SelectedSite
    {
        get
        {
            RescueNode node = NodeSelectionManager.Instance != null ? NodeSelectionManager.Instance.SelectedNode : null;
            return node != null && node.nodeId != ScenarioSpec_CampId ? node.nodeId : null;
        }
    }

    private void ToggleSiteList()
    {
        string by = Pressed;
        pendingBoardAction = () => { showDestinations = !showDestinations; RecordToggle("site_list", showDestinations, by); };
    }

    private void ChooseTelescopeSite(string id, string source)
    {
        if (phase != Phase.TelescopeSelect || GuideRefuses(id) || id == SelectedSite || !scenario.TryGetSceneNode(id, out RescueNode node)) return;
        RecordLookSelect(id, source, SelectedSite != null);
        NodeSelectionManager.Instance?.SelectNode(node);
    }

    private void DrawHudResult()
    {
        DayOutcome outcome = game.LastOutcome;
        if (outcome == null) { HudHeading(Loc.T("round.204", "Results")); return; }
        float s = FrostUi.S;
        HudHeading(outcome.Expeditions.Count == 0 ? Loc.T("round.205", "No one was sent") : outcome.Rescued == 1 ? Loc.T("round.206", "1 person rescued") : Loc.T("round.207", "{0} people rescued", outcome.Rescued));
        for (int i = 0; i < outcome.Expeditions.Count; i++)
        {
            ExpeditionOutcome e = outcome.Expeditions[i];
            Rect row = GUILayoutUtility.GetRect(1f, Mathf.Max(28f, 28f * s), GUILayout.ExpandWidth(true));
            FrostUi.Fill(row, FrostUi.SurfaceRaised);
            FrostUi.Fill(new Rect(row.x, row.y, Mathf.Max(4f, 4f * s), row.height), LiteRouteColor(i));
            var left = new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleLeft, wordWrap = false };
            FrostUi.Text(new Rect(row.x + 14f * s, row.y, row.width * .4f, row.height), Shown(e.Target), left);
            // one destination: the heading has already said how many
            string found = e.Revisit ? Loc.T("round.208", "already reached") : outcome.Expeditions.Count > 1 ? Loc.T("round.209", "{0} rescued", e.Rescued) : null;
            if (found != null) FrostUi.Text(new Rect(row.x, row.y, row.width - 10f * s, row.height), found,
                new GUIStyle(FrostUi.HudText) { alignment = TextAnchor.MiddleRight, wordWrap = false }, e.Rescued > 0 ? FrostUi.Rescued : FrostUi.Frost);
            if (i < outcome.Expeditions.Count - 1) GUILayout.Space(4f * s);
        }
    }

    // ------------------------------------------------------------------ zoom, help
    private void DrawHudNavigation()
    {
        Rect zoom = HudZoomRect, help = HudHelpRect;
        float step = HudIcon + Mathf.Round(8f * FrostUi.S);
        GraphCameraFraming framing = GetMapCamera();
        if (framing != null)
        {
            if (FrostUi.IconButton(new Rect(zoom.x, zoom.y, HudIcon, HudIcon), FrostUi.Glyph.Plus, framing.CanZoomIn, Loc.T("round.210", "Zoom in"))) { zoomSource = Pressed; framing.ZoomIn(); }
            if (FrostUi.IconButton(new Rect(zoom.x, zoom.y + step, HudIcon, HudIcon), FrostUi.Glyph.Fit, !framing.IsDefaultView, Loc.T("round.211", "Whole map"))) { zoomSource = Pressed; framing.ResetView(); }
            if (FrostUi.IconButton(new Rect(zoom.x, zoom.y + 2f * step, HudIcon, HudIcon), FrostUi.Glyph.Minus, framing.CanZoomOut, Loc.T("round.212", "Zoom out"))) { zoomSource = Pressed; framing.ZoomOut(); }
        }
        Anchor("zoom", zoom);
        if (FrostUi.IconButton(help, FrostUi.Glyph.Help, true, helpOpen ? null : Loc.T("help.127", "Help"))) pendingBoardAction = ToggleHelp;
        Anchor("help", help);
    }

    // ------------------------------------------------------------------ the step's action
    /// <summary>Seconds a new step ignores its action, so a burst of clicks finishes one step only.</summary>
    private const float StepSettle = .6f;

    private string HudActionLabel => phase switch
    {
        Phase.Observe => InPractice || OnlinePlay ? Loc.T("round.213", "Begin") : Loc.T("help.110", "Private turns"),
        Phase.TelescopeSelect => HasLegalTelescopeTarget ? SelectedSite is string id ? Loc.T("round.214", "Observe {0}", Shown(id)) : Loc.T("round.215", "Observe") : Loc.T("round.216", "Continue"),
        Phase.Initial => PrivateActionLabel,
        Phase.Discuss => confirmEmptyPlan ? Loc.T("round.217", "Send no one") : Loc.T("round.218", "Lock plan"),
        Phase.FinalPlan => confirmEmptyPlan ? Loc.T("round.217", "Send no one") : Loc.T("round.219", "Lock final plan"),
        Phase.PracticeResult => OnlinePlay ? Loc.T("online.practiceFinish", "Finish tutorial") : Loc.T("round.220", "Start game"),
        _ => Loc.T("round.216", "Continue")
    };

    /// <summary>
    /// The private turn's one action names what it proposes. Points can be saved only while a round is still
    /// to come. It ends this player's turn; nothing is spent or carried until the team's final lock.
    /// </summary>
    private string PrivateActionLabel => draft.Count > 0 ? Loc.T("round.221", "Submit proposal") : InPractice || IsLastRound ? Loc.T("round.222", "Propose no dispatch") : Loc.T("round.223", "Propose saving LP");

    /// <summary>Why the step cannot continue yet (validation only; the clock never blocks), or null.</summary>
    private string HudActionBlock => OnlineBlock ?? StepBlock ?? (InPractice ? PracticeBlock : null);

    private string StepBlock => phase switch
    {
        Phase.TelescopeSelect when HasLegalTelescopeTarget => SelectedSite is string id ? TelescopeBlockReason(id) : Loc.T("round.224", "Choose a site first."),
        Phase.WaitForSupport => Loc.T("round.225", "The message is not ready yet."),
        Phase.Discuss or Phase.FinalPlan => Shortfall > 0 ? Loc.T("round.226", "{0} short", Lp(Shortfall)) : null,
        _ => null
    };

    private int Shortfall => Mathf.Max(0, PlanCost(draft) - game.LogisticsRemaining);

    /// <summary>Warning text on the quiet surfaces, light enough to read at the small size.</summary>
    private static readonly Color WarningInk = new Color32(240, 160, 150, 255);

    private void DrawHudAction()
    {
        Rect rect = HudActionRect;
        if (phase == Phase.Waiting || phase == Phase.TelescopeReport) return; // nothing to press until the others are ready; the count has its own buttons
        if (WatchesTeamPlan) { DrawOwnerStatus(rect); return; }
        string block = HudActionBlock;
        // a double click finishes one step, never the next one that appears under the pointer
        if (FrostUi.ActionButton(rect, HudActionLabel, block == null, out bool refused) && Time.unscaledTime - phaseEnteredAt > StepSettle) pendingBoardAction = PressHudAction;
        if (refused) RecordBlocked(Pressed);
        Anchor("action", rect);

        // one short line beside the button, only when something is exceptional
        string note = error;
        bool warn = error != null;
        // the column already says why a look is refused or that the message is still on its way
        if (note == null && block != null && phase != Phase.TelescopeSelect && phase != Phase.WaitForSupport) { note = block; warn = StepBlock != null; }
        if (note == null && IsHudPlanning)
        {
            int over = Shortfall, expires = HudView.ExpiringAfter(PlanCost(draft));
            if (over > 0) { note = Loc.T("round.226", "{0} short", Lp(over)); warn = true; }
            else if (expires > 0) note = phase == Phase.Initial ? Loc.T("round.228", "{0} would expire", Lp(expires)) : expires == 1 ? Loc.T("round.229", "{0} expires", Lp(1)) : Loc.T("round.230", "{0} expire", Lp(expires));
        }
        if (string.IsNullOrEmpty(note)) return;
        float s = FrostUi.S, pad = 11f * s, most = rect.x - HudMapRect.x - 20f * s;
        var style = new GUIStyle(FrostUi.HudStrong) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
        float w = Mathf.Min(most, FrostUi.Measure(note, new GUIStyle(style) { wordWrap = false }).x + 2f * pad + 4f);
        float h = FrostUi.Height(note, style, w - 2f * pad) + 12f * s;
        Rect box = new(rect.x - w - 12f * s, rect.center.y - h * .5f, w, h);
        FrostUi.Fill(box, FrostUi.QuietSurface);
        FrostUi.Fill(new Rect(box.x, box.y, Mathf.Max(3f, 3f * s), box.height), warn ? FrostUi.Oxide : FrostUi.Amber);
        FrostUi.Text(new Rect(box.x + pad, box.y, w - 2f * pad + 4f, h), note, style, warn ? WarningInk : FrostUi.Enamel);
        Anchor("notice", box);
    }

    /// <summary>The lower-right button. Validation blocks a step; an advisory clock never does.</summary>
    private void PressHudAction()
    {
        if (HudActionBlock != null) return;
        if (OnlineScored) { PressOnlineAction(); return; }
        switch (phase)
        {
            case Phase.Observe: StartPrivateJudgments(); break;
            case Phase.TelescopeSelect:
                if (!HasLegalTelescopeTarget) PassWithoutTarget();
                else BeginSighting(Lookout.Site(SelectedSite));
                break;
            case Phase.Initial when InPractice && !ShowsSurveyPreview:
                GuideNext(); // still on the cards about the released map: the proposal is explained before it can be submitted
                phaseEnteredAt = Time.unscaledTime;
                break;
            case Phase.Initial: FinishInitialJudgment(); break;
            case Phase.Intervention: ContinueAfterIntervention(); break;
            case Phase.PracticeResult when InPractice: NextScenario(); break; // once: afterwards this is the scored game
            case Phase.Discuss when draft.Count == 0 && !confirmEmptyPlan:
            case Phase.FinalPlan when draft.Count == 0 && !confirmEmptyPlan:
                confirmEmptyPlan = true; // an empty plan is allowed, but never by accident
                Tell(null);
                RecordEmptyPrompt("shown", Pressed);
                break;
            case Phase.Discuss:
            case Phase.Reconsider:
            case Phase.FinalPlan:
            case Phase.Result:
                if (confirmEmptyPlan) RecordEmptyPrompt("confirmed", Pressed);
                AdvanceLiteBoard();
                break;
        }
    }

    /// <summary>Everything on the HUD that owns its own pointer input.</summary>
    private bool IsPointerOverHud(Vector2 pointer)
    {
        if (helpOpen || OverReport(pointer) || hudColumn.Contains(pointer) || HudActionRect.Contains(pointer) || HudHelpRect.Contains(pointer) ||
            HudZoomRect.Contains(pointer)) return true;
        return IsPointerOverBranchLabel(pointer);
    }
}
