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
            branch = scenarioController.CurrentScenario.branches.Find(
                report => report.branchName == branchName
            );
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

        // Emphasize the key figures when the
        // pointer is on the sign, when a site of this branch is selected, or when all are shown.
        bool expanded = ShowAllDetails || IsHovered() || BranchSelected();
        if (ContentOverride != null)
        {
            label.Content = ContentOverride(branch.branchName, expanded);
            return;
        }

        int estimate = scenarioController.GetBranchEstimate(branch);
        string report = (scenarioController.HasRevisedBranchEstimate(branch) ? "Revised: " : "Report: ") +
            Figure(estimate.ToString(), expanded) + (estimate == 1 ? " survivor" : " survivors");

        if (
            DesignerView.TruthVisible &&
            scenarioController != null &&
            !string.IsNullOrEmpty(branch.rootNodeId)
        )
        {
            report +=
                "  <color=#" + DesignerView.TruthHex + ">(true: " +
                scenarioController.CountRemainingBranchSurvivors(branch.rootNodeId) +
                " left)</color>";
        }

        // Six-round rules: the estimate stays the original number on the branch, so people already
        // rescued are shown beside it. Both sizes show the price of remaining destinations.
        string outlook = "";
        if (scenarioController.Spec != null && scenarioController.Spec.SharedPathPricing)
        {
            CLSR.Simulation.PublicView view = scenarioController.View();
            int rescued = view.Get(branch.rootNodeId)?.RescuedInBranch ?? 0;
            if (rescued > 0) report += " · " + rescued + " rescued";
            var remaining = view.Outlook(branch.rootNodeId);
            if (remaining.AllReached) outlook = "\nAll destinations reached";
            else
            {
                string price = CLSR.Simulation.RoutePricing.FormatPoints(remaining.AveragePrice);
                int space = price.IndexOf(' ');
                outlook = "\nAvg. cost: " + Figure(price.Substring(0, space), expanded) + price.Substring(space);
                if (expanded) outlook += "\n" + remaining.LeavesLeft +
                    (remaining.LeavesLeft == 1 ? " destination left" : " destinations left");
            }
        }

        label.Content =
            "<b>" + branch.branchName.ToUpper() + "</b>\n" + report + outlook;
    }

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
