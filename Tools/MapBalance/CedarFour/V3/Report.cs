using static CedarFour.Terrain;
namespace CedarFour;

static partial class Information
{
    const int FirstTest = 1480000, Sample = 5000;
    static void Report(Layout map)
    {
        string root = Path.Combine(Home, "results");
        Directory.CreateDirectory(root);
        using var policy = new StreamWriter(Path.Combine(root, "policies.csv"));
        using var freq = new StreamWriter(Path.Combine(root, "distribution.csv"));
        using var pairs = new StreamWriter(Path.Combine(root, "paired.csv"));
        using var transitions = new StreamWriter(Path.Combine(root, "rounds.csv"));
        using var openings = new StreamWriter(Path.Combine(root, "openings.csv"));
        using var control = new StreamWriter(Path.Combine(root, "shortcuts.csv"));
        using var trails = new StreamWriter(Path.Combine(root, "trails.csv"));
        trails.WriteLine("map,shortcut,mean,min,max");
        using var endings = new StreamWriter(Path.Combine(root, "solutions.csv"));
        policy.WriteLine("map,policy,n,maximum,mean,pct_of_max,p10,p50,p90,optimum_pct,any_reveal_by_r2_pct,mean_reveals,mean_duplicate_looks,mean_looks,mean_reports,mean_ep_carried_sum,mean_ep_expired,mean_rounds_voluntary_saving,mean_inferred_site_rounds");
        freq.WriteLine("map,policy,rescues,frequency");
        pairs.WriteLine("map,policy,comparison,mean_difference,paired_se,wins,ties,losses");
        transitions.WriteLine("map,policy,round,mean_spend,mean_carried,mean_rescued_this_round,mean_points_of_optimum_lost,mean_reveals_to_date,most_common_dispatch,frequency");
        openings.WriteLine("map,dispatch,ep,opening_saved,ceiling,coordinated_plan_mean,plan_with_triple_first_look_mean,ordinary_greedy_mean");
        control.WriteLine("map,shortcut,sets,mean,min,max");
        endings.WriteLine("map,targets,ep,people");
        var challenger = map with { Costs = Parse("3222211111211112"), Survivors = Parse("1224100221000240") };
        foreach (var (label, layout) in new[]{("old_no_estimates",Source),("selected",map),("challenger",challenger),
            ("carry3",map with {Carry=3}),("carry4",map with {Carry=4}),("unlimited",map with {Carry=14})})
        {
            var x = Make(layout); var y = x.Y; var rules = x.Rules; var t = rules.T;
            foreach (var z in Trails(x)) trails.WriteLine($"{label},{z.rule},{z.mean:F4},{z.low},{z.high}");
            var data = new Dictionary<string, Record[]>();
            var selected = new[] { Ordinary, Strong, Now, Loose, Plan, Spend, Bank };
            var profiles = label is "selected" or "old_no_estimates" or "challenger" ? Profiles : selected;
            foreach (var p in profiles)
            {
                int n = Sample;
                var records = new Record[n]; data.Add(p.Name, records);
                bool trace = selected.Contains(p) || p.Style == Strategy.Future;
                var logs = trace ? new RoundTrace[n][] : null;
                Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = 4 }, j =>
                {
                    if (trace) logs[j] = new RoundTrace[4];
                    records[j] = x.Play(p, FirstTest + j, trace ? logs[j] : null);
                });
                var scores = records.Select(v => v.Score).Order().ToArray();
                double mean = scores.Average();
                string prefix = $"{label},{p.Name}";
                policy.WriteLine($"{prefix},{n},{y.Best},{mean:F4},{100 * mean / y.Best:F2},{scores[n / 10]},{scores[n / 2]},{scores[n * 9 / 10]}," +
                    $"{100.0 * scores.Count(s => s == y.Best) / n:F2},{100.0 * records.Count(v => v.Early > 0) / n:F2}," +
                    $"{records.Average(v => v.Checks):F4},{records.Average(v => v.Duplicates):F4},{records.Average(v => v.Looks):F4}," +
                    $"{records.Average(v => v.Shared):F4},{records.Average(v => v.Banked):F4},{records.Average(v => v.Expired):F4}," +
                    $"{records.Average(v => v.SavedRounds):F4},{records.Average(v => v.Inferred):F4}");
                foreach (var g in scores.GroupBy(k => k)) freq.WriteLine($"{prefix},{g.Key},{g.Count()}");
                if (!trace) continue;
                for (int r = 0; r < 4; r++)
                {
                    var ds = logs.Select(v => v[r]).ToArray();
                    var common = ds.GroupBy(d => t.Targets(rules.Layers[r][d.From].Mask, rules.Layers[r + 1][d.To].Mask))
                        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
                    transitions.WriteLine($"{prefix},{r + 1},{ds.Average(d => d.Cost):F4},{ds.Average(d => rules.Layers[r + 1][d.To].Bank):F4}," +
                        $"{ds.Average(d => d.People):F4},{ds.Average(d => y.Ceiling[r][d.From] - d.BestLeft):F4},{ds.Average(d => Count(d.Confirmed)):F4}," +
                        $"{(common.Key == "" ? "wait" : common.Key)},{common.Count()}");
                }
            }
            foreach (var lhs in new[] { Plan, Strong, Now, Loose }) foreach (var key in data.Keys.Where(s => s != lhs.Name))
            {
                var delta = data[lhs.Name].Zip(data[key], (u, v) => u.Score - v.Score).ToArray();
                double d = delta.Average(), se = Math.Sqrt(delta.Sum(a => (a - d) * (a - d)) / ((double)Sample * (Sample - 1)));
                pairs.WriteLine($"{label},{lhs.Name},{key},{d:F4},{se:F5},{delta.Count(a => a > 0)},{delta.Count(a => a == 0)},{delta.Count(a => a < 0)}");
            }
            foreach (var end in rules.Layers[4].Where(v => y.Saved[v.Mask] == y.Best))
                endings.WriteLine($"{label},{t.Targets(0, end.Mask)},{t.Cost[end.Mask]},{y.Best}");
            void Shortcut(string name, IEnumerable<int> sets)
            {
                var scores = sets.Select(i => y.Saved[i]).ToArray();
                control.WriteLine($"{label},{name},{scores.Length},{scores.Average():F4},{scores.Min()},{scores.Max()}");
            }
            Shortcut("most sites", rules.Widest);
            Shortcut("max extra cost over unit", rules.Premium);
            var all = rules.Layers[4].Select(v => v.Mask).ToArray();
            Shortcut("spend full budget", all.Where(m => t.Cost[m] == 14));
            int wait = 0;
            for (int r = 0; r < 3; r++) wait = rules.Edges[r][wait].Single(e => e.Spent == 0).To;
            Shortcut("wait until R4", rules.Edges[3][wait].Select(e => rules.Layers[4][e.To].Mask));
            if (label != "selected") continue;
            Pacing(x, root);
            for (int i = 0; i < rules.Edges[0][0].Length; i++)
            {
                var first = rules.Edges[0][0][i]; var at = rules.Layers[1][first.To];
                double Avg(Profile p, bool triple = false) => Enumerable.Range(1510000, 500).Average(s => x.Play(p, s, force: i, triplicate: triple).Score);
                openings.WriteLine($"{label},{(at.Mask == 0 ? "wait" : t.Targets(0, at.Mask))},{first.Spent},{y.Saved[at.Mask]},{y.Ceiling[1][first.To]},{Avg(Plan):F3},{Avg(Plan, true):F3},{Avg(Ordinary):F3}");
            }
            using var states = new StreamWriter(Path.Combine(root, "recovery.csv"));
            states.WriteLine("after_round,states,expired_ep,ceiling");
            for (int r = 1; r <= 3; r++)
                foreach (var g in rules.Layers[r].Select((v, i) => (Lost: rules.Grants.Take(r).Sum() - v.Bank - t.Cost[v.Mask], Best: y.Ceiling[r][i]))
                    .GroupBy(v => v).OrderBy(g => g.Key.Lost).ThenBy(g => g.Key.Best))
                    states.WriteLine($"{r},{g.Count()},{g.Key.Lost},{g.Key.Best}");
            using var walks = new StreamWriter(Path.Combine(root, "examples.csv"));
            walks.WriteLine("seed,policy,round,opening_ep,looks,reported,verified_to_date,targets,spent,bank,expired,rescued_now,cumulative,ceiling");
            for (int s = 0; s < 12; s++)
                foreach (var p in new[] { Ordinary, Strong, Now, Plan, Spend, Bank })
                {
                    RoundTrace[] trace = new RoundTrace[4];
                    var seed = FirstTest + s;
                    x.Play(p, seed, trace);
                    for (int r = 0; r < 4; r++)
                    {
                        var d = trace[r]; var prev = rules.Layers[r][d.From]; var next = rules.Layers[r + 1][d.To];
                        var looks = string.Join(" ", d.Looks.Select(i => i < 0 ? "-" : t.Ids[i]));
                        var readings = string.Join(" ", d.Reported.Select(i => i < 0 ? "-" : i.ToString()));
                        var verified = string.Join(" ", Enumerable.Range(0, 4).Where(b => (d.Confirmed & (1 << b)) != 0).Select(b => t.Ids[Low(t.Branch[b])]));
                        walks.WriteLine($"{seed},{p.Name},{r + 1},{prev.Bank + rules.Grants[r]},{looks},{readings},{verified},{t.Targets(prev.Mask, next.Mask)},{d.Cost},{next.Bank},{d.Expired},{d.People},{y.Saved[next.Mask]},{d.BestLeft}");
                    }
                }
        }
    }
}
