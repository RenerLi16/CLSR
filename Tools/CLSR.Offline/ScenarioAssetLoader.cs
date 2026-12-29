using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CLSR.Simulation;

namespace CLSR.Offline
{
    /// <summary>
    /// Reads RescueScenarioData .asset files (Unity YAML) into ScenarioSpec, so the
    /// offline tools use exactly the scenarios the game ships. Supports the
    /// subset Unity writes for this class: nested maps, "- " lists, [] and
    /// plain, single- or double-quoted scalars (with \x, \u escapes).
    /// </summary>
    public static class ScenarioAssetLoader
    {
        public static ScenarioSpec Load(string path) => Parse(File.ReadAllText(path));

        /// <summary>The map's six-round study run (shared-path rules), or null when the asset defines none.</summary>
        public static ScenarioSpec LoadSixRound(string path) => ParseSixRound(File.ReadAllText(path));

        public static ScenarioSpec Parse(string text) => ToSpec(ParseRoot(text));

        /// <summary>Mirrors ScenarioController.ToSixRoundSpec in the game.</summary>
        public static ScenarioSpec ParseSixRound(string text)
        {
            var root = ParseRoot(text);
            if (!root.TryGetValue("sixRoundRun", out object value) || !(value is Dictionary<string, object> run) ||
                Int(run, "enabled") == 0)
                return null;
            var grants = Ints(run, "roundGrants");
            if (grants.Count == 0) return null;

            ScenarioSpec authored = ToSpec(root);
            var notes = new Dictionary<string, string>();
            foreach (var note in Items(run, "branchNotes")) notes[Str(note, "rootNodeId")] = Str(note, "note");
            var branches = new List<BranchReportSpec>();
            foreach (BranchReportSpec branch in authored.Branches)
                branches.Add(new BranchReportSpec(branch.Name, branch.RootId, branch.ReportedSurvivors,
                    notes.TryGetValue(branch.RootId, out string text2) ? text2 : branch.Note));
            string briefing = Str(run, "briefing");
            return authored.WithSharedRounds(grants, briefing.Trim().Length > 0 ? briefing : authored.Briefing,
                branches, Reports(run));
        }

        /// <summary>The scored V3 run exactly as the asset serializes it, or null when it has none.</summary>
        public static CedarBalance LoadObservationRun(string path) => ParseObservationRun(File.ReadAllText(path));

        private static CedarBalance ParseObservationRun(string text)
        {
            var root = ParseRoot(text);
            if (!root.TryGetValue("observationRun", out object value) || !(value is Dictionary<string, object> run)) return null;
            var ids = new List<string>();
            if (run.TryGetValue("ids", out object listed) && listed is List<object> items)
                foreach (object item in items) ids.Add(item as string);
            return new CedarBalance
            {
                rulesetId = Str(run, "rulesetId"), initialEstimates = Int(run, "initialEstimates") != 0, carry = Int(run, "carry"),
                grants = Ints(run, "grants").ToArray(), costs = Ints(run, "costs").ToArray(), survivors = Ints(run, "survivors").ToArray(), ids = ids.ToArray(),
            };
        }

        /// <summary>The map as the scored game plays it. Mirrors ScenarioController.UseStandardRunRules.</summary>
        /// <param name="board">Another known board on the same map (<see cref="CedarBalance.As"/>). Null: the authored source board, V3, and not the default of new games.</param>
        public static ScenarioSpec LoadScored(string path, List<string> errors = null, string board = null) =>
            ParseScored(File.ReadAllText(path), errors ?? new List<string>(), board);

        /// <summary>The same from the asset's text (the room service carries it inside its own program).</summary>
        public static ScenarioSpec ParseScored(string text, List<string> errors, string board = null)
        {
            CedarBalance run = ParseObservationRun(text);
            return (board == null ? run : run?.As(board))?.Build(Parse(text), errors);
        }

        /// <summary>The archived V2 run (public estimates), or null when the asset defines none. Errors go to <paramref name="errors"/>.</summary>
        public static ScenarioSpec LoadFourRound(string path, List<string> errors = null) =>
            ParseFourRound(File.ReadAllText(path), errors ?? new List<string>());

        /// <summary>Mirrors ScenarioController.ToFourRoundDefinition / ToFourRoundSpec in the game.</summary>
        public static RunDefinition ParseFourRoundDefinition(string text)
        {
            var root = ParseRoot(text);
            if (!root.TryGetValue("fourRoundRun", out object value) || !(value is Dictionary<string, object> run) ||
                Int(run, "enabled") == 0)
                return null;
            var grants = Ints(run, "roundGrants");
            var notes = new Dictionary<string, string>();
            foreach (var note in Items(run, "branchNotes")) notes[Str(note, "rootNodeId")] = Str(note, "note");
            var sites = new List<SiteOverride>();
            foreach (var site in Items(run, "sites"))
                sites.Add(new SiteOverride(Str(site, "nodeId"), Int(site, "cost"), Int(site, "survivors")));
            var branches = new List<BranchEstimateOverride>();
            foreach (var estimate in Items(run, "branchEstimates"))
            {
                string rootId = Str(estimate, "rootNodeId");
                branches.Add(new BranchEstimateOverride(rootId, Int(estimate, "reportedSurvivors", -1),
                    notes.TryGetValue(rootId, out string note) ? note : null));
            }
            string ruleset = Str(run, "rulesetId");
            return new RunDefinition
            {
                RulesetId = ruleset.Trim().Length > 0 ? ruleset : StudyProtocol.EstimateRuleset,
                RoundGrants = grants,
                CarryLimit = Int(run, "carryLimit", 2),
                TelescopeVerification = Int(run, "telescopeVerification", 1) != 0,
                Briefing = Str(run, "briefing"),
                Sites = sites,
                Branches = branches,
            };
        }

        public static ScenarioSpec ParseFourRound(string text, List<string> errors)
        {
            RunDefinition run = ParseFourRoundDefinition(text);
            return run == null ? null : StandardRun.Build(Parse(text), run, errors);
        }

        private static Dictionary<string, object> ParseRoot(string text)
        {
            var lines = new List<string>();
            bool inBody = false;
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (!inBody)
                {
                    if (raw.StartsWith("MonoBehaviour:", StringComparison.Ordinal)) inBody = true;
                    continue;
                }
                if (raw.Trim().Length == 0) continue;
                lines.Add(raw);
            }

            int index = 0;
            return ParseMap(lines, ref index, Indent(lines, 0));
        }

        private static int Indent(List<string> lines, int i)
        {
            if (i >= lines.Count) return -1;
            int n = 0;
            while (n < lines[i].Length && lines[i][n] == ' ') n++;
            return n;
        }

        private static Dictionary<string, object> ParseMap(List<string> lines, ref int i, int indent,
            string firstLine = null)
        {
            var map = new Dictionary<string, object>();
            bool first = firstLine != null;
            while (first || (i < lines.Count && Indent(lines, i) == indent && !IsListItem(lines[i], indent)))
            {
                string line = first ? firstLine : lines[i].Substring(indent);
                if (!first) i++;
                first = false;
                int colon = KeyColon(line);
                if (colon < 0) continue;
                string key = line.Substring(0, colon).Trim();
                string rest = line.Substring(colon + 1).Trim();

                if (rest.Length == 0)
                {
                    int next = Indent(lines, i);
                    if (next == indent && i < lines.Count && IsListItem(lines[i], indent))
                        map[key] = ParseList(lines, ref i, indent);
                    else if (next > indent)
                    {
                        if (IsListItem(lines[i], next)) map[key] = ParseList(lines, ref i, next);
                        else map[key] = ParseMap(lines, ref i, next);
                    }
                    else map[key] = "";
                }
                else if (rest == "[]") map[key] = new List<object>();
                else if (rest == "{}") map[key] = new Dictionary<string, object>();
                else
                {
                    // Continuation lines of a wrapped scalar are indented further and are not keys.
                    var value = new StringBuilder(rest);
                    while (i < lines.Count && Indent(lines, i) > indent && !IsListItem(lines[i], Indent(lines, i)) &&
                           (rest.StartsWith("\"") || rest.StartsWith("'") || KeyColon(lines[i].Trim()) < 0))
                    {
                        value.Append(' ').Append(lines[i].Trim());
                        i++;
                    }
                    map[key] = Scalar(value.ToString());
                }
            }
            return map;
        }

        private static List<object> ParseList(List<string> lines, ref int i, int indent)
        {
            var list = new List<object>();
            while (i < lines.Count && Indent(lines, i) == indent && IsListItem(lines[i], indent))
            {
                string item = lines[i].Substring(indent + 2);
                i++;
                if (KeyColon(item) >= 0) list.Add(ParseMap(lines, ref i, indent + 2, item));
                else list.Add(Scalar(item.Trim()));
            }
            return list;
        }

        private static bool IsListItem(string line, int indent) =>
            line.Length > indent + 1 && line[indent] == '-' && line[indent + 1] == ' ';

        private static int KeyColon(string line)
        {
            if (line.StartsWith("\"") || line.StartsWith("'")) return -1;
            for (int c = 0; c < line.Length; c++)
                if (line[c] == ':' && (c + 1 == line.Length || line[c + 1] == ' ')) return c;
            return -1;
        }

        private static string Scalar(string value)
        {
            value = value.Trim();
            if (value.Length >= 2 && value[0] == '\'' && value[value.Length - 1] == '\'')
                return value.Substring(1, value.Length - 2).Replace("''", "'");
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                return Unescape(value.Substring(1, value.Length - 2));
            return value;
        }

        private static string Unescape(string value)
        {
            var text = new StringBuilder();
            for (int c = 0; c < value.Length; c++)
            {
                if (value[c] != '\\' || c + 1 >= value.Length)
                {
                    text.Append(value[c]);
                    continue;
                }
                char e = value[++c];
                switch (e)
                {
                    case 'n': text.Append('\n'); break;
                    case 't': text.Append('\t'); break;
                    case '"': text.Append('"'); break;
                    case '\\': text.Append('\\'); break;
                    case '/': text.Append('/'); break;
                    case ' ': text.Append(' '); break;
                    case 'x':
                        text.Append((char)int.Parse(value.Substring(c + 1, 2), NumberStyles.HexNumber));
                        c += 2;
                        break;
                    case 'u':
                        text.Append((char)int.Parse(value.Substring(c + 1, 4), NumberStyles.HexNumber));
                        c += 4;
                        break;
                    default: text.Append(e); break;
                }
            }
            return text.ToString();
        }

        private static string Str(Dictionary<string, object> map, string key) =>
            map.TryGetValue(key, out object value) && value is string text ? text : "";

        private static int Int(Dictionary<string, object> map, string key, int fallback = 0) =>
            int.TryParse(Str(map, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;

        /// <summary>
        /// A List&lt;int&gt; field: either "- n" items, or the packed form Unity writes for primitive
        /// arrays (hex of little-endian 32-bit values, e.g. 0200000004000000 = [2, 4]).
        /// </summary>
        private static List<int> Ints(Dictionary<string, object> map, string key)
        {
            var values = new List<int>();
            if (!map.TryGetValue(key, out object value)) return values;
            if (value is List<object> items)
            {
                foreach (object item in items)
                    values.Add(int.Parse((string)item, NumberStyles.Integer, CultureInfo.InvariantCulture));
                return values;
            }
            string hex = (value as string ?? "").Trim();
            if (hex.Length % 8 != 0) throw new FormatException("Packed integer list " + key + " has a bad length.");
            for (int i = 0; i < hex.Length; i += 8)
            {
                int n = 0;
                for (int b = 3; b >= 0; b--)
                    n = (n << 8) | int.Parse(hex.Substring(i + 2 * b, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                values.Add(n);
            }
            return values;
        }

        private static IEnumerable<Dictionary<string, object>> Items(Dictionary<string, object> map, string key)
        {
            if (!map.TryGetValue(key, out object value) || !(value is List<object> list)) yield break;
            foreach (object item in list)
                if (item is Dictionary<string, object> entry) yield return entry;
        }

        private static List<IntelReportSpec> Reports(Dictionary<string, object> map)
        {
            var reports = new List<IntelReportSpec>();
            foreach (var report in Items(map, "intelligenceReports"))
            {
                var revisions = new List<EstimateRevisionSpec>();
                foreach (var revision in Items(report, "revisedEstimates"))
                    revisions.Add(new EstimateRevisionSpec(Str(revision, "rootNodeId"), Int(revision, "reportedSurvivors")));
                reports.Add(new IntelReportSpec(Int(report, "afterDay", 2), Str(report, "nodeId"),
                    Int(report, "newDifficulty"), revisions, Str(report, "message")));
            }
            return reports;
        }

        private static ScenarioSpec ToSpec(Dictionary<string, object> map)
        {
            var nodes = new List<NodeSpec>();
            foreach (var node in Items(map, "nodes"))
                nodes.Add(new NodeSpec(Str(node, "nodeId"), Str(node, "parentNodeId"), Int(node, "depth"),
                    Int(node, "difficulty"), Int(node, "survivorCount"), Int(node, "logisticsReward")));

            var branches = new List<BranchReportSpec>();
            foreach (var branch in Items(map, "branches"))
                branches.Add(new BranchReportSpec(Str(branch, "branchName"), Str(branch, "rootNodeId"),
                    Int(branch, "reportedSurvivors"), Str(branch, "note")));

            var reports = Reports(map);

            // Field defaults mirror RescueScenarioData's initialisers.
            return new ScenarioSpec(Str(map, "scenarioName"), Int(map, "totalDays", 3),
                Int(map, "totalLogisticsPoints", 9), Int(map, "dailyDeploymentCap", 4),
                Int(map, "maxExpeditionsPerDay", 2), Str(map, "briefing"), nodes, branches, reports, Int(map, "cumulativeCosts") != 0);
        }
    }
}
