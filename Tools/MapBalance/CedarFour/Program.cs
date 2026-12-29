using CLSR.Offline;
using CLSR.Simulation;
using static CedarFour.Terrain;
using System.Globalization;

namespace CedarFour;

static class Program
{
    public static ScenarioSpec Source;
    public static string Dir;
    public static Rules RulesFor(Layout a) => new(new Terrain(a.Spec(Source)), a.Grants, a.Carry);
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
        Source = ScenarioAssetLoader.Load(Path.Combine(Dir, "../../../Assets/Scenario Data/S3_CedarValley.asset"));
        if (args.Length > 0 && args[0] == "v3") { Information.Run(args.Skip(1).ToArray()); return; }
        if (args.Length > 0 && args[0] == "v5") { FinalRound.Run(args.Skip(1).ToArray()); return; }
        if (args.Length == 0 || args[0] == "verify") { Benchmark.Run(args.Contains("--traces")); return; }
        if (args[0] == "search") { Search.Run(Layout.Read(Path.Combine(Dir, "public-v1.json"))); return; }
        var a = Layout.Read(Path.Combine(Dir, args[0]));
        var x = new Experiment(RulesFor(a), a);
        int count = args.Length > 1 ? int.Parse(args[1]) : 500;
        Print(x, count);
    }

    public static void Print(Experiment x, int count)
    {
        var t = x.Rules.T; var y = x.Truth;
        Console.WriteLine($"{y.Layout.Name} best {y.Best} branches {string.Join(",", y.Totals)}");
        for (int r = 1; r <= 4; r++)
        {
            var ix = Enumerable.Range(0, x.Rules.Layers[r].Length).Where(i =>
            {
                var p = x.Rules.Layers[r][i]; return t.Cost[p.Mask] + p.Bank == x.Rules.Grants.Take(r).Sum();
            });
            Console.WriteLine($"R{r} all {x.Rules.Layers[r].Length}, no overflow " +
                string.Join(", ", ix.GroupBy(i => y.Ceiling[r][i]).OrderBy(q => q.Key).Select(q => $"{q.Key}x{q.Count()}")));
        }
        foreach (var policy in Policy.Main.Concat(new[] { Policy.Private, Policy.Unverified, Policy.Loose, Policy.Random, Policy.Coverage, Policy.Premium, Policy.Blind, Policy.Planner with { Name = "Count error", Error = 0.15 } }))
        {
            var runs = Enumerable.Range(1, count).Select(seed => x.Play(seed, policy)).ToArray();
            Console.WriteLine($"{policy.Name,-12} {runs.Average(s => s.Score):F2}  top {runs.Count(s => s.Score == y.Best) * 1.0 / count:P1}  " +
                $"R2 {runs.Count(s => s.Days[1].Correction != 0) * 1.0 / count:P1}   lost " +
                string.Join(" ", Enumerable.Range(0, 4).Select(r => runs.Average(s => s.Days[r].Lost).ToString("F2"))) +
                "   " + string.Join(", ", runs.GroupBy(s => s.Score).OrderBy(q => q.Key).Select(q => $"{q.Key}x{q.Count()}")));
        }
    }
}
