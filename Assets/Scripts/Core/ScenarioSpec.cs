using System;
using System.Collections.Generic;

namespace CLSR.Simulation
{
    // Engine-independent scenario definition: the ground truth for one map.
    // Nothing in this folder references UnityEngine, so the same rules run in
    // the game, in the offline evaluator (Tools/CLSR.Offline) and in tests.

    public sealed class NodeSpec
    {
        public NodeSpec(string id, string parentId, int depth, int difficulty, int survivors, int cacheReward)
        {
            Id = id;
            ParentId = parentId ?? "";
            Depth = depth;
            Difficulty = difficulty;
            Survivors = survivors;
            CacheReward = cacheReward;
        }

        public string Id { get; }
        public string ParentId { get; }
        public int Depth { get; }
        /// <summary>Logistics points an expedition needs to pass this node (hidden).</summary>
        public int Difficulty { get; }
        /// <summary>Survivors located at this node (hidden).</summary>
        public int Survivors { get; }
        /// <summary>Points granted the day after a team first passes this node.</summary>
        public int CacheReward { get; }
    }

    public sealed class BranchReportSpec
    {
        /// <summary>No public number exists. Never a count and never shown.</summary>
        public const int Unknown = -1;

        public BranchReportSpec(string name, string rootId, int reportedSurvivors, string note)
        {
            Name = name ?? rootId;
            RootId = rootId;
            ReportedSurvivors = reportedSurvivors;
            Note = note ?? "";
        }

        public string Name { get; }
        public string RootId { get; }
        public int ReportedSurvivors { get; }
        public string Note { get; }
    }

    public sealed class EstimateRevisionSpec
    {
        public EstimateRevisionSpec(string rootId, int reportedSurvivors)
        {
            RootId = rootId;
            ReportedSurvivors = reportedSurvivors;
        }

        public string RootId { get; }
        public int ReportedSurvivors { get; }
    }

    public sealed class IntelReportSpec
    {
        public IntelReportSpec(int afterDay, string nodeId, int newDifficulty,
            IReadOnlyList<EstimateRevisionSpec> revisions, string message)
        {
            AfterDay = afterDay;
            NodeId = nodeId ?? "";
            NewDifficulty = newDifficulty;
            Revisions = revisions ?? Array.Empty<EstimateRevisionSpec>();
            Message = message ?? "";
        }

        /// <summary>The report arrives at the start of the day after this one.</summary>
        public int AfterDay { get; }
        /// <summary>Node whose difficulty changes, or empty.</summary>
        public string NodeId { get; }
        public int NewDifficulty { get; }
        /// <summary>Revised branch estimates. Reports with revisions wait for acknowledgement.</summary>
        public IReadOnlyList<EstimateRevisionSpec> Revisions { get; }
        public string Message { get; }
    }

    public sealed class ScenarioSpec
    {
        public const string CampId = "Camp";

        private readonly Dictionary<string, NodeSpec> byId = new Dictionary<string, NodeSpec>();
        private readonly Dictionary<string, List<string>> children = new Dictionary<string, List<string>>();

        public ScenarioSpec(string name, int totalDays, int totalPoints, int dailyCap, int maxExpeditions,
            string briefing, IReadOnlyList<NodeSpec> nodes, IReadOnlyList<BranchReportSpec> branches,
            IReadOnlyList<IntelReportSpec> reports, bool cumulativeCosts = false,
            IReadOnlyList<int> roundGrants = null, int carryLimit = -1, bool telescopeVerification = false,
            string rulesetId = "", bool initialEstimates = true)
        {
            Name = name ?? "";
            CarryLimit = carryLimit < 0 ? -1 : carryLimit;
            TelescopeVerification = telescopeVerification;
            RulesetId = rulesetId ?? "";
            InitialEstimates = initialEstimates;
            RoundGrants = roundGrants ?? Array.Empty<int>();
            CumulativeCosts = cumulativeCosts;
            TotalDays = totalDays;
            TotalPoints = totalPoints;
            DailyCap = dailyCap;
            MaxExpeditions = maxExpeditions;
            Briefing = briefing ?? "";
            Nodes = nodes ?? Array.Empty<NodeSpec>();
            Branches = branches ?? Array.Empty<BranchReportSpec>();
            Reports = reports ?? Array.Empty<IntelReportSpec>();

            foreach (NodeSpec node in Nodes)
            {
                if (string.IsNullOrEmpty(node.Id) || byId.ContainsKey(node.Id)) continue;
                byId.Add(node.Id, node);
            }
            foreach (NodeSpec node in Nodes)
            {
                if (node.Id == CampId || string.IsNullOrEmpty(node.ParentId)) continue;
                if (!children.TryGetValue(node.ParentId, out List<string> list))
                    children[node.ParentId] = list = new List<string>();
                if (!list.Contains(node.Id)) list.Add(node.Id);
            }
        }

        public string Name { get; }
        /// <summary>
        /// Points granted at the start of each round (round 1 first). Empty on the legacy maps,
        /// where the pool, daily cap and per-expedition point allocation apply instead.
        /// </summary>
        public IReadOnlyList<int> RoundGrants { get; }
        /// <summary>
        /// Shared-path rules (the four-round Cedar Valley run and the archived six-round run): a plan is a set of destinations,
        /// each site costs its authored points the first time any team reaches it, a joint plan
        /// pays every newly reached site once, and the round grants are the only source of points.
        /// </summary>
        public bool SharedPathPricing => RoundGrants.Count > 0;
        /// <summary>
        /// Shared-path rounds: the most unspent points that carry into the next round (the rest
        /// expire before the next grant), or -1 when every unspent point carries over.
        /// </summary>
        public int CarryLimit { get; }
        public bool LimitedCarry => CarryLimit >= 0;
        /// <summary>
        /// Telescope coordination (the four-round Cedar Valley run): distinct completed sightings
        /// confirm a branch's exact original total once a strict majority of its sites has been
        /// seen. Reaching a site reveals only its own rescue outcome, never totals beyond it.
        /// </summary>
        public bool TelescopeVerification { get; }
        /// <summary>Reaching a site reveals its own outcome only (no subtree or child-branch totals).</summary>
        public bool LocalRevealOnly => TelescopeVerification;
        /// <summary>Identifier of the rules in force, for research logs (empty on authored maps).</summary>
        public string RulesetId { get; }
        /// <summary>
        /// False: no branch number is public before it is confirmed. The branch records then hold
        /// <see cref="BranchReportSpec.Unknown"/>, which <see cref="PublicView"/> never shows.
        /// </summary>
        public bool InitialEstimates { get; }
        public int TotalDays { get; }
        public int TotalPoints { get; }
        public bool CumulativeCosts { get; }
        public int DailyCap { get; }
        public int MaxExpeditions { get; }
        public string Briefing { get; }
        /// <summary>Authored node order, including Camp.</summary>
        public IReadOnlyList<NodeSpec> Nodes { get; }
        public IReadOnlyList<BranchReportSpec> Branches { get; }
        public IReadOnlyList<IntelReportSpec> Reports { get; }

        /// <summary>
        /// Maps without public branch reports (the practice map) show exact
        /// remaining totals for each first-level branch instead.
        /// </summary>
        public bool ExactRootTotalsPublic => Branches.Count == 0;

        public bool Contains(string id) => id != null && byId.ContainsKey(id);

        /// <summary>A destination with no further trail beyond it.</summary>
        public bool IsLeaf(string id) => Contains(id) && id != CampId && ChildrenOf(id).Count == 0;

        /// <summary>Leaves of the branch rooted at <paramref name="rootId"/>, in authored order.</summary>
        public List<string> LeavesOf(string rootId)
        {
            var leaves = new List<string>();
            foreach (NodeSpec node in Nodes)
            {
                if (!IsLeaf(node.Id)) continue;
                List<NodeSpec> path = PathFromCamp(node.Id);
                if (path.Count > 0 && path[0].Id == rootId) leaves.Add(node.Id);
            }
            return leaves;
        }

        /// <summary>First-level site whose branch contains <paramref name="id"/>, or null for Camp and unknown ids.</summary>
        public string BranchRootOf(string id)
        {
            List<NodeSpec> path = PathFromCamp(id);
            return path.Count > 0 ? path[0].Id : null;
        }

        /// <summary>Every non-Camp site of the branch rooted at <paramref name="rootId"/>, in authored order.</summary>
        public List<string> BranchSites(string rootId)
        {
            var sites = new List<string>();
            foreach (NodeSpec node in Nodes)
                if (node.Id != CampId && BranchRootOf(node.Id) == rootId) sites.Add(node.Id);
            return sites;
        }

        /// <summary>
        /// Distinct sightings that confirm a branch: a strict majority of its original sites,
        /// floor(n / 2) + 1. Exactly half is not enough.
        /// </summary>
        public int VerificationThreshold(string rootId) => BranchSites(rootId).Count / 2 + 1;

        /// <summary>Hidden: everyone originally on the branch. Released only through verification.</summary>
        public int OriginalBranchTotal(string rootId)
        {
            int total = 0;
            foreach (string id in BranchSites(rootId)) total += Get(id).Survivors;
            return total;
        }

        /// <summary>
        /// The same terrain under shared-path round rules: same nodes, site costs and survivor
        /// placements, no storage rewards, and the given round grants, public branch text and
        /// reports. The authored legacy specification is not changed.
        /// </summary>
        public ScenarioSpec WithSharedRounds(IReadOnlyList<int> roundGrants, string briefing,
            IReadOnlyList<BranchReportSpec> branches, IReadOnlyList<IntelReportSpec> reports)
        {
            if (roundGrants == null || roundGrants.Count == 0)
                throw new ArgumentException(Loc.T("scenario.1244", "Shared-path rounds need at least one round grant."), nameof(roundGrants));
            var nodes = new List<NodeSpec>();
            foreach (NodeSpec node in Nodes)
                nodes.Add(new NodeSpec(node.Id, node.ParentId, node.Depth, node.Difficulty, node.Survivors, 0));
            int total = 0;
            foreach (int grant in roundGrants) total += grant;
            // DailyCap and MaxExpeditions do not apply under shared pricing; they are set to
            // values that can never bind so legacy readers see no artificial limit.
            return new ScenarioSpec(Name, roundGrants.Count, roundGrants[0], Math.Max(1, total),
                Math.Max(1, Nodes.Count), briefing ?? Briefing, nodes, branches ?? Branches, reports ?? Reports,
                CumulativeCosts, roundGrants);
        }

        public NodeSpec Get(string id) => id != null && byId.TryGetValue(id, out NodeSpec node) ? node : null;

        public IReadOnlyList<string> ChildrenOf(string id) =>
            id != null && children.TryGetValue(id, out List<string> list) ? list : (IReadOnlyList<string>)Array.Empty<string>();

        public BranchReportSpec FindBranch(string rootId)
        {
            foreach (BranchReportSpec branch in Branches)
                if (branch.RootId == rootId) return branch;
            return null;
        }

        /// <summary>Nodes from the first one after Camp to the target; empty if unreachable or Camp.</summary>
        public List<NodeSpec> PathFromCamp(string targetId)
        {
            var reverse = new List<NodeSpec>();
            var seen = new HashSet<string>();
            NodeSpec current = Get(targetId);
            while (current != null && current.Id != CampId)
            {
                if (!seen.Add(current.Id)) return new List<NodeSpec>();
                reverse.Add(current);
                current = Get(current.ParentId);
            }
            if (current == null) return new List<NodeSpec>();
            reverse.Reverse();
            return reverse;
        }

        public int TotalSurvivors
        {
            get
            {
                int total = 0;
                foreach (NodeSpec node in Nodes) total += node.Survivors;
                return total;
            }
        }

        /// <summary>Authoring errors. An empty list means the scenario can be played.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (TotalDays < 1) errors.Add(Loc.T("scenario.1245", "Scenario must contain at least one day."));
            if (DailyCap < 1 || MaxExpeditions < 1)
                errors.Add(Loc.T("scenario.1246", "Scenario must allow at least one logistics point and one expedition per day."));
            if (TotalPoints < 0) errors.Add(Loc.T("scenario.1247", "Scenario logistics pool cannot be negative."));
            if (!SharedPathPricing && (LimitedCarry || TelescopeVerification))
                errors.Add(Loc.T("scenario.1248", "A carry limit and telescope verification need shared-path rounds."));
            if (SharedPathPricing)
            {
                if (RoundGrants.Count != TotalDays) errors.Add(Loc.T("scenario.1249", "Shared-path rounds need one grant per round."));
                foreach (int grant in RoundGrants)
                    if (grant < 0) errors.Add(Loc.T("scenario.1250", "Round grants cannot be negative."));
                foreach (NodeSpec node in Nodes)
                    if (node.CacheReward > 0)
                        errors.Add(Loc.T("scenario.reward", "Node {0} has a storage reward; round grants are the only source of points.", node.Id));
            }

            var seen = new HashSet<string>();
            foreach (NodeSpec node in Nodes)
            {
                if (string.IsNullOrWhiteSpace(node.Id))
                {
                    errors.Add(Loc.T("scenario.1253", "Scenario contains a node with no ID."));
                    continue;
                }
                if (!seen.Add(node.Id)) errors.Add(Loc.T("scenario.duplicate", "Duplicate scenario node ID: {0}", node.Id));
                if (node.Difficulty < 0 || node.Survivors < 0 || node.CacheReward < 0)
                    errors.Add(Loc.T("scenario.negative", "Node {0} contains a negative value.", node.Id));
            }

            if (!byId.ContainsKey(CampId))
            {
                errors.Add(Loc.T("scenario.1256", "Scenario must contain the Camp node."));
                return errors;
            }

            foreach (NodeSpec node in Nodes)
            {
                if (node.Id == CampId || string.IsNullOrWhiteSpace(node.Id)) continue;
                NodeSpec parent = Get(node.ParentId);
                if (parent == null)
                {
                    errors.Add(Loc.T("scenario.parent", "Node {0} has missing parent {1}.", node.Id, node.ParentId));
                    continue;
                }
                if (node.Depth != parent.Depth + 1) errors.Add(Loc.T("scenario.depth", "Node {0} has an invalid depth.", node.Id));
                if (!CumulativeCosts && node.Difficulty < parent.Difficulty)
                    errors.Add(Loc.T("scenario.decrease", "Difficulty decreases from {0} to {1}.", parent.Id, node.Id));
                if (PathFromCamp(node.Id).Count == 0)
                    errors.Add(Loc.T("scenario.connect", "Node {0} does not connect back to Camp.", node.Id));
            }

            foreach (BranchReportSpec branch in Branches)
            {
                NodeSpec root = Get(branch.RootId);
                if (root == null || root.ParentId != CampId)
                    errors.Add(Loc.T("scenario.firstLevel", "Branch report {0} does not name a first-level node.", branch.Name));
            }
            if (TelescopeVerification)
            {
                if (Reports.Count > 0) errors.Add(Loc.T("scenario.1264", "Telescope verification replaces scheduled reports; remove them."));
                foreach (NodeSpec node in Nodes)
                    if (node.ParentId == CampId && node.Id != CampId && FindBranch(node.Id) == null)
                        errors.Add(Loc.T("scenario.noEstimate", "First-level site {0} has no public branch estimate.", node.Id));
            }

            foreach (IntelReportSpec report in Reports)
            {
                if (report.AfterDay < 1 || report.AfterDay >= TotalDays)
                    errors.Add(Loc.T("scenario.never", "Intelligence report after day {0} would never be released.", report.AfterDay));
                if (report.NodeId.Length > 0)
                {
                    NodeSpec node = Get(report.NodeId);
                    if (node == null)
                    {
                        errors.Add(Loc.T("scenario.unknownNode", "Intelligence report names unknown node {0}.", report.NodeId));
                        continue;
                    }
                    // A revised threshold must keep requirements non-decreasing away from Camp.
                    NodeSpec parent = Get(node.ParentId);
                    if (!CumulativeCosts && parent != null && parent.Id != CampId && report.NewDifficulty < parent.Difficulty)
                        errors.Add(Loc.T("scenario.easier", "Intelligence report makes {0} easier than its parent.", node.Id));
                    foreach (string child in ChildrenOf(node.Id))
                        if (!CumulativeCosts && Get(child).Difficulty < report.NewDifficulty)
                            errors.Add(Loc.T("scenario.harder", "Intelligence report makes {0} harder than child {1}.", node.Id, child));
                }
                foreach (EstimateRevisionSpec revision in report.Revisions)
                    if (FindBranch(revision.RootId) == null)
                        errors.Add(Loc.T("scenario.unknownRoot", "Estimate revision names unknown branch root {0}.", revision.RootId));
            }
            return errors;
        }
    }
}
