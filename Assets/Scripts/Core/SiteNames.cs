using System.Collections.Generic;

namespace CLSR.Simulation
{
    /// <summary>
    /// The one mapping between stable site IDs (scene objects, telescope anchors, logs, research rows) and the
    /// labels players read. It depends on the ruleset, because the same characters mean different sites on each
    /// side: internal C1 is shown as D1, while internal R1 is shown as C1. Always translate once, from the
    /// original ID, and never translate a label again. Rulesets without an entry show their own IDs.
    /// </summary>
    public sealed class SiteNames
    {
        public static readonly SiteNames Stable = new SiteNames(new Dictionary<string, string>(), new Dictionary<string, string>());
        public static readonly SiteNames Cedar = FromPrefixes(
            ("N", 4, "A", "Alpine Ridge"), ("W", 4, "B", "Birch Woods"), ("R", 5, "C", "Creek Road"), ("C", 3, "D", "Drift Pass"));
        public static readonly SiteNames Practice = new SiteNames(new Dictionary<string, string>
        {
            ["A"] = "A1", ["C"] = "A2", ["D"] = "A3", ["B"] = "B1", ["E"] = "B2", ["F"] = "B3", ["G"] = "B4",
        }, new Dictionary<string, string>());

        private readonly Dictionary<string, string> labels, branches, ids = new Dictionary<string, string>();

        private SiteNames(Dictionary<string, string> labels, Dictionary<string, string> branches)
        {
            this.labels = labels;
            this.branches = branches;
            foreach (KeyValuePair<string, string> pair in labels) ids.Add(pair.Value, pair.Key); // a repeated label throws here
        }

        public static SiteNames For(string ruleset) =>
            ruleset == CedarBalance.Ruleset ? Cedar : ruleset == PracticeRun.RulesetId ? Practice : Stable;

        private static SiteNames FromPrefixes(params (string prefix, int sites, string shown, string name)[] map)
        {
            var labels = new Dictionary<string, string>();
            var branches = new Dictionary<string, string>();
            foreach (var (prefix, sites, shown, name) in map)
            {
                branches.Add(prefix + "1", name);
                for (int i = 1; i <= sites; i++) labels.Add(prefix + i, shown + i);
            }
            return new SiteNames(labels, branches);
        }

        /// <summary>The label players see for a stable ID. Camp and unlisted IDs stay as they are.</summary>
        public string Site(string id) => id != null && labels.TryGetValue(id, out string label) ? label : id;

        /// <summary>The stable ID behind a label, or null when this ruleset shows no such label.</summary>
        public string Id(string label) => labels.Count == 0 ? label : label != null && ids.TryGetValue(label, out string id) ? id : null;

        /// <summary>A branch's shown name by its stable root ID, or the authored name.</summary>
        public string Branch(string root, string authored) => root != null && branches.TryGetValue(root, out string name) ? name : authored;
    }
}
