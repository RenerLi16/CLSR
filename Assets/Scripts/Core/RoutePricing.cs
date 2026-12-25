using System;
using System.Collections.Generic;
using System.Globalization;

namespace CLSR.Simulation
{
    /// <summary>The price of a set of destinations under shared-path rules.</summary>
    public sealed class RouteQuote
    {
        /// <summary>Sum of the authored costs of every site on the selected paths that is still unpaid, each once.</summary>
        public int Total;
        /// <summary>Those unpaid sites, each once: paths in the order given, each from camp outward.</summary>
        public readonly List<string> NewSites = new List<string>();
        /// <summary>First target that is Camp, unknown or not connected to Camp, or null.</summary>
        public string InvalidTarget;
        /// <summary>First target named twice, or null.</summary>
        public string DuplicateTarget;
        public bool IsValid => InvalidTarget == null && DuplicateTarget == null;
    }

    /// <summary>What remains on one first-level branch, from committed visits only.</summary>
    public sealed class BranchOutlook
    {
        public string RootId;
        /// <summary>Leaves (destinations with no trail beyond them) not reached yet.</summary>
        public int LeavesLeft;
        public int LeavesTotal;
        /// <summary>Equal-weight mean of the standalone remaining route price of each unreached leaf; 0 when none are left.</summary>
        public double AveragePrice;
        public bool AllReached => LeavesLeft == 0;

        /// <summary>"2 destinations left · average 3.5 points.", "1 destination left · 2 points." or "All destinations reached."</summary>
        public string Text
        {
            get
            {
                if (AllReached) return Loc.T("route.548", "All destinations reached.");
                string price = RoutePricing.FormatPoints(AveragePrice);
                return LeavesLeft == 1
                    ? Loc.T("hud.outlook.one", "1 destination left · {price}.", price)
                    : Loc.T("hud.outlook.many", "{n} destinations left · average {price}.", LeavesLeft, price);
            }
        }
    }

    /// <summary>
    /// The single shared-path pricing rule. The simulation (authoritative charge) and the
    /// player-visible view (quotes, marginal costs, branch averages) both call this, so a
    /// preview can never disagree with the charge applied on confirmation.
    /// Pricing never changes state.
    /// </summary>
    public static class RoutePricing
    {
        /// <summary>
        /// Collects the sites on the path from camp to each target, takes each site once, drops
        /// sites already paid (reached in an earlier round) and sums the rest. Camp costs zero.
        /// The result does not depend on the order of <paramref name="targets"/>.
        /// </summary>
        /// <param name="parentOf">Parent of a site, Camp's id for first-level sites, null if unknown.</param>
        public static RouteQuote Quote(IEnumerable<string> targets, Func<string, string> parentOf,
            Func<string, int> costOf, Func<string, bool> isPaid)
        {
            var quote = new RouteQuote();
            if (targets == null) return quote;
            var named = new HashSet<string>();
            var counted = new HashSet<string>();
            foreach (string target in targets)
            {
                List<string> path = Path(target, parentOf);
                if (path.Count == 0)
                {
                    if (quote.InvalidTarget == null) quote.InvalidTarget = target ?? "";
                    continue;
                }
                if (!named.Add(target))
                {
                    if (quote.DuplicateTarget == null) quote.DuplicateTarget = target;
                    continue;
                }
                foreach (string site in path)
                {
                    if (isPaid(site) || !counted.Add(site)) continue;
                    quote.Total += Math.Max(0, costOf(site));
                    quote.NewSites.Add(site);
                }
            }
            return quote;
        }

        /// <summary>Sites from the first one after Camp to the target; empty for Camp, unknown ids or cycles.</summary>
        public static List<string> Path(string target, Func<string, string> parentOf)
        {
            var reverse = new List<string>();
            if (string.IsNullOrEmpty(target) || target == ScenarioSpec.CampId) return reverse;
            var seen = new HashSet<string>();
            string current = target;
            while (current != ScenarioSpec.CampId)
            {
                string parent = parentOf(current);
                if (parent == null || !seen.Add(current)) return new List<string>();
                reverse.Add(current);
                current = parent;
            }
            reverse.Reverse();
            return reverse;
        }

        /// <summary>"2 points", "1 point", "3.5 points": at most one decimal place.</summary>
        public static string FormatPoints(double value)
        {
            double rounded = Math.Round(value, 1, MidpointRounding.AwayFromZero);
            string number = rounded.ToString("0.#", CultureInfo.InvariantCulture);
            return rounded == 1 ? Loc.T("hud.routePoint", "{n} point", number) : Loc.T("hud.routePoints", "{n} points", number);
        }

        public static string FormatPoints(int value) => FormatPoints((double)value);
    }
}
