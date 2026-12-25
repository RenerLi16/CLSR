using System.Collections.Concurrent;
namespace CedarFour;

static partial class Information
{
    static IEnumerable<string> Neighbours(string s, int low, int high, bool resize)
    {
        yield return s;
        var a = Parse(s);
        for (int i = 0; i < 16; i++)
        {
            if (resize && a[i] < high) { a[i]++; yield return Code(a); a[i]--; }
            if (a[i] <= low) continue;
            a[i]--;
            if (resize) yield return Code(a);
            for (int j = 0; j < 16; j++)
            {
                if (j == i || a[j] >= high) continue;
                a[j]++; yield return Code(a); a[j]--;
            }
            a[i]++;
        }
    }
    // Start with promising cost families and explore nearby costs and populations.
    static void Refine(Layout basis)
    {
        var candidates = File.ReadAllLines(Path.Combine(Home, "finalists.csv")).Skip(1)
            .Select(s => s.Split(',')).Where(a => int.Parse(a[2]) >= 17).Take(32);
        var boards = new Dictionary<string, HashSet<string>>();
        foreach (var line in candidates)
        {
            var pop = Neighbours(line[1], 0, 4, false).ToArray();
            foreach (var k in Neighbours(line[0], 1, 3, true))
            {
                if (!boards.ContainsKey(k)) boards.Add(k, new());
                boards[k].UnionWith(pop);
            }
        }
        var workers = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        int count = 0, accepted = 0;
        var pool = new ConcurrentBag<Candidate>();
        Parallel.ForEach(boards, workers, g =>
        {
            var a = basis with { Costs = Parse(g.Key) };
            var rules = Program.RulesFor(a);
            if (rules.Layers[1].Length < 7) return;
            foreach (var code in g.Value)
            {
                var b = a with { Survivors = Parse(code) };
                var x = new Match(rules, b);
                var y = x.Y;
                int opt = y.Best;
                if (opt != 18 || y.Totals.Min() < 2 || y.Totals.Max() > 9 || y.Ceiling[4].Count(n => n == opt) < 2 ||
                    y.Ceiling[1].Min() < opt - 2 || y.Ceiling[1].Count(n => n == opt) < 4 ||
                    y.Ceiling[2].Min() < opt - 5 || rules.Widest.Average(m => y.Saved[m]) > .73 * opt ||
                    rules.Widest.Max(m => y.Saved[m]) >= opt || rules.Premium.Average(m => y.Saved[m]) > .78 * opt) continue;
                Interlocked.Increment(ref accepted);
                var e = Evaluate(x, 23600, 18);
                if (e.Rank > 5) pool.Add(e);
            }
            if (Interlocked.Increment(ref count) % 500 == 0) Console.WriteLine($"{count} families {accepted} simulations");
        });
        var top = pool.OrderByDescending(e => e.Rank).ThenBy(e => e.Costs).ThenBy(e => e.People).Take(360).ToArray();
        var result = new ConcurrentBag<Candidate>();
        Parallel.ForEach(top.GroupBy(e => e.Costs), workers, g =>
        {
            var a = basis with { Costs = Parse(g.Key) };
            var r = Program.RulesFor(a);
            foreach (var u in g)
                result.Add(Evaluate(new Match(r, a with { Survivors = Parse(u.People) }), 36000, 350));
        });
        Write("refined", result.OrderByDescending(e => e.Rank).ThenBy(e => e.Costs).ThenBy(e => e.People).ToArray());
        string summary = $"costs={boards.Count} pairs={boards.Sum(g => g.Value.Count)} screened={accepted} rescored={top.Length}";
        Console.WriteLine(summary);
        File.WriteAllText(Path.Combine(Home, "refine.txt"), summary + "\n");
    }
}
