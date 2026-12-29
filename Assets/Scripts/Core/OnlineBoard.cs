using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;

namespace CLSR.Online
{
    /// <summary>
    /// The public board on the wire. The service writes it from its own <see cref="PublicView"/>; a game rebuilds the
    /// same view from it, so every price and label on screen uses the ordinary public rules. Nothing here can hold a
    /// hidden number: an unconfirmed total is -1 on the wire and null in the view.
    /// </summary>
    public static class OnlineBoard
    {
        private static int Wire(int? value) => value ?? -1;
        private static int? Known(int value) => value < 0 ? (int?)null : value;

        /// <param name="resolved">Set while the round's result is on screen: the board then belongs to that round and
        /// shows its own balance after paying, not the next round's grant.</param>
        public static WireBoard From(PublicView view, int population, DayOutcome resolved = null)
        {
            return new WireBoard
            {
                has = true, ruleset = view.RulesetId, rounds = view.TotalDays, carryLimit = Wire(view.CarryLimit),
                round = resolved?.Day ?? view.Day, pool = resolved?.BalanceAfterDispatch ?? view.Pool,
                nextGrant = resolved == null ? view.NextGrant : resolved.Day < view.RoundGrants.Count ? view.RoundGrants[resolved.Day] : 0,
                expired = view.PointsExpired, rescued = view.TotalRescued, population = population, over = view.GameOver,
                grants = view.RoundGrants.ToArray(),
                sites = view.Nodes.Select(n => new WireSite
                {
                    id = n.Id, parent = n.ParentId, cost = n.SiteCost ?? 0, reached = n.IsReached, observed = n.ObservedByTeam, rescued = Wire(n.RescuedHere),
                    reports = n.Reports.Select(report => new WireReport { round = report.Round, values = report.Values.ToArray(), unsure = report.Unsure }).ToArray(),
                }).ToArray(),
                branches = view.Nodes.Where(n => n.BranchName != null).Select(n => new WireBranch
                {
                    root = n.Id, name = n.BranchName, observed = n.BranchSitesObserved, needed = n.BranchObservationsNeeded, sites = n.BranchSiteCount,
                    rescued = n.RescuedInBranch, confirmed = n.BranchVerified, total = Wire(n.BranchEstimate), remaining = Wire(n.BranchRemaining),
                }).ToArray(),
            };
        }

        /// <summary>The view a game draws. Depths come from the parents, everything else from the wire.</summary>
        public static PublicView ToView(WireBoard board, string scenarioName)
        {
            var view = new PublicView
            {
                ScenarioName = scenarioName, RulesetId = board.ruleset, Day = board.round, TotalDays = board.rounds, Pool = board.pool, NextGrant = board.nextGrant,
                DailyCap = board.pool, MaxExpeditions = board.sites.Length, SharedPathPricing = true, TelescopeVerification = true,
                CarryLimit = Known(board.carryLimit), PointsExpired = board.expired, TotalRescued = board.rescued, Population = board.population, GameOver = board.over,
                PointsGranted = board.grants.Take(board.round).Sum(), FinalTotalSurvivors = board.over ? board.population : (int?)null,
            };
            view.RoundGrants.AddRange(board.grants);
            var depth = new Dictionary<string, int> { [ScenarioSpec.CampId] = 0 };
            foreach (WireSite site in board.sites)
            {
                int d = depth.TryGetValue(site.parent, out int above) ? above + 1 : 1;
                depth[site.id] = d;
                view.Add(new PublicNode
                {
                    Id = site.id, ParentId = site.parent, Depth = d, Discovery = site.reached ? NodeDiscovery.Reached : NodeDiscovery.Unexplored,
                    SurvivorsRescuedHere = site.rescued > 0, ObservedByTeam = site.observed, KnownDifficulty = site.cost, SiteCost = site.cost,
                    KnownRemainingHere = site.reached ? 0 : (int?)null, RescuedHere = Known(site.rescued),
                    Reports = site.reports.Select(report => new RoundReport(report.round, report.values, report.unsure)).ToList(),
                });
            }
            foreach (WireBranch branch in board.branches)
            {
                PublicNode root = view.Get(branch.root);
                if (root == null) continue;
                root.BranchName = branch.name;
                root.BranchNote = "";
                root.BranchVerified = branch.confirmed;
                root.BranchEstimate = Known(branch.total);
                root.BranchEstimateRevised = branch.confirmed;
                root.BranchRemaining = Known(branch.remaining);
                root.BranchSitesObserved = branch.observed;
                root.BranchObservationsNeeded = branch.needed;
                root.BranchSiteCount = branch.sites;
                root.RescuedInBranch = branch.rescued;
            }
            return view;
        }

        /// <summary>The telescope rule on a public board, the same as <see cref="RescueSimulation.CheckObservable"/>.</summary>
        public static ObservationError CheckObservable(PublicView view, string id)
        {
            if (view.GameOver) return ObservationError.Unavailable;
            List<PublicNode> path = view.PathFromCamp(id);
            if (path.Count == 0) return ObservationError.UnknownSite;
            int unreached = path.Count(n => !n.IsReached);
            return unreached == 0 ? ObservationError.AlreadyReached : unreached > 2 ? ObservationError.OutOfRange : ObservationError.None;
        }

        public static WireOutcome From(DayOutcome outcome) => new WireOutcome
        {
            has = true, round = outcome.Day, opening = outcome.OpeningBalance, spent = outcome.PointsSpent, rescued = outcome.Rescued, balanceAfter = outcome.BalanceAfterDispatch,
            carried = outcome.PointsCarried, expired = outcome.PointsExpired, unused = outcome.UnusedAtEnd, over = outcome.GameOver, newSites = outcome.NewSites.ToArray(),
            dispatches = outcome.Expeditions.Select(e => new WireDispatch { target = e.Target, points = e.Points, rescued = e.Rescued, newSites = e.NewSites.ToArray() }).ToArray(),
        };

        public static DayOutcome ToOutcome(WireOutcome wire)
        {
            var outcome = new DayOutcome
            {
                Day = wire.round, OpeningBalance = wire.opening, PointsSpent = wire.spent, Rescued = wire.rescued, BalanceAfterDispatch = wire.balanceAfter,
                PointsCarried = wire.carried, PointsExpired = wire.expired, UnusedAtEnd = wire.unused, GameOver = wire.over,
            };
            outcome.NewSites.AddRange(wire.newSites);
            foreach (WireDispatch dispatch in wire.dispatches)
            {
                var result = new ExpeditionOutcome { Target = dispatch.target, Points = dispatch.points, Rescued = dispatch.rescued, ReachedTarget = true };
                result.NewSites.AddRange(dispatch.newSites);
                outcome.Expeditions.Add(result);
            }
            return outcome;
        }

        /// <summary>True when this game's own map has the sites, trails and prices the service plays with.</summary>
        public static bool SameMap(WireBoard board, ScenarioSpec spec)
        {
            if (board.ruleset != spec.RulesetId || !board.grants.SequenceEqual(spec.RoundGrants) || board.sites.Length != spec.Nodes.Count - 1) return false;
            foreach (WireSite site in board.sites)
            {
                NodeSpec own = spec.Get(site.id);
                if (own == null || own.ParentId != site.parent || own.Difficulty != site.cost) return false;
            }
            return true;
        }
    }
}
