using System;
using System.Collections.Generic;

namespace CLSR.Simulation
{
    /// <summary>
    /// The guided practice round: one round of the standard rules (shared trail prices, private looks,
    /// majority confirmation, carry limit) on the small training graph. It has its own allowance, shows
    /// no branch number before it is confirmed, is never scored, and shares no values with the scored map. Site costs and
    /// people are the training map's own; the authored specification is not changed.
    /// </summary>
    public static class PracticeRun
    {
        /// <summary>v4 asks for a count or Unsure after every look; in v3 both could be skipped, and v2 kept a private note.</summary>
        public const string RulesetId = "practice_round_v4";
        /// <summary>Practice points. The scored game still opens with its own first grant.</summary>
        public const int Allowance = 4;
        public const int CarryLimit = 2;
        /// <summary>What the transition tells the team to expect; checked against the scored run in the offline tests.</summary>
        public const int ScoredOpeningPoints = 2;
        /// <summary>The rest of what the last shared step says about the scored map; same check.</summary>
        /// <summary>The points each scored round adds, as the lesson lists them; same check.</summary>
        public static readonly IReadOnlyList<int> ScoredGrants = new[] { 2, 2, 4, 6 };
        public const int ScoredRounds = 4, ScoredSites = 16, ScoredSitesInRange = 8;

        /// <summary>Where each player looks in the exercise: two different sites of branch A, one of branch B.</summary>
        public static readonly IReadOnlyList<string> Looks = new[] { "A", "C", "B" };
        /// <summary>
        /// What the two example teammates answer after their looks, in the order of <see cref="Looks"/>: a number, and an
        /// Unsure, so that both kinds of marker are on the map. The learner's own answer is theirs, and never prefilled:
        /// the first entry is no answer at all.
        /// </summary>
        public static readonly IReadOnlyList<SightAnswer> Reports = new[] { default, SightAnswer.Count(1), SightAnswer.Unsure };
        /// <summary>The joint plan the exercise ends with: two routes that share A.</summary>
        public static readonly IReadOnlyList<string> Destinations = new[] { "C", "D" };

        /// <summary>Null, with reasons, when the training map no longer supports the exercise.</summary>
        public static ScenarioSpec Build(ScenarioSpec authored, List<string> errors)
        {
            if (errors == null) throw new ArgumentNullException(nameof(errors));
            if (authored == null) { errors.Add(Loc.T("board.1001", "No tutorial map.")); return null; }
            void Expect(string id, string parent, int cost, int people)
            {
                NodeSpec node = authored.Get(id);
                if (node == null || node.ParentId != parent || node.Difficulty != cost || node.Survivors != people)
                    errors.Add(Loc.T("board.1002", "The tutorial needs site {0} beyond {1} with {2} LP and {3} people.", id, parent, cost, people));
            }
            Expect("A", ScenarioSpec.CampId, 1, 0);
            Expect("C", "A", 2, 1);
            Expect("D", "A", 1, 1);
            if (authored.Get("B")?.ParentId != ScenarioSpec.CampId) errors.Add(Loc.T("board.1003", "The tutorial needs branch B at Camp."));
            if (errors.Count > 0) return null;

            var sites = new List<SiteOverride>();
            foreach (NodeSpec node in authored.Nodes)
                if (node.Id != ScenarioSpec.CampId) sites.Add(new SiteOverride(node.Id, node.Difficulty, node.Survivors));
            var branches = new[]
            {
                new BranchReportSpec("Branch A", "A", BranchReportSpec.Unknown, ""),
                new BranchReportSpec("Branch B", "B", BranchReportSpec.Unknown, ""),
            };
            var terrain = new ScenarioSpec(authored.Name, 1, Allowance, Allowance, authored.Nodes.Count, "Practice round.",
                authored.Nodes, branches, Array.Empty<IntelReportSpec>(), authored.CumulativeCosts);
            return StandardRun.Build(terrain, new RunDefinition
            {
                RulesetId = RulesetId,
                RoundGrants = new[] { Allowance },
                CarryLimit = CarryLimit,
                TelescopeVerification = true,
                Briefing = "Practice round.",
                Sites = sites,
                InitialEstimates = false,
            }, errors);
        }
    }

    /// <summary>
    /// The practice round's picture of the telescope rule: trail steps counted on the public graph from Camp,
    /// or from a site a rescue is imagined to have reached. Pure arithmetic on the view it is given. The rule
    /// itself is <see cref="RescueSimulation.CheckObservable"/>; the offline tests hold the two together.
    /// </summary>
    public static class RangeExample
    {
        /// <summary>The farthest site a look can frame, in trail steps beyond reached ground.</summary>
        public const int MaxSteps = 2;
        /// <summary>Where the imagined rescue ends, and the site that would come into range because of it.</summary>
        public const string Reached = "B", Answer = "G";
        /// <summary>The trail both pictures count along.</summary>
        public static readonly IReadOnlyList<string> Trail = new[] { "B", "E", "G" };

        /// <summary>Steps beyond Camp, or beyond the imagined rescue's route: 0 on that route, -1 for an unknown site.</summary>
        public static int Steps(PublicView view, string id, string imagined = null)
        {
            List<PublicNode> path = view.PathFromCamp(id), route = view.PathFromCamp(imagined);
            return path.Count == 0 ? -1 : path.FindAll(site => !route.Contains(site)).Count;
        }

        /// <summary>Every site one or two steps away, in map order.</summary>
        public static List<string> InRange(PublicView view, string imagined = null)
        {
            var sites = new List<string>();
            foreach (PublicNode node in view.Nodes)
                if (Steps(view, node.Id, imagined) is int steps && steps >= 1 && steps <= MaxSteps) sites.Add(node.Id);
            return sites;
        }
    }
}
