namespace CedarFour;

static partial class Information
{
    // Enumerate all optimal legal dispatch schedules. Count each distinct tuple of
    // four paid site sets once, regardless of ordering or redundant destination choices.
    static void Pacing(Match x, string root)
    {
        var y = x.Y; var rules = x.Rules; var t = rules.T;
        var paths = new List<(string first, int score1, int score2, int score3, string steps)>();
        var paid = new string[4]; var scores = new int[4];
        void Visit(int r, int i)
        {
            if (r == 4)
            {
                paths.Add((paid[0], scores[0], scores[1], scores[2], string.Join(" / ", paid)));
                return;
            }
            foreach (var e in rules.Edges[r][i])
            {
                if (y.Ceiling[r + 1][e.To] != y.Best) continue;
                int m = rules.Layers[r + 1][e.To].Mask;
                scores[r] = y.Saved[m];
                paid[r] = e.Spent == 0 ? "wait" : t.Targets(rules.Layers[r][i].Mask, m);
                Visit(r + 1, e.To);
            }
        }
        Visit(0, 0);
        using var file = new StreamWriter(Path.Combine(root, "pacing.csv"));
        file.WriteLine("opening,optimal_schedules,by_r1,max_by_r2,min_by_r3,max_by_r3,example_early_rescues");
        foreach (var g in paths.GroupBy(z => z.first))
        {
            var front = g.OrderByDescending(z => z.score3).ThenByDescending(z => z.score2).First();
            file.WriteLine($"{g.Key},{g.Count()},{front.score1},{g.Max(z => z.score2)},{g.Min(z => z.score3)},{front.score3},{front.steps}");
        }
    }
}
