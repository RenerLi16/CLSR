using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(
    fileName = "NewRescueScenario",
    menuName = "Cascade Lab/Rescue Scenario"
)]
public class RescueScenarioData : ScriptableObject
{
    [Header("Scenario Settings")]
    public string scenarioName = "Mountain Search";
    public int totalDays = 3;

    [Header("Logistics")]
    [Tooltip("Spend the local crossing cost at every site along the route.")]
    public bool cumulativeCosts;

    [Tooltip("Logistics points available for the whole scenario. Deployed points are spent permanently.")]
    [Min(0)]
    public int totalLogisticsPoints = 9;

    [Tooltip("Most logistics points that can be deployed in a single day.")]
    [Min(1)]
    public int dailyDeploymentCap = 4;

    [Tooltip("Most expeditions (separate destinations) that can be launched in a single day.")]
    [Min(1)]
    public int maxExpeditionsPerDay = 2;

    [Header("Briefing")]
    [Tooltip("Shown in the LAST SEARCH box before the first search.")]
    [TextArea(2, 4)]
    public string briefing;

    [Tooltip("Public reports shown above each branch. Reported counts may differ from the truth.")]
    public List<BranchReport> branches = new List<BranchReport>();

    [Tooltip("Reports released between days. They can revise a branch estimate or, for legacy maps, a route difficulty.")]
    public List<IntelligenceReport> intelligenceReports = new List<IntelligenceReport>();

    [Header("Six-round study run (archived)")]
    [Tooltip("The earlier six-round shared-path run, kept for archived comparisons. The standard run " +
        "uses the four-round run below whenever it is enabled.")]
    public SixRoundRun sixRoundRun = new SixRoundRun();

    [Header("Four-round run with estimates, V2 (archived)")]
    [Tooltip("The earlier four-round run with public branch estimates. Kept as a readable fixture. " +
        "No participant screen loads it.")]
    public FourRoundRun fourRoundRun = new FourRoundRun();

    [Header("Four-round study run, V3 (standard)")]
    [Tooltip("The scored run on this map. Imported from Tools/MapBalance/CedarFour/V3/preset.json " +
        "(Tools > CLSR Modes > Import Cedar V3 Preset); do not edit it by hand.")]
    public CLSR.Simulation.CedarBalance observationRun = new CLSR.Simulation.CedarBalance();

    [Header("Hidden Map Data")]
    public List<RescueNodeDefinition> nodes =
        new List<RescueNodeDefinition>();
}

/// <summary>
/// The revised study run on this terrain: the same nodes, site costs and survivors, with joint
/// destination pricing, one point grant at the start of each round and its own public text.
/// </summary>
[Serializable]
public class SixRoundRun
{
    public bool enabled;

    [Tooltip("Points granted at the start of each round, round 1 first. The count sets the number of rounds.")]
    public List<int> roundGrants = new List<int>();

    [TextArea(2, 4)]
    public string briefing;

    [Tooltip("Replaces the sign note of each named branch in this run.")]
    public List<BranchNote> branchNotes = new List<BranchNote>();

    [Tooltip("Reports for this run (replace the legacy list).")]
    public List<IntelligenceReport> intelligenceReports = new List<IntelligenceReport>();
}

/// <summary>
/// The archived four-round run with estimates (V2): its own grants, carry limit, site costs, survivor placements and
/// initial branch estimates, keyed by site ID and branch root, plus telescope verification.
/// Generated from Tools/MapBalance/CedarFour/balanced.json by the Editor importer; the text fields
/// (briefing, branch notes) are authored here.
/// </summary>
[Serializable]
public class FourRoundRun
{
    public bool enabled;

    [Tooltip("Recorded in research logs to tell this ruleset from archived runs.")]
    public string rulesetId = CLSR.Simulation.StudyProtocol.EstimateRuleset;

    [Tooltip("Name of the imported designer preset.")]
    public string presetName;

    [Tooltip("Points granted at the start of each round, round 1 first.")]
    public List<int> roundGrants = new List<int>();

    [Tooltip("Most unspent points banked into the next round; the rest expire.")]
    [Min(0)]
    public int carryLimit = 2;

    [Tooltip("Distinct telescope sightings confirm a branch total once a strict majority of its sites is seen.")]
    public bool telescopeVerification = true;

    [TextArea(2, 4)]
    public string briefing;

    [Tooltip("Replaces the sign note of each named branch in this run.")]
    public List<BranchNote> branchNotes = new List<BranchNote>();

    [Tooltip("Initial public estimate of each branch (imported).")]
    public List<BranchEstimateRevision> branchEstimates = new List<BranchEstimateRevision>();

    [Tooltip("LP cost and people at every site (imported).")]
    public List<SiteBalance> sites = new List<SiteBalance>();
}

[Serializable]
public class SiteBalance
{
    public string nodeId;

    [Min(0)]
    public int cost;

    [Min(0)]
    public int survivors;
}

[Serializable]
public class BranchNote
{
    public string rootNodeId;
    public string note;
}

[Serializable]
public class BranchReport
{
    public string branchName;

    [Tooltip("First node of the branch; used to show the true count in Designer truth view.")]
    public string rootNodeId;

    [Tooltip("Survivor count the public report claims for this branch.")]
    [Min(0)]
    public int reportedSurvivors;

    [Tooltip("Second line of the sign, e.g. \"Storage +3 · access estimate 3–4\".")]
    public string note;
}

[Serializable]
public class IntelligenceReport
{
    [Tooltip("The report arrives at the start of the day after this one.")]
    [Min(1)]
    public int afterDay = 2;

    public string nodeId;

    [Min(0)]
    public int newDifficulty;

    public List<BranchEstimateRevision> revisedEstimates = new List<BranchEstimateRevision>();

    [TextArea(2, 4)]
    public string message;
}

[Serializable]
public class BranchEstimateRevision
{
    public string rootNodeId;

    [Min(0)]
    public int reportedSurvivors;
}

[Serializable]
public class RescueNodeDefinition
{
    public string nodeId;
    public string parentNodeId;

    [Min(0)]
    public int depth;

    [Tooltip("Number of logistics points an expedition needs to pass this location.")]
    [Min(0)]
    public int difficulty;

    [Tooltip("Number of survivors located directly at this node.")]
    [Min(0)]
    public int survivorCount;

    [Tooltip("Storage camp reward: logistics points granted the day after a team first passes this node.")]
    [Min(0)]
    public int logisticsReward;

    [Header("Explanations")]
    [Tooltip("Player view: what players know about this node at the start.")]
    [TextArea(2, 4)]
    public string playerNote;

    [Tooltip("Designer truth: what is actually there.")]
    [TextArea(2, 4)]
    public string truthNote;
}
