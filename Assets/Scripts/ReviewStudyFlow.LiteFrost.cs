using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The archived point-allocation board (maps without shared-path rounds), drawn with the shared FrostUi
// kit. Shared-path rounds use the map interface in ReviewStudyFlow.Hud. The map stays the working surface;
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
        if (IsLitePlanning && liteDestination != null) DrawLiteDispatchEditor(side);
        else if (IsLiteResult) DrawLiteOutcome(side);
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
        DrawLegacyHeaderBlock(block, today, pool, reserved, day);

        // stage and timer, top right, always in the same place
        Rect timer = new(Screen.width - p - timerWidth, p, timerWidth, 76f * s);
        FrostUi.Panel(timer);
        string stage = phase switch
        {
            Phase.Practice => Loc.T("hud.177", "Practice"),
            Phase.Discuss => Loc.T("lite.1462", "Discuss"),
            Phase.Reconsider => Loc.T("lite.1463", "Reconsider"),
            Phase.FinalPlan => Loc.T("lite.1464", "Final plan"),
            _ => Loc.T("lite.1465", "Outcome")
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
                IsLiteResult ? Loc.T("lite.1467", "Results are in") : SharedRounds ? Loc.T("lite.1468", "Choose destinations") : Loc.T("lite.1469", "Choose a route"), FrostUi.Body);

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
            game.GameOver ? Loc.T("alternate.668", "Search complete") : IsLiteResult ? Loc.T("lite.1470", "LP ready for the next day") : Loc.T("lite.1471", "LP available today"), FrostUi.BodyStrong);
        FrostUi.Text(new Rect(lx, iy + 24f * s, lw, 20f * s),
            Loc.T("lite.1472", "Day {0} of {1}   ·   Scenario pool {2} LP   ·   Max {3} LP per day", day, game.TotalDays, pool, game.DailyDeploymentCap), FrostUi.Secondary);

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
        lx2 = Legend(lx2, ly, FrostUiTheme.Enamel, Loc.T("lite.1473", "Unassigned in pool"));
        lx2 = Legend(lx2, ly, FrostUiTheme.Amber, Loc.T("lite.1474", "Assigned in today's plan"));
        Legend(lx2, ly, FrostUiTheme.Steel, Loc.T("lite.1475", "Spent"));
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
            Phase.Practice => Loc.T("lite.1476", "PRACTICE DISPATCH"),
            Phase.Discuss => Loc.T("lite.1477", "TEAM DISCUSSION"),
            Phase.Reconsider => Loc.T("lite.1478", "FURTHER DISCUSSION"),
            _ => Loc.T("lite.1479", "FINAL PLAN")
        };
        FrostUi.Label(caption, FrostUi.Caption);
        FrostUi.Label(phase == Phase.FinalPlan ? Loc.T("lite.1480", "Lock the final plan") : Loc.T("lite.1481", "Today's plan"), FrostUi.Heading);
        GUILayout.Space(FrostUi.Gap);
        if (phase == Phase.Reconsider && !string.IsNullOrEmpty(message)) SupportMessage(message);
        FrostUi.BodyText(Loc.T("lite.1482", "Click a destination on the map to plan an expedition (up to {0} per day).", game.MaxExpeditionsPerDay));
        int used = draft.Sum(leg => leg.assignedGroups);
        if (draft.Count == 0) FrostUi.SecondaryText(Loc.T("lite.1483", "No expeditions yet. Locking an empty plan sends no one today."));
        foreach (var leg in draft.ToList())
        {
            int slot = LiteSlot(leg.targetNodeId);
            if (FrostUi.Option(Loc.T("lite.1484", "Route {0} · {1}  ·  {2} LP", slot + 1, Shown(leg.targetNodeId), leg.assignedGroups), false, true, Loc.T("lite.1485", "Edit this dispatch")) &&
                scenario.TryGetSceneNode(leg.targetNodeId, out var node))
                OpenLiteDraft(node);
        }
        GUILayout.Space(FrostUi.Gap);
        FrostUi.Label(Loc.T("lite.1486", "Assigned: {0} of {1} LP available today", used, Mathf.Min(game.DailyDeploymentCap, game.LogisticsRemaining)), FrostUi.BodyStrong);
        if (phase == Phase.FinalPlan && provisional != null)
        {
            GUILayout.Space(FrostUi.Gap);
            FrostUi.SecondaryText(Loc.T("lite.provisional", "Provisional plan: {0}", Describe(provisional)));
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
        FrostUi.Text(new Rect(head.x, head.y + 3f * s, head.width, head.height), current == null ? Loc.T("lite.1488", "PLAN A DISPATCH") : Loc.T("lite.1489", "EDIT DISPATCH"), FrostUi.Caption);
        var closeLabel = new GUIStyle(FrostUi.Caption) { alignment = TextAnchor.MiddleCenter, wordWrap = false, clipping = TextClipping.Overflow };
        float closeWidth = closeLabel.CalcSize(new GUIContent(Loc.T("lite.1490", "CLOSE"))).x + 18f * s;
        if (FrostUi.ButtonAt(new Rect(head.xMax - closeWidth, head.y, closeWidth, head.height), Loc.T("lite.1490", "CLOSE"), FrostUi.Kind.Quiet, true, closeLabel))
        {
            CloseLiteDraft();
            GUILayout.EndArea();
            return;
        }
        string branch = scenario.CurrentScenario.branches.Find(b => scenario.Spec.PathFromCamp(id).Count > 0 &&
            b.rootNodeId == scenario.Spec.PathFromCamp(id)[0].Id)?.branchName;
        FrostUi.Label(Shown(id), FrostUi.Heading);
        if (!string.IsNullOrEmpty(branch) && !string.Equals(branch, id, System.StringComparison.OrdinalIgnoreCase))
            FrostUi.Label(Loc.T("lite.branch", "{0} branch", Loc.Branch(branch)), FrostUi.Secondary);
        GUILayout.Space(FrostUi.Gap);

        // what the team knows about this site (public view only)
        PublicNode known = scenario.GetPublicNode(id);
        bool frontier = known != null && !known.KnownRemainingBeyond.HasValue && known.KnownBranchRemaining.HasValue;
        KnownRow(Loc.T("lite.1492", "Survivors here"), known?.KnownRemainingHere);
        KnownRow(frontier ? Loc.T("lite.1493", "Branch total") : Loc.T("lite.1494", "Survivors beyond"), known?.KnownRemainingBeyond ?? known?.KnownBranchRemaining);
        KnownRow(scenario.Spec.CumulativeCosts ? Loc.T("lite.1495", "Crossing cost") : Loc.T("lite.1496", "Minimum LP to pass"), known?.KnownDifficulty);
        string note = Loc.Authored(scenario.GetDefinition(id)?.playerNote);
        if (!string.IsNullOrEmpty(note)) FrostUi.SecondaryText(note);

        FrostUi.Section(Loc.T("labels.1421", "Logistics"));
        if (max == 0)
            FrostUi.Status(draft.Count >= game.MaxExpeditionsPerDay ? Loc.T("lite.1497", "Dispatch limit reached for today.") : Loc.T("lite.1498", "No LP available today."),
                FrostUi.Tone.Warning);
        else
        {
            Rect row = GUILayoutUtility.GetRect(1f, FrostUi.ControlHeight + 6f * s, GUILayout.ExpandWidth(true));
            float b = Mathf.Max(FrostUi.ControlHeight, 46f * s);
            if (FrostUi.ButtonAt(new Rect(row.x, row.y, b, FrostUi.ControlHeight), "−1", FrostUi.Kind.Secondary, liteDraftPoints > 1)) liteDraftPoints--;
            if (FrostUi.ButtonAt(new Rect(row.xMax - b, row.y, b, FrostUi.ControlHeight), "+1", FrostUi.Kind.Secondary, liteDraftPoints < max)) liteDraftPoints++;
            var count = new GUIStyle(FrostUi.Number) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(32f * s) };
            FrostUi.Text(new Rect(row.x + b, row.y - 2f * s, row.width - 2 * b, FrostUi.ControlHeight), liteDraftPoints.ToString(), count, FrostUi.Amber);
            FrostUi.Label(Loc.T("lite.1499", "LP assigned to this expedition"), new GUIStyle(FrostUi.Secondary) { alignment = TextAnchor.MiddleCenter });
            FrostUi.Label(Loc.T("lite.1500", "Up to {0} LP can go to this expedition today.", max), new GUIStyle(FrostUi.Secondary) { alignment = TextAnchor.MiddleCenter });
        }
        GUILayout.Space(FrostUi.Gap);
        if (FrostUi.Button(current == null ? Loc.T("lite.1501", "Add dispatch") : Loc.T("lite.1502", "Save dispatch"), FrostUi.Kind.Primary, max > 0 && liteDraftPoints <= max,
                Loc.T("lite.1503", "Free a dispatch slot or LP to add this destination.")))
        {
            SaveLiteDraft(id, current, max);
            GUILayout.EndArea();
            return;
        }
        if (current != null && FrostUi.Button(Loc.T("lite.1504", "Remove dispatch"), FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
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
        FrostUi.Label(phase == Phase.PracticeResult ? Loc.T("lite.1505", "PRACTICE RESULT") : Loc.T("lite.1506", "DAY RESULT"), FrostUi.Caption);
        FrostUi.Label(outcome != null ? Loc.T("lite.1507", "Day {0} results", outcome.Day) : Loc.T("round.204", "Results"), FrostUi.Heading);
        if (outcome != null)
        {
            var big = new GUIStyle(FrostUi.Number) { fontSize = Mathf.RoundToInt(36f * s) };
            Rect row = GUILayoutUtility.GetRect(1f, 44f * s, GUILayout.ExpandWidth(true));
            string n = outcome.Rescued.ToString();
            float w = big.CalcSize(new GUIContent(n)).x + 8f * s;
            FrostUi.Text(new Rect(row.x, row.y, w, row.height), n, big, FrostUi.Rescued);
            FrostUi.Text(new Rect(row.x + w, row.y + 12f * s, row.width - w, 22f * s),
                outcome.Rescued == 1 ? Loc.T("dispatch.765", "person rescued today") : Loc.T("dispatch.766", "people rescued today"), FrostUi.BodyStrong);
            FrostUi.SecondaryText(Loc.T("lite.1508", "Total rescued so far: {0}", game.TotalRescued));
        }
        FrostUi.Section(Loc.T("lite.1509", "Dispatch details"));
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
            Phase.Practice => Loc.T("lite.1510", "Run practice"),
            Phase.PracticeResult => Loc.T("lite.1511", "Start scenario"),
            Phase.Discuss => Loc.T("round.218", "Lock plan"),
            Phase.FinalPlan => Loc.T("round.219", "Lock final plan"),
            _ => Loc.T("round.216", "Continue")
        };
        // Shared-path rules: a plan over the balance stays editable but cannot be locked.
        string shortfall = SharedRounds && (phase == Phase.Discuss || phase == Phase.FinalPlan) ? PlanShortfallText() : null;
        bool ready = shortfall == null;
        if (FrostUi.ActionButton(arrow, action, ready, out _)) AdvanceLiteBoard();

        string status = error ?? shortfall;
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
