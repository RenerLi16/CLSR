using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CLSR.Simulation
{
    /// <summary>
    /// Turns public game state and plans into research columns. Reads <see cref="PublicView"/> only, so no
    /// unreached site's people and no solution can reach the file.
    /// </summary>
    public static class ResearchFacts
    {
        /// <summary>Unique destinations in the map's own order, whatever order they were added in.</summary>
        public static List<string> Order(PublicView view, IEnumerable<string> targets)
        {
            var wanted = new HashSet<string>(targets ?? Array.Empty<string>());
            return view.Nodes.Where(n => wanted.Contains(n.Id)).Select(n => n.Id).ToList();
        }

        /// <summary>Fills the plan columns for a change from one draft to another (equal for a lock).</summary>
        public static ResearchRow Plan(ResearchRow row, PublicView view, IEnumerable<string> before, IEnumerable<string> after)
        {
            List<string> old = Order(view, before), now = Order(view, after);
            int costBefore = view.Quote(old).Total, cost = view.Quote(now).Total;
            return row.Set("targets_before", old).Set("targets_after", now)
                .Set("added_targets", now.Except(old)).Set("removed_targets", old.Except(now))
                .Set("empty_plan", now.Count == 0).Set("dispatch_count", now.Count)
                .Set("cost_before", costBefore).Set("plan_cost", cost).Set("cost_delta", cost - costBefore)
                .Set("points_available", view.Pool).Set("shortfall", Math.Max(0, cost - view.Pool))
                .Set("would_carry", view.CarriedAfter(cost)).Set("would_expire", view.ExpiringAfter(cost))
                .Set("paths_json", Paths(view, now));
        }

        /// <summary>{"paths":{"C2":["C1","C2"]},"new_sites":[{"site":"C1","cost":1}]}: shared trail appears once under new_sites.</summary>
        public static string Paths(PublicView view, IReadOnlyList<string> targets)
        {
            var json = new StringBuilder("{\"paths\":{");
            for (int i = 0; i < targets.Count; i++)
                json.Append(i > 0 ? "," : "").Append(SupportSnapshot.Quote(targets[i])).Append(':')
                    .Append(ResearchRow.JsonArray(view.PathFromCamp(targets[i]).Select(n => n.Id)));
            json.Append("},\"new_sites\":[");
            List<string> paid = Order(view, view.Quote(targets).NewSites);
            for (int i = 0; i < paid.Count; i++)
                json.Append(i > 0 ? "," : "").Append("{\"site\":").Append(SupportSnapshot.Quote(paid[i])).Append(",\"cost\":").Append(Number(view.Get(paid[i]).SiteCost)).Append('}');
            return json.Append("]}").ToString();
        }

        /// <summary>The public trail graph, prices, balance, released player reports, branch progress and visible outcomes.</summary>
        public static string PublicState(PublicView view)
        {
            var json = new StringBuilder("{\"round\":").Append(Number(view.Day)).Append(",\"rounds\":").Append(Number(view.TotalDays))
                .Append(",\"balance\":").Append(Number(view.Pool)).Append(",\"next_grant\":").Append(Number(view.NextGrant))
                .Append(",\"carry_limit\":").Append(Number(view.CarryLimit)).Append(",\"points_expired\":").Append(Number(view.PointsExpired))
                .Append(",\"rescued_total\":").Append(Number(view.TotalRescued)).Append(",\"over\":").Append(view.GameOver ? "true" : "false").Append(",\"sites\":[");
            bool first = true;
            foreach (PublicNode node in view.Nodes)
            {
                json.Append(first ? "" : ",").Append("{\"id\":").Append(SupportSnapshot.Quote(node.Id)).Append(",\"parent\":").Append(SupportSnapshot.Quote(node.ParentId))
                    .Append(",\"cost\":").Append(Number(node.SiteCost)).Append(",\"reached\":").Append(node.IsReached ? "true" : "false")
                    .Append(",\"rescued\":").Append(Number(node.RescuedHere)).Append(",\"observed\":").Append(node.ObservedByTeam ? "true" : "false")
                    .Append(",\"reports\":").Append(Reports(node.Reports)).Append('}');
                first = false;
            }
            json.Append("],\"branches\":[");
            first = true;
            foreach (PublicNode root in view.Nodes.Where(n => n.BranchName != null))
            {
                json.Append(first ? "" : ",").Append("{\"id\":").Append(SupportSnapshot.Quote(root.Id)).Append(",\"name\":").Append(SupportSnapshot.Quote(root.BranchName))
                    .Append(",\"initial_estimate\":").Append(Number(root.InitialBranchReport)).Append(",\"total\":").Append(Number(root.BranchEstimate))
                    .Append(",\"verified\":").Append(root.BranchVerified ? "true" : "false").Append(",\"observed\":").Append(Number(root.BranchSitesObserved))
                    .Append(",\"needed\":").Append(Number(root.BranchObservationsNeeded)).Append(",\"sites\":").Append(Number(root.BranchSiteCount))
                    .Append(",\"rescued\":").Append(Number(root.RescuedInBranch)).Append(",\"remaining\":").Append(Number(root.BranchRemaining)).Append('}');
                first = false;
            }
            return json.Append("]}").ToString();
        }

        /// <summary>[{"round":1,"values":[0,2],"unsure_count":1}]: every released answer by round, without a player.</summary>
        public static string Reports(IReadOnlyList<RoundReport> reports) => "[" + string.Join(",", reports.Select(report =>
            "{\"round\":" + Number(report.Round) + ",\"values\":[" + string.Join(",", report.Values.Select(value => Number(value))) + "],\"unsure_count\":" + Number(report.Unsure) + "}")) + "]";

        /// <summary>report_status of a look row: submitted, unsure, or no_opportunity when no look was completed. report_skipped is in old records only.</summary>
        public static string ReportStatus(SightReport state) => state switch
        {
            SightReport.Submitted => "submitted",
            SightReport.Unsure => "unsure",
            SightReport.Skipped => "report_skipped",
            SightReport.None => "no_opportunity",
            _ => null, // still open: nothing is claimed about it
        };

        private static string Number(int? value) => value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "null";

        /// <summary>"ConnectionError:500" → "connectionerror_500": a short code without free text.</summary>
        public static string Code(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var code = new StringBuilder();
            foreach (char c in text.ToLowerInvariant())
            {
                if (code.Length >= 40) break;
                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') code.Append(c);
                else if (code.Length > 0 && code[code.Length - 1] != '_') code.Append('_');
            }
            return code.ToString().Trim('_') is string s && s.Length > 0 ? s : "other";
        }
    }
}
