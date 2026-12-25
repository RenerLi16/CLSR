using System.Collections.Concurrent;
namespace CedarFour;

static partial class Information
{
    static int Divergence(Truth y, Rules rules)
    {
        var wins = rules.Layers[4].Where(m => y.Saved[m.Mask] == y.Best).Select(m => m.Mask).ToArray();
        int best = 0;
        foreach (int a in wins) foreach (int b in wins) best = Math.Max(best, y.Best - y.Saved[a & b]);
        return best;
    }
    static void Forks(Layout basis, bool diverse = false, bool tune = false)
    {
        // Reject ties due solely to optional visits to empty sites.
        var starts = File.ReadAllLines(Path.Combine(Home, diverse ? "forks.csv" : "refined.csv")).Skip(1).Select(s => s.Split(','))
            .Where(a => !diverse || a[0].StartsWith("32") || a[0] == "1111221112122221" || a[0] == "2122112121221112").DistinctBy(a => diverse ? a[1] : a[0]).Take(diverse ? 9 : 16);
        if (tune) starts = File.ReadLines(Path.Combine(Home, "robust.csv")).Skip(1).Select(line => line.Split(',').Skip(1).Take(2).ToArray())
            .DistinctBy(l => l[0]).Take(10);
        var boards = new Dictionary<string, HashSet<string>>();
        foreach (var line in starts)
        {
            var people = Neighbours(line[1], 0, 4, false).SelectMany(p => Neighbours(p, 0, 4, false)).Distinct().Order().ToArray();
            foreach (var key in Neighbours(line[0], 1, 3, true))
            {
                if (!boards.ContainsKey(key)) boards.Add(key, new());
                boards[key].UnionWith(people);
            }
        }
        int valid = 0;
        var pool = new ConcurrentBag<Candidate>();
        var workers = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        Parallel.ForEach(boards, workers, g =>
        {
            var a = basis with { Costs = Parse(g.Key) };
            var r = Program.RulesFor(a);
            if (r.Layers[1].Length < 7) return;
            int[] sums = new int[65536];
            var children = r.T.Sets.Skip(1).Select(m => (m, prior: m & ~(1 << System.Numerics.BitOperations.Log2((uint)m)),
                last: System.Numerics.BitOperations.Log2((uint)m))).ToArray();
            var wins = new List<int>();
            foreach (string code in g.Value)
            {
                var pop = Parse(code);
                if (tune && (pop.Count(v => v == 0) > 6 || pop.Count(v => v == 2 || v == 3) < 3)) continue;
                if (diverse && (pop.Count(v => v == 0) > 5 || pop.Skip(8).Take(5).Count(v => v == 0) > 3)) continue;
                foreach (var (m, prior, last) in children) sums[m] = sums[prior] + pop[last];
                wins.Clear();
                int best = 0;
                foreach (var e in r.Layers[4])
                {
                    int n = sums[e.Mask];
                    if (n > best) { best = n; wins.Clear(); }
                    if (n == best) wins.Add(e.Mask);
                }
                if (best != 18 || wins.Count < 2 || wins.Count > 8 ||
                    !wins.Any(m => wins.Any(v => sums[m & v] <= 16)) || r.Widest.Average(m => sums[m]) > 13
                    || r.Widest.Max(m => sums[m]) >= 18 || r.Premium.Average(m => sums[m]) > 14) continue;
                var x = new Match(r, a with { Survivors = pop });
                var y = x.Y;
                if (tune && (x.Y.Totals.Min() < 3 || Trails(x).Max(v => v.mean) > 13.75)) continue;
                if (diverse && Trails(x).Max(v => v.mean) > 14.5) continue;
                if (y.Totals.Min() < 2 || y.Totals.Max() > 9 || y.Ceiling[1].Min() < 16 || y.Ceiling[1].Count(n => n == 18) < 4 ||
                    y.Ceiling[2].Min() < 13) continue;
                Interlocked.Increment(ref valid);
                var c = Evaluate(x, tune ? 330000 : diverse ? 98500 : 62000, 16);
                if (tune && c.Rank > -2)
                {
                    double Mu(Profile p) => Enumerable.Range(330000, 16).Average(s => x.Play(p, s).Score);
                    var mean = c.Means[3];
                    double coarse = Math.Max(Mu(Plan with { Coarse = 1 }), Mu(Plan with { Coarse = 2 }));
                    double alt = Mu(Plan with { Early = .06 });
                    c = c with { Rank = c.Rank + 6 * Math.Min(1.5, mean - coarse) + 3 * (alt - 16) };
                }
                if (c.Rank > 2) pool.Add(c);
            }
        });
        var rescore = pool.OrderByDescending(x => x.Rank).ThenBy(x => x.Costs).ThenBy(x => x.People).Take(tune ? 460 : 260).ToArray();
        var result = new ConcurrentBag<Candidate>();
        Parallel.ForEach(rescore.GroupBy(x => x.Costs), workers, g =>
        {
            var a = basis with { Costs = Parse(g.Key) };
            var r = Program.RulesFor(a);
            foreach (var u in g)
                result.Add(Evaluate(new Match(r, a with { Survivors = Parse(u.People) }), tune ? 341000 : diverse ? 121000 : 75300, 400));
        });
        Write(tune ? "tune" : diverse ? "diverse" : "forks", result.OrderByDescending(e => e.Rank).ThenBy(e => e.Costs).ThenBy(e => e.People).ToArray());
        string summary = $"costs={boards.Count} pairs={boards.Sum(g => g.Value.Count)} screened={valid} rescored={rescore.Length}";
        Console.WriteLine(summary);
        File.WriteAllText(Path.Combine(Home, tune ? "tune.txt" : diverse ? "diverse.txt" : "forks.txt"), summary + "\n");
    }
}
