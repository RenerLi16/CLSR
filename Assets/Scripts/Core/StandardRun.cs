using System;
using System.Collections.Generic;

namespace CLSR.Simulation
{
    /// <summary>One site's balance values in a run definition (keyed by site ID).</summary>
    public sealed class SiteOverride
    {
        public SiteOverride(string id, int cost, int survivors)
        {
            Id = id ?? "";
            Cost = cost;
            Survivors = survivors;
        }

        public string Id { get; }
        public int Cost { get; }
        public int Survivors { get; }
    }

    /// <summary>One branch's initial public estimate in a run definition (keyed by branch root).</summary>
    public sealed class BranchEstimateOverride
    {
        public BranchEstimateOverride(string rootId, int estimate, string note = null)
        {
            RootId = rootId ?? "";
            Estimate = estimate;
            Note = note;
        }

        public string RootId { get; }
        public int Estimate { get; }
        /// <summary>Replacement sign note, or null to keep the authored one.</summary>
        public string Note { get; }
    }

    /// <summary>
    /// A complete scored run on an authored map: its own round grants, carry limit, site costs,
    /// survivor placements and initial branch estimates. The authored map supplies the terrain
    /// (sites, parent links, depths, names); every balance value comes from here, so nothing is
    /// inherited from another mode's hidden data.
    /// </summary>
    public sealed class RunDefinition
    {
        public string RulesetId = "";
        public IReadOnlyList<int> RoundGrants = Array.Empty<int>();
        public int CarryLimit = -1;
        public bool TelescopeVerification;
        /// <summary>False: branch totals stay unknown until confirmed, and <see cref="Branches"/> is not used.</summary>
        public bool InitialEstimates = true;
        public string Briefing = "";
        public IReadOnlyList<SiteOverride> Sites = Array.Empty<SiteOverride>();
        public IReadOnlyList<BranchEstimateOverride> Branches = Array.Empty<BranchEstimateOverride>();
    }

    public static class StandardRun
    {
        /// <summary>Largest number of people one site may hold (the telescope shows up to four figures).</summary>
        public const int MaxSurvivorsPerSite = 4;

        /// <summary>
        /// Builds the run's specification from the authored terrain. Returns null and fills
        /// <paramref name="errors"/> on any duplicate, unknown or missing site or branch, a bad count,
        /// grant or carry limit, or an invalid result. The authored specification is not changed.
        /// </summary>
        public static ScenarioSpec Build(ScenarioSpec authored, RunDefinition run, List<string> errors)
        {
            if (errors == null) throw new ArgumentNullException(nameof(errors));
            if (authored == null || run == null)
            {
                errors.Add(Loc.T("scenario.1274", "No authored map or run definition."));
                return null;
            }
            int before = errors.Count;
            if (run.RoundGrants == null || run.RoundGrants.Count == 0) errors.Add(Loc.T("scenario.1275", "The run needs at least one round grant."));
            else
                foreach (int grant in run.RoundGrants)
                    if (grant < 0) errors.Add(Loc.T("scenario.1250", "Round grants cannot be negative."));
            if (run.CarryLimit < -1) errors.Add(Loc.T("scenario.1276", "Carry limit must be -1 (unlimited) or at least 0."));

            var sites = new Dictionary<string, SiteOverride>();
            foreach (SiteOverride site in run.Sites ?? Array.Empty<SiteOverride>())
            {
                if (site == null || string.IsNullOrWhiteSpace(site.Id)) { errors.Add(Loc.T("scenario.1277", "A site override has no ID.")); continue; }
                if (site.Id == ScenarioSpec.CampId) { errors.Add(Loc.T("scenario.1278", "Camp cannot be overridden; it is free and empty.")); continue; }
                if (!authored.Contains(site.Id)) { errors.Add(Loc.T("scenario.unknownSite", "Unknown site ID {0}.", site.Id)); continue; }
                if (sites.ContainsKey(site.Id)) { errors.Add(Loc.T("scenario.duplicateSite", "Duplicate site ID {0}.", site.Id)); continue; }
                if (site.Cost < 1) errors.Add(Loc.T("scenario.siteCost", "Site {0} must cost at least 1 point.", site.Id));
                if (site.Survivors < 0 || site.Survivors > MaxSurvivorsPerSite)
                    errors.Add(Loc.T("scenario.sitePeople", "Site {0} must hold 0 to {1} people.", site.Id, MaxSurvivorsPerSite));
                sites[site.Id] = site;
            }
            foreach (NodeSpec node in authored.Nodes)
                if (node.Id != ScenarioSpec.CampId && !sites.ContainsKey(node.Id))
                    errors.Add(Loc.T("scenario.missingSite", "Missing site {0}.", node.Id));

            var estimates = new Dictionary<string, BranchEstimateOverride>();
            foreach (BranchEstimateOverride branch in run.InitialEstimates && run.Branches != null ? run.Branches : Array.Empty<BranchEstimateOverride>())
            {
                if (branch == null || string.IsNullOrWhiteSpace(branch.RootId)) { errors.Add(Loc.T("scenario.1286", "A branch estimate has no root.")); continue; }
                if (authored.FindBranch(branch.RootId) == null) { errors.Add(Loc.T("scenario.unknownBranch", "Unknown branch root {0}.", branch.RootId)); continue; }
                if (estimates.ContainsKey(branch.RootId)) { errors.Add(Loc.T("scenario.duplicateBranch", "Duplicate branch root {0}.", branch.RootId)); continue; }
                if (branch.Estimate < 0) errors.Add(Loc.T("scenario.negativeEstimate", "Branch {0} estimate cannot be negative.", branch.RootId));
                estimates[branch.RootId] = branch;
            }
            foreach (BranchReportSpec branch in authored.Branches)
                if (run.InitialEstimates && !estimates.ContainsKey(branch.RootId)) errors.Add(Loc.T("scenario.missingEstimate", "Missing estimate for branch {0}.", branch.RootId));
            if (errors.Count > before) return null;

            var nodes = new List<NodeSpec>();
            foreach (NodeSpec node in authored.Nodes)
            {
                if (node.Id == ScenarioSpec.CampId) nodes.Add(new NodeSpec(node.Id, node.ParentId, node.Depth, 0, 0, 0));
                else
                {
                    SiteOverride site = sites[node.Id];
                    nodes.Add(new NodeSpec(node.Id, node.ParentId, node.Depth, site.Cost, site.Survivors, 0));
                }
            }
            var branches = new List<BranchReportSpec>();
            SiteNames names = SiteNames.For(run.RulesetId);
            foreach (BranchReportSpec branch in authored.Branches)
            {
                string name = names.Branch(branch.RootId, branch.Name);
                if (!run.InitialEstimates)
                {
                    branches.Add(new BranchReportSpec(name, branch.RootId, BranchReportSpec.Unknown, ""));
                    continue;
                }
                BranchEstimateOverride estimate = estimates[branch.RootId];
                branches.Add(new BranchReportSpec(name, branch.RootId, estimate.Estimate, estimate.Note ?? branch.Note));
            }
            int total = 0;
            foreach (int grant in run.RoundGrants) total += grant;
            var spec = new ScenarioSpec(authored.Name, run.RoundGrants.Count, run.RoundGrants[0], Math.Max(1, total),
                Math.Max(1, authored.Nodes.Count), string.IsNullOrWhiteSpace(run.Briefing) ? authored.Briefing : run.Briefing,
                nodes, branches, Array.Empty<IntelReportSpec>(), authored.CumulativeCosts, run.RoundGrants,
                run.CarryLimit, run.TelescopeVerification, run.RulesetId, run.InitialEstimates);
            List<string> problems = spec.Validate();
            if (problems.Count > 0)
            {
                errors.AddRange(problems);
                return null;
            }
            return spec;
        }
    }
}
