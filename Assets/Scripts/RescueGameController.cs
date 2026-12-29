using System;
using System.Collections.Generic;
using CLSR.Simulation;
using UnityEngine;

/// <summary>
/// Scene-facing wrapper around <see cref="RescueSimulation"/>. It keeps the
/// draft plan for the legacy prototype panel, submits plans to the simulation,
/// mirrors the result to the scene and formats the day summary. It contains no
/// rules of its own: legality and resolution live in the simulation.
/// </summary>
public class RescueGameController : MonoBehaviour
{
    private static string StartingSummary =>
        Loc.T("rescue.1303", "Select destinations and assign LP.");
    private static string SharedStartingSummary =>
        Loc.T("rescue.1304", "Select destinations on the map. The plan's LP total updates as you add or remove them.");

    [Header("Required Components")]
    [SerializeField]
    private ScenarioController scenarioController;

    [SerializeField]
    private List<ExpeditionAssignment> plannedAssignments =
        new List<ExpeditionAssignment>();

    [SerializeField]
    private List<ExpeditionResult> lastDayResults =
        new List<ExpeditionResult>();

    /// <summary>Raised after every resolved day, before the summary is shown.</summary>
    public event Action<DayOutcome> DayResolved;

    private Func<string> summary = () => StartingSummary;
    /// <summary>The last result in words, in the language on screen.</summary>
    public string LastDaySummary => summary();

    public DayOutcome LastOutcome { get; private set; }

    private RescueSimulation Sim
    {
        get
        {
            if (scenarioController == null) scenarioController = GetComponent<ScenarioController>();
            return scenarioController.Simulation;
        }
    }

    /// <summary>The public figures of a three-device game. While they are set, nothing here reads or changes the simulation.</summary>
    private CLSR.Online.WireBoard online;

    internal void ShowOnline(CLSR.Online.WireBoard board, DayOutcome outcome)
    {
        online = board;
        if (outcome != null) LastOutcome = outcome;
    }

    public int CurrentDay => online != null ? online.round : Sim.Day;

    public int TotalDays => Sim.Scenario.TotalDays;

    public int TotalLogisticsGranted => Sim.PointsGranted;

    /// <summary>Points still available to plan with (pool minus today's plan).</summary>
    public int LogisticsRemaining => online != null ? online.pool : Sim.Pool - PointsPlannedToday;

    public int PendingLogistics => Sim.PendingPoints;

    public int PointsPlannedToday
    {
        get
        {
            int total = 0;

            foreach (ExpeditionAssignment assignment in plannedAssignments)
            {
                total += assignment.assignedGroups;
            }

            return total;
        }
    }

    public int DailyDeploymentCap => Sim.Scenario.DailyCap;

    public int ExpeditionsPlannedToday => plannedAssignments.Count;

    public int MaxExpeditionsPerDay => Sim.Scenario.MaxExpeditions;

    public IReadOnlyList<ExpeditionAssignment> PlannedAssignments => plannedAssignments;

    public int TotalRescued => online != null ? online.rescued : Sim.TotalRescued;

    /// <summary>
    /// The true scenario total. Hidden information: show it to participants
    /// only once the scenario has ended (use PublicView.FinalTotalSurvivors).
    /// </summary>
    public int TotalSurvivors => Sim.Scenario.TotalSurvivors;

    public bool GameOver => online != null ? online.over : Sim.GameOver;

    private void Start()
    {
        if (scenarioController == null)
        {
            scenarioController = GetComponent<ScenarioController>();
        }

        if (
            scenarioController == null ||
            scenarioController.CurrentScenario == null ||
            !scenarioController.IsReady
        )
        {
            Debug.LogError("RescueGameController requires a valid ScenarioController.");
            enabled = false;
            return;
        }

        ResetState();
    }

    public void AddGroupToSelectedNode()
    {
        RescueNode selectedNode = GetSelectedNodeForPlanning();

        if (selectedNode == null)
        {
            return;
        }

        if (LogisticsRemaining <= 0)
        {
            Debug.LogWarning("No logistics points remain.");
            return;
        }

        if (PointsPlannedToday >= DailyDeploymentCap)
        {
            Debug.LogWarning(
                "Daily cap reached: at most " + DailyDeploymentCap +
                " logistics points can be deployed per day."
            );
            return;
        }

        ExpeditionAssignment assignment =
            FindAssignment(selectedNode.nodeId);

        if (assignment == null)
        {
            if (plannedAssignments.Count >= MaxExpeditionsPerDay)
            {
                Debug.LogWarning(
                    "At most " + MaxExpeditionsPerDay +
                    " expeditions can be launched per day."
                );
                return;
            }

            assignment = new ExpeditionAssignment
            {
                targetNodeId = selectedNode.nodeId,
                assignedGroups = 0
            };
            plannedAssignments.Add(assignment);
        }

        assignment.assignedGroups++;
        PrintCurrentState();
    }

    public void RemoveGroupFromSelectedNode()
    {
        RescueNode selectedNode = GetSelectedNodeForPlanning();

        if (selectedNode == null)
        {
            return;
        }

        ExpeditionAssignment assignment =
            FindAssignment(selectedNode.nodeId);

        if (assignment == null || assignment.assignedGroups <= 0)
        {
            Debug.LogWarning(
                "No logistics points are assigned to " + selectedNode.nodeId + "."
            );
            return;
        }

        assignment.assignedGroups--;

        if (assignment.assignedGroups == 0)
        {
            plannedAssignments.Remove(assignment);
        }

        PrintCurrentState();
    }

    public void ClearPlan()
    {
        if (GameOver)
        {
            return;
        }

        plannedAssignments.Clear();
        PrintCurrentState();
    }

    public static List<Leg> ToLegs(IEnumerable<ExpeditionAssignment> plan)
    {
        var legs = new List<Leg>();
        if (plan == null) return legs;
        foreach (ExpeditionAssignment trip in plan)
            legs.Add(new Leg(trip.targetNodeId, trip.assignedGroups));
        return legs;
    }

    /// <summary>Checks a plan against the simulation's rules without changing anything.</summary>
    public PlanError ValidatePlan(IEnumerable<ExpeditionAssignment> plan) => Sim.Validate(ToLegs(plan));

    // The study screens draft plans without touching the simulation. Only the
    // final team plan reaches the engine, after all pre-outcome forms are closed.
    public bool TrySetPlan(IReadOnlyList<ExpeditionAssignment> plan)
    {
        if (online != null || ValidatePlan(plan) != PlanError.None)
            return false;

        plannedAssignments.Clear();
        foreach (var trip in plan)
            plannedAssignments.Add(new ExpeditionAssignment
            {
                targetNodeId = trip.targetNodeId,
                assignedGroups = trip.assignedGroups
            });
        return true;
    }

    /// <summary>
    /// Launches today's expeditions (an empty plan simply ends the day),
    /// spends the deployed points and advances to the next day.
    /// </summary>
    public void ConfirmPlan() => Confirm(null);

    /// <summary>
    /// Confirms the plan set by <see cref="TrySetPlan"/> for <paramref name="expectedRound"/> only.
    /// Returns false (and changes nothing) if that round has already been resolved, so a repeated
    /// confirmation can never resolve, charge or grant a second round.
    /// </summary>
    public bool ConfirmPlan(int expectedRound) => Confirm(expectedRound);

    private bool Confirm(int? expectedRound)
    {
        if (online != null || Sim.HasPendingBranchReports)
            return false;

        if (GameOver)
        {
            Debug.LogWarning("The search has already ended.");
            return false;
        }

        DayOutcome outcome = Sim.Submit(ToLegs(plannedAssignments), expectedRound);
        if (outcome == null)
        {
            Debug.LogWarning(expectedRound.HasValue && expectedRound.Value != Sim.Day
                ? "Plan ignored: round " + expectedRound.Value + " has already been dispatched."
                : "Plan rejected: " + Sim.Validate(ToLegs(plannedAssignments)));
            return false;
        }

        plannedAssignments.Clear();
        LastOutcome = outcome;
        lastDayResults.Clear();
        foreach (ExpeditionOutcome expedition in outcome.Expeditions)
            lastDayResults.Add(ExpeditionResult.From(expedition));

        scenarioController.SyncSceneFromSimulation();
        bool shared = scenarioController.Spec.SharedPathPricing;
        bool cumulative = scenarioController.Spec.CumulativeCosts, limited = scenarioController.Spec.LimitedCarry;
        int rescued = TotalRescued, everyone = TotalSurvivors, pool = Sim.Pool; // as they are now: the summary is still read when the next round has moved them
        summary = LanguageSettings.InEveryLanguage(() => Summarize(outcome, shared, cumulative, limited, rescued, everyone, pool));
        Debug.Log((shared ? "Round " : "Day ") + outcome.Day + " result: " + LastDaySummary);

        PrintCurrentState();
        DayResolved?.Invoke(outcome);
        return true;
    }

    /// <summary>One resolved round or day in words, with the figures of that moment.</summary>
    private static string Summarize(DayOutcome outcome, bool shared, bool cumulative, bool limited, int rescued, int everyone, int pool)
    {
        string text = shared ? BuildRoundSummary(outcome) : BuildDaySummary(outcome, cumulative);

        if (outcome.GameOver)
        {
            text +=
                Loc.T("result.complete", " Search complete: {0} of {1} survivors rescued.", rescued, everyone) +
                (shared && outcome.UnusedAtEnd > 0
                    ? Loc.T("result.unused", " {0} unused.", RoutePricing.FormatPoints(outcome.UnusedAtEnd)) : "");
        }
        else
        {
            foreach (string report in outcome.RouteReports)
                text += Loc.T("rescue.1321", "\n<b>Intelligence report:</b> ") + Loc.Authored(report);

            string opening = Loc.T("result.opens", "Round {0} opens with +{1}: balance {2} LP.", outcome.Day + 1, RoutePricing.FormatPoints(outcome.PointsGranted), pool);
            if (outcome.PointsGranted > 0 && limited)
            {
                text +=
                    Loc.T("result.carried", "\n{0} unspent LP carried over", outcome.PointsCarried) +
                    (outcome.PointsExpired > 0 ? Loc.T("result.expired", ", {0} LP expired", outcome.PointsExpired) : "") + Loc.T("list.period", ". ") + opening;
            }
            else if (outcome.PointsGranted > 0)
            {
                text +=
                    "\n" + opening;
            }

            if (outcome.PointsArrived > 0)
            {
                text +=
                    Loc.T("result.arrived", "\n+{0} LP arrived from storage camps.", outcome.PointsArrived);
            }
        }

        return text;
    }

    public void RestartGame()
    {
        ResetState();
        scenarioController.ResetSceneNodes();

        if (NodeSelectionManager.Instance != null)
        {
            NodeSelectionManager.Instance.ClearSelection();
        }
    }

    public bool IsStorageCampClaimed(string nodeId) => Sim.IsCacheClaimed(nodeId);

    public int GetAssignedGroups(string nodeId)
    {
        ExpeditionAssignment assignment = FindAssignment(nodeId);
        return assignment == null ? 0 : assignment.assignedGroups;
    }

    private void ResetState()
    {
        Sim.Reset();
        plannedAssignments.Clear();
        lastDayResults.Clear();
        LastOutcome = null;
        bool sharedStart = Sim.Scenario.SharedPathPricing;
        string briefing = scenarioController.CurrentScenario.briefing;
        summary = () => (sharedStart ? SharedStartingSummary : StartingSummary) + (string.IsNullOrWhiteSpace(briefing) ? "" : "\n" + Loc.Authored(briefing));

        PrintCurrentState();
    }

    private RescueNode GetSelectedNodeForPlanning()
    {
        if (GameOver)
        {
            Debug.LogWarning("The search has already ended.");
            return null;
        }

        if (NodeSelectionManager.Instance == null)
        {
            Debug.LogWarning("Node selection is unavailable.");
            return null;
        }

        RescueNode selectedNode = NodeSelectionManager.Instance.SelectedNode;

        if (selectedNode == null)
        {
            Debug.LogWarning("Select a destination first.");
        }

        return selectedNode;
    }

    private ExpeditionAssignment FindAssignment(string nodeId)
    {
        return plannedAssignments.Find(
            assignment => assignment.targetNodeId == nodeId
        );
    }

    /// <summary>
    /// One joint result for a shared-path round: the charge, then every dispatch with the sites it
    /// reached first and anyone rescued there. Revisits are reported as free and finding no one new.
    /// </summary>
    public static string BuildRoundSummary(DayOutcome outcome)
    {
        if (outcome.Expeditions.Count == 0)
            return outcome.GameOver ? Loc.T("rescue.1333", "No teams were sent in the last round.") :
                outcome.PointsExpired > 0 || outcome.PointsCarried < outcome.BalanceAfterDispatch
                    ? Loc.T("rescue.1334", "No teams were sent.")
                    : Loc.T("rescue.1335", "No teams were sent. The balance carries over.");

        var lines = new List<string>
        {
            Loc.T("result.dispatched", "{0} dispatched with {1}; balance after dispatch {2} LP.", 
                outcome.Expeditions.Count == 1 ? Loc.T("rescue.1336", "1 team") : Loc.T("result.teams", "{0} teams", outcome.Expeditions.Count), 
                RoutePricing.FormatPoints(outcome.PointsSpent), outcome.BalanceAfterDispatch)
        };
        foreach (ExpeditionOutcome result in outcome.Expeditions)
        {
            string line = "• " + Loc.Authored(result.Target) + Loc.T("list.colon", ": ");
            if (result.Revisit)
                line += Loc.T("rescue.1340", "already reached; no LP needed, no one new found.");
            else
            {
                line += Loc.T("result.reached", "reached {0} ({1})", Loc.Joined(System.Linq.Enumerable.Select(result.NewSites, Loc.Authored)), RoutePricing.FormatPoints(result.Points));
                line += result.Rescued == 0 ? Loc.T("rescue.1344", ", no one found.") : result.Rescued == 1
                    ? Loc.T("result.rescued.one", ", rescued 1 person.") : Loc.T("result.rescued.many", ", rescued {0} people.", result.Rescued);
            }
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    public static string BuildDaySummary(DayOutcome outcome, bool cumulativeCosts = false)
    {
        if (outcome.Expeditions.Count == 0)
        {
            return Loc.T("rescue.1345", "No expeditions were launched.");
        }

        List<string> summaries = new List<string>();

        foreach (ExpeditionOutcome result in outcome.Expeditions)
        {
            string team = Loc.T("result.team", "Team of {0}", RoutePricing.FormatPoints(result.Points)), target = Loc.Authored(result.Target);

            if (!string.IsNullOrEmpty(result.StoppedAt))
            {
                summaries.Add(
                    (cumulativeCosts
                        ? Loc.T("result.short", "{0} heading to {1} stopped at {2}; short by {3} LP to pass.", team, target, Loc.Authored(result.StoppedAt), result.RequiredPoints)
                        : Loc.T("result.needs", "{0} heading to {1} stopped at {2}; it needs {3} LP to pass.", team, target, Loc.Authored(result.StoppedAt), result.RequiredPoints)) +
                    (result.Rescued > 0
                        ? Loc.T("result.onTheWay", " Rescued {0} on the way.", result.Rescued)
                        : "")
                );
            }
            else if (result.Rescued > 0)
            {
                summaries.Add(
                    result.Rescued == 1
                        ? Loc.T("result.arrive.one", "{0} reached {1} and rescued {2} survivor.", team, target, result.Rescued)
                        : Loc.T("result.arrive.many", "{0} reached {1} and rescued {2} survivors.", team, target, result.Rescued)
                );
            }
            else
            {
                summaries.Add(
                    Loc.T("result.none", "{0} reached {1}. No new survivors found.", team, target)
                );
            }

            if (result.PointsEarned > 0)
            {
                summaries.Add(
                    Loc.T("result.supply", "Storage camp secured: +{0} LP tomorrow.", result.PointsEarned)
                );
            }
        }

        return string.Join(Loc.T("list.sentence", " "), summaries);
    }

    private void PrintCurrentState()
    {
        if (Sim.Scenario.SharedPathPricing)
        {
            Debug.Log("Round " + CurrentDay + " of " + TotalDays + " | Balance: " + Sim.Pool +
                (Sim.NextGrant > 0 ? " | Next round: +" + Sim.NextGrant : ""));
            return;
        }
        Debug.Log(
            "Day " + CurrentDay +
            " | Logistics left: " + LogisticsRemaining +
            " | Planned today: " + PointsPlannedToday + "/" + DailyDeploymentCap +
            " | Expeditions: " + ExpeditionsPlannedToday + "/" + MaxExpeditionsPerDay +
            (PendingLogistics > 0 ? " | Arriving tomorrow: " + PendingLogistics : "")
        );
    }
}

[Serializable]
public class ExpeditionAssignment
{
    public string targetNodeId;

    [Tooltip("Logistics points deployed on this expedition.")]
    public int assignedGroups;
}

[Serializable]
public class ExpeditionResult
{
    public string targetNodeId;
    public int assignedGroups;
    public bool reachedTarget;
    public bool invalidRoute;
    public string stoppedAtNodeId;
    public int requiredGroups;
    public int rescuedSurvivors;
    public int logisticsEarned;
    public List<string> encounteredNodeIds = new List<string>();
    public List<string> reachedNodeIds = new List<string>();
    public List<string> cacheNodeIds = new List<string>();

    public static ExpeditionResult From(ExpeditionOutcome outcome)
    {
        var result = new ExpeditionResult
        {
            targetNodeId = outcome.Target,
            assignedGroups = outcome.Points,
            reachedTarget = outcome.ReachedTarget,
            stoppedAtNodeId = outcome.StoppedAt,
            requiredGroups = outcome.RequiredPoints,
            rescuedSurvivors = outcome.Rescued,
            logisticsEarned = outcome.PointsEarned,
        };
        result.encounteredNodeIds.AddRange(outcome.Encountered);
        result.reachedNodeIds.AddRange(outcome.Reached);
        result.cacheNodeIds.AddRange(outcome.Caches);
        return result;
    }
}
