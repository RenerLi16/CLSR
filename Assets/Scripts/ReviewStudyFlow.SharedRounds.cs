using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// Six-round Cedar Valley planning surfaces on the existing Lite board and private plan editor:
// destination selection (no per-team points), a live joint quote, the marginal price of each
// destination, the plan's shortfall, per-branch remaining-endpoint averages and one joint
// result per round. Every number comes from the committed PublicView through RoutePricing, the
// same rule the simulation charges with; nothing here changes game state until confirmation.
public sealed partial class ReviewStudyFlow
{
    private Vector2 liteSummaryScroll;
    private Action pendingBoardAction; // applied after layout, so IMGUI's control list stays stable

    private IEnumerable<string> DraftTargets => draft.Select(leg => leg.targetNodeId);

    private static string Pts(int value) => RoutePricing.FormatPoints(value);

    /// <summary>"Add for 2 points" (the inspector's add button).</summary>
    private static string AddLabel(int marginal) => "Add for " + Pts(marginal);

    /// <summary>"West Woods · estimate 5 · 2 destinations left · average 3.5 points."</summary>
    private string BranchLine(PublicView view, BranchReport report)
    {
        PublicNode root = view.Get(report.rootNodeId);
        int estimate = root?.BranchEstimate ?? report.reportedSurvivors;
        string rescued = root != null && root.RescuedInBranch > 0 ? $" · {root.RescuedInBranch} rescued so far" : "";
        return $"{report.branchName} · estimate {estimate}" + (root != null && root.BranchEstimateRevised ? " (revised)" : "") +
            rescued + " · " + view.Outlook(report.rootNodeId).Text;
    }

    /// <summary>The removal saving: how much cheaper the draft gets without <paramref name="id"/>.</summary>
    private int RemovalSaving(PublicView view, string id)
    {
        var targets = DraftTargets.ToList();
        int with = view.Quote(targets).Total;
        targets.Remove(id);
        return with - view.Quote(targets).Total;
    }

    private void ApplyPendingBoardAction()
    {
        if (Event.current.type == EventType.Layout || Event.current.type == EventType.Repaint) return;
        Action action = pendingBoardAction;
        pendingBoardAction = null;
        action?.Invoke();
    }

    // ------------------------------------------------------------------ header (left block)
    private void DrawSharedHeaderBlock(Rect block)
    {
        float s = FrostUi.S;
        float ix = block.x + 14f * s, iy = block.y + 8f * s;
        PublicView view = scenario.View();
        int balance = game.LogisticsRemaining;
        int cost = IsLitePlanning ? view.Quote(DraftTargets).Total : 0;
        int shortfall = Mathf.Max(0, cost - balance);
        int round = DisplayRound;
        DayOutcome last = game.LastOutcome;

        var number = new GUIStyle(FrostUi.Number) { fontSize = Mathf.RoundToInt(44f * s) };
        string balanceText = balance.ToString();
        float numberWidth = Mathf.Max(48f * s, number.CalcSize(new GUIContent(balanceText)).x + 6f * s);
        FrostUi.Text(new Rect(ix, iy - 2f * s, numberWidth, 50f * s), balanceText, number, FrostUi.Enamel);
        float lx = ix + numberWidth + 8f * s, lw = block.xMax - lx - 12f * s;
        string title = game.GameOver ? "Search complete · points left" :
            IsLiteResult ? $"points available in round {game.CurrentDay}" : "points available";
        FrostUi.Text(new Rect(lx, iy + 2f * s, lw, 22f * s), title, FrostUi.BodyStrong);
        string line = IsLitePlanning
            ? $"Round {round} of {game.TotalDays}   ·   Plan {Pts(cost)}   ·   " +
              (shortfall > 0 ? $"Short by {shortfall}" : $"After dispatch {balance - cost}") +
              (view.NextGrant > 0 ? $"   ·   Next round +{view.NextGrant}" : "   ·   Last round")
            : last != null
                ? $"Round {last.Day} of {game.TotalDays}   ·   Spent {Pts(last.PointsSpent)}" +
                  (last.PointsGranted > 0 ? $"   ·   +{last.PointsGranted} for round {last.Day + 1}" : "")
                : $"Round {round} of {game.TotalDays}";
        FrostUi.Text(new Rect(lx, iy + 24f * s, lw, 20f * s), line, FrostUi.Secondary, shortfall > 0 ? FrostUi.Oxide : (Color?)null);

        // one token per point granted so far: left after the plan, in the plan, spent; then any shortfall
        int granted = game.TotalLogisticsGranted;
        int tokens = granted + shortfall;
        float rowY = iy + 52f * s;
        if (tokens > 0)
        {
            float step = Mathf.Min(26f * s, (block.width - 28f * s) / tokens);
            float size = Mathf.Min(21f * s, step * .86f);
            int inPlan = Mathf.Min(cost, balance);
            for (int i = 0; i < tokens; i++)
            {
                Color color = i < balance - inPlan ? FrostUiTheme.Enamel : i < balance ? FrostUiTheme.Amber :
                    i < granted ? FrostUiTheme.Steel : FrostUiTheme.Oxide;
                Rect glyph = new(ix + i * step, rowY, size, size);
                TintLiteTexture(new Rect(glyph.x + 1, glyph.y + 1, size, size), liteLogisticsMask, FrostUiTheme.Coal);
                TintLiteTexture(glyph, liteLogisticsMask, color);
            }
        }
        float ly = rowY + 26f * s, lx2 = ix;
        lx2 = Legend(lx2, ly, FrostUiTheme.Enamel, IsLitePlanning ? "Left after this plan" : "Available");
        if (IsLitePlanning) lx2 = Legend(lx2, ly, FrostUiTheme.Amber, "In this plan");
        lx2 = Legend(lx2, ly, FrostUiTheme.Steel, "Spent");
        if (shortfall > 0) Legend(lx2, ly, FrostUiTheme.Oxide, "Short");
    }

    // ------------------------------------------------------------------ side column: plan
    private void DrawSharedPlanSummary(Rect side)
    {
        float s = FrostUi.S, pad = 16f * s;
        PublicView view = scenario.View();
        int balance = game.LogisticsRemaining;
        int cost = view.Quote(DraftTargets).Total;
        FrostUi.Column(side.width - 2 * pad - 14f);
        GUILayout.BeginArea(new Rect(side.x + pad, side.y + pad, side.width - 2 * pad, side.height - 2 * pad));
        liteSummaryScroll = GUILayout.BeginScrollView(liteSummaryScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
        GUILayout.Label(phase switch
        {
            Phase.Discuss => "TEAM DISCUSSION",
            Phase.Reconsider => "FURTHER DISCUSSION",
            _ => "FINAL PLAN"
        }, FrostUi.Caption);
        GUILayout.Label(phase == Phase.FinalPlan ? "Lock the final plan" : $"Round {game.CurrentDay} plan", FrostUi.Heading);
        GUILayout.Space(FrostUi.Gap);
        if (phase == Phase.Reconsider && !string.IsNullOrEmpty(message)) SupportMessage(message);
        FrostUi.SecondaryText("Click destinations on the map to add them. Shared trail is paid once; trail already reached is free.");

        if (draft.Count == 0)
            FrostUi.SecondaryText("No dispatches yet. Locking an empty plan sends no one this round and keeps the balance.");
        foreach (var leg in draft.OrderBy(l => LiteSlot(l.targetNodeId)).ToList())
        {
            string id = leg.targetNodeId;
            int slot = LiteSlot(id), alone = view.StandalonePrice(id);
            Rect row = GUILayoutUtility.GetRect(1f, FrostUi.ControlHeight, GUILayout.ExpandWidth(true));
            float removeWidth = FrostUi.ButtonLabel.CalcSize(new GUIContent("Remove")).x + 28f * s;
            Rect open = new(row.x, row.y, row.width - removeWidth - 4f * s, row.height);
            // One line per route: shrink the label to fit rather than wrap.
            string routeLabel = $"Route {slot + 1} · {id} · {alone} alone";
            var rowLabel = new GUIStyle(FrostUi.ButtonLabel) { wordWrap = false };
            float room = open.width - 30f * s, wide = rowLabel.CalcSize(new GUIContent(routeLabel)).x;
            if (wide > room) rowLabel.fontSize = Mathf.Max(10, Mathf.FloorToInt(rowLabel.fontSize * room / wide));
            if (FrostUi.ButtonAt(open, routeLabel, FrostUi.Kind.Secondary, true, rowLabel))
                pendingBoardAction = () => { if (scenario.TryGetSceneNode(id, out var node)) OpenLiteDraft(node); };
            FrostUi.Fill(new Rect(open.x + 5f * s, open.y + 7f * s, Mathf.Max(3f, 4f * s), open.height - 14f * s), LiteRouteColor(slot));
            if (FrostUi.ButtonAt(new Rect(open.xMax + 4f * s, row.y, removeWidth, row.height), "Remove", FrostUi.Kind.Quiet))
                pendingBoardAction = () => ToggleDestination(id);
            GUILayout.Space(4f * s);
        }

        GUILayout.Space(FrostUi.Gap);
        GUILayout.Label($"Plan total: {Pts(cost)}", FrostUi.BodyStrong);
        if (cost > balance)
            FrostUi.Status($"Short by {Pts(cost - balance)}: the team has {balance}. Remove a destination or choose a nearer site.", FrostUi.Tone.Warning);
        else
            FrostUi.SecondaryText($"Balance {balance} → {balance - cost} after dispatch." +
                (view.NextGrant > 0 ? $" Round {game.CurrentDay + 1} adds {view.NextGrant}." : " This is the last round."));
        if (phase == Phase.FinalPlan && provisional != null)
            FrostUi.SecondaryText("Provisional plan: " + Describe(provisional));

        FrostUi.Section("Branches");
        foreach (BranchReport report in scenario.CurrentScenario.branches)
            FrostUi.SecondaryText(BranchLine(view, report));
        GUILayout.EndScrollView();
        GUILayout.EndArea();
        ApplyPendingBoardAction();
    }

    // ------------------------------------------------------------------ side column: selected site
    private void DrawSharedInspector(Rect side)
    {
        float s = FrostUi.S, pad = 16f * s;
        string id = liteDestination.nodeId;
        PublicView view = scenario.View();
        bool inPlan = draft.Any(leg => leg.targetNodeId == id);
        int balance = game.LogisticsRemaining;
        int alone = view.StandalonePrice(id);
        int marginal = view.MarginalPrice(DraftTargets, id);
        int cost = view.Quote(DraftTargets).Total;
        int after = inPlan ? cost : cost + marginal;
        FrostUi.Column(side.width - 2 * pad);
        GUILayout.BeginArea(new Rect(side.x + pad, side.y + pad, side.width - 2 * pad, side.height - 2 * pad));
        Rect head = GUILayoutUtility.GetRect(1f, Mathf.Max(24f, 26f * s), GUILayout.ExpandWidth(true));
        FrostUi.Text(new Rect(head.x, head.y + 3f * s, head.width, head.height), inPlan ? "IN THIS PLAN" : "DESTINATION", FrostUi.Caption);
        var closeLabel = new GUIStyle(FrostUi.Caption) { alignment = TextAnchor.MiddleCenter, wordWrap = false, clipping = TextClipping.Overflow };
        float closeWidth = closeLabel.CalcSize(new GUIContent("CLOSE")).x + 18f * s;
        if (FrostUi.ButtonAt(new Rect(head.xMax - closeWidth, head.y, closeWidth, head.height), "CLOSE", FrostUi.Kind.Quiet, true, closeLabel))
            pendingBoardAction = CloseLiteDraft;
        List<NodeSpec> path = scenario.Spec.PathFromCamp(id);
        string branch = path.Count > 0 ? scenario.CurrentScenario.branches.Find(b => b.rootNodeId == path[0].Id)?.branchName : null;
        GUILayout.Label(id, FrostUi.Heading);
        if (!string.IsNullOrEmpty(branch) && !string.Equals(branch, id, StringComparison.OrdinalIgnoreCase))
            GUILayout.Label(branch + " branch", FrostUi.Secondary);
        GUILayout.Space(FrostUi.Gap);

        PublicNode known = view.Get(id);
        bool frontier = known != null && !known.KnownRemainingBeyond.HasValue && known.KnownBranchRemaining.HasValue;
        KnownRow("Survivors here", known?.KnownRemainingHere);
        KnownRow(frontier ? "Branch total" : "Survivors beyond", known?.KnownRemainingBeyond ?? known?.KnownBranchRemaining);
        KnownRow("Site cost", known?.SiteCost);

        FrostUi.Section("Route price");
        KnownRow("By itself", alone);
        if (inPlan) KnownRow("Saved if removed", RemovalSaving(view, id));
        else KnownRow("Added to this plan", marginal);
        KnownRow("Plan total", after);
        if (alone == 0)
            FrostUi.SecondaryText("Already reached. Sending a team costs nothing and finds no one new.");
        else if (!inPlan && marginal < alone)
            FrostUi.SecondaryText($"Shares trail with the plan: {Pts(alone - marginal)} of its route is already paid for.");
        if (after > balance)
            FrostUi.Status($"Plan would be short by {Pts(after - balance)} (balance {balance}).", FrostUi.Tone.Warning);
        else
            FrostUi.SecondaryText($"Balance after dispatch: {balance - after}.");
        string note = scenario.GetDefinition(id)?.playerNote;
        if (!string.IsNullOrEmpty(note)) FrostUi.SecondaryText(note);

        GUILayout.Space(FrostUi.Gap);
        if (!inPlan)
        {
            if (FrostUi.Button(AddLabel(marginal), FrostUi.Kind.Primary))
                pendingBoardAction = () => { ToggleDestination(id); CloseLiteDraft(); };
        }
        else if (FrostUi.Button("Remove from plan", FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
            pendingBoardAction = () => { ToggleDestination(id); CloseLiteDraft(); };
        GUILayout.EndArea();
        ApplyPendingBoardAction();
    }

    // ------------------------------------------------------------------ side column: round result
    private void DrawSharedOutcome(Rect side)
    {
        float s = FrostUi.S, pad = 16f * s;
        FrostUi.Column(side.width - 2 * pad);
        GUILayout.BeginArea(new Rect(side.x + pad, side.y + pad, side.width - 2 * pad, side.height - 2 * pad));
        DayOutcome outcome = game.LastOutcome;
        GUILayout.Label("ROUND RESULT", FrostUi.Caption);
        GUILayout.Label(outcome != null ? $"Round {outcome.Day} of {game.TotalDays} results" : "Results", FrostUi.Heading);
        if (outcome != null)
        {
            var big = new GUIStyle(FrostUi.Number) { fontSize = Mathf.RoundToInt(36f * s) };
            Rect row = GUILayoutUtility.GetRect(1f, 44f * s, GUILayout.ExpandWidth(true));
            string n = outcome.Rescued.ToString();
            float w = big.CalcSize(new GUIContent(n)).x + 8f * s;
            FrostUi.Text(new Rect(row.x, row.y, w, row.height), n, big, FrostUi.Rescued);
            FrostUi.Text(new Rect(row.x + w, row.y + 12f * s, row.width - w, 22f * s),
                outcome.Rescued == 1 ? "person rescued this round" : "people rescued this round", FrostUi.BodyStrong);
            FrostUi.SecondaryText($"Total rescued so far: {game.TotalRescued}");
            FrostUi.SecondaryText($"Spent {Pts(outcome.PointsSpent)} · balance after dispatch {outcome.BalanceAfterDispatch}" +
                (outcome.PointsGranted > 0 ? $" · round {outcome.Day + 1} opens with {game.LogisticsRemaining}" : ""));
        }
        FrostUi.Section("Dispatches");
        string frontier = DiscoveredFrontier();
        liteNoteScroll = GUILayout.BeginScrollView(liteNoteScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
        if (outcome != null)
            for (int i = 0; i < outcome.Expeditions.Count; i++)
            {
                ExpeditionOutcome e = outcome.Expeditions[i];
                Rect bar = GUILayoutUtility.GetRect(1f, 3f * s, GUILayout.ExpandWidth(true));
                FrostUi.Fill(new Rect(bar.x, bar.y, 28f * s, bar.height), LiteRouteColor(i));
                FrostUi.BodyText($"Route {i + 1} · {e.Target}: " + (e.Revisit ? "already reached, no cost, no one new." :
                    $"reached {string.Join(", ", e.NewSites)} for {Pts(e.Points)}; " +
                    (e.Rescued > 0 ? $"rescued {e.Rescued}." : "no one found.")));
            }
        // The dispatch lines are shown above; keep the rest (no-dispatch note, next grant, reports).
        string rest = string.Join("\n", Summary().Split('\n')
            .Where(line => !line.StartsWith("• ") && !line.Contains(" dispatched for ")));
        if (rest.Trim().Length > 0) FrostUi.SecondaryText(rest.Trim());
        if (frontier.Length > 0) FrostUi.SecondaryText(frontier);
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ private plan editor (panel)
    private void DrawSharedPrivatePlan()
    {
        PublicView view = scenario.View();
        int balance = game.LogisticsRemaining;
        int cost = view.Quote(DraftTargets).Total;
        FrostUi.Status("Plan: " + Describe(draft), FrostUi.Tone.Action);
        if (cost > balance)
            FrostUi.Status($"Short by {Pts(cost - balance)}: the team has {balance} this round.", FrostUi.Tone.Warning);
        else
            FrostUi.SecondaryText($"Plan total {Pts(cost)} of {balance} available; {balance - cost} left after dispatch.");
        var selection = NodeSelectionManager.Instance;
        string id = selection?.SelectedNode?.nodeId;
        FrostUi.BodyText("Destination: " + (id ?? "Click a site on the map, or choose from the list"), id != null);
        if (FrostUi.Button(showDestinations ? "Hide destination list" : "Choose from list", FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
            showDestinations = !showDestinations;
        if (showDestinations)
        {
            foreach (var node in scenario.CurrentScenario.nodes)
            {
                if (node.nodeId == ScenarioSpec.CampId ||
                    !FrostUi.Option(node.nodeId, node.nodeId == id, true, $"{view.StandalonePrice(node.nodeId)} alone")) continue;
                if (scenario.TryGetSceneNode(node.nodeId, out var target) && selection != null &&
                    selection.SelectedNode != target) selection.SelectNode(target);
                showDestinations = false;
                return;
            }
        }
        if (id != null && view.Get(id) != null)
        {
            FrostUi.SecondaryText(PublicNodeText(id));
            bool inPlan = draft.Any(leg => leg.targetNodeId == id);
            int alone = view.StandalonePrice(id);
            FrostUi.SecondaryText(inPlan
                ? $"In your plan. By itself {Pts(alone)}; removing it saves {Pts(RemovalSaving(view, id))}."
                : $"By itself {Pts(alone)}; adding it to your plan costs {Pts(view.MarginalPrice(DraftTargets, id))}.");
            if (!inPlan && FrostUi.Button(AddLabel(view.MarginalPrice(DraftTargets, id)), FrostUi.Kind.Secondary))
                ToggleDestination(id);
            else if (inPlan && FrostUi.Button("Remove from my plan", FrostUi.Kind.Secondary))
                ToggleDestination(id);
            GUILayout.Space(FrostUi.Gap);
        }
        if (FrostUi.Button("Clear plan / send no teams", FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
        {
            draft.Clear();
            liteRouteSlots.Clear();
            error = null;
        }
    }
}
