using System;
using System.Collections.Generic;
using System.Linq;

namespace CLSR.Simulation
{
    // The scored Cedar Valley map without initial estimates. The scenario asset holds the serialized copy that
    // the game and every build use. The offline audit and the editor preview read the designer's
    // V3/preset.json through the same fields, and the editor importer checks that the two are equal.
    [Serializable]
    public sealed class CedarBalance
    {
        public const string Ruleset = "cedar_four_round_v3";
        public string rulesetId;
        public bool initialEstimates;
        public int[] grants, costs, survivors;
        public string[] ids;
        public int carry;

        /// <summary>Something was authored here. Whether it is valid is decided by <see cref="Build"/>, with reasons.</summary>
        public bool IsAuthored => !string.IsNullOrEmpty(rulesetId) || ids != null && ids.Length > 0;

        public ScenarioSpec Build(ScenarioSpec terrain, List<string> errors)
        {
            if (terrain == null || rulesetId != Ruleset || initialEstimates ||
                ids == null || ids.Length != 16 || costs?.Length != ids.Length || survivors?.Length != ids.Length ||
                !ids.SequenceEqual(terrain.Nodes.Where(n => n.Id != ScenarioSpec.CampId).Select(n => n.Id)) ||
                grants == null || !grants.SequenceEqual(new[] { 2, 2, 4, 6 }) || carry != 2 || survivors.Sum() != 21)
            {
                errors.Add(Loc.T("board.915", "Expected the four-round Cedar V3 preset and matching terrain."));
                return null;
            }

            return StandardRun.Build(terrain, new RunDefinition
            {
                RulesetId = Ruleset,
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
