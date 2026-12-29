using System;
using System.Collections.Generic;
using System.Linq;

namespace CLSR.Simulation
{
    // A Cedar Valley board without initial estimates. The scenario asset holds the authored source board, V3, with its
    // terrain. New scored games play the release board, V5, which is derived here on the same terrain with its own prices
    // and placements. The development boards are derived here too, and only a developer can choose one. The
    // offline audit and the editor preview read the designer's preset files through the same fields, and the editor importer checks that
    // they are equal. A board's name stands for its public prices: other prices under the same name are refused.
    // The release board and the final-round candidate also have their own placements, and their names stand for those too.
    [Serializable]
    public sealed class CedarBalance
    {
        /// <summary>The authored board of the scenario asset, V3. Frozen: its name keeps the meaning it has in earlier records. Not the default for new games.</summary>
        public const string Ruleset = "cedar_four_round_v3";
        /// <summary>The price candidate of Cedar 16: A2 costs 3 instead of 2, A4 costs 1 instead of 2. For development and evaluation only.</summary>
        public const string Candidate = "cedar_four_round_v4_dev";
        /// <summary>
        /// The final-round candidate of Cedar 17, for development and evaluation only: its own prices and its own placements.
        /// The name is known everywhere, so that a release can refuse it. Player builds do not play it under this name,
        /// except a local fixture build made for it. The release board shares its two tables.
        /// </summary>
        public const string FinalRound = "cedar_four_round_v5_dev";
        /// <summary>The release board, V5: the default of every new scored game, in every build. Same tables as <see cref="FinalRound"/>, its own name.</summary>
        public const string Release = "cedar_four_round_v5";
        /// <summary>Every board this program can play, the authored one first.</summary>
        public static readonly IReadOnlyList<string> Boards = HasFinalRound ? new[] { Ruleset, Candidate, FinalRound, Release } : new[] { Ruleset, Candidate, Release };
#if !UNITY_5_3_OR_NEWER || UNITY_EDITOR || CLSR_FINAL_ROUND_CANDIDATE
        public const bool HasFinalRound = true;
#else
        public const bool HasFinalRound = false;
#endif
        // The one authoritative copy of the V5 tables, for the release board and the candidate it came from. In every build.
        private static int[] V5Costs => new[] { 3, 1, 1, 1, 3, 2, 1, 1, 1, 5, 2, 2, 1, 2, 1, 2 };
        private static int[] V5Survivors => new[] { 2, 3, 2, 2, 0, 0, 0, 0, 1, 4, 0, 2, 4, 0, 1, 0 };
        private static readonly string[] Sites = { "N1", "N2", "N3", "N4", "W1", "W2", "W3", "W4", "R1", "R2", "R3", "R4", "R5", "C1", "C2", "C3" };

        public string rulesetId;
        public bool initialEstimates;
        public int[] grants, costs, survivors;
        public string[] ids;
        public int carry;

        public static bool IsBoard(string ruleset) => ruleset == Release || ruleset == Ruleset || ruleset == Candidate || HasFinalRound && ruleset == FinalRound;

        /// <summary>The board plays the V5 tables: the release board, or the candidate where this program has it.</summary>
        public static bool IsV5(string ruleset) => ruleset == Release || HasFinalRound && ruleset == FinalRound;

        /// <summary>The public price of each site on a board, in map order, or null for an unknown board.</summary>
        public static IReadOnlyList<int> PublicCosts(string ruleset) =>
            ruleset == Ruleset ? new[] { 3, 2, 1, 2, 2, 1, 1, 1, 1, 1, 2, 1, 1, 1, 1, 2 } :
            ruleset == Candidate ? new[] { 3, 3, 1, 1, 2, 1, 1, 1, 1, 1, 2, 1, 1, 1, 1, 2 } :
            IsV5(ruleset) ? V5Costs : null;

        /// <summary>
        /// The same map under another known board: its name and its public prices, and for a V5 board its own placements.
        /// Trails, grants and the carry limit stay the authored ones, so a derived board can never differ in those. V5
        /// placements never go to an earlier board: that has none here, and <see cref="Build"/> refuses it.
        /// </summary>
        public CedarBalance As(string board) => new CedarBalance
        {
            rulesetId = board, initialEstimates = initialEstimates, grants = grants, ids = ids, carry = carry,
            survivors = board == rulesetId ? survivors : IsV5(board) ? V5Survivors : IsV5(rulesetId) ? null : survivors,
            costs = board == rulesetId ? costs : PublicCosts(board)?.ToArray(),
        };

        /// <summary>Something was authored here. Whether it is valid is decided by <see cref="Build"/>, with reasons.</summary>
        public bool IsAuthored => !string.IsNullOrEmpty(rulesetId) || ids != null && ids.Length > 0;

        public ScenarioSpec Build(ScenarioSpec terrain, List<string> errors)
        {
            if (terrain == null || !IsBoard(rulesetId) || initialEstimates ||
                ids == null || !ids.SequenceEqual(Sites) || costs?.Length != ids.Length || survivors?.Length != ids.Length ||
                !ids.SequenceEqual(terrain.Nodes.Where(n => n.Id != ScenarioSpec.CampId).Select(n => n.Id)) ||
                grants == null || !grants.SequenceEqual(new[] { 2, 2, 4, 6 }) || carry != 2 || survivors.Sum() != 21)
            {
                errors.Add(Loc.T("board.915", "Expected the four-round Cedar V3 preset and matching terrain."));
                return null;
            }
            if (!costs.SequenceEqual(PublicCosts(rulesetId)))
            {
                errors.Add(Loc.T("board.prices", "The prices do not belong to the board {0}.", rulesetId));
                return null;
            }
            // The price candidate keeps the placements of V3, so only the V5 boards have a second table to match.
            if (IsV5(rulesetId) && !survivors.SequenceEqual(V5Survivors))
            {
                errors.Add(Loc.T("board.people", "The survivor placements do not belong to the board {0}.", rulesetId));
                return null;
            }

            return StandardRun.Build(terrain, new RunDefinition
            {
                RulesetId = rulesetId,
                RoundGrants = grants,
                CarryLimit = carry,
                TelescopeVerification = true,
                InitialEstimates = false,
                Briefing = "Observe distinct sites to confirm a branch total. Unused EP carry over up to 2.",
                Sites = ids.Select((id, i) => new SiteOverride(id, costs[i], survivors[i])).ToArray(),
            }, errors);
        }
    }
}
