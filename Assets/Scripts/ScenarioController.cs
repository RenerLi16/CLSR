using System.Collections.Generic;
using CLSR.Simulation;
using UnityEngine;

/// <summary>
/// Loads the authored scenario into the engine-independent
/// <see cref="RescueSimulation"/> and connects it to the scene. The simulation
/// is the single source of truth for rules, hidden values and discovery; the
/// scene nodes only mirror its state for rendering.
/// </summary>
public class ScenarioController : MonoBehaviour
{
    [Header("Scenario")]
    [SerializeField]
    private RescueScenarioData scenario;

    private readonly Dictionary<string, RescueNode> sceneNodes =
        new Dictionary<string, RescueNode>();
    private HashSet<string> publicCaches;

    // The scenario asset as authored. During play the controller works on a
    // copy, so intelligence reports never overwrite the asset itself.
    private RescueScenarioData sourceScenario;

    public RescueScenarioData CurrentScenario
    {
        get { return scenario; }
    }

    public ScenarioSpec Spec { get; private set; }
    /// <summary>True once the scene runs the six-round shared-path rules (<see cref="UseSixRoundRules"/>).</summary>
    public bool UsesSixRoundRules { get; private set; }
    /// <summary>True once the scene runs the four-round standard rules (<see cref="UseFourRoundRules"/>).</summary>
    public bool UsesFourRoundRules { get; private set; }
    /// <summary>The authored map defines the four-round standard run.</summary>
    public bool HasFourRoundRun => (sourceScenario != null ? sourceScenario : scenario)?.fourRoundRun is FourRoundRun run &&
        run.enabled && run.roundGrants != null && run.roundGrants.Count > 0;
    /// <summary>The authored map defines a scored run (V3, or an archived one).</summary>
    public bool HasStandardRun => HasObservationRun || HasFourRoundRun || HasSixRoundRun;
    /// <summary>The authored map holds the scored V3 run (four rounds, no estimate before confirmation).</summary>
    public bool HasObservationRun => (sourceScenario != null ? sourceScenario : scenario)?.observationRun?.IsAuthored == true;
    /// <summary>Why the scored run could not start, for the screen; null when nothing is wrong.</summary>
    public string LoadProblem => loadProblem?.Invoke();
    private System.Func<string> loadProblem;
    /// <summary>The authored map defines a six-round study run.</summary>
    public bool HasSixRoundRun => (sourceScenario != null ? sourceScenario : scenario)?.sixRoundRun is SixRoundRun run &&
        run.enabled && run.roundGrants != null && run.roundGrants.Count > 0;
    public RescueSimulation Simulation { get; private set; }
    public bool IsReady { get; private set; }

    public IReadOnlyList<string> ReleasedRouteReports => Simulation.ReleasedReports;
    public bool HasPendingBranchReports => Simulation.HasPendingBranchReports;

    public bool HasRevisedBranchEstimate(BranchReport branch) => Simulation.HasRevisedEstimate(branch.rootNodeId);

    public int GetBranchEstimate(BranchReport branch)
    {
        BranchReportSpec spec = Spec.FindBranch(branch.rootNodeId);
        return spec != null ? Simulation.BranchEstimate(spec) : branch.reportedSurvivors;
    }

    private void Awake()
    {
        LoadScenario();
    }

    private void LoadScenario()
    {
        IsReady = false;

        if (scenario == null)
        {
            Debug.LogError("No rescue scenario has been assigned.");
            return;
        }

        ScenarioSpec spec = ToSpec(scenario);
        List<string> errors = spec.Validate();
        if (errors.Count > 0)
        {
            foreach (string error in errors) Debug.LogError(error);
            Debug.LogError("Scenario validation failed. Gameplay initialization stopped.");
            return;
        }

        sourceScenario = scenario;
        scenario = Instantiate(sourceScenario);
        scenario.name = sourceScenario.name + " (runtime)";
        Spec = spec;
        Simulation = new RescueSimulation(spec);

        sceneNodes.Clear();

        foreach (RescueNode node in FindObjectsByType<RescueNode>())
        {
            if (sceneNodes.ContainsKey(node.nodeId))
            {
                Debug.LogError("Duplicate node ID: " + node.nodeId);
                continue;
            }

            sceneNodes.Add(node.nodeId, node);
        }

        foreach (RescueNodeDefinition definition in scenario.nodes)
        {
            // Camp is not an ordinary selectable rescue node.
            if (definition.nodeId == ScenarioSpec.CampId)
            {
                continue;
            }

            if (sceneNodes.TryGetValue(definition.nodeId, out RescueNode sceneNode))
            {
                sceneNode.LoadDefinition(definition);
            }
            else
            {
                Debug.LogWarning("No scene node found for ID: " + definition.nodeId);
            }
        }

        Debug.Log("Loaded scenario: " + scenario.scenarioName);
        IsReady = true;
    }

    /// <summary>Converts the authored asset to the engine-independent specification.</summary>
    public static ScenarioSpec ToSpec(RescueScenarioData data)
    {
        var nodes = new List<NodeSpec>();
        foreach (RescueNodeDefinition node in data.nodes)
            nodes.Add(new NodeSpec(node.nodeId, node.parentNodeId, node.depth, node.difficulty,
                node.survivorCount, node.logisticsReward));

        var branches = new List<BranchReportSpec>();
        foreach (BranchReport branch in data.branches)
            branches.Add(new BranchReportSpec(branch.branchName, branch.rootNodeId, branch.reportedSurvivors, branch.note));

        var reports = new List<IntelReportSpec>();
        foreach (IntelligenceReport report in data.intelligenceReports)
        {
            var revisions = new List<EstimateRevisionSpec>();
            foreach (BranchEstimateRevision revision in report.revisedEstimates)
                revisions.Add(new EstimateRevisionSpec(revision.rootNodeId, revision.reportedSurvivors));
            reports.Add(new IntelReportSpec(report.afterDay, report.nodeId, report.newDifficulty, revisions, report.message));
        }

        return new ScenarioSpec(data.scenarioName, data.totalDays, data.totalLogisticsPoints,
            data.dailyDeploymentCap, data.maxExpeditionsPerDay, data.briefing, nodes, branches, reports, data.cumulativeCosts);
    }

    /// <summary>
    /// The authored map under its six-round study rules, or null when the asset defines none.
    /// Nodes, site costs and survivor placements are the authored ones; storage rewards are dropped,
    /// and the run's own grants, briefing, branch notes and reports replace the legacy values.
    /// </summary>
    public static ScenarioSpec ToSixRoundSpec(RescueScenarioData data)
    {
        SixRoundRun run = data != null ? data.sixRoundRun : null;
        if (run == null || !run.enabled || run.roundGrants == null || run.roundGrants.Count == 0) return null;
        ScenarioSpec authored = ToSpec(data);

        var branches = new List<BranchReportSpec>();
        foreach (BranchReportSpec branch in authored.Branches)
        {
            BranchNote note = run.branchNotes?.Find(n => n.rootNodeId == branch.RootId);
            branches.Add(new BranchReportSpec(branch.Name, branch.RootId, branch.ReportedSurvivors,
                note != null ? note.note : branch.Note));
        }

        var reports = new List<IntelReportSpec>();
        foreach (IntelligenceReport report in run.intelligenceReports)
        {
            var revisions = new List<EstimateRevisionSpec>();
            foreach (BranchEstimateRevision revision in report.revisedEstimates)
                revisions.Add(new EstimateRevisionSpec(revision.rootNodeId, revision.reportedSurvivors));
            reports.Add(new IntelReportSpec(report.afterDay, report.nodeId, report.newDifficulty, revisions, report.message));
        }
        return authored.WithSharedRounds(run.roundGrants,
            string.IsNullOrWhiteSpace(run.briefing) ? authored.Briefing : run.briefing, branches, reports);
    }

    /// <summary>The run's balance as the engine-independent definition (keyed by site ID and branch root).</summary>
    public static RunDefinition ToFourRoundDefinition(RescueScenarioData data)
    {
        FourRoundRun run = data != null ? data.fourRoundRun : null;
        if (run == null || !run.enabled) return null;
        var sites = new List<SiteOverride>();
        foreach (SiteBalance site in run.sites ?? new List<SiteBalance>())
            sites.Add(new SiteOverride(site?.nodeId, site?.cost ?? 0, site?.survivors ?? 0));
        var branches = new List<BranchEstimateOverride>();
        foreach (BranchEstimateRevision estimate in run.branchEstimates ?? new List<BranchEstimateRevision>())
        {
            BranchNote note = run.branchNotes?.Find(n => n.rootNodeId == estimate?.rootNodeId);
            branches.Add(new BranchEstimateOverride(estimate?.rootNodeId, estimate?.reportedSurvivors ?? -1, note?.note));
        }
        return new RunDefinition
        {
            RulesetId = string.IsNullOrWhiteSpace(run.rulesetId) ? StudyProtocol.EstimateRuleset : run.rulesetId,
            RoundGrants = new List<int>(run.roundGrants ?? new List<int>()),
            CarryLimit = run.carryLimit,
            TelescopeVerification = run.telescopeVerification,
            Briefing = run.briefing ?? "",
            Sites = sites,
            Branches = branches,
        };
    }

    /// <summary>
    /// The authored terrain under its four-round standard run, or null (with the reasons in
    /// <paramref name="errors"/>) when the asset defines none or the overrides are invalid.
    /// </summary>
    public static ScenarioSpec ToFourRoundSpec(RescueScenarioData data, List<string> errors)
    {
        RunDefinition run = ToFourRoundDefinition(data);
        if (run == null) return null;
        return StandardRun.Build(ToSpec(data), run, errors);
    }

    /// <summary>
    /// The scored run of this map: the board of this game, built on the authored V3 run wherever a four-round run is
    /// authored. Damaged or missing data stops the scene with a reason on screen; it never falls back to another board
    /// or to the archived V2 numbers. Maps with only the
    /// archived six-round run keep that one.
    /// </summary>
    /// <param name="board">The board pinned for this game. Null: the authored source board, V3, which is not the default of new games (<see cref="DevelopmentBoard.Ruleset"/>).</param>
    public bool UseStandardRunRules(string board = null)
    {
        if (UsesFourRoundRules) return true; // the editor preview has already applied its preset
        if (HasObservationRun || HasFourRoundRun)
        {
            CedarBalance authored = (sourceScenario != null ? sourceScenario : scenario).observationRun ?? new CedarBalance();
            return UseFourRoundRules(board == null ? authored : authored.As(board));
        }
        return UseSixRoundRules();
    }

    /// <summary>
    /// Switches this scene to a four-round run (null: the archived V2 fixture) before anything is shown: the run's
    /// own costs, survivor placements, estimates, grants, carry limit and telescope verification
    /// replace the authored values in the simulation, the runtime copy of the map (site visuals,
    /// telescope figures, signs) and the public view. Storage badges retire. The authored asset is
    /// not changed. Invalid overrides or a missing telescope marker stop the scene with an error.
    /// </summary>
    public bool UseFourRoundRules() => UseFourRoundRules(null);

    internal bool UseFourRoundRules(CedarBalance balance)
    {
        if (UsesFourRoundRules) return balance == null || Spec.RulesetId == balance.rulesetId;
        if (!IsReady || UsesSixRoundRules) return false;
        var lookout = TelescopeLookout.Find();
        ScenarioSpec Check(List<string> errors)
        {
            ScenarioSpec checkedSpec = balance == null ? ToFourRoundSpec(sourceScenario, errors)
                : balance.Build(ToSpec(sourceScenario), errors);
            if (checkedSpec == null || !checkedSpec.TelescopeVerification) return checkedSpec;
            if (lookout == null) errors.Add(Loc.T("warning.1620", "The four-round run needs the telescope lookout in this scene."));
            else
                foreach (NodeSpec node in checkedSpec.Nodes)
                    if (node.Id != ScenarioSpec.CampId && lookout.Site(node.Id) == null)
                        errors.Add(Loc.T("warning.marker", "Missing telescope marker for site {0}.", node.Id));
            return checkedSpec;
        }
        var errors = new List<string>();
        ScenarioSpec revised = Check(errors);
        if (revised == null || errors.Count > 0)
        {
            foreach (string error in errors) Debug.LogError("Four-round run: " + error);
            Debug.LogError("Four-round run validation failed. Gameplay initialization stopped.");
            loadProblem = LanguageSettings.InEveryLanguage(() =>
            {
                var found = new List<string>();
                Check(found);
                return Loc.T("warning.1624", "The map data for this game did not load. ") + string.Join(" ", found);
            });
            IsReady = false;
            return false;
        }
        ApplySharedRun(revised, lookout);
        UsesFourRoundRules = true;
        return true;
    }

    /// <summary>True once the training scene runs the guided practice round (<see cref="UsePracticeRules"/>).</summary>
    public bool UsesPracticeRules { get; private set; }

    /// <summary>
    /// Switches the training scene to the guided practice round before anything is shown. It has its
    /// own specification, simulation and runtime copy of the map; the authored asset is not changed
    /// and nothing here is read by the scored scene.
    /// </summary>
    public bool UsePracticeRules()
    {
        if (UsesPracticeRules) return true;
        if (!IsReady || UsesSixRoundRules || UsesFourRoundRules) return false;
        var errors = new List<string>();
        ScenarioSpec practice = PracticeRun.Build(ToSpec(sourceScenario), errors);
        var lookout = TelescopeLookout.Find();
        if (lookout == null) errors.Add(Loc.T("warning.1625", "The tutorial needs the telescope lookout in this scene."));
        else
            foreach (string site in PracticeRun.Looks)
                if (lookout.Site(site) == null) errors.Add(Loc.T("warning.practiceMarker", "Missing tutorial telescope marker for site {0}.", site));
        if (practice == null || errors.Count > 0)
        {
            foreach (string error in errors) Debug.LogError("Practice round: " + error);
            IsReady = false;
            return false;
        }
        scenario.branches = new List<BranchReport>();
        foreach (BranchReportSpec branch in practice.Branches)
            scenario.branches.Add(new BranchReport { branchName = branch.Name, rootNodeId = branch.RootId, reportedSurvivors = branch.ReportedSurvivors, note = "" });
        ApplySharedRun(practice, lookout);
        UsesPracticeRules = true;
        return true;
    }

    /// <summary>The simulation, the runtime copy of the map and the scene sites all take the run's values.</summary>
    private void ApplySharedRun(ScenarioSpec revised, TelescopeLookout lookout)
    {
        UseDerivedRules(revised);
        if (lookout != null)
        {
            var sites = new HashSet<string>();
            foreach (TelescopeSite site in lookout.sites)
                if (site != null && !string.IsNullOrEmpty(site.nodeId)) sites.Add(site.nodeId);
            Simulation.TelescopeSites = sites;
        }

        scenario.totalDays = revised.TotalDays;
        scenario.totalLogisticsPoints = revised.TotalPoints;
        scenario.dailyDeploymentCap = revised.DailyCap;
        scenario.maxExpeditionsPerDay = revised.MaxExpeditions;
        scenario.briefing = revised.Briefing;
        foreach (BranchReport branch in scenario.branches)
        {
            BranchReportSpec spec = revised.FindBranch(branch.rootNodeId);
            if (spec == null) continue;
            branch.branchName = spec.Name; // the name players see
            branch.note = spec.Note;
            branch.reportedSurvivors = Mathf.Max(0, spec.ReportedSurvivors); // never read while the total is unknown
        }
        scenario.intelligenceReports = new List<IntelligenceReport>();
        foreach (RescueNodeDefinition node in scenario.nodes)
        {
            NodeSpec spec = revised.Get(node.nodeId);
            if (spec == null) continue;
            node.difficulty = spec.Difficulty;
            node.survivorCount = spec.Survivors;
            node.logisticsReward = 0;
            node.truthNote = "HERE " + spec.Survivors;
            if (sceneNodes.TryGetValue(node.nodeId, out RescueNode sceneNode)) sceneNode.LoadDefinition(node);
        }

        foreach (StorageCampMarker marker in FindObjectsByType<StorageCampMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            marker.Retire();
        publicCaches = null;
    }

    /// <summary>
    /// Switches this scene to the six-round study rules: the shared-path simulation, and a runtime
    /// copy of the map whose public text matches them (no storage reward, cache marker or tag, the
    /// run's briefing, branch notes and reports). The authored asset is not changed, and the next
    /// scene load starts from the authored rules again. Call RescueGameController.RestartGame
    /// afterwards if the game has already started.
    /// </summary>
    public bool UseSixRoundRules()
    {
        if (UsesSixRoundRules) return true;
        if (!IsReady || UsesFourRoundRules) return false;
        ScenarioSpec revised = ToSixRoundSpec(sourceScenario);
        if (revised == null) return false;
        UseDerivedRules(revised);
        UsesSixRoundRules = true;

        SixRoundRun run = sourceScenario.sixRoundRun;
        scenario.totalDays = revised.TotalDays;
        scenario.totalLogisticsPoints = revised.TotalPoints;
        scenario.dailyDeploymentCap = revised.DailyCap;
        scenario.maxExpeditionsPerDay = revised.MaxExpeditions;
        scenario.briefing = revised.Briefing;
        foreach (BranchReport branch in scenario.branches)
            branch.note = revised.FindBranch(branch.rootNodeId)?.Note ?? branch.note;
        scenario.intelligenceReports = new List<IntelligenceReport>(run.intelligenceReports);
        foreach (RescueNodeDefinition node in scenario.nodes)
            node.logisticsReward = 0;

        // The searchable site stays; its supply badge and tag go, so nothing promises a delivery.
        foreach (StorageCampMarker marker in FindObjectsByType<StorageCampMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            marker.Retire();
        publicCaches = null;
        return true;
    }

    /// <summary>
    /// Runs the scene on a derived specification instead of the authored one (the v16 alternative
    /// mode: its own pool, no day-1 report). The authored asset and the standard modes are untouched;
    /// the next scene load builds the authored rules again. Call RescueGameController.RestartGame after.
    /// </summary>
    public void UseDerivedRules(ScenarioSpec derived)
    {
        if (derived == null) throw new System.ArgumentNullException(nameof(derived));
        List<string> errors = derived.Validate();
        if (errors.Count > 0) throw new System.ArgumentException(string.Join("; ", errors));
        Spec = derived;
        Simulation = new RescueSimulation(derived);
    }

    // ----- What the player is allowed to know -----
    //
    // DIFF  is revealed once any expedition reaches the node, whether it got
    //       past or was blocked there. A blocked team reveals nothing else.
    // HERE and BEYOND are revealed only once a team has passed the node.
    // Passing a junction also reveals a separate aggregate for each immediate
    // child branch; it does not reveal an unreached child's HERE or DIFF.
    // All of this is computed by PublicView; UI and AI payloads read View().

    /// <summary>Storage camps announced on this map (their markers are visible).</summary>
    public ICollection<string> PublicCacheIds
    {
        get
        {
            if (publicCaches == null)
            {
                publicCaches = new HashSet<string>();
                foreach (StorageCampMarker marker in FindObjectsByType<StorageCampMarker>(FindObjectsSortMode.None))
                    if (marker.isActiveAndEnabled) publicCaches.Add(marker.NodeId);
            }
            return publicCaches;
        }
    }

    /// <summary>The runtime branch behind a scene sign, which is placed under the branch's authored name.</summary>
    public BranchReport BranchOfSign(string authoredName)
    {
        BranchReport authored = (sourceScenario != null ? sourceScenario : scenario)?.branches.Find(b => b.branchName == authoredName);
        return authored == null ? null : scenario.branches.Find(b => b.rootNodeId == authored.rootNodeId);
    }

    /// <summary>
    /// The public board of a three-device game, as the room service sent it. While it is set, every question about the state
    /// of the map is answered from it and the local simulation of the scored map stays unused.
    /// </summary>
    private PublicView online;

    internal void ShowOnline(PublicView view)
    {
        online = view;
        foreach (PublicNode node in view.Nodes)
        {
            if (!node.IsReached || !sceneNodes.TryGetValue(node.Id, out RescueNode sceneNode)) continue;
            if (!sceneNode.reached) sceneNode.RevealEncounter(true);
            if (!sceneNode.survivorsRescued) sceneNode.MarkSurvivorsRescued();
        }
    }

    /// <summary>The player-visible state. Everything participant-facing should read this.</summary>
    public PublicView View() => online ?? Simulation.View(PublicCacheIds);

    /// <summary>An expedition has reached this site. Camp counts as reached.</summary>
    public bool IsReached(string nodeId) => online == null ? Simulation.IsReached(nodeId) : nodeId == ScenarioSpec.CampId ? Simulation.IsReached(nodeId) : online.Get(nodeId)?.IsReached == true;

    public int? FrontierSiteCost(string nodeId) => online == null ? Simulation.FrontierSiteCost(nodeId) : null;

    /// <summary>Why the telescope cannot look at a site now, by the round's committed public map.</summary>
    public ObservationError CheckObservable(string nodeId) => online == null ? Simulation.CheckObservable(nodeId) : CLSR.Online.OnlineBoard.CheckObservable(online, nodeId);

    public bool AnyObservable
    {
        get
        {
            if (online == null) return Simulation.ObservableSites().Count > 0;
            foreach (PublicNode node in online.Nodes) if (CheckObservable(node.Id) == ObservationError.None) return true;
            return false;
        }
    }

    public PublicNode GetPublicNode(string nodeId) => View().Get(nodeId);

    public bool IsDifficultyKnown(string nodeId) => online == null ? Simulation.IsExplored(nodeId) : online.Get(nodeId)?.IsReached == true;

    public bool AreSurvivorCountsKnown(string nodeId) => IsReached(nodeId);

    public bool TryGetDiscoveredBranchCount(string nodeId, out int remaining)
    {
        PublicNode node = GetPublicNode(nodeId);
        remaining = node?.KnownBranchRemaining ?? 0;
        // Keep the original meaning: a count discovered by passing the parent junction.
        return node != null && node.KnownBranchRemaining.HasValue && IsReached(node.ParentId);
    }

    // ----- Ground truth: designer view, scoring and legacy prototype only -----

    public int CountBranchSurvivors(string rootNodeId)
    {
        NodeSpec node = Spec.Get(rootNodeId);
        if (node == null) return 0;
        int total = node.Survivors;
        foreach (string child in Spec.ChildrenOf(rootNodeId)) total += CountBranchSurvivors(child);
        return total;
    }

    public int CountRemainingBranchSurvivors(string rootNodeId) => Simulation.RemainingInSubtree(rootNodeId);

    /// <summary>Survivors still waiting at this node itself.</summary>
    public int CountRemainingHere(string nodeId) => Simulation.RemainingHere(nodeId);

    /// <summary>Survivors still waiting further along the branch past this node.</summary>
    public int CountRemainingBeyond(string nodeId) => Simulation.RemainingBeyond(nodeId);

    public int CountTotalSurvivors() => Spec.TotalSurvivors;

    public RescueNodeDefinition GetDefinition(string nodeId)
    {
        return scenario.nodes.Find(node => node.nodeId == nodeId);
    }

    public bool TryGetSceneNode(string nodeId, out RescueNode sceneNode)
    {
        return sceneNodes.TryGetValue(nodeId, out sceneNode);
    }

    public List<RescueNodeDefinition> GetPathFromCamp(string targetNodeId)
    {
        var path = new List<RescueNodeDefinition>();
        foreach (NodeSpec node in Spec.PathFromCamp(targetNodeId))
            path.Add(GetDefinition(node.Id));
        return path;
    }

    /// <summary>Copies the simulation's discovery state and current thresholds to the scene.</summary>
    public void SyncSceneFromSimulation()
    {
        foreach (RescueNodeDefinition definition in scenario.nodes)
        {
            string id = definition.nodeId;
            int current = Simulation.CurrentDifficulty(id);
            definition.difficulty = current;
            if (!sceneNodes.TryGetValue(id, out RescueNode sceneNode)) continue;

            sceneNode.difficulty = current;
            if (Simulation.IsExplored(id) &&
                (!sceneNode.explored || sceneNode.reached != Simulation.IsReached(id)))
                sceneNode.RevealEncounter(Simulation.IsReached(id));
            if (Simulation.IsRescued(id) && !sceneNode.survivorsRescued)
                sceneNode.MarkSurvivorsRescued();
        }
    }

    /// <summary>Restores scene visuals after the simulation has been reset.</summary>
    public void ResetSceneNodes()
    {
        foreach (RescueNodeDefinition definition in scenario.nodes)
        {
            // The rules in force (authored, six- or four-round) define the starting cost.
            NodeSpec original = Spec.Get(definition.nodeId);

            if (original != null)
            {
                definition.difficulty = original.Difficulty;
            }

            if (sceneNodes.TryGetValue(definition.nodeId, out RescueNode sceneNode))
            {
                sceneNode.difficulty = definition.difficulty;
            }
        }

        foreach (RescueNode sceneNode in sceneNodes.Values)
        {
            sceneNode.ResetDiscovery();
        }
    }

    public IEnumerable<string> PendingBranchReportMessages(bool forReading = false) => Simulation.PendingBranchReportMessages(forReading);

    public void AcknowledgeBranchReports() => Simulation.AcknowledgeBranchReports();
}
