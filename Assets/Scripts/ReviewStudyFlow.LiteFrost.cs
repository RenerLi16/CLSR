using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The Lite dispatch board drawn with the shared FrostUi kit. The map stays the working surface;
// a stable header holds the day, the points available today, the scenario pool and the timer;
// the side column holds the plan, the destination editor or the day's results; the primary
// action keeps its arrow at the bottom right and the zoom group stands at the map's right edge.
public sealed partial class ReviewStudyFlow
{
    private void DrawLiteBoard()
    {
        if (UseTacticalHud)
        {
            DrawTacticalHud();
            return;
        }
        EnsureLiteStyles();
        Event input = Event.current;
        if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape && liteDestination != null)
        {
            CloseLiteDraft();
            input.Use();
        }
        DrawLiteRoutes();
        DrawLiteHeader();
        Rect side = LiteSideRect;
        FrostUi.Panel(side);
        bool shared = SharedRounds;
        if (IsLitePlanning && liteDestination != null) { if (shared) DrawSharedInspector(side); else DrawLiteDispatchEditor(side); }
        else if (IsLiteResult) { if (shared) DrawSharedOutcome(side); else DrawLiteOutcome(side); }
        else if (shared) DrawSharedPlanSummary(side);
        else DrawLitePlanSummary(side);
        DrawLiteControls();
        FrostUi.ZoomGroup(LiteMapRect, GetMapCamera());
        DrawFrostNodePopup();
    }

    // ------------------------------------------------------------------ header
    private void DrawLiteHeader()
    {
        float s = FrostUi.S, p = LitePad;
        int reserved = IsLitePlanning ? draft.Sum(leg => leg.assignedGroups) : 0;
        int pool = game.LogisticsRemaining;
        int today = game.GameOver ? 0 : Mathf.Max(0, Mathf.Min(game.DailyDeploymentCap, pool) - reserved);
        int day = IsLiteResult && !game.GameOver ? game.CurrentDay - 1 : game.CurrentDay;

        float timerWidth = 170f * s;
        Rect block = new(p, p, Mathf.Min(560f * s, Screen.width - 3 * p - timerWidth), LiteTop - p - 6f * s);
        FrostUi.Panel(block);
        if (SharedRounds) DrawSharedHeaderBlock(block);
        else DrawLegacyHeaderBlock(block, today, pool, reserved, day);

        // stage and timer, top right, always in the same place
        Rect timer = new(Screen.width - p - timerWidth, p, timerWidth, 76f * s);
        FrostUi.Panel(timer);
        string stage = phase switch
        {
            Phase.Practice => "Practice",
            Phase.Discuss => "Discuss",
            Phase.Reconsider => "Reconsider",
            Phase.FinalPlan => "Final plan",
            _ => "Outcome"
        };
        FrostUi.Text(new Rect(timer.x + 14f * s, timer.y + 10f * s, timer.width - 28f * s, 16f * s), stage.ToUpperInvariant(), FrostUi.Caption);
        int seconds = LiteSecondsRemaining;
        if (phase == Phase.Discuss || phase == Phase.Reconsider)
        {
            var clock = new GUIStyle(FrostUi.Number) { fontSize = Mathf.RoundToInt(32f * s) };
            FrostUi.Text(new Rect(timer.x + 14f * s, timer.y + 28f * s, timer.width - 28f * s, 40f * s), $"{seconds / 60}:{seconds % 60:00}",
                clock, seconds is > 0 and <= 15 ? FrostUi.Oxide : FrostUi.Enamel);
        }
        else
            FrostUi.Text(new Rect(timer.x + 14f * s, timer.y + 32f * s, timer.width - 28f * s, 36f * s),
                IsLiteResult ? "Results are in" : SharedRounds ? "Choose destinations" : "Choose a route", FrostUi.Body);

    }

    private void DrawLegacyHeaderBlock(Rect block, int today, int pool, int reserved, int day)
    {
        float s = FrostUi.S;
        float ix = block.x + 14f * s, iy = block.y + 8f * s;

        // points available today: the large number
        var number = new GUIStyle(FrostUi.Number) { fontSize = Mathf.RoundToInt(44f * s) };
        string todayText = today.ToString();
        float numberWidth = Mathf.Max(48f * s, number.CalcSize(new GUIContent(todayText)).x + 6f * s);
        FrostUi.Text(new Rect(ix, iy - 2f * s, numberWidth, 50f * s), todayText, number, FrostUi.Enamel);
        float lx = ix + numberWidth + 8f * s, lw = block.xMax - lx - 12f * s;
        FrostUi.Text(new Rect(lx, iy + 2f * s, lw, 22f * s),
            game.GameOver ? "Search complete" : IsLiteResult ? "LP ready for the next day" : "LP available today", FrostUi.BodyStrong);
        FrostUi.Text(new Rect(lx, iy + 24f * s, lw, 20f * s),
            $"Day {day} of {game.TotalDays}   ·   Scenario pool {pool} LP   ·   Max {game.DailyDeploymentCap} LP per day", FrostUi.Secondary);

        // one token per granted point: available, assigned in today's plan, spent
        int granted = game.TotalLogisticsGranted;
        float rowY = iy + 52f * s;
        if (granted > 0)
        {
            float step = Mathf.Min(26f * s, (block.width - 28f * s) / granted);
            float size = Mathf.Min(21f * s, step * .86f);
            for (int i = 0; i < granted; i++)
            {
                Color color = i < pool - reserved ? FrostUiTheme.Enamel : i < pool ? FrostUiTheme.Amber : FrostUiTheme.Steel;
                Rect glyph = new(ix + i * step, rowY, size, size);
                TintLiteTexture(new Rect(glyph.x + 1, glyph.y + 1, size, size), liteLogisticsMask, FrostUiTheme.Coal);
                TintLiteTexture(glyph, liteLogisticsMask, color);
            }
        }
        float ly = rowY + 26f * s;
        float lx2 = ix;
        lx2 = Legend(lx2, ly, FrostUiTheme.Enamel, "Unassigned in pool");
        lx2 = Legend(lx2, ly, FrostUiTheme.Amber, "Assigned in today's plan");
        Legend(lx2, ly, FrostUiTheme.Steel, "Spent");
    }

    private float Legend(float x, float y, Color color, string label)
    {
        float s = FrostUi.S, box = 9f * s;
        FrostUi.Fill(new Rect(x, y + 4f * s, box, box), color);
        float w = FrostUi.Secondary.CalcSize(new GUIContent(label)).x;
        FrostUi.Text(new Rect(x + box + 5f * s, y, w + 4, 18f * s), label, FrostUi.Secondary);
        return x + box + 5f * s + w + 16f * s;
    }

    // ------------------------------------------------------------------ side column: plan summary
    private void DrawLitePlanSummary(Rect side)
    {
        float s = FrostUi.S, pad = 16f * s;
        FrostUi.Column(side.width - 2 * pad);
        GUILayout.BeginArea(new Rect(side.x + pad, side.y + pad, side.width - 2 * pad, side.height - 2 * pad));
        string caption = phase switch
        {
            Phase.Practice => "PRACTICE DISPATCH",
            Phase.Discuss => "TEAM DISCUSSION",
            Phase.Reconsider => "FURTHER DISCUSSION",
            _ => "FINAL PLAN"
        };
        GUILayout.Label(caption, FrostUi.Caption);
        GUILayout.Label(phase == Phase.FinalPlan ? "Lock the final plan" : "Today's plan", FrostUi.Heading);
        GUILayout.Space(FrostUi.Gap);
        if (phase == Phase.Reconsider && !string.IsNullOrEmpty(message)) SupportMessage(message);
        FrostUi.BodyText($"Click a destination on the map to plan an expedition (up to {game.MaxExpeditionsPerDay} per day).");
        int used = draft.Sum(leg => leg.assignedGroups);
        if (draft.Count == 0) FrostUi.SecondaryText("No expeditions yet. Locking an empty plan sends no one today.");
        foreach (var leg in draft.ToList())
        {
            int slot = LiteSlot(leg.targetNodeId);
            if (FrostUi.Option($"Route {slot + 1} · {leg.targetNodeId}  ·  {leg.assignedGroups} LP", false, true, "Edit this dispatch") &&
                scenario.TryGetSceneNode(leg.targetNodeId, out var node))
                OpenLiteDraft(node);
        }
        GUILayout.Space(FrostUi.Gap);
        GUILayout.Label($"Assigned: {used} of {Mathf.Min(game.DailyDeploymentCap, game.LogisticsRemaining)} LP available today", FrostUi.BodyStrong);
        if (phase == Phase.FinalPlan && provisional != null)
        {
            GUILayout.Space(FrostUi.Gap);
            FrostUi.SecondaryText("Provisional plan: " + Describe(provisional));
        }
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ side column: destination editor
    private void DrawLiteDispatchEditor(Rect side)
    {
        float s = FrostUi.S, pad = 16f * s;
        string id = liteDestination.nodeId;
        var current = draft.Find(leg => leg.targetNodeId == id);
        int max = LiteDraftMax(current);
        FrostUi.Column(side.width - 2 * pad);
        GUILayout.BeginArea(new Rect(side.x + pad, side.y + pad, side.width - 2 * pad, side.height - 2 * pad));
        Rect head = GUILayoutUtility.GetRect(1f, Mathf.Max(24f, 26f * s), GUILayout.ExpandWidth(true));
        FrostUi.Text(new Rect(head.x, head.y + 3f * s, head.width, head.height), current == null ? "PLAN A DISPATCH" : "EDIT DISPATCH", FrostUi.Caption);
        var closeLabel = new GUIStyle(FrostUi.Caption) { alignment = TextAnchor.MiddleCenter, wordWrap = false, clipping = TextClipping.Overflow };
        float closeWidth = closeLabel.CalcSize(new GUIContent("CLOSE")).x + 18f * s;
        if (FrostUi.ButtonAt(new Rect(head.xMax - closeWidth, head.y, closeWidth, head.height), "CLOSE", FrostUi.Kind.Quiet, true, closeLabel))
        {
            CloseLiteDraft();
            GUILayout.EndArea();
            return;
        }
        string branch = scenario.CurrentScenario.branches.Find(b => scenario.Spec.PathFromCamp(id).Count > 0 &&
            b.rootNodeId == scenario.Spec.PathFromCamp(id)[0].Id)?.branchName;
        GUILayout.Label(id, FrostUi.Heading);
        if (!string.IsNullOrEmpty(branch) && !string.Equals(branch, id, System.StringComparison.OrdinalIgnoreCase))
            GUILayout.Label(branch + " branch", FrostUi.Secondary);
        GUILayout.Space(FrostUi.Gap);

        // what the team knows about this site (public view only)
        PublicNode known = scenario.GetPublicNode(id);
        bool frontier = known != null && !known.KnownRemainingBeyond.HasValue && known.KnownBranchRemaining.HasValue;
        KnownRow("Survivors here", known?.KnownRemainingHere);
        KnownRow(frontier ? "Branch total" : "Survivors beyond", known?.KnownRemainingBeyond ?? known?.KnownBranchRemaining);
        KnownRow(scenario.Spec.CumulativeCosts ? "Crossing cost" : "Minimum LP to pass", known?.KnownDifficulty);
        string note = scenario.GetDefinition(id)?.playerNote;
        if (!string.IsNullOrEmpty(note)) FrostUi.SecondaryText(note);

        FrostUi.Section("Logistics");
        if (max == 0)
            FrostUi.Status(draft.Count >= game.MaxExpeditionsPerDay ? "Dispatch limit reached for today." : "No LP available today.",
                FrostUi.Tone.Warning);
        else
        {
            Rect row = GUILayoutUtility.GetRect(1f, FrostUi.ControlHeight + 6f * s, GUILayout.ExpandWidth(true));
            float b = Mathf.Max(FrostUi.ControlHeight, 46f * s);
            if (FrostUi.ButtonAt(new Rect(row.x, row.y, b, FrostUi.ControlHeight), "−1", FrostUi.Kind.Secondary, liteDraftPoints > 1)) liteDraftPoints--;
            if (FrostUi.ButtonAt(new Rect(row.xMax - b, row.y, b, FrostUi.ControlHeight), "+1", FrostUi.Kind.Secondary, liteDraftPoints < max)) liteDraftPoints++;
            var count = new GUIStyle(FrostUi.Number) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(32f * s) };
            FrostUi.Text(new Rect(row.x + b, row.y - 2f * s, row.width - 2 * b, FrostUi.ControlHeight), liteDraftPoints.ToString(), count, FrostUi.Amber);
            GUILayout.Label("LP assigned to this expedition", new GUIStyle(FrostUi.Secondary) { alignment = TextAnchor.MiddleCenter });
            GUILayout.Label($"Up to {max} LP can go to this expedition today.", new GUIStyle(FrostUi.Secondary) { alignment = TextAnchor.MiddleCenter });
        }
        GUILayout.Space(FrostUi.Gap);
        if (FrostUi.Button(current == null ? "Add dispatch" : "Save dispatch", FrostUi.Kind.Primary, max > 0 && liteDraftPoints <= max,
                "Free a dispatch slot or LP to add this destination."))
        {
            SaveLiteDraft(id, current, max);
            GUILayout.EndArea();
            return;
        }
        if (current != null && FrostUi.Button("Remove dispatch", FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
        {
            draft.Remove(current);
            liteRouteSlots.Remove(id);
            CloseLiteDraft();
        }
        GUILayout.EndArea();
    }

    private static void KnownRow(string name, int? value)
    {
        Rect row = GUILayoutUtility.GetRect(1f, 22f * FrostUi.S, GUILayout.ExpandWidth(true));
        FrostUi.Text(new Rect(row.x, row.y, row.width - 40f * FrostUi.S, row.height), name, FrostUi.Body, value.HasValue ? FrostUi.Enamel : FrostUi.Frost);
        var right = new GUIStyle(FrostUi.BodyStrong) { alignment = TextAnchor.UpperRight };
        FrostUi.Text(new Rect(row.xMax - 40f * FrostUi.S, row.y, 40f * FrostUi.S, row.height), value?.ToString() ?? "?", right,
            value.HasValue ? FrostUi.Rescued : FrostUi.Frost);
    }

    // ------------------------------------------------------------------ side column: results
    private void DrawLiteOutcome(Rect side)
    {
        float s = FrostUi.S, pad = 16f * s;
        FrostUi.Column(side.width - 2 * pad);
        GUILayout.BeginArea(new Rect(side.x + pad, side.y + pad, side.width - 2 * pad, side.height - 2 * pad));
        DayOutcome outcome = game.LastOutcome;
        GUILayout.Label(phase == Phase.PracticeResult ? "PRACTICE RESULT" : "DAY RESULT", FrostUi.Caption);
        GUILayout.Label(outcome != null ? $"Day {outcome.Day} results" : "Results", FrostUi.Heading);
        if (outcome != null)
        {
            var big = new GUIStyle(FrostUi.Number) { fontSize = Mathf.RoundToInt(36f * s) };
            Rect row = GUILayoutUtility.GetRect(1f, 44f * s, GUILayout.ExpandWidth(true));
            string n = outcome.Rescued.ToString();
            float w = big.CalcSize(new GUIContent(n)).x + 8f * s;
            FrostUi.Text(new Rect(row.x, row.y, w, row.height), n, big, FrostUi.Rescued);
            FrostUi.Text(new Rect(row.x + w, row.y + 12f * s, row.width - w, 22f * s),
                outcome.Rescued == 1 ? "person rescued today" : "people rescued today", FrostUi.BodyStrong);
            FrostUi.SecondaryText($"Total rescued so far: {game.TotalRescued}");
        }
        FrostUi.Section("Dispatch details");
        string frontier = DiscoveredFrontier();
        liteNoteScroll = GUILayout.BeginScrollView(liteNoteScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
        FrostUi.BodyText(Summary());
        if (frontier.Length > 0) FrostUi.SecondaryText(frontier);
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ bottom controls
    private void DrawLiteControls()
    {
        float s = LiteScale, p = LitePad;
        Rect arrow = new(Screen.width - p - 195 * s, Screen.height - LiteBottom + 4 * s, 195 * s, Mathf.Max(44f, 49 * s));
        string action = phase switch
        {
            Phase.Practice => "Run practice",
            Phase.PracticeResult => "Start scenario",
            Phase.Discuss => "Lock plan",
            Phase.FinalPlan => "Lock final plan",
            _ => "Continue"
        };
        bool timed = (phase != Phase.Discuss && phase != Phase.Reconsider) || LiteSecondsRemaining == 0;
        // Six-round rules: a plan over the balance stays editable but cannot be locked.
        string shortfall = SharedRounds && (phase == Phase.Discuss || phase == Phase.FinalPlan) ? PlanShortfallText() : null;
        bool ready = timed && shortfall == null;
        TintLiteTexture(arrow, liteArrowMask, FrostUiTheme.Coal);
        TintLiteTexture(arrow, liteArrowEtch, ready ? FrostUiTheme.Amber : FrostUiTheme.Steel);
        LabelLite(new Rect(arrow.x + 4 * s, arrow.y, arrow.width - 26 * s, arrow.height),
            action, liteArrowLabel, ready ? FrostUiTheme.Enamel : FrostUiTheme.Frost, outline: false);
        if (LiteArrowButton(arrow, ready)) AdvanceLiteBoard();

        string status = error ?? shortfall ?? (!ready ? "Available when the discussion time ends." : null);
        if (!string.IsNullOrEmpty(status))
        {
            float w = Mathf.Min(arrow.x - 2 * p, FrostUi.Body.CalcSize(new GUIContent(status)).x + 30f * s);
            Rect notice = new(arrow.x - w - 12f * s, arrow.y + 4f * s, w, arrow.height - 8f * s);
            FrostUi.Fill(notice, new Color(.06f, .09f, .11f, .92f));
            bool warn = error != null || shortfall != null;
            FrostUi.Fill(new Rect(notice.x, notice.y, Mathf.Max(3f, 4f * s), notice.height), warn ? FrostUi.Oxide : FrostUi.Frost);
            FrostUi.Text(new Rect(notice.x + 12f * s, notice.y + (notice.height - 20f * s) * .5f, notice.width - 16f * s, 22f * s),
                status, FrostUi.Body, warn ? FrostUi.Oxide : FrostUi.Enamel);
        }
    }
}
