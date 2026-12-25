using System;
using System.Collections.Generic;

namespace CLSR.Simulation
{
    /// <summary>One expedition in a daily plan.</summary>
    public readonly struct Leg
    {
        public Leg(string target, int points)
        {
            Target = target;
            Points = points;
        }

        public string Target { get; }
        public int Points { get; }

        public override string ToString() => Points + " LP to " + Target;
    }

    public enum PlanError
    {
        None,
        GameOver,
        PendingBranchReports,
        TooManyExpeditions,
        NonPositivePoints,
        DuplicateTarget,
        UnknownTarget,
        OverDailyCap,
        OverPool,
        /// <summary>The plan was confirmed for a round that has already been resolved.</summary>
        StaleRound,
    }

    public sealed class ExpeditionOutcome
    {
        public string Target;
        public int Points;
        public bool ReachedTarget;
        /// <summary>Node whose threshold stopped the team, or null.</summary>
        public string StoppedAt;
        /// <summary>Extra points needed at a blocked crossing, or the absolute threshold on legacy maps.</summary>
        public int RequiredPoints;
        public int Rescued;
        public int PointsEarned;
        public readonly List<string> Encountered = new List<string>();
        public readonly List<string> Reached = new List<string>();
        public readonly List<string> RescuedAt = new List<string>();
        public readonly List<string> Caches = new List<string>();
        /// <summary>Shared-path rounds: sites this dispatch reached for the first time (and paid for).</summary>
        public readonly List<string> NewSites = new List<string>();
        /// <summary>Shared-path rounds: the dispatch only crossed ground already reached.</summary>
        public bool Revisit => ReachedTarget && NewSites.Count == 0;
    }

    public sealed class DayOutcome
    {
        public int Day;
        public readonly List<ExpeditionOutcome> Expeditions = new List<ExpeditionOutcome>();
        public int PointsSpent;
        public int Rescued;
        public int PointsArrived;
        public readonly List<string> RouteReports = new List<string>();
        public bool BranchReportsPending;
        public bool GameOver;
        /// <summary>Shared-path rounds: points granted at the start of the next round (0 after the last round).</summary>
        public int PointsGranted;
        /// <summary>Shared-path rounds: balance after paying this round's plan, before the next grant.</summary>
        public int BalanceAfterDispatch;
        /// <summary>Shared-path rounds: every site reached for the first time this round, each once.</summary>
        public readonly List<string> NewSites = new List<string>();
        /// <summary>Shared-path rounds: the balance the round opened with (before this plan).</summary>
        public int OpeningBalance;
        /// <summary>Shared-path rounds: unspent points banked into the next round (0 after the last round).</summary>
        public int PointsCarried;
        /// <summary>Shared-path rounds with a carry limit: unspent points that expired before the next grant.</summary>
        public int PointsExpired;
        /// <summary>Last round only: points left unspent when the run ended.</summary>
        public int UnusedAtEnd;
        /// <summary>Telescope rounds: the sightings this round released (published before discussion).</summary>
        public ObservationRelease Observations;
    }

    /// <summary>
    /// Authoritative rules for one scenario run. Holds the hidden state and is
    /// the only place where expeditions are resolved. It is deterministic: the
    /// same scenario and the same sequence of plans always give the same result.
    /// Player-facing code should read <see cref="View"/>, never the truth.
    /// </summary>
    public sealed partial class RescueSimulation
    {
        private readonly HashSet<string> explored = new HashSet<string>();
        private readonly HashSet<string> reached = new HashSet<string>();
        private readonly HashSet<string> rescued = new HashSet<string>();
        private readonly HashSet<string> claimedCaches = new HashSet<string>();
        private readonly Dictionary<string, int> difficulty = new Dictionary<string, int>();
        private readonly Dictionary<string, int> revisedEstimates = new Dictionary<string, int>();
        private readonly List<IntelReportSpec> pendingBranchReports = new List<IntelReportSpec>();
        private readonly List<string> releasedReports = new List<string>();
        private readonly List<DayOutcome> history = new List<DayOutcome>();
        private readonly Dictionary<string, int> rescuedByBranch = new Dictionary<string, int>();

        public RescueSimulation(ScenarioSpec scenario)
        {
            Scenario = scenario ?? throw new ArgumentNullException(nameof(scenario));
            Reset();
        }

        public ScenarioSpec Scenario { get; }
        public int Day { get; private set; }
        /// <summary>Undeployed logistics points. Deployed points are spent permanently.</summary>
        public int Pool { get; private set; }
        /// <summary>Storage-camp points earned today that arrive tomorrow.</summary>
        public int PendingPoints { get; private set; }
        public int PointsGranted { get; private set; }
        /// <summary>Shared-path rounds with a carry limit: every point that has expired so far.</summary>
        public int PointsExpired { get; private set; }
        /// <summary>Shared-path rounds: the balance the current round opened with.</summary>
        public int OpeningBalance { get; private set; }
        public int TotalRescued { get; private set; }
        public bool GameOver { get; private set; }
        public bool HasPendingBranchReports => pendingBranchReports.Count > 0;
        public IReadOnlyList<string> ReleasedReports => releasedReports;
        public IReadOnlyList<DayOutcome> History => history;
        public int TodayBudget => GameOver ? 0 : Scenario.SharedPathPricing ? Pool : Math.Min(Scenario.DailyCap, Pool);
        /// <summary>Shared-path rounds: the grant that opens the next round, or 0 in the last round.</summary>
        public int NextGrant => Scenario.SharedPathPricing && !GameOver && Day < Scenario.RoundGrants.Count
            ? Scenario.RoundGrants[Day] : 0;

        public void Reset()
        {
            explored.Clear();
            reached.Clear();
            rescued.Clear();
            claimedCaches.Clear();
            revisedEstimates.Clear();
            pendingBranchReports.Clear();
            releasedReports.Clear();
            history.Clear();
            rescuedByBranch.Clear();
            difficulty.Clear();
            foreach (NodeSpec node in Scenario.Nodes)
                difficulty[node.Id] = node.Difficulty;
            Day = 1;
            // Shared-path rounds: the first grant opens round 1; each later grant is paid once, when
            // the previous round resolves. Nothing else adds points.
            Pool = Scenario.SharedPathPricing ? Scenario.RoundGrants[0] : Scenario.TotalPoints;
            PointsGranted = Pool;
            OpeningBalance = Pool;
            PointsExpired = 0;
            ResetTelescope();
            PendingPoints = 0;
            TotalRescued = 0;
            GameOver = false;
        }

        // ----- Discovery state (what has been legitimately revealed) -----

        /// <summary>DIFF is known once any expedition reaches the node, passed or blocked.</summary>
        public bool IsExplored(string id) => explored.Contains(id);
        /// <summary>HERE and BEYOND are known once a team has passed the node.</summary>
        public bool IsReached(string id) => reached.Contains(id);
        public bool IsRescued(string id) => rescued.Contains(id);
        public bool IsCacheClaimed(string id) => claimedCaches.Contains(id);
        public bool HasRevisedEstimate(string rootId) => revisedEstimates.ContainsKey(rootId);
        /// <summary>Survivors rescued so far in a first-level branch (announced in day results).</summary>
        public int RescuedInBranch(string rootId) => rescuedByBranch.TryGetValue(rootId, out int count) ? count : 0;

        public int BranchEstimate(BranchReportSpec branch) =>
            revisedEstimates.TryGetValue(branch.RootId, out int revised) ? revised : branch.ReportedSurvivors;

        // ----- Ground truth. Do not route these to participants. -----

        public int CurrentDifficulty(string id) => difficulty.TryGetValue(id, out int value) ? value : 0;

        public int RemainingHere(string id)
        {
            NodeSpec node = Scenario.Get(id);
            return node == null || rescued.Contains(id) ? 0 : node.Survivors;
        }

        public int RemainingInSubtree(string id)
        {
            int total = RemainingHere(id);
            foreach (string child in Scenario.ChildrenOf(id)) total += RemainingInSubtree(child);
            return total;
        }

        public int RemainingBeyond(string id)
        {
            int total = 0;
            foreach (string child in Scenario.ChildrenOf(id)) total += RemainingInSubtree(child);
            return total;
        }

        // ----- Actions -----

        /// <summary>
        /// Shared-path price of a set of destinations in the committed state: every unpaid site on
        /// the selected paths, each once. Drafts, selections and sightings never change it.
        /// </summary>
        public RouteQuote Quote(IEnumerable<string> targets) =>
            RoutePricing.Quote(targets, ParentOf, CurrentDifficulty, IsReached);

        private string ParentOf(string id)
        {
            NodeSpec node = Scenario.Get(id);
            return node == null || node.Id == ScenarioSpec.CampId ? null : node.ParentId;
        }

        private static List<string> Targets(IReadOnlyList<Leg> plan)
        {
            var targets = new List<string>();
            if (plan != null) foreach (Leg leg in plan) targets.Add(leg.Target);
            return targets;
        }

        public PlanError Validate(IReadOnlyList<Leg> plan)
        {
            if (GameOver) return PlanError.GameOver;
            if (HasPendingBranchReports) return PlanError.PendingBranchReports;
            if (plan == null) return PlanError.None;
            if (Scenario.SharedPathPricing)
            {
                // Any number of distinct destinations; leg points are not used. The whole plan
                // costs its joint quote, which must fit the current balance.
                RouteQuote quote = Quote(Targets(plan));
                if (quote.InvalidTarget != null) return PlanError.UnknownTarget;
                if (quote.DuplicateTarget != null) return PlanError.DuplicateTarget;
                return quote.Total > Pool ? PlanError.OverPool : PlanError.None;
            }
            if (plan.Count > Scenario.MaxExpeditions) return PlanError.TooManyExpeditions;
            int spent = 0;
            var targets = new HashSet<string>();
            foreach (Leg leg in plan)
            {
                if (leg.Points <= 0) return PlanError.NonPositivePoints;
                if (leg.Target == null || leg.Target == ScenarioSpec.CampId || !Scenario.Contains(leg.Target) ||
                    Scenario.PathFromCamp(leg.Target).Count == 0)
                    return PlanError.UnknownTarget;
                if (!targets.Add(leg.Target)) return PlanError.DuplicateTarget;
                if (leg.Points > Scenario.DailyCap) return PlanError.OverDailyCap;
                spent += leg.Points;
            }
            if (spent > Scenario.DailyCap) return PlanError.OverDailyCap;
            if (spent > Pool) return PlanError.OverPool;
            return PlanError.None;
        }

        /// <summary>
        /// Resolves the whole day at once. An empty plan ends the day. Returns
        /// null (and changes nothing) for an illegal plan.
        /// </summary>
        public DayOutcome Submit(IReadOnlyList<Leg> plan) => Submit(plan, null);

        /// <summary>
        /// As <see cref="Submit(IReadOnlyList{Leg})"/>. When <paramref name="expectedRound"/> is
        /// given, the plan is only accepted for that round, so a repeated confirmation of the same
        /// plan (a double click, a re-entered screen) can never resolve or grant a second round.
        /// </summary>
        public DayOutcome Submit(IReadOnlyList<Leg> plan, int? expectedRound)
        {
            if (expectedRound.HasValue && expectedRound.Value != Day) return null;
            if (Validate(plan) != PlanError.None) return null;
            plan = plan ?? Array.Empty<Leg>();

            var outcome = new DayOutcome { Day = Day, OpeningBalance = Pool };
            // Sightings not yet released (a flow that skipped discussion) are released before the
            // dispatch resolves, so their progress is never lost or applied twice.
            if (Scenario.TelescopeVerification) outcome.Observations = ReleaseObservations();
            if (Scenario.SharedPathPricing) ResolveShared(plan, outcome);
            else
            {
                foreach (Leg leg in plan) outcome.PointsSpent += leg.Points;
                Pool -= outcome.PointsSpent;

                // Every expedition travels against the thresholds in force today.
                foreach (Leg leg in plan)
                {
                    ExpeditionOutcome expedition = Resolve(leg);
                    outcome.Expeditions.Add(expedition);
                    outcome.Rescued += expedition.Rescued;
                }
            }

            history.Add(outcome);
            if (Day >= Scenario.TotalDays)
            {
                GameOver = true;
                outcome.GameOver = true;
                if (Scenario.SharedPathPricing) outcome.UnusedAtEnd = Pool;
                return outcome;
            }

            int finished = Day;
            Day++;
            if (Scenario.SharedPathPricing)
            {
                // Bank at most the carry limit of what is unspent; the rest expires. Then the grant
                // that opens the new round, paid exactly once (only Submit advances Day).
                int carried = Scenario.LimitedCarry ? Math.Min(Pool, Scenario.CarryLimit) : Pool;
                outcome.PointsCarried = carried;
                outcome.PointsExpired = Pool - carried;
                PointsExpired += outcome.PointsExpired;
                int grant = Scenario.RoundGrants[Day - 1];
                Pool = carried + grant;
                PointsGranted += grant;
                outcome.PointsGranted = grant;
                OpeningBalance = Pool;
                BeginObservationRound();
            }
            foreach (IntelReportSpec report in Scenario.Reports)
            {
                if (report.AfterDay != finished) continue;
                if (report.NodeId.Length > 0 && difficulty.ContainsKey(report.NodeId))
                    difficulty[report.NodeId] = report.NewDifficulty;
                if (report.Revisions.Count > 0)
                {
                    pendingBranchReports.Add(report);
                    outcome.BranchReportsPending = true;
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(report.Message))
                {
                    releasedReports.Add(report.Message);
                    outcome.RouteReports.Add(report.Message);
                }
            }

            if (PendingPoints > 0)
            {
                Pool += PendingPoints;
                PointsGranted += PendingPoints;
                outcome.PointsArrived = PendingPoints;
                PendingPoints = 0;
            }
            return outcome;
        }

        /// <summary>
        /// Shared-path resolution: charge the joint quote once, then send every dispatch along its
        /// path. Dispatches are resolved in authored site order, not in the order they were added,
        /// so the charge, discoveries, rescues and their attribution do not depend on how the plan
        /// was built. Each newly reached site is counted once, by the first dispatch to cross it.
        /// </summary>
        private void ResolveShared(IReadOnlyList<Leg> plan, DayOutcome outcome)
        {
            var targets = Targets(plan);
            RouteQuote quote = Quote(targets);
            outcome.PointsSpent = quote.Total;
            Pool -= quote.Total;
            outcome.BalanceAfterDispatch = Pool;

            var order = new Dictionary<string, int>();
            for (int i = 0; i < Scenario.Nodes.Count; i++) order[Scenario.Nodes[i].Id] = i;
            targets.Sort((a, b) => order[a].CompareTo(order[b]));

            int charged = 0;
            foreach (string target in targets)
            {
                var result = new ExpeditionOutcome { Target = target };
                List<NodeSpec> path = Scenario.PathFromCamp(target);
                string root = path[0].Id;
                foreach (NodeSpec node in path)
                {
                    explored.Add(node.Id);
                    result.Encountered.Add(node.Id);
                    result.Reached.Add(node.Id);
                    if (!reached.Add(node.Id)) continue; // already open: free, nothing new here
                    result.NewSites.Add(node.Id);
                    outcome.NewSites.Add(node.Id);
                    result.Points += CurrentDifficulty(node.Id);
                    if (node.Survivors > 0 && rescued.Add(node.Id))
                    {
                        result.Rescued += node.Survivors;
                        result.RescuedAt.Add(node.Id);
                        TotalRescued += node.Survivors;
                        rescuedByBranch.TryGetValue(root, out int soFar);
                        rescuedByBranch[root] = soFar + node.Survivors;
                    }
                }
                result.ReachedTarget = true;
                charged += result.Points;
                outcome.Rescued += result.Rescued;
                outcome.Expeditions.Add(result);
            }
            if (charged != quote.Total)
                throw new InvalidOperationException("Shared-path charge " + charged + " differs from quote " + quote.Total + ".");
        }

        private ExpeditionOutcome Resolve(Leg leg)
        {
            var result = new ExpeditionOutcome { Target = leg.Target, Points = leg.Points };
            List<NodeSpec> path = Scenario.PathFromCamp(leg.Target);
            string root = path.Count > 0 ? path[0].Id : "";
            int remaining = leg.Points;
            foreach (NodeSpec node in path)
            {
                int difficulty = CurrentDifficulty(node.Id);
                bool canPass = remaining >= difficulty;
                explored.Add(node.Id);
                result.Encountered.Add(node.Id);
                if (!canPass)
                {
                    result.StoppedAt = node.Id;
                    result.RequiredPoints = Scenario.CumulativeCosts ? difficulty - remaining : difficulty;
                    return result;
                }

                if (Scenario.CumulativeCosts) remaining -= difficulty;
                reached.Add(node.Id);
                result.Reached.Add(node.Id);
                if (node.Survivors > 0 && rescued.Add(node.Id))
                {
                    result.Rescued += node.Survivors;
                    result.RescuedAt.Add(node.Id);
                    TotalRescued += node.Survivors;
                    rescuedByBranch.TryGetValue(root, out int soFar);
                    rescuedByBranch[root] = soFar + node.Survivors;
                }
                if (node.CacheReward > 0 && claimedCaches.Add(node.Id))
                {
                    result.Caches.Add(node.Id);
                    result.PointsEarned += node.CacheReward;
                    PendingPoints += node.CacheReward;
                }
            }
            result.ReachedTarget = true;
            return result;
        }

        /// <summary>
        /// Messages of revised-estimate reports waiting for the team to acknowledge. Records and requests keep the
        /// authored English; <paramref name="forReading"/> gives them in the language on screen.
        /// </summary>
        public List<string> PendingBranchReportMessages(bool forReading = false)
        {
            var messages = new List<string>();
            foreach (IntelReportSpec report in pendingBranchReports)
            {
                var changes = new List<string>();
                foreach (EstimateRevisionSpec revision in report.Revisions)
                {
                    BranchReportSpec branch = Scenario.FindBranch(revision.RootId);
                    if (branch != null)
                        changes.Add((forReading ? Loc.Branch(branch.Name) : branch.Name) + ": " + BranchEstimate(branch) + " → " + revision.ReportedSurvivors);
                }
                messages.Add(((forReading ? Loc.Authored(report.Message) : report.Message) + " " + string.Join(" · ", changes)).Trim());
            }
            return messages;
        }

        public void AcknowledgeBranchReports()
        {
            releasedReports.AddRange(PendingBranchReportMessages());
            foreach (IntelReportSpec report in pendingBranchReports)
            foreach (EstimateRevisionSpec revision in report.Revisions)
                revisedEstimates[revision.RootId] = revision.ReportedSurvivors;
            pendingBranchReports.Clear();
        }

        /// <summary>
        /// The player-visible projection. <paramref name="publicCaches"/> lists
        /// storage camps whose reward is announced on the map; pass null to
        /// treat every authored cache as public.
        /// </summary>
        public PublicView View(ICollection<string> publicCaches = null) => PublicView.From(this, publicCaches);

        /// <summary>
        /// The site cost players may see. Under shared-path rules every authored cost is public
        /// route information; on legacy maps it is known only once a team has reached the site.
        /// </summary>
        public int? PublicSiteCost(string id) =>
            Scenario.SharedPathPricing || IsExplored(id) ? CurrentDifficulty(id) : (int?)null;

        /// <summary>Map label for the first unpaid site on a trail from camp.</summary>
        public int? FrontierSiteCost(string id)
        {
            NodeSpec site = Scenario.Get(id);
            if (!Scenario.SharedPathPricing || site == null || id == ScenarioSpec.CampId || IsReached(id))
                return null;
            // Every reached site on the tree has a reached path back to camp.
            return site.ParentId == ScenarioSpec.CampId || IsReached(site.ParentId) ? PublicSiteCost(id) : null;
        }
    }
}
