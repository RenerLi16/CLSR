using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CLSR.Simulation
{
    /// <summary>One anonymous, structured initial judgment. No names, confidence or free text.</summary>
    public sealed class SupportJudgment
    {
        public string Branch;
        public string Reason;
        public IReadOnlyList<Leg> Plan;
    }

    /// <summary>
    /// Builds the rescue-support-v2 request body from the player-visible view
    /// only. Both AI conditions receive exactly this projection; only the
    /// condition string differs. The builder cannot see hidden scenario values.
    /// </summary>
    public static class SupportSnapshot
    {
        public const string Version = "rescue-support-v2";

        public static string Build(string condition, PublicView view, IReadOnlyList<Leg> provisional,
            IEnumerable<SupportJudgment> judgments)
        {
            if (view.SharedPathPricing) return BuildShared(condition, view, provisional, judgments);
            var json = new StringBuilder(4096);
            json.Append("{\"version\":").Append(Quote(Version))
                .Append(",\"condition\":").Append(Quote(condition))
                .Append(",\"context\":{")
                .Append("\"day\":").Append(Number(view.Day))
                .Append(",\"total_days\":").Append(Number(view.TotalDays))
                .Append(",\"points_available\":").Append(Number(view.Pool))
                .Append(",\"daily_cap\":").Append(Number(view.DailyCap))
                .Append(",\"max_expeditions\":").Append(Number(view.MaxExpeditions))
                .Append(view.CumulativeCosts ? ",\"cumulative_costs\":true" : "")
                .Append(",\"sites\":[");

            bool first = true;
            foreach (PublicNode node in view.Nodes)
            {
                if (!first) json.Append(',');
                first = false;
                json.Append("{\"id\":").Append(Quote(node.Id))
                    .Append(",\"parent\":").Append(Quote(node.ParentId))
                    .Append(",\"known_difficulty\":").Append(Number(node.KnownDifficulty))
                    .Append(",\"initial_branch_report\":").Append(Number(node.InitialBranchReport))
                    .Append(",\"initial_branch_note\":")
                    .Append(Quote(string.IsNullOrEmpty(node.BranchNote) ? null : node.BranchNote))
                    .Append(",\"known_branch_remaining\":").Append(Number(node.KnownBranchRemaining))
                    .Append(",\"known_remaining_here\":").Append(Number(node.KnownRemainingHere))
                    .Append(",\"known_remaining_beyond\":").Append(Number(node.KnownRemainingBeyond))
                    .Append(",\"available_cache_reward\":").Append(Number(node.AvailableCacheReward))
                    .Append('}');
            }

            json.Append("],\"released_route_reports\":[");
            for (int i = 0; i < view.ReleasedReports.Count; i++)
            {
                if (i > 0) json.Append(',');
                json.Append(Quote(view.ReleasedReports[i]));
            }
            json.Append("],\"provisional_plan\":").Append(Plan(provisional)).Append(",\"initial_judgments\":[");
            first = true;
            if (judgments != null)
            {
                foreach (SupportJudgment judgment in judgments)
                {
                    if (!first) json.Append(',');
                    first = false;
                    json.Append("{\"branch\":").Append(Quote(judgment.Branch))
                        .Append(",\"reason\":").Append(Quote(judgment.Reason))
                        .Append(",\"plan\":").Append(Plan(judgment.Plan)).Append('}');
                }
            }
            return json.Append("]}}").ToString();
        }

        /// <summary>
        /// Shared-path rounds. Plans are destination lists (no per-team points); every site carries
        /// its public cost, whether it has been reached, and its standalone remaining route price;
        /// first-level sites carry the branch's public total (null while it is unknown) and its
        /// remaining-leaf outlook. These route quotes are the same for every condition. Nothing private (sightings,
        /// unrevealed counts, unreleased reports) is in the view, so nothing private can be sent.
        /// </summary>
        private static string BuildShared(string condition, PublicView view, IReadOnlyList<Leg> provisional,
            IEnumerable<SupportJudgment> judgments)
        {
            SiteNames names = SiteNames.For(view.RulesetId); // the labels players see, translated once
            var json = new StringBuilder(6144);
            json.Append("{\"version\":").Append(Quote(Version))
                .Append(",\"condition\":").Append(Quote(condition))
                .Append(",\"context\":{")
                .Append("\"shared_path_costs\":true")
                .Append(",\"day\":").Append(Number(view.Day))
                .Append(",\"total_days\":").Append(Number(view.TotalDays))
                .Append(",\"points_available\":").Append(Number(view.Pool));
            // Four-round rules: the carry limit and released telescope progress, the same public
            // information the board shows. Which sites were seen, and any count, stays private.
            bool telescope = view.TelescopeVerification;
            if (telescope) json.Append(",\"carry_limit\":").Append(Number(view.CarryLimit));
            json.Append(",\"upcoming_grants\":[");
            for (int round = view.Day + 1; round <= view.RoundGrants.Count; round++)
            {
                if (round > view.Day + 1) json.Append(',');
                json.Append(Number(view.RoundGrants[round - 1]));
            }
            json.Append("],\"sites\":[");

            bool first = true;
            foreach (PublicNode node in view.Nodes)
            {
                if (!first) json.Append(',');
                first = false;
                bool root = node.ParentId == ScenarioSpec.CampId;
                BranchOutlook outlook = root ? view.Outlook(node.Id) : null;
                json.Append("{\"id\":").Append(Quote(names.Site(node.Id)))
                    .Append(",\"parent\":").Append(Quote(names.Site(node.ParentId)))
                    .Append(",\"known_difficulty\":").Append(Number(node.KnownDifficulty))
                    .Append(",\"initial_branch_report\":").Append(Number(node.InitialBranchReport))
                    .Append(",\"initial_branch_note\":")
                    .Append(Quote(string.IsNullOrEmpty(node.BranchNote) ? null : node.BranchNote))
                    .Append(",\"known_branch_remaining\":").Append(Number(node.KnownBranchRemaining))
                    .Append(",\"known_remaining_here\":").Append(Number(node.KnownRemainingHere))
                    .Append(",\"known_remaining_beyond\":").Append(Number(node.KnownRemainingBeyond))
                    .Append(",\"available_cache_reward\":null")
                    .Append(",\"reached\":").Append(node.IsReached ? "true" : "false")
                    .Append(",\"route_quote\":").Append(Number(view.StandalonePrice(node.Id)))
                    .Append(",\"branch_estimate\":").Append(Number(node.BranchEstimate))
                    .Append(",\"remaining_destinations\":").Append(Number(outlook?.LeavesLeft))
                    .Append(",\"average_remaining_quote\":")
                    .Append(outlook == null || outlook.AllReached ? "null" :
                        System.Math.Round(outlook.AveragePrice, 1).ToString("0.0", CultureInfo.InvariantCulture));
                if (telescope)
                    json.Append(",\"rescued_here\":").Append(Number(node.RescuedHere))
                        .Append(",\"branch_verified\":").Append(root ? (node.BranchVerified ? "true" : "false") : "null")
                        .Append(",\"branch_remaining\":").Append(Number(root ? node.BranchRemaining : null))
                        .Append(",\"sites_observed\":").Append(Number(root ? node.BranchSitesObserved : (int?)null))
                        .Append(",\"observations_needed\":").Append(Number(root ? node.BranchObservationsNeeded : (int?)null));
                json.Append('}');
            }

            json.Append("],\"released_route_reports\":[");
            for (int i = 0; i < view.ReleasedReports.Count; i++)
            {
                if (i > 0) json.Append(',');
                json.Append(Quote(view.ReleasedReports[i]));
            }
            json.Append("],\"provisional_plan\":").Append(Destinations(provisional, names))
                .Append(",\"provisional_plan_cost\":").Append(Number(view.Quote(Targets(provisional)).Total))
                .Append(",\"initial_judgments\":[");
            first = true;
            if (judgments != null)
            {
                foreach (SupportJudgment judgment in judgments)
                {
                    if (!first) json.Append(',');
                    first = false;
                    json.Append("{\"branch\":").Append(Quote(names.Site(judgment.Branch)))
                        .Append(",\"reason\":").Append(Quote(judgment.Reason))
                        .Append(",\"plan\":").Append(Destinations(judgment.Plan, names)).Append('}');
                }
            }
            return json.Append("]}}").ToString();
        }

        private static List<string> Targets(IReadOnlyList<Leg> plan)
        {
            var targets = new List<string>();
            if (plan != null) foreach (Leg leg in plan) targets.Add(leg.Target);
            return targets;
        }

        private static string Destinations(IReadOnlyList<Leg> plan, SiteNames names)
        {
            var json = new StringBuilder("[");
            if (plan != null)
            {
                for (int i = 0; i < plan.Count; i++)
                {
                    if (i > 0) json.Append(',');
                    json.Append("{\"target\":").Append(Quote(names.Site(plan[i].Target))).Append('}');
                }
            }
            return json.Append(']').ToString();
        }

        private static string Plan(IReadOnlyList<Leg> plan)
        {
            var json = new StringBuilder("[");
            if (plan != null)
            {
                for (int i = 0; i < plan.Count; i++)
                {
                    if (i > 0) json.Append(',');
                    json.Append("{\"target\":").Append(Quote(plan[i].Target))
                        .Append(",\"points\":").Append(Number(plan[i].Points)).Append('}');
                }
            }
            return json.Append(']').ToString();
        }

        private static string Number(int? value) =>
            value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "null";

        public static string Quote(string value)
        {
            if (value == null) return "null";
            var json = new StringBuilder("\"");
            foreach (char c in value)
            {
                if (c == '\\' || c == '"') json.Append('\\').Append(c);
                else if (c < ' ' || char.IsSurrogate(c))
                    json.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else json.Append(c);
            }
            return json.Append('"').ToString();
        }
    }
}
