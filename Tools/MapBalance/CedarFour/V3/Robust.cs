using System.Collections.Concurrent;
namespace CedarFour;

static partial class Information
{
    // Final local check. Shift at most one survivor or one EP around the most robust
    // less sparse finalist. Select on fresh design seeds, never the final report seeds.
    static void NeighbourCheck()
    {
        var row = File.ReadLines(Path.Combine(Home, "tuned.csv")).Skip(1).First().Split(',');
        var results = new ConcurrentBag<string>();
        var basis = Source;
        var people = Neighbours(row[2], 0, 4, false).ToArray();
        Parallel.ForEach(Neighbours(row[1], 1, 3, true), new ParallelOptions { MaxDegreeOfParallelism = 4 }, key =>
        {
            var a = basis with { Costs = Parse(key) };
            var rules = Program.RulesFor(a);
            int[] sums = new int[65536];
            var children = rules.T.Sets.Skip(1).Select(m => (m, prior: m & ~(1 << System.Numerics.BitOperations.Log2((uint)m)),
                last: System.Numerics.BitOperations.Log2((uint)m))).ToArray();
            foreach (string code in people)
            {
                var pop = Parse(code);
                if (pop.Count(v => v == 0) > 6) continue;
                foreach (var (m, prior, last) in children) sums[m] = sums[prior] + pop[last];
                if (rules.Layers[4].Max(q => sums[q.Mask]) != 18 || rules.Layers[4].Count(q => sums[q.Mask] == 18) < 2 ||
                    rules.Widest.Average(m => sums[m]) > 13 || rules.Premium.Average(m => sums[m]) > 14) continue;
                var x = new Match(rules, a with { Survivors = pop }); var y = x.Y;
                if (Divergence(y, rules) < 2 || y.Totals.Min() < 3 || y.Ceiling[1].Min() < 16 || y.Ceiling[1].Count(n => n == 18) < 4) continue;
                if (Trails(x).Max(q => q.mean) > 13.5) continue;
                var candidate = Evaluate(x, 570000, 32);
                if (candidate.Rank < 5) continue;
                candidate = Evaluate(x, 580000, 250);
                double Mu(Profile p) => Enumerable.Range(580000, 250).Average(s => x.Play(p, s).Score);
                double low = Mu(Plan with { Coarse = 1 }), high = Mu(Plan with { Coarse = 2 });
                var v = candidate.Means;
                double score = candidate.Rank + 6 * Math.Min(1.2, v[3] - Math.Max(low, high)) - 2 * Math.Abs(v[0] - 13.5)
                    - 3 * Math.Max(0, v[4] - 16.5) - 3 * Math.Max(0, v[5] - 16.5);
                results.Add($"{score:F3},{key},{code},{low:F2},{high:F2}," + string.Join(",", v.Select(m => m.ToString("F2"))));
            }
        });
        using var f = new StreamWriter(Path.Combine(Home, "neighbours.csv"));
        f.WriteLine("objective,costs,survivors,low_bin_plan,high_bin_plan," + string.Join(",", Screen.Select(s => s.Name)));
        foreach (var line in results.OrderByDescending(line => double.Parse(line.Split(',')[0])).ThenBy(s => s)) f.WriteLine(line);
    }
    // Challenge the search objective using alternative tie preferences and rough sightings.
    static void Robust(bool tuned = false)
    {
        var inputs = (tuned ? new[] { "tune" } : new[] { "forks", "diverse", "refined", "finalists" })
            .SelectMany(file => File.ReadLines(Path.Combine(Home, file + ".csv")).Skip(1))
            .Select(line => line.Split(',')).Where(a => a[2] == "18").DistinctBy(a => (a[0], a[1])).ToArray();
        var rows = new ConcurrentBag<(double score, string row)>();
        Parallel.ForEach(inputs.GroupBy(a => a[0]), new ParallelOptions { MaxDegreeOfParallelism = 4 }, g =>
        {
            var a = Source with { Costs = Parse(g.Key) };
            var r = Program.RulesFor(a);
            foreach (var row in g)
            {
                var x = new Match(r, a with { Survivors = Parse(row[1]) });
                if (Divergence(x.Y, r) < 2 || x.Y.Ceiling[1].Min() < 16 || x.Y.Ceiling[1].Count(n => n == 18) < 4) continue;
                var trails = Trails(x).Max(v => v.mean);
                if (trails > 14.5) continue;
                double Mu(Profile p) => Enumerable.Range(471000, 300).Average(seed => x.Play(p, seed).Score);
                double d = Mu(Plan), lo = Mu(Plan with { Coarse = 1 }), hi = Mu(Plan with { Coarse = 2 }),
                    early = Mu(Plan with { Early = .06 }), access = Mu(Plan with { Access = .15 }), flat = Mu(Plan with { Saving = 0, Access = 0, Early = 0 }),
                    before = 0;
                var log = new RoundTrace[4];
                for (int s = 471000; s < 471300; s++) { x.Play(Plan, s, log); before += log[3].People / 300.0; }
                var c = Evaluate(x, 471000, 300);
                var score = c.Rank + 5 * (d - (lo + hi) * .5) + 1.5 * ((early + access + flat) / 3 - 16) - .55 * before - .8 * row[1].Count(z => z == '0');
                rows.Add((score, $"{row[0]},{row[1]},{trails:F2},{before:F2},{early:F2},{access:F2},{flat:F2},{lo:F2},{hi:F2}," +
                    string.Join(",", c.Means.Select(m => m.ToString("F2")))));
            }
        });
        using var f = new StreamWriter(Path.Combine(Home, tuned ? "tuned.csv" : "robust.csv"));
        f.WriteLine("objective,costs,survivors,worst_blind_mean,final_round_rescues,early,access,flat,low_bin_plan,high_bin_plan," + string.Join(",", Screen.Select(s => s.Name)));
        foreach (var z in rows.OrderByDescending(z => z.score).ThenBy(z => z.row)) f.WriteLine($"{z.score:F2},{z.row}");
        Console.WriteLine($"{rows.Count} of {inputs.Length} finalists qualified for robustness comparison");
    }
}
