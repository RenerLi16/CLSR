using CLSR.Simulation;
using UnityEngine;

/// <summary>
/// Sign above a branch showing its public report (from the scenario's
/// branch list, matched by <see cref="branchName"/>). In Designer truth view
/// it also shows how many survivors are really left on the branch.
/// The sign's left edge sits at this object's position.
/// </summary>
public class BranchSign : MonoBehaviour
{
    [Tooltip("Must match a branch name in the scenario's branch list.")]
    [SerializeField]
    private string branchName;

    /// <summary>
    /// When set (the v16 alternative mode), replaces the sign text for a branch name so the map
    /// shows that mode's own public briefing instead of the standard branch reports.
    /// </summary>
    public static System.Func<string, bool, string> ContentOverride;

    /// <summary>Full descriptions for every sign at once (keyboard: hold or toggle from a flow).</summary>
    public static bool ShowAllDetails;

    public string BranchName => branchName;

    private BranchReport branch;
    private ScenarioController scenarioController;
    private WorldLabel label;

    private void Awake()
    {
        Camera activeCamera = Camera.main;
        Vector3 up = activeCamera != null ? activeCamera.transform.up : Vector3.up;
        label = WorldLabel.Create(
            "SignLabel_" + branchName,
            transform.position + up * (0.8f * WorldLabel.SceneScale),
            new Vector2(625f, 224f),
            new Vector2(0f, 0.5f),
            47,
            TextAnchor.MiddleLeft
        );
        label.transform.SetParent(transform, true);
    }

    private void Start()
    {
        scenarioController = FindAnyObjectByType<ScenarioController>();

        if (scenarioController != null && scenarioController.CurrentScenario != null)
        {
            branch = scenarioController.BranchOfSign(branchName);
        }

        if (branch == null)
        {
            Debug.LogWarning("Branch sign " + name + " has no matching branch \"" + branchName + "\" in the scenario.");
        }
    }

    private void LateUpdate()
    {
        if (branch == null || label == null)
        {
            return;
        }

        // The standard flow letters its own map; this sign then only holds the label's place for framing.
        if (ReviewStudyFlow.DrawsMapLabels && ContentOverride == null)
        {
            label.Content = "";
            return;
        }

        // Emphasize the key figures when the
        // pointer is on the sign, when a site of this branch is selected, or when all are shown.
        bool expanded = ShowAllDetails || IsHovered() || BranchSelected();
        if (ContentOverride != null)
        {
            label.Content = ContentOverride(branch.branchName, expanded);
            return;
        }

        if (scenarioController.Spec != null && scenarioController.Spec.TelescopeVerification)
        {
            label.Content = VerificationContent(expanded);
            return;
        }

        int estimate = scenarioController.GetBranchEstimate(branch);
        string figure = Figure(estimate.ToString(), expanded);
        string report = scenarioController.HasRevisedBranchEstimate(branch)
            ? estimate == 1 ? Loc.T("sign.revised.one", "Revised: {0} survivor", figure) : Loc.T("sign.revised.many", "Revised: {0} survivors", figure)
            : estimate == 1 ? Loc.T("sign.report.one", "Report: {0} survivor", figure) : Loc.T("sign.report.many", "Report: {0} survivors", figure);

        if (
            DesignerView.TruthVisible &&
            scenarioController != null &&
            !string.IsNullOrEmpty(branch.rootNodeId)
        )
        {
            report += "  " + DesignerText();
        }

        // Archived six-round rules: the estimate stays the original number on the branch, so people already
        // rescued are shown beside it. Both sizes show the price of remaining destinations.
        string outlook = "";
        if (scenarioController.Spec != null && scenarioController.Spec.SharedPathPricing)
        {
            CLSR.Simulation.PublicView view = scenarioController.View();
            int rescued = view.Get(branch.rootNodeId)?.RescuedInBranch ?? 0;
            if (rescued > 0) report += Loc.T("shared.371", " · {0} rescued", rescued);
            var remaining = view.Outlook(branch.rootNodeId);
            if (remaining.AllReached) outlook = Loc.T("sign.613", "\nAll destinations reached");
            else
            {
                string price = CLSR.Simulation.RoutePricing.FormatPoints(remaining.AveragePrice);
                int space = price.IndexOf(' ');
                outlook = Loc.T("sign.614", "\nAvg. cost: ") + Figure(price.Substring(0, space), expanded) + price.Substring(space);
                if (expanded) outlook += "\n" + LeavesText(remaining.LeavesLeft);
            }
        }

        label.Content =
            "<b>" + Loc.Branch(branch.branchName).ToUpper() + "</b>\n" + report + outlook;
    }

    /// <summary>
    /// Four-round rules: estimate or confirmed total, telescope progress, people remaining and the
    /// average price of the remaining destinations, all from the public view.
    /// </summary>
    private string VerificationContent(bool expanded)
    {
        CLSR.Simulation.PublicView view = scenarioController.View();
        CLSR.Simulation.PublicNode root = view.Get(branch.rootNodeId);
        if (root == null) return "<b>" + Loc.Branch(branch.branchName).ToUpper() + "</b>";
        string total = root.BranchEstimate?.ToString(); // null: no public number, and none is implied
        // Three lines, like the other signs: name; estimate or confirmed total with progress or
        // people remaining; average price of the remaining destinations. Hover adds detail.
        string head = root.BranchVerified
            ? Loc.T("sign.confirmed", "Confirmed: {0}{1} · {2} left", Figure(total, expanded), 
                root.InitialBranchReport.HasValue && root.InitialBranchReport != root.BranchEstimate ? Loc.T("sign.was", " (was {0})", root.InitialBranchReport.Value) : "", root.BranchRemaining ?? 0)
            : (total != null ? Loc.T("sign.estimate", "Estimate: {0} · ", Figure(total, expanded)) : "") +
              Loc.T("sign.observed", "{0} of {1} observed", root.BranchSitesObserved, root.BranchObservationsNeeded);
        if (DesignerView.TruthVisible)
            head += "  " + DesignerText();
        var remaining = view.Outlook(branch.rootNodeId);
        string outlook;
        if (remaining.AllReached) outlook = Loc.T("sign.622", "All destinations reached");
        else
        {
            string price = CLSR.Simulation.RoutePricing.FormatPoints(remaining.AveragePrice);
            int space = price.IndexOf(' ');
            outlook = Loc.T("sign.623", "Avg. cost: ") + Figure(price.Substring(0, space), expanded) + price.Substring(space);
        }
        string detail = "";
        if (expanded)
        {
            detail += root.BranchVerified ? Loc.T("sign.624", "\nConfirmed by telescope sightings")
                : "\n" + Loc.T("shared.366", "{0} of {1} sites observed to confirm", root.BranchSitesObserved, root.BranchObservationsNeeded) +
                  (root.BranchRemaining.HasValue ? "\n" + Loc.T("sign.626", "{0} remaining (estimated)", root.BranchRemaining) : "");
            if (!remaining.AllReached)
                detail += "\n" + LeavesText(remaining.LeavesLeft);
        }
        return "<b>" + Loc.Branch(branch.branchName).ToUpper() + "</b>\n" + head + "\n" + outlook + detail;
    }

    private static string LeavesText(int left) => left == 1
        ? Loc.T("sign.left.one", "{0} destination left", left)
        : Loc.T("sign.left.many", "{0} destinations left", left);

    private string DesignerText() => Loc.T("sign.designer", "<color=#{hex}>(true: {remaining} left)</color>",
        DesignerView.TruthHex, scenarioController.CountRemainingBranchSurvivors(branch.rootNodeId));

    private static string Figure(string number, bool expanded) =>
        expanded ? "<size=58><b>" + number + "</b></size>" : number;

    private bool BranchSelected()
    {
        RescueNode selected = NodeSelectionManager.Instance != null ? NodeSelectionManager.Instance.SelectedNode : null;
        if (selected == null || scenarioController == null || scenarioController.Spec == null) return false;
        var path = scenarioController.Spec.PathFromCamp(selected.nodeId);
        return path.Count > 0 && path[0].Id == branch.rootNodeId;
    }

    private bool IsHovered()
    {
        Camera camera = Camera.main;
        if (camera == null || !Application.isFocused) return false;
        Vector3 p = camera.WorldToScreenPoint(transform.position);
        if (p.z <= 0f) return false;
        float s = FrostUi.S;
        Vector3 m = Input.mousePosition;
        return m.x >= p.x - 8f * s && m.x <= p.x + 190f * s && Mathf.Abs(m.y - p.y) <= 36f * s;
    }
}
