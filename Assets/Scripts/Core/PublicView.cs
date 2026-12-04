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
        public bool IsReached => Discovery == NodeDiscovery.Reached;
    }

    /// <summary>
    /// Player-visible game state. UI, participant-facing AI payloads and offline
    /// agents read only this object; it never carries unrevealed values.
    /// </summary>
    public sealed class PublicView
    {
        private readonly Dictionary<string, PublicNode> byId = new Dictionary<string, PublicNode>();

        public string ScenarioName;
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
        public int TotalRescued;
        public bool GameOver;
        public bool BranchReportsPending;
        /// <summary>The true scenario total; only published after the scenario ends.</summary>
        public int? FinalTotalSurvivors;
        public readonly List<PublicNode> Nodes = new List<PublicNode>();
        public readonly List<string> ReleasedReports = new List<string>();

        public int TodayBudget => GameOver ? 0 : SharedPathPricing ? Pool : System.Math.Min(DailyCap, Pool);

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

        internal static PublicView From(RescueSimulation sim, ICollection<string> publicCaches)
        {
            ScenarioSpec spec = sim.Scenario;
            var view = new PublicView
            {
                ScenarioName = spec.Name,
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
                TotalRescued = sim.TotalRescued,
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
                    KnownDifficulty = sim.PublicSiteCost(id),
                    SiteCost = spec.SharedPathPricing ? sim.CurrentDifficulty(id) : (int?)null,
                    KnownRemainingHere = passed ? sim.RemainingHere(id) : (int?)null,
                    KnownRemainingBeyond = passed ? sim.RemainingBeyond(id) : (int?)null,
                    KnownBranchRemaining = parentPassed || (firstLevel && spec.ExactRootTotalsPublic)
                        ? sim.RemainingInSubtree(id) : (int?)null,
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
                    node.InitialBranchReport = branch.ReportedSurvivors;
                    node.BranchEstimate = sim.BranchEstimate(branch);
                    node.BranchEstimateRevised = sim.HasRevisedEstimate(id);
                }
                view.Nodes.Add(node);
                view.byId[id] = node;
            }
            return view;
        }
    }
}
