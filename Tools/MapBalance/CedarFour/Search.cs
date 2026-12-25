using System.Collections.Concurrent;
using static CedarFour.Terrain;

namespace CedarFour;

// Vary the hidden distribution while preserving the geometry, public estimates,
// grant schedule and the C1+C2 deduction. The candidate is fixed before play.
static class Search
{
    static readonly Policy[] Test = Policy.Main.Concat(new[] { Policy.Private, Policy.Blind, Policy.Random }).ToArray();
    record Entry(Layout Map, double Rank, double[] Scores, double Coverage, double Expensive,
        double Early, double Switch, int Floor, int Ties);

    static IEnumerable<int[]> Split(int total, int size)
    {
        if (size == 0) { if (total == 0) yield return Array.Empty<int>(); yield break; }
        for (int n = 0; n <= Math.Min(total, 4); n++)
            foreach (var tail in Split(total - n, size - 1)) yield return tail.Prepend(n).ToArray();
    }

    static IEnumerable<int[]> Layouts()
    {
        var river = Split(6, 5).Where(x => x[0] <= 1 && x[4] >= 2).ToArray();
        foreach (var n in Split(5, 4).Where(x => x[0] <= 1))
            foreach (var w in Split(5, 4).Where(x => x[0] == 1))
                foreach (var r in river)
                    yield return n.Concat(w).Concat(r).Concat(new[] { 0, 1, 4 }).ToArray();
    }

    static Entry Rate(Experiment x, int times, int offset)
    {
        var y = x.Truth; var rules = x.Rules; var t = rules.T;
        if (y.Best != 18 || y.Ceiling[1].Min() != 18 || y.Ceiling[2].Min() < 16) return null;
        int floor = Enumerable.Range(0, rules.Layers[2].Length).Where(i =>
        {
            var p = rules.Layers[2][i]; return t.Cost[p.Mask] + p.Bank == 4;
        }).Min(i => y.Ceiling[2][i]);
        double coverage = rules.Widest.Average(m => y.Saved[m]);
        double expensive = rules.Premium.Average(m => y.Saved[m]);
        if (coverage > 14 || rules.Widest.Max(m => y.Saved[m]) > 15) return null;
        var start = t.Mask("W2", "C1", "N1");
        int idx = Array.IndexOf(rules.Layers[2], new Position(start, 0));
        int ties = rules.Edges[2][idx].Where(m => m.Spent == 4)
            .GroupBy(m => y.Saved[rules.Layers[3][m.To].Mask])
            .Select(g => g.Select(m => y.Ceiling[3][m.To]).Distinct().ToArray())
            .Where(g => g.Contains(18)).DefaultIfEmpty(Array.Empty<int>()).Max(g => g.Length);
        double[] scores = new double[Test.Length];
        double early = 0, late = 0;
        for (int i = 0; i < times; i++)
        {
            for (int j = 0; j < Test.Length; j++)
            {
                var run = x.Play(offset + i, Test[j]);
                scores[j] += (double)run.Score / times;
                if (j < 5) early += (double)run.Days[1].Lost / (times * 5);
            }
            late += (x.Play(offset + i, Policy.Planner, greedyRounds: 2).Score -
                x.Play(offset + i, Policy.Planner, greedyRounds: 3).Score) / (double)times;
        }
        double[] target = { 13.5, 14.7, 15.7, 16.8, 17.9 };
        double gap = Enumerable.Range(0, 4).Min(j => scores[j + 1] - scores[j]);
        double rank = -target.Select((p, i) => Math.Abs(p - scores[i])).Sum() + 2 * Math.Min(1, gap)
            + Math.Min(1.6, scores[4] - scores[5]) + 2 * (scores[4] - 18) - 2 * early
            + Math.Min(1.6, late) - Math.Max(0, scores[6] - 14) - Math.Abs(scores[7] - 12)
            - Math.Max(0, expensive - 14.5) - Math.Max(0, coverage - 13.5)
            + 1.1 * (floor - 16) + 0.45 * Math.Min(3, ties);
        return new Entry(y.Layout, rank, scores, coverage, expensive, early, late, floor, ties);
    }

    public static void Run(Layout baseline)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        // 12 one-point sites, 4 two-point sites. Keep the first two levels cheap.
        var patterns = new[] { "1112112211112111", "1112112211111112", "1112111211112112",
            "1111112211112112","1112111111212112", "1111111211212112", "1122111111112112",
            "1122111211111112","1122111111211112","1112111211211112","1111112211211112" };
        var boards = patterns.Select(p => baseline with { Costs = p.Select(c => c - '0').ToArray() }).ToArray();
        var cache = boards.ToDictionary(b => b.Costs, Program.RulesFor);
        var pool = new ConcurrentBag<Entry>();
        var layouts = Layouts().ToArray();
        foreach (var board in boards)
        {
            var rules = cache[board.Costs];
            Parallel.ForEach(layouts, options, counts =>
            {
                // Cheap prefilter from known candidate placements, never used by the players.
                int Value(int m) => counts.Where((n, i) => (m & (1 << i)) != 0).Sum();
                if (rules.Widest.Average(Value) > 14 || rules.Widest.Max(Value) > 15) return;
                var e = Rate(new Experiment(rules, board with { Survivors = counts }), 16, 301);
                if (e != null) pool.Add(e);
            });
        }
        string Key(Entry e) => string.Concat(e.Map.Costs) + string.Concat(e.Map.Survivors);
        var sorted = pool.OrderByDescending(e => e.Rank).ThenBy(Key).ToArray();
        var shortlist = sorted.Take(128).Concat(sorted.Where(e => e.Floor == 17).Take(32))
            .Concat(sorted.GroupBy(e => e.Map.Costs).SelectMany(g => g.Take(2))).Distinct().ToArray();
        Console.WriteLine($"Eligible at floor 17: {pool.Count(e => e.Floor == 17)}");
        Console.WriteLine($"Layouts {layouts.Length * patterns.Length}, eligible {pool.Count}, rescoring {shortlist.Length}");
        var finalists = new ConcurrentBag<Entry>();
        Parallel.ForEach(shortlist, options, e => finalists.Add(Rate(new Experiment(cache[e.Map.Costs], e.Map), 160, 901)));
        string dir = Path.Combine(Program.Dir, "results");
        Directory.CreateDirectory(dir);
        using var csv = new StreamWriter(Path.Combine(dir, "shortlist.csv"));
        csv.WriteLine("rank,costs,survivors,objective,headline,greedy,survey,deduce,plan,solo,no_scope,random,coverage_exact,premium_exact,r2_loss,switch_gap,r2_floor,distinct_finishes");
        int rank = 0;
        foreach (var e in finalists.OrderByDescending(e => e.Rank).ThenBy(Key))
        {
            string line = $"{++rank},{string.Join(" ", e.Map.Costs)},{string.Join(" ", e.Map.Survivors)},{e.Rank:F3}," +
                string.Join(",", e.Scores.Select(v => v.ToString("F3"))) +
                $",{e.Coverage:F2},{e.Expensive:F2},{e.Early:F3},{e.Switch:F3},{e.Floor},{e.Ties}";
            csv.WriteLine(line);
            if (rank <= 10) Console.WriteLine(line);
        }
    }
}
