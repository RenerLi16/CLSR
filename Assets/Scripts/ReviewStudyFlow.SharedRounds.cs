using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// Shared-path pricing helpers for the map interface (ReviewStudyFlow.Hud): the current draft's targets,
// removal savings and the public branch summary. Every number comes from the committed PublicView
// through RoutePricing, the same rule the simulation charges with.
public sealed partial class ReviewStudyFlow
{
    private Action pendingBoardAction; // applied after layout, so IMGUI's control list stays stable

    private IEnumerable<string> DraftTargets => draft.Select(leg => leg.targetNodeId);

    private static string Pts(int value) => RoutePricing.FormatPoints(value);


    /// <summary>
    /// Four-round rules with estimates (archived): "West Woods · estimate 8 · 2 of 3 sites observed to confirm · 7 remaining · …" or
    /// "West Woods · confirmed 5 (estimate was 8) · 1 rescued · 4 remaining · …".
    /// </summary>
    private static string VerificationText(PublicNode root)
    {
        if (!root.InitialBranchReport.HasValue)
            return root.BranchVerified ? Loc.T("shared.365", "confirmed {0}", root.BranchEstimate) :
                Loc.T("shared.366", "{0} of {1} sites observed to confirm", root.BranchSitesObserved, root.BranchObservationsNeeded);
        if (root.BranchVerified)
            return Loc.T("shared.365", "confirmed {0}", root.BranchEstimate) +
                (root.InitialBranchReport != root.BranchEstimate ? Loc.T("shared.367", " (estimate was {0})", root.InitialBranchReport) : Loc.T("shared.368", " (matches the estimate)"));
        return Loc.T("shared.369", "estimate {0} · {1} of {2} sites observed to confirm", root.BranchEstimate, root.BranchSitesObserved, root.BranchObservationsNeeded);
    }

    /// <summary>"West Woods · estimate 5 · 2 destinations left · average 3.5 points."</summary>
    private string BranchLine(PublicView view, BranchReport report)
    {
        PublicNode root = view.Get(report.rootNodeId);
        if (view.TelescopeVerification && root != null)
            return Loc.T("shared.370", "{0} · {1}", Loc.Branch(report.branchName), VerificationText(root)) +
                (root.RescuedInBranch > 0 ? Loc.T("shared.371", " · {0} rescued", root.RescuedInBranch) : "") +
                (root.BranchRemaining.HasValue ? Loc.T("shared.372", " · {0} remaining", root.BranchRemaining) + (root.BranchVerified ? "" : Loc.T("shared.373", " (estimated)")) : "") +
                " · " + view.Outlook(report.rootNodeId).Text;
        int estimate = root?.BranchEstimate ?? report.reportedSurvivors;
        string rescued = root != null && root.RescuedInBranch > 0 ? Loc.T("shared.374", " · {0} rescued so far", root.RescuedInBranch) : "";
        return Loc.T("shared.375", "{0} · estimate {1}", Loc.Branch(report.branchName), estimate) + (root != null && root.BranchEstimateRevised ? Loc.T("shared.376", " (revised)") : "") +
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
}
