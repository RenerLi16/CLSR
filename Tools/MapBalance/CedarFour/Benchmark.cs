using static CedarFour.Terrain;

namespace CedarFour;

static class Benchmark
{
    // Disjoint from tuning, pilot and previous benchmark seeds.
    const int First = 410000, N = 3000, Recovery = 400;
    static IEnumerable<int> Seeds => Enumerable.Range(First, N);
    static string Rate(double v) => (v * 100).ToString("F2") + "%";
    static double Fraction(Trial[] runs, Func<Trial, bool> fn) => runs.Count(fn) / (double)runs.Length;
    static Trial[] Runs(Experiment x, Policy p) => Seeds.Select(s => x.Play(s, p)).ToArray();
    static string Targets(Experiment x, int r, Day day)
    {
        var t = x.Rules.T;
        string s = t.Targets(x.Rules.Layers[r][day.State].Mask, x.Rules.Layers[r + 1][day.Next].Mask);
        return s.Length > 0 ? s : "wait";
    }

    public static void Run(bool traces)
    {
        Experiment Get(string name)
        {
            var a = Layout.Read(Path.Combine(Program.Dir, name + ".json"));
            return new(Program.RulesFor(a), a);
        }
        var old = Get("public-v1"); var x = Get("balanced");
        Audit.Run(old, false); Audit.Run(x, true);
        Console.WriteLine("Engine and recovery checks passed.");
        var configurations = new (string Name, Experiment Board)[] { ("Previous", old), ("Balanced", x) };
        string dir = Path.Combine(Program.Dir, "results");
        Directory.CreateDirectory(dir);
        if (traces) Directory.CreateDirectory(Path.Combine(Program.Dir, "traces"));
        using var csv = new StreamWriter(Path.Combine(dir, "policies.csv"));
        csv.WriteLine("configuration,policy,miscount_rate,n,mean,sd,p10,median,p90,top_pct,one_or_more_corrections_by_r1_pct,one_or_more_corrections_by_r2_pct,both_by_r2_pct,mean_lp_expired,loss_r1,loss_r2,loss_r3,loss_r4");
        using var distribution = new StreamWriter(Path.Combine(dir, "distribution.csv"));
        distribution.WriteLine("configuration,policy,miscount_rate,score,count");
        using var comparisons = new StreamWriter(Path.Combine(dir, "paired.csv"));
        comparisons.WriteLine("configuration,miscount_rate,first_policy,second_policy,mean_first_minus_second,first_wins,ties,second_wins");
        foreach (var (name, board) in configurations)
        {
            var policies = Policy.Main.Concat(new[]{Policy.Private,Policy.Loose,Policy.Unverified,Policy.Efficiency,
                Policy.Planner with {Name="Spread",Focus=0},Policy.Planner with {Name="Half focus",Focus=0.5},
                Policy.Random,Policy.Coverage,Policy.Premium,Policy.Blind}).ToArray();
            foreach (var err in new[] { 0.0, 0.1 })
            {
                var scores = new Dictionary<string, Trial[]>();
                foreach (var p in policies)
                {
                    var runs = Runs(board, p with { Error = err }); scores[p.Name] = runs;
                    var hist = runs.Select(q => q.Score).Order().ToArray();
                    double mean = hist.Average(), sd = Math.Sqrt(hist.Average(n => Math.Pow(n - mean, 2)));
                    double top = Fraction(runs, q => q.Score == board.Truth.Best);
                    double c1 = Fraction(runs, q => q.Days[0].Correction != 0), c2 = Fraction(runs, q => q.Days[1].Correction != 0);
                    double both = Fraction(runs, q => Count(q.Days[1].Correction) == 2);
                    var loss = string.Join(",", Enumerable.Range(0, 4).Select(r => runs.Average(q => q.Days[r].Lost).ToString("F4")));
                    csv.WriteLine($"{name},{p.Name},{err},{N},{mean:F4},{sd:F3},{hist[N / 10]},{hist[N / 2]},{hist[N * 9 / 10]},{100 * top:F2},{100 * c1:F2},{100 * c2:F2},{100 * both:F2},{runs.Average(q => q.Days.Sum(d => d.Expired)):F4},{loss}");
                    foreach (var g in hist.GroupBy(q => q)) distribution.WriteLine($"{name},{p.Name},{err},{g.Key},{g.Count()}");
                    Console.WriteLine($"{name,-12} {err:F1} {p.Name,-10} {mean:F3}  top {Rate(top),7}  correction {Rate(c1),7} / {Rate(c2),7}  loss {loss}");
                    if (traces) Trace(board, name, p.Name, err, runs);
                }
                if (name == "Balanced") CheckSeparation(scores);
                foreach (var (first, a) in scores) foreach (var (second, b) in scores)
                {
                    if (first == second) continue;
                    var diff = a.Zip(b, (one, two) => one.Score - two.Score).ToArray();
                    comparisons.WriteLine($"{name},{err},{first},{second},{diff.Average():F4},{diff.Count(v => v > 0)},{diff.Count(v => v == 0)},{diff.Count(v => v < 0)}");
                }
            }
        }
        using var shortcut = new StreamWriter(Path.Combine(dir, "public-costs.csv"));
        shortcut.WriteLine("configuration,policy,eligible_final_sets,site_count,min,exact_mean,max,optimal_sets");
        using var coverage = new StreamWriter(Path.Combine(dir, "coverage.csv"));
        coverage.WriteLine("configuration,targets,lp,sites,rescues");
        foreach (var (name, board) in configurations)
        {
            var t = board.Rules.T;
            foreach (var (label, masks) in new[] { ("Max sites", board.Rules.Widest), ("Max expensive", board.Rules.Premium) })
            {
                var values = masks.Select(m => board.Truth.Saved[m]).ToArray();
                shortcut.WriteLine($"{name},{label},{masks.Length},{Count(masks[0])},{values.Min()},{values.Average():F4},{values.Max()},{values.Count(n => n == board.Truth.Best)}");
            }
            foreach (int mask in board.Rules.Widest)
                coverage.WriteLine($"{name},{t.Targets(0, mask)},{t.Cost[mask]},{Count(mask)},{board.Truth.Saved[mask]}");
        }
        SaveTiming(dir, configurations);
        SaveDiscovery(dir, x);
        SaveRecovery(dir, x);
    }

    // Regression guardrails for this preset. These thresholds describe the policies
    // in this program only. Human participants can play differently.
    static void CheckSeparation(Dictionary<string, Trial[]> scores)
    {
        var steps = Policy.Main.Select(p => scores[p.Name].Average(t => t.Score)).ToArray();
        if (scores[Policy.Blind.Name].Any(trial => trial.Days.Any(day => day.Seen != 0 || day.Verified != 0)) ||
            scores[Policy.Coverage.Name].Any(trial => trial.Score > 15) || scores[Policy.Random.Name].Average(t => t.Score) > 13.5)
            throw new InvalidOperationException("Check strategies without observations.");
        if (steps[^1] - steps[0] < 3 || steps.Zip(steps.Skip(1), (a, b) => b - a).Min() < 0.4)
            throw new InvalidOperationException("Check adjacent strategy scores and overall separation.");
        if (Fraction(scores[Policy.Planner.Name], t => t.Days[1].Correction != 0) < 0.9)
            throw new InvalidOperationException("Coordinated observations rarely correct a branch in time.");
    }

    static void Trace(Experiment x, string name, string policy, double error, Trial[] runs)
    {
        using var log = new StreamWriter(Path.Combine(Program.Dir, "traces", $"{name}-{policy}-{error}.csv"));
        log.WriteLine("seed,round,look1,look2,look3,corrected_branches,dispatch,expired,bank_after,score,ceiling_lost");
        var t = x.Rules.T;
        for (int i = 0; i < runs.Length; i++) for (int r = 0; r < 4; r++)
        {
            Day d = runs[i].Days[r]; var end = x.Rules.Layers[r + 1][d.Next];
            string looks = string.Join(",", d.Looks.Select((k, j) => k < 0 ? "skip" : t.Ids[k] + "=" + d.Counts[j]));
            string revised = string.Join("+", "NWRC".Where((c, b) => (d.Correction & (1 << b)) != 0));
            log.WriteLine($"{First + i},{r + 1},{looks},{revised},{Targets(x, r, d)},{d.Expired},{end.Bank},{x.Truth.Saved[end.Mask]},{d.Lost}");
        }
    }

    static void SaveTiming(string dir, (string Name, Experiment Board)[] configs)
    {
        using var csv = new StreamWriter(Path.Combine(dir, "timing.csv"));
        csv.WriteLine("configuration,round,all_states,worst_all,states_without_lp_waste,worst_without_waste,perfect_still_possible,best_after_waiting,mean_loss_one_full_spend_decision");
        foreach (var (name, x) in configs)
        {
            var rules = x.Rules; var t = rules.T; var ceiling = x.Truth.Ceiling; int idle = 0;
            for (int r = 0; r < 4; r++)
            {
                idle = rules.Edges[r][idle].Single(m => m.Spent == 0).To;
                // Equal weight to each still-optimal start state. Equal weight to all
                // feasible ways of spending today's entire balance within that state.
                var loss = new List<double>();
                for (int i = 0; i < rules.Layers[r].Length; i++)
                {
                    if (ceiling[r][i] != x.Truth.Best) continue;
                    int funds = rules.Layers[r][i].Bank + rules.Grants[r];
                    var choices = rules.Edges[r][i].Where(m => m.Spent == funds).ToArray();
                    if (choices.Length > 0) loss.Add(choices.Average(e => ceiling[r][i] - ceiling[r + 1][e.To]));
                }
                var end = rules.Layers[r + 1];
                var clean = Enumerable.Range(0, end.Length).Where(i => t.Cost[end[i].Mask] + end[i].Bank == rules.Grants.Take(r + 1).Sum())
                    .Select(i => ceiling[r + 1][i]).ToArray();
                csv.WriteLine($"{name},{r + 1},{end.Length},{ceiling[r + 1].Min()},{clean.Length},{clean.Min()},{clean.Count(v => v == x.Truth.Best)},{ceiling[r + 1][idle]},{loss.Average():F4}");
            }
        }
    }

    // Give each first-round set of three different sightings equal weight.
    // Enumerate every legal assignment of up to three more distinct sightings.
    // This is a feasibility bound, independent of any policy's preference for a branch.
    static void SaveDiscovery(string dir, Experiment x)
    {
        using var csv = new StreamWriter(Path.Combine(dir, "discovery.csv"));
        csv.WriteLine("opening,unique_first_scan_sets,one_corrected_in_r1,one_possible_by_r2,both_possible_by_r2");
        var rules = x.Rules; var t = rules.T;
        int Corrections(int seen) => Enumerable.Range(0, 4).Count(b =>
            x.Truth.Totals[b] != x.Truth.Layout.Estimates[b] && Count(t.Branch[b] & seen) >= t.Need[b]);
        var first = new List<int>();
        for (int s = t.Visible[0]; s != 0; s = (s - 1) & t.Visible[0])
            if (Count(s) == 3) first.Add(s);
        foreach (var move in rules.Edges[0][0])
        {
            int mask = rules.Layers[1][move.To].Mask;
            int one = 0, both = 0;
            foreach (int s in first)
            {
                int possible = 0, legal = t.Visible[mask] & ~s;
                for (int scan = legal; ; scan = (scan - 1) & legal)
                {
                    if (Count(scan) <= 3) possible = Math.Max(possible, Corrections(s | scan));
                    if (scan == 0 || possible == 2) break;
                }
                if (possible >= 1) one++;
                if (possible == 2) both++;
            }
            csv.WriteLine($"{(mask == 0 ? "wait" : t.Targets(0, mask))},{first.Count},{first.Count(s => Corrections(s) > 0)},{one},{both}");
        }
    }

    static void SaveRecovery(string dir, Experiment x)
    {
        using var csv = new StreamWriter(Path.Combine(dir, "recovery.csv"));
        csv.WriteLine("opening,scout_mode,n,mean,min,at_least_17_pct,optimal_pct,first_correction_by_r2_pct");
        var r = x.Rules; var t = r.T;
        for (int i = 0; i < r.Edges[0][0].Length; i++)
        {
            int mask = r.Layers[1][r.Edges[0][0][i].To].Mask;
            foreach (bool repeat in new[] { false, true })
            {
                var runs = Enumerable.Range(420000, Recovery).Select(seed => x.Play(seed, Policy.Planner, i, duplicateFirst: repeat)).ToArray();
                string mode = repeat ? "same site 3x" : "coordinated";
                csv.WriteLine($"{(mask == 0 ? "wait" : t.Targets(0, mask))},{mode},{Recovery},{runs.Average(q => q.Score):F4},{runs.Min(q => q.Score)},{100 * Fraction(runs, q => q.Score >= 17):F2},{100 * Fraction(runs, q => q.Score == 18):F2},{100 * Fraction(runs, q => q.Days[1].Correction != 0):F2}");
            }
        }
        using var switches = new StreamWriter(Path.Combine(dir, "switch.csv"));
        switches.WriteLine("greedy_rounds_before_planning,n,mean,optimal_pct");
        var final = new double[5];
        for (int d = 0; d <= 4; d++)
        {
            var runs = Seeds.Select(s => x.Play(s, Policy.Planner, greedyRounds: d)).ToArray();
            final[d] = runs.Average(q => q.Score);
            switches.WriteLine($"{d},{N},{final[d]:F4},{100 * Fraction(runs, q => q.Score == 18):F2}");
        }
        if (final[0] - final[1] > 0.25 || final[2] - final[3] < 1)
            throw new InvalidOperationException("Check first-round forgiveness and third-round impact.");
        Console.WriteLine("Strategy separation, discovery and late-round checks passed.");
    }
}
