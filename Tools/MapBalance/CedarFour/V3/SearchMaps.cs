using System.Collections.Concurrent;
namespace CedarFour;

static partial class Information
{
    static readonly Profile[] Screen = { Ordinary, Strong, Now, Plan, Spend, Bank, Loose, NoFocus, NoInference, Prefix, Blind };
    record Candidate(string Costs, string People, int Max, int Ties, int OpenFloor, int R2Floor,
                     double Coverage, double Rank, double[] Means);
    static string Code(int[] v) => string.Concat(v);
    static Candidate Evaluate(Match game, int offset, int times)
    {
        var truth = game.Y; var rules = game.Rules; int opt = truth.Best;
        var sums = new double[Screen.Length];
        for (int j = 0; j < Screen.Length; j++)
        {
            for (int seed = offset; seed < offset + times; seed++) sums[j] += game.Play(Screen[j], seed).Score;
            sums[j] /= times;
        }
        double a = sums[0] / opt, b = sums[1] / opt, c = sums[2] / opt, d = sums[3] / opt;
        double spend = sums[4] / opt, bank = sums[5] / opt, loose = sums[6] / opt, focus = sums[7] / opt;
        double ignored = sums[8] / opt, prefix = sums[9] / opt, blind = sums[10] / opt;
        double wide = rules.Widest.Average(m => truth.Saved[m]);
        int floor = truth.Ceiling[1].Min(), clean = Enumerable.Range(0, rules.Layers[2].Length)
            .Where(i => rules.T.Cost[rules.Layers[2][i].Mask] + rules.Layers[2][i].Bank == 4).Min(i => truth.Ceiling[2][i]);
        int ties = truth.Ceiling[4].Count(x => x == opt);
        double rank = 100 * (-1.8 * Math.Abs(a - .75) - 1.15 * Math.Abs(b - .835) - .97 * Math.Abs(c - .84)
            - 3.5 * Math.Max(0, .962 - d) + .6 * (d - .96)
            + .8 * Math.Min(.074, b - a) + .55 * Math.Min(.07, d - loose) - .85 * Math.Max(0, b + .015 - loose)
            + 1.0 * Math.Min(.07, d - spend) + .75 * Math.Min(.055, d - bank)
            + .7 * Math.Min(.06, d - focus) + .95 * Math.Min(.07, d - ignored)
            - .8 * Math.Max(0, prefix - .875) - .9 * Math.Max(0, blind - .66) - .9 * Math.Max(0, wide / opt - .69))
            + .7 * (floor - opt) + .6 * (clean - opt) + .4 * (opt - 17) + (ties > 1 ? 1.25 : 0);
        return new(Code(truth.Layout.Costs), Code(truth.Layout.Survivors), opt, ties, floor, clean, wide, rank, sums);
    }
    static int[] Costs(Random rng)
    {
        int[] c = Enumerable.Repeat(1, 16).ToArray();
        int[] roots = [0, 4, 8, 13];
        int extra = rng.Next(6, 14);
        while (extra > 0)
        {
            int i = rng.Next(16);
            if (c[i] >= 3 || (roots.Contains(i) && (c[i] >= 2 || rng.Next(4) != 0))) continue;
            if (c[i] == 2 && rng.Next(2) == 0) continue;
            c[i]++; extra--;
        }
        return c;
    }
    static int[] Counts(Random rng)
    {
        int[] people = new int[16];
        int roots = 0x2111;
        double discount = rng.NextDouble() * .8 + .1;
        int remaining = 21;
        while (remaining > 0)
        {
            int i = rng.Next(16);
            if (people[i] >= 4 || ((roots & (1 << i)) != 0 && (people[i] >= 2 || rng.NextDouble() < discount))) continue;
            people[i]++; remaining--;
        }
        return people;
    }
    static void Write(string file, Candidate[] pool)
    {
        using var f = new StreamWriter(Path.Combine(Home, file + ".csv"));
        f.WriteLine("costs,survivors,maximum,ties,opening_floor,r2_clean_floor,widest_mean,objective," + string.Join(",", Screen.Select(s => s.Name)));
        foreach (var e in pool)
            f.WriteLine($"{e.Costs},{e.People},{e.Max},{e.Ties},{e.OpenFloor},{e.R2Floor},{e.Coverage:F3},{e.Rank:F4}," +
                string.Join(",", e.Means.Select(s => s.ToString("F4"))));
    }
    static void SearchMaps(Layout basis, int patterns, int draws)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var pruned = new ConcurrentBag<Candidate>();
        int passed = 0, screened = 0, done = 0;
        var workers = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        var random = new Random(2205);
        var costCodes = new HashSet<string> { Code(basis.Costs) };
        while (costCodes.Count < patterns) costCodes.Add(Code(Costs(random)));
        var costs = costCodes.OrderBy(x => x).ToArray();
        Parallel.For(0, patterns, workers, i =>
        {
            var rng = new Random(98765 + 31 * i);
            var board = basis with { Costs = Parse(costs[i]) };
            var rules = Program.RulesFor(board);
            var t = rules.T;
            var pre = new List<(int[] people, double rank)>();
            int[] sums = new int[65536];
            var children = t.Sets.Skip(1).Select(m => (m, prior: m & ~(1 << System.Numerics.BitOperations.Log2((uint)m)),
                last: System.Numerics.BitOperations.Log2((uint)m))).ToArray();
            for (int j = 0; j < draws; j++)
            {
                var pop = Counts(rng);
                if (pop.Count(v => v == 0) > 7 || pop.Count(v => v >= 3) < 2) continue;
                int a = pop.Take(4).Sum(), b = pop.Skip(4).Take(4).Sum(), c = pop.Skip(8).Take(5).Sum(), d = pop.Skip(13).Sum();
                if (Math.Min(Math.Min(a, b), Math.Min(c, d)) < 2 || Math.Max(Math.Max(a, b), Math.Max(c, d)) > 9) continue;
                foreach (var (m, prior, last) in children) sums[m] = sums[prior] + pop[last];
                int opt = 0, ties = 0;
                foreach (var end in rules.Layers[4])
                {
                    int n = sums[end.Mask];
                    if (n > opt) { opt = n; ties = 1; } else if (n == opt) ties++;
                }
                if (opt < 17 || opt > 19 || ties < 2 || ties > 6) continue;
                double coverage = rules.Widest.Average(m => sums[m]);
                if (coverage > .755 * opt || rules.Widest.Max(m => sums[m]) >= opt || rules.Premium.Average(m => sums[m]) > .79 * opt) continue;
                Interlocked.Increment(ref passed);
                double rank = .4 * (opt - 16) + (ties >= 2 ? .85 : 0) - .44 * Math.Abs(coverage - .64 * opt)
                    - .25 * Math.Abs(d - 5) + 1.7 * rng.NextDouble();
                pre.Add((pop, rank));
            }
            var group = new List<Candidate>();
            foreach (var (people, _) in pre.OrderByDescending(x => x.rank).Take(115))
            {
                var match = new Match(rules, board with { Survivors = people });
                var y = match.Y;
                if (y.Ceiling[1].Min() < y.Best - 2 || y.Ceiling[1].Count(n => n == y.Best) < 4 ||
                    y.Ceiling[2].Min() < y.Best - 5) continue;
                group.Add(Evaluate(match, 7100, 12));
                Interlocked.Increment(ref screened);
            }
            foreach (var item in group.OrderByDescending(e => e.Rank).Take(5)) pruned.Add(item);
            if (Interlocked.Increment(ref done) % 200 == 0)
                Console.WriteLine($"{done}/{patterns} patterns, {passed} pass, {screened} screened after {watch.Elapsed.TotalSeconds:F1}s");
        });
        var pool = pruned.OrderByDescending(e => e.Rank).ThenBy(e => e.Costs).ThenBy(e => e.People).ToArray();
        var finalists = new ConcurrentBag<Candidate>();
        Parallel.ForEach(pool.Take(600).GroupBy(e => e.Costs), workers, g =>
        {
            var a = basis with { Costs = Parse(g.Key) };
            var r = Program.RulesFor(a);
            foreach (var e in g)
                finalists.Add(Evaluate(new Match(r, a with { Survivors = Parse(e.People) }), 14100, 150));
        });
        var ranked = finalists.OrderByDescending(e => e.Rank).ThenBy(e => e.Costs).ThenBy(e => e.People).ToArray();
        Write("finalists", ranked);
        string summary = $"patterns={patterns} draws={draws} structure_pass={passed} screened={screened} retained={pool.Length} rescored={ranked.Length}";
        File.WriteAllText(Path.Combine(Home, "search.txt"), summary + "\n");
        Console.WriteLine(summary + " in " + watch.Elapsed);
    }
}
