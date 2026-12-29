using System.Collections.Generic;

namespace CLSR.Simulation
{
    public enum NodeDiscovery
    {
        Unexplored,
        /// <summary>A team reached the node but could not pass it.</summary>
        Blocked,
        /// <summary>A team passed the node.</summary>
        Reached,
    }

    /// <summary>What players may know about one site. Null means "not yet revealed".</summary>
    public sealed class PublicNode
    {
        public string Id;
        public string ParentId;
        public int Depth;
        public NodeDiscovery Discovery;
        public bool SurvivorsRescuedHere;
        /// <summary>Telescope rounds: the team has a released sighting of this site. Not by whom.</summary>
        public bool ObservedByTeam;
        /// <summary>
        /// Telescope rounds: the answers for this site, by round: numbers, which may be wrong and may disagree, and how many
        /// players were unsure. Kept after the site is reached, as a record.
        /// </summary>
        public IReadOnlyList<RoundReport> Reports = System.Array.Empty<RoundReport>();
        /// <summary>Minimum points to pass (revealed when any team reaches the node).</summary>
        public int? KnownDifficulty;
        /// <summary>Survivors still waiting here (revealed when a team passes the node).</summary>
        public int? KnownRemainingHere;
        /// <summary>Survivors still waiting further along (revealed when a team passes the node).</summary>
        public int? KnownRemainingBeyond;
        /// <summary>
        /// Remaining survivors in the branch rooted here. Revealed when a team
        /// passes the parent junction (or, on maps without reports, for first-level branches).
        /// </summary>
        public int? KnownBranchRemaining;
        /// <summary>Announced storage reward that has not been claimed yet.</summary>
        public int? AvailableCacheReward;
        public bool CacheClaimed;
        /// <summary>Public estimate for a first-level branch (initial or revised).</summary>
        public int? BranchEstimate;
        public bool BranchEstimateRevised;
        public string BranchName;
        public string BranchNote;
        public int? InitialBranchReport;
        /// <summary>First-level nodes only: survivors already rescued in this branch.</summary>
        public int RescuedInBranch;
        /// <summary>Shared-path rounds: authored cost of this site (public route information); null on legacy maps.</summary>
        public int? SiteCost;
        /// <summary>People rescued at this site itself (its local outcome), once a team has reached it.</summary>
        public int? RescuedHere;
        /// <summary>Telescope rounds, first-level sites: the estimate is the confirmed original total.</summary>
        public bool BranchVerified;
        /// <summary>Telescope rounds, first-level sites: distinct sites of the branch seen through the telescope.</summary>
        public int BranchSitesObserved;
        /// <summary>Telescope rounds, first-level sites: distinct sightings that confirm the branch.</summary>
        public int BranchObservationsNeeded;
        /// <summary>Telescope rounds, first-level sites: every site of the branch, reached or not.</summary>
        public int BranchSiteCount;
        /// <summary>First-level sites with an estimate: max(0, current estimate or confirmed total − rescues in the branch).</summary>
        public int? BranchRemaining;
        public bool IsReached => Discovery == NodeDiscovery.Reached;

        /// <summary>The different counts that still count for this site, rising. Empty without a number, and once the site's real result is public.</summary>
        public List<int> OpenCounts()
        {
            var values = new SortedSet<int>();
            if (!IsReached) foreach (RoundReport report in Reports) foreach (int value in report.Values) values.Add(value);
            return new List<int>(values);
        }

        /// <summary>Answers of Unsure that still count for this site. 0 once its real result is public.</summary>
        public int OpenUnsure()
        {
            int unsure = 0;
            if (!IsReached) foreach (RoundReport report in Reports) unsure += report.Unsure;
            return unsure;
        }

        /// <summary>
        /// The evidence for this unreached site is not one clear number: somebody was unsure, or different numbers were
        /// entered in any round so far. Two equal numbers are no conflict. Worked out from the released answers each time.
        /// </summary>
        public bool HasConflictOrUnsure => OpenUnsure() > 0 || OpenCounts().Count > 1;
    }

    /// <summary>
    /// Player-visible game state. UI, participant-facing AI payloads and offline
    /// agents read only this object; it never carries unrevealed values.
    /// </summary>
    public sealed class PublicView
    {
        private readonly Dictionary<string, PublicNode> byId = new Dictionary<string, PublicNode>();

        public string ScenarioName;
        /// <summary>The rules in force; decides which site names players see (<see cref="SiteNames"/>).</summary>
        public string RulesetId;
        public int Day;
        public int TotalDays;
        public int Pool;
        public int DailyCap;
        public int MaxExpeditions;
        public bool CumulativeCosts;
        /// <summary>Shared-path rounds: joint destination pricing, round grants, no cap or point allocation.</summary>
        public bool SharedPathPricing;
        /// <summary>Shared-path rounds: the grant schedule (round 1 first). Empty on legacy maps.</summary>
        public readonly List<int> RoundGrants = new List<int>();
        /// <summary>Shared-path rounds: the grant that opens the next round, 0 in the last round.</summary>
        public int NextGrant;
        public int PendingPoints;
        public int PointsGranted;
        /// <summary>Shared-path rounds: most unspent points banked into the next round, or null when all carry.</summary>
        public int? CarryLimit;
        /// <summary>Shared-path rounds: every point that has expired so far.</summary>
        public int PointsExpired;
        /// <summary>Telescope coordination and majority verification are part of these rules.</summary>
        public bool TelescopeVerification;
        public int TotalRescued;
        /// <summary>The published number of people on the map ("3 / 21 rescued"). Where they are is not published.</summary>
        public int Population;
        public bool GameOver;
        public bool BranchReportsPending;
        /// <summary>The true scenario total; only published after the scenario ends.</summary>
        public int? FinalTotalSurvivors;
        public readonly List<PublicNode> Nodes = new List<PublicNode>();
        public readonly List<string> ReleasedReports = new List<string>();

        public int TodayBudget => GameOver ? 0 : SharedPathPricing ? Pool : System.Math.Min(DailyCap, Pool);

        /// <summary>Unspent points that would be banked after a plan costing <paramref name="cost"/> (0 in the last round).</summary>
        public int CarriedAfter(int cost)
        {
            int unspent = System.Math.Max(0, Pool - cost);
            if (!SharedPathPricing || GameOver || Day >= TotalDays) return 0;
            return CarryLimit.HasValue ? System.Math.Min(unspent, CarryLimit.Value) : unspent;
        }

        /// <summary>Unspent points that would expire before the next grant after a plan costing <paramref name="cost"/>.</summary>
        public int ExpiringAfter(int cost)
        {
            if (!SharedPathPricing || GameOver || Day >= TotalDays) return 0;
            return System.Math.Max(0, Pool - cost) - CarriedAfter(cost);
        }

        // ----- Shared-path quotes. Committed visits only: a draft never counts as reached. -----

        private string ParentOf(string id) => Get(id)?.ParentId;
        private int CostOf(string id) => Get(id)?.SiteCost ?? 0;
        private bool Paid(string id) => Get(id)?.IsReached ?? false;

        /// <summary>Price of the whole plan: each unpaid site on the selected paths, once.</summary>
        public RouteQuote Quote(IEnumerable<string> targets) => RoutePricing.Quote(targets, ParentOf, CostOf, Paid);

        /// <summary>What this destination costs by itself (0 once it has been reached).</summary>
        public int StandalonePrice(string id) => Quote(new[] { id }).Total;

        /// <summary>The increase over the current draft if <paramref name="id"/> were added (0 if it is already in it).</summary>
        public int MarginalPrice(IEnumerable<string> draft, string id)
        {
            var targets = new List<string>();
            if (draft != null) targets.AddRange(draft);
            int before = Quote(targets).Total;
            if (!targets.Contains(id)) targets.Add(id);
            return Quote(targets).Total - before;
        }

        /// <summary>
        /// The plan in map order, each destination with the points it would be charged when the
        /// round resolves (each new site is paid by the first dispatch, in map order, that crosses
        /// it). The shares sum to <see cref="Quote"/>. Used for logs and result displays.
        /// </summary>
        public List<Leg> PricedPlan(IEnumerable<string> targets)
        {
            var ordered = new List<string>();
            if (targets != null)
                foreach (string target in targets)
                    if (Get(target) != null && !ordered.Contains(target)) ordered.Add(target);
            ordered.Sort((a, b) => Nodes.IndexOf(Get(a)).CompareTo(Nodes.IndexOf(Get(b))));
            var legs = new List<Leg>();
            var prefix = new List<string>();
            int before = 0;
            foreach (string target in ordered)
            {
                prefix.Add(target);
                int total = Quote(prefix).Total;
                legs.Add(new Leg(target, total - before));
                before = total;
            }
            return legs;
        }

        /// <summary>Destinations with no trail beyond them, in map order.</summary>
        public bool IsLeaf(string id)
        {
            if (Get(id) == null) return false;
            foreach (PublicNode node in Nodes)
                if (node.ParentId == id) return false;
            return true;
        }

        /// <summary>
        /// Remaining leaves of a first-level branch and the equal-weight average of their
        /// standalone remaining prices. Shared trail counts in each leaf's own price.
        /// </summary>
        public BranchOutlook Outlook(string rootId)
        {
            var outlook = new BranchOutlook { RootId = rootId };
            int sum = 0;
            foreach (PublicNode node in Nodes)
            {
                if (!IsLeaf(node.Id)) continue;
                List<PublicNode> path = PathFromCamp(node.Id);
                if (path.Count == 0 || path[0].Id != rootId) continue;
                outlook.LeavesTotal++;
                if (node.IsReached) continue;
                outlook.LeavesLeft++;
                sum += StandalonePrice(node.Id);
            }
            outlook.AveragePrice = outlook.LeavesLeft == 0 ? 0 : (double)sum / outlook.LeavesLeft;
            return outlook;
        }

        public PublicNode Get(string id) => id != null && byId.TryGetValue(id, out PublicNode node) ? node : null;

        public IEnumerable<PublicNode> ChildrenOf(string id)
        {
            foreach (PublicNode node in Nodes)
                if (node.ParentId == id) yield return node;
        }

        /// <summary>Path from the first node after Camp to the target (topology is public).</summary>
        public List<PublicNode> PathFromCamp(string id)
        {
            var path = new List<PublicNode>();
            var seen = new HashSet<string>();
            PublicNode current = Get(id);
            while (current != null && seen.Add(current.Id))
            {
                path.Add(current);
                if (current.ParentId == ScenarioSpec.CampId)
                {
                    path.Reverse();
                    return path;
                }
                current = Get(current.ParentId);
            }
            return new List<PublicNode>();
        }

        /// <summary>For a view that is rebuilt from published values only (<see cref="CLSR.Online.OnlineBoard"/>).</summary>
        internal void Add(PublicNode node)
        {
            Nodes.Add(node);
            byId[node.Id] = node;
        }

        internal static PublicView From(RescueSimulation sim, ICollection<string> publicCaches)
        {
            ScenarioSpec spec = sim.Scenario;
            var view = new PublicView
            {
                ScenarioName = spec.Name,
                RulesetId = spec.RulesetId,
                Day = sim.Day,
                TotalDays = spec.TotalDays,
                Pool = sim.Pool,
                DailyCap = spec.DailyCap,
                MaxExpeditions = spec.MaxExpeditions,
                CumulativeCosts = spec.CumulativeCosts,
                SharedPathPricing = spec.SharedPathPricing,
                NextGrant = sim.NextGrant,
                PendingPoints = sim.PendingPoints,
                PointsGranted = sim.PointsGranted,
                CarryLimit = spec.SharedPathPricing && spec.LimitedCarry ? spec.CarryLimit : (int?)null,
                PointsExpired = sim.PointsExpired,
                TelescopeVerification = spec.TelescopeVerification,
                TotalRescued = sim.TotalRescued,
                Population = spec.TotalSurvivors,
                GameOver = sim.GameOver,
                BranchReportsPending = sim.HasPendingBranchReports,
                FinalTotalSurvivors = sim.GameOver ? spec.TotalSurvivors : (int?)null,
            };
            view.ReleasedReports.AddRange(sim.ReleasedReports);
            view.RoundGrants.AddRange(spec.RoundGrants);

            foreach (NodeSpec def in spec.Nodes)
            {
                if (def.Id == ScenarioSpec.CampId) continue;
                string id = def.Id;
                bool passed = sim.IsReached(id);
                bool parentPassed = sim.IsReached(def.ParentId);
                bool firstLevel = def.ParentId == ScenarioSpec.CampId;
                var node = new PublicNode
                {
                    Id = id,
                    ParentId = def.ParentId,
                    Depth = def.Depth,
                    Discovery = passed ? NodeDiscovery.Reached :
                        sim.IsExplored(id) ? NodeDiscovery.Blocked : NodeDiscovery.Unexplored,
                    SurvivorsRescuedHere = sim.IsRescued(id),
                    ObservedByTeam = spec.TelescopeVerification && sim.WasScoped(id),
                    Reports = spec.TelescopeVerification ? new List<RoundReport>(sim.ReportsOf(id)) : (IReadOnlyList<RoundReport>)System.Array.Empty<RoundReport>(),
                    KnownDifficulty = sim.PublicSiteCost(id),
                    SiteCost = spec.SharedPathPricing ? sim.CurrentDifficulty(id) : (int?)null,
                    KnownRemainingHere = passed ? sim.RemainingHere(id) : (int?)null,
                    // Telescope rules reveal a reached site's own outcome only, never totals beyond it.
                    KnownRemainingBeyond = passed && !spec.LocalRevealOnly ? sim.RemainingBeyond(id) : (int?)null,
                    KnownBranchRemaining = !spec.LocalRevealOnly && (parentPassed || (firstLevel && spec.ExactRootTotalsPublic))
                        ? sim.RemainingInSubtree(id) : (int?)null,
                    RescuedHere = passed ? (sim.IsRescued(id) ? def.Survivors : 0) : (int?)null,
                    CacheClaimed = sim.IsCacheClaimed(id),
                    RescuedInBranch = firstLevel ? sim.RescuedInBranch(id) : 0,
                };
                bool cacheAnnounced = def.CacheReward > 0 &&
                    (publicCaches == null || publicCaches.Contains(id));
                if (cacheAnnounced && !node.CacheClaimed) node.AvailableCacheReward = def.CacheReward;

                BranchReportSpec branch = firstLevel ? spec.FindBranch(id) : null;
                if (branch != null)
                {
                    node.BranchName = branch.Name;
                    node.BranchNote = branch.Note;
                    bool initial = spec.InitialEstimates; // otherwise the total stays absent until it is confirmed
                    if (initial) node.InitialBranchReport = branch.ReportedSurvivors;
                    if (initial || sim.IsBranchVerified(id))
                    {
                        node.BranchEstimate = sim.BranchEstimate(branch);
                        node.BranchEstimateRevised = sim.HasRevisedEstimate(id);
                        node.BranchRemaining = System.Math.Max(0, node.BranchEstimate.Value - node.RescuedInBranch);
                    }
                    if (spec.TelescopeVerification)
                    {
                        node.BranchVerified = sim.IsBranchVerified(id);
                        node.BranchSitesObserved = sim.ObservedSitesInBranch(id);
                        node.BranchObservationsNeeded = spec.VerificationThreshold(id);
                        node.BranchSiteCount = spec.BranchSites(id).Count;
                    }
                }
                view.Nodes.Add(node);
                view.byId[id] = node;
            }
            return view;
        }
    }
}
