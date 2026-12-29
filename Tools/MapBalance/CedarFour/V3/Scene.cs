using System.Text.RegularExpressions;
using CLSR.Simulation;

namespace CedarFour;

static partial class Information
{
    // Offline asset inventory. Read the serialized lookout's own references, including inactive
    // figures, rather than assuming all sites are present or counting unrelated objects.
    internal static string VerifyMarkers(ScenarioSpec spec)
    {
        string assets = Path.Combine(Program.Dir, "../../../Assets");
        string GuidFor(string name) => File.ReadLines(Path.Combine(assets, "Scripts/Telescope", name + ".cs.meta"))
            .Single(s => s.StartsWith("guid: ")).Substring(6).Trim();
        string scene = File.ReadAllText(Path.Combine(assets, "Scenes/CedarValley.unity")).Replace("\r\n", "\n");
        var objects = scene.Split("--- !u!114 &").Skip(1)
            .Select(s => s.Split("\n--- !u!", 2)[0])
            .ToDictionary(s => s.Split('\n', 2)[0].Trim());
        string[] References(string text, string field)
        {
            string block = Regex.Match(text, @"\n  " + field + @":\n(  - \{fileID: \d+\}\n?)+").Value;
            return Regex.Matches(block, @"fileID: (\d+)").Select(m => m.Groups[1].Value).ToArray();
        }
        string lookout = GuidFor("TelescopeLookout"), marker = GuidFor("TelescopeSite"), figure = GuidFor("SurvivorFigure");
        var list = References(objects.Values.Single(s => s.Contains("guid: " + lookout)), "sites");
        var slots = new HashSet<string>();
        var sites = new HashSet<string>();
        foreach (var key in list)
        {
            var site = objects[key];
            string id = Regex.Match(site, @"\n  nodeId: (\w+)").Groups[1].Value;
            Check(site.Contains("guid: " + marker) && sites.Add(id) && spec.Contains(id), "lookout marker " + id);
            string[] figures = References(site, "survivors");
            Check(figures.Length >= spec.Get(id).Survivors &&
                figures.All(i => slots.Add(i) && objects[i].Contains("guid: " + figure)), "figure slots " + id);
        }
        Check(sites.Count == 16 && !sites.Contains(ScenarioSpec.CampId), "scene sites");
        return $"PASS  Serialized Cedar lookout references {sites.Count} unique sites and {slots.Count} distinct figures, sufficient at every site.";
    }
}
