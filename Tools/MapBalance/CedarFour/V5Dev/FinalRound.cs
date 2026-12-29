using System.Text;
using CLSR.Simulation;
namespace CedarFour;

/// <summary>
/// The final-round candidate of Cedar 17, against the real game rules. DESIGNER ONLY: it knows where people are.
///   v5 check                                   exact targets and the worked example, no simulation
///   v5 policies [--first SEED] [--games N]     simulated policies
///   v5 third [--first SEED] [--games N]        the same games up to round 3, which must then leave 0, 1 or 2 EP
/// Add --out FOLDER to choose where the tables go; the default is process work/Cedar_17/results.
/// Simulated policies are not the study's conditions and say nothing about people.
/// </summary>
static class FinalRound
{
    const int First = 6820000, Games = 5000; // fresh seeds. The brief's own table used 6810000 to 6814999
    static string PresetFile => Path.Combine(Program.Dir, "V5Dev", "preset.json");
    static string AssetFile => Path.Combine(Program.Dir, "../../../Assets/Scenario Data/S3_CedarValley.asset");

    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidDataException("FAIL  " + why);
    }

    public static void Run(string[] args)
    {
        int first = First, games = Games;
        string folder = Path.GetFullPath(Path.Combine(Program.Dir, "../../../process work/Cedar_17/results"));
        for (int i = 1; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length) throw new ArgumentException("A value is missing after " + args[i] + ".");
            if (args[i] == "--first") first = int.Parse(args[i + 1]);
            else if (args[i] == "--games") games = int.Parse(args[i + 1]);
            else if (args[i] == "--out") folder = Path.GetFullPath(args[i + 1]);
            else throw new ArgumentException("Unknown option " + args[i] + ".");
        }
        Match match = Exact(args.Length > 0 && args[0] == "check");
        if (args.Length > 0 && args[0] == "check") return;
        if (args.Length == 0 || args[0] is not ("policies" or "third")) throw new ArgumentException("Use v5 check | policies | third.");
        Directory.CreateDirectory(folder);
        if (args[0] == "policies") Policies(match, first, games, folder);
        else Third(match, first, games, folder);
    }

    // ------------------------------------------------------------------ exact
    /// <summary>Loads the board the way the game does and compares both of its tables with the designer's file.</summary>
    static Match Exact(bool say)
    {
        var errors = new List<string>();
        ScenarioSpec spec = CLSR.Offline.ScenarioAssetLoader.LoadScored(AssetFile, errors, CedarBalance.FinalRound);
        Check(spec != null && errors.Count == 0, "the board loads: " + string.Join(" ", errors));
        Layout layout = Layout.Read(PresetFile) with { Estimates = new int[4] };
        Check(spec.RulesetId == CedarBalance.FinalRound && spec.TotalSurvivors == 21 && spec.CarryLimit == layout.Carry && spec.RoundGrants.SequenceEqual(layout.Grants) &&
            layout.Ids.Select(id => spec.Get(id).Difficulty).SequenceEqual(layout.Costs) && layout.Ids.Select(id => spec.Get(id).Survivors).SequenceEqual(layout.Survivors),
            "the loaded prices and placements are those of preset.json");
        Match match = Information.Make(layout);
        if (!say) return match;
        Console.WriteLine("PASS  The loaded board equals V5Dev/preset.json in prices and placements.");
        Console.WriteLine(Information.VerifyMarkers(spec));

        Rules rules = match.Rules; Truth truth = match.Y; Terrain t = rules.T;
        // Every sequence of paid-site sets, one after another. A different order of the same destinations is the same sequence.
        var sequences = new long[3];
        var best = new int[3];
        var highest = new SortedDictionary<string, int>();
        var wins = new SortedDictionary<string, int>();
        var endings = new HashSet<int>();
        var path = new int[4];
        var sim = new RescueSimulation(spec);
        long replayed = 0;
        void Visit(int r, int state, string pattern)
        {
            foreach (Move e in rules.Edges[r][state])
            {
                Position next = rules.Layers[r + 1][e.To];
                path[r] = next.Mask;
                if (r < 3) { Visit(r + 1, e.To, pattern + next.Bank); continue; }
                int score = Replay(sim, spec, match, path), bank = pattern[2] - '0';
                replayed++;
                sequences[bank]++;
                best[bank] = Math.Max(best[bank], score);
                highest[pattern] = Math.Max(highest.GetValueOrDefault(pattern), score);
                if (score == 18) { wins[pattern] = wins.GetValueOrDefault(pattern) + 1; endings.Add(next.Mask); }
            }
        }
        Visit(0, 0, "");
        Check(sequences.SequenceEqual(new long[] { 4364, 4243, 7924 }), "legal sequences by round 3 carry: " + string.Join(", ", sequences));
        Check(best.SequenceEqual(new[] { 14, 16, 18 }), "most people by round 3 carry: " + string.Join(", ", best));
        Check(highest.Count == 27 && highest["222"] == 16 && highest["000"] == 13, "all 27 patterns, 16 for 222 and 13 for 000");
        Check(string.Join(" ", wins.Select(w => w.Key + ":" + w.Value)) == "102:2 202:4 212:2" && endings.Count == 2, "eight ways to 18 with two endings: " + string.Join(" ", wins));
        Console.WriteLine($"PASS  {replayed} legal sequences replayed through the game's quotes and dispatches.");
        Console.WriteLine("      carry after round 3: " + string.Join(", ", Enumerable.Range(0, 3).Select(i => $"{i} EP {sequences[i]} sequences, at most {best[i]}")));
        Console.WriteLine("      most people by balances after rounds 1, 2 and 3: " + string.Join(" ", highest.Select(h => h.Key + "=" + h.Value)));
        Console.WriteLine("      18 is reached by " + string.Join(", ", wins.Select(w => w.Value + " with " + w.Key)) + "; endings " + string.Join(" and ", endings.Select(m => Named(t, m))));

        foreach (Move e in rules.Edges[0][0])
        {
            string opening = Named(t, rules.Layers[1][e.To].Mask);
            Check(truth.Ceiling[1][e.To] == (opening == "D1" ? 14 : 18) && (opening is "wait" or "C1" or "D1"), "opening " + opening + " can still reach " + truth.Ceiling[1][e.To]);
        }
        Check(rules.Edges[0][0].Length == 3, "three openings");
        var second = truth.Ceiling[2];
        Check(second.Length == 11 && second.Count(v => v == 18) == 3, $"after round 2: {second.Count(v => v == 18)} of {second.Length} positions keep 18");
        Console.WriteLine("PASS  D1 first caps the score at 14; C1 or waiting keeps 18. After round 2, 3 of 11 positions keep 18: " +
            string.Join(", ", rules.Layers[2].Where((_, i) => second[i] == 18).Select(p => Named(t, p.Mask) + " with " + p.Bank + " EP")));

        foreach (var (plan, cost, now, pool, last, final) in new[] { ("A3+D1", 4, 5, 6, "A4+C2", 14), ("A3+A4", 3, 7, 7, "C4", 16), ("A3", 2, 5, 8, "C5", 18), ("A4", 2, 5, 8, "C5", 18) })
        {
            var game = new RescueSimulation(spec);
            Look(game, "A1", "A2", "C1");
            Check(game.Submit(Go("C1"), 1) is { PointsSpent: 1, PointsCarried: 1, Rescued: 1 }, "round 1 of the example");
            Look(game, "C2", "C3", "C4");
            Check(game.Submit(Go("A1"), 2) is { PointsSpent: 3, PointsCarried: 0, Rescued: 2 }, "round 2 of the example");
            Look(game, "A3", "A4", "D1");
            PublicView view = game.View();
            Check(view.Get("R1").BranchVerified && view.Get("N1").BranchVerified && !view.Get("W1").BranchVerified && view.Quote(Go(plan).Select(leg => leg.Target).ToArray()).Total == cost, plan + ": the quote, after confirmations that the looks explain");
            Check(game.Submit(Go(plan), 3) is { } day && day.PointsSpent == cost && day.Rescued == now && game.Pool == pool, plan + ": " + cost + " EP, then " + pool);
            int at = t.Ids.Where(game.IsReached).Aggregate(0, (m, id) => m | t.Mask(id));
            int index = Array.FindIndex(rules.Layers[3], p => p.Mask == at && p.Bank == pool - 6);
            Check(index >= 0 && truth.Ceiling[3][index] == final, plan + ": " + final + " is the most that is left");
            Look(game, "B1", "B2", "D2");
            Check(game.Submit(Go(last), 4) != null && game.TotalRescued == final, plan + ", then " + last + ": " + final);
        }
        Console.WriteLine("PASS  The worked example and its alternatives: 14, 16 and 18.");
        return match;
    }

    static Leg[] Go(string plan) => plan.Split('+').Select(label => new Leg(SiteNames.Cedar.Id(label), 0)).ToArray();

    static void Look(RescueSimulation game, params string[] shown)
    {
        for (int p = 0; p < 3; p++)
        {
            string id = SiteNames.Cedar.Id(shown[p]);
            if (game.IsReached(id)) continue; // no look in this example
            Check(game.BeginObservation(p, id) == ObservationError.None && game.CompleteObservation(p) && game.SubmitReport(p, game.RemainingHere(id)), "look at " + shown[p]);
        }
        game.ReleaseObservations();
    }

    static int Replay(RescueSimulation sim, ScenarioSpec spec, Match match, int[] path)
    {
        Terrain t = match.Rules.T;
        sim.Reset();
        int from = 0, bank = 0;
        for (int r = 0; r < 4; r++)
        {
            int funds = bank + spec.RoundGrants[r], price = t.Cost[path[r]] - t.Cost[from];
            string[] targets = t.Ids.Where((_, i) => (t.Tips[path[r]] & ~from & 1 << i) != 0).ToArray();
            Check(sim.Pool == funds && sim.View().Quote(targets).Total == price, "the game quotes what the evaluator pays");
            DayOutcome day = sim.Submit(targets.Select(id => new Leg(id, 0)).ToArray(), r + 1);
            bank = r == 3 ? 0 : Math.Min(2, funds - price);
            Check(day != null && day.PointsSpent == price && (r == 3 || day.PointsCarried == bank && day.PointsExpired == funds - price - bank) && sim.TotalRescued == match.Y.Saved[path[r]], "and dispatches it");
            from = path[r];
        }
        return sim.TotalRescued;
    }

    static string Named(Terrain t, int mask) => mask == 0 ? "wait" : string.Join("+", t.Ids.Where((_, i) => (t.Tips[mask] & 1 << i) != 0).Select(SiteNames.Cedar.Site));

    // ------------------------------------------------------------------ simulated policies
    static readonly Profile Planner = Information.Plan with { Name = "flexible planner" };
    static readonly Profile[] Players =
    {
        Planner with { Name = "spend the most", Style = Strategy.SpendNow },
        Planner with { Name = "spend 1 less when it costs nothing now", Style = Strategy.Incidental },
        Planner with { Name = "fixed 222", Style = Strategy.Fixed, Carry = "222" },
        Planner with { Name = "fixed 102", Style = Strategy.Fixed, Carry = "102" },
        Planner,
        Information.Loose with { Name = "flexible planner, own unfocused looks, 15% skipped, 5% errors" },
    };

    static RoundTrace[][] Play(Match match, Profile policy, int first, int games)
    {
        var logs = new RoundTrace[games][];
        Parallel.For(0, games, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => { logs[i] = new RoundTrace[4]; match.Play(policy, first + i, logs[i]); });
        return logs;
    }

    static int Score(Match match, RoundTrace[] game) => match.Y.Ceiling[4][game[3].To];

    static void Policies(Match match, int first, int games, string folder)
    {
        Rules rules = match.Rules; Truth y = match.Y; Terrain t = rules.T;
        string stamp = $"{first}-{first + games - 1}";
        var summary = new StringBuilder("policy,seeds,mean,sd,scored_18,can_still_reach_18_after_round_1,after_round_2,after_round_3,needs_2_ep_after_round_3,of_these_left_2_ep,first_round_on_branch_B_or_D,infeasible_rounds\n");
        var openings = new StringBuilder("policy,round_1_looks,round_1_plan,games,mean,needs_2_ep_after_round_3\n");
        var branches = new StringBuilder("policy,round,branches_entered,games,best_still_possible,choices_that_keep_it,all_choices\n");
        foreach (Profile policy in Players)
        {
            RoundTrace[][] logs = Play(match, policy, first, games);
            double mean = logs.Average(g => Score(match, g)), sd = Math.Sqrt(logs.Sum(g => Math.Pow(Score(match, g) - mean, 2)) / Math.Max(1, games - 1));
            double Share(Func<RoundTrace[], bool> which) => logs.Count(which) / (double)games;
            // The most people that each balance after round 3 still allows from the state this game was in, with everything known.
            int Most(RoundTrace[] g, Func<int, bool> bank) => rules.Edges[2][g[2].From].Where(e => bank(rules.Layers[3][e.To].Bank)).Select(e => y.Ceiling[3][e.To]).DefaultIfEmpty(-1).Max();
            bool Needs(RoundTrace[] g) => Most(g, b => b == 2) > Most(g, b => b < 2);
            int needing = logs.Count(Needs);
            // B has nobody and D has one person: how early does a team commit there?
            int Poor(RoundTrace[] g) { for (int r = 0; r < 4; r++) if ((rules.Layers[r + 1][g[r].To].Mask & (t.Branch[1] | t.Branch[3])) != 0) return r + 1; return 0; }
            string poor = string.Join(" ", logs.GroupBy(Poor).OrderBy(g => g.Key).Select(g => (g.Key == 0 ? "never" : "round " + g.Key) + ":" + g.Count()));
            int missed = policy.Style != Strategy.Fixed ? 0 : logs.Sum(g => Enumerable.Range(0, 3).Count(r => rules.Layers[r + 1][g[r].To].Bank + g[r].Expired != policy.Carry[r] - '0'));
            summary.AppendLine($"\"{policy.Name}\",{stamp},{mean:F4},{sd:F4},{Share(g => Score(match, g) == 18):F4},{Share(g => g[0].BestLeft == 18):F4},{Share(g => g[1].BestLeft == 18):F4},{Share(g => g[2].BestLeft == 18):F4}," +
                $"{needing / (double)games:F4},{(needing == 0 ? "" : (logs.Count(g => Needs(g) && rules.Layers[3][g[2].To].Bank == 2) / (double)needing).ToString("F4"))},{poor},{missed}");
            foreach (var group in logs.GroupBy(g => (string.Join(" ", g[0].Looks.Where(i => i >= 0).Order().Select(i => SiteNames.Cedar.Site(t.Ids[i]))), Named(t, rules.Layers[1][g[0].To].Mask))).OrderByDescending(g => g.Count()))
                openings.AppendLine($"\"{policy.Name}\",{group.Key.Item1},{group.Key.Item2},{group.Count()},{group.Average(g => Score(match, g)):F4},{group.Count(Needs) / (double)group.Count():F4}");
            for (int r = 1; r < 4; r++)
                foreach (var group in logs.GroupBy(g => g[r].From).OrderByDescending(g => g.Count()))
                {
                    int mask = rules.Layers[r][group.Key].Mask, top = y.Ceiling[r][group.Key];
                    string entered = string.Concat(Enumerable.Range(0, 4).Where(b => (mask & t.Branch[b]) != 0).Select(b => "ABCD"[b]));
                    branches.AppendLine($"\"{policy.Name}\",{r + 1},{(entered == "" ? "none" : entered)},{group.Count()},{top},{rules.Edges[r][group.Key].Count(e => y.Ceiling[r + 1][e.To] == top)},{rules.Edges[r][group.Key].Length}");
                }
            Console.WriteLine($"{policy.Name,-64} mean {mean:F2}  18: {Share(g => Score(match, g) == 18):P2}  18 still possible after round 2: {Share(g => g[1].BestLeft == 18):P1}  2 EP needed: {needing / (double)games:P1}");
        }
        Write(folder, ("policies-" + stamp, summary), ("openings-" + stamp, openings), ("commitments-" + stamp, branches));
    }

    /// <summary>
    /// One game per seed up to round 3. From there three copies must leave 0, 1 or 2 EP and are free otherwise. A copy that
    /// cannot leave its balance is counted as infeasible and left out of its mean, never replaced by a nearby balance.
    /// </summary>
    static void Third(Match match, int first, int games, string folder)
    {
        Rules rules = match.Rules;
        string stamp = $"{first}-{first + games - 1}";
        RoundTrace[][] free = Play(match, Planner, first, games);
        var copies = Enumerable.Range(0, 3).Select(bank => Play(match, Planner with { Third = bank }, first, games)).ToArray();
        bool Kept(int bank, int i) => rules.Layers[3][copies[bank][i][2].To].Bank == bank;
        for (int bank = 0; bank < 3; bank++)
            for (int i = 0; i < games; i++)
            {
                RoundTrace[] mine = copies[bank][i], other = free[i];
                Check(Enumerable.Range(0, 2).All(r => Same(mine[r], other[r])) && mine[2].From == other[2].From && mine[2].Looks.SequenceEqual(other[2].Looks) && mine[2].Reported.SequenceEqual(other[2].Reported),
                    "seed " + (first + i) + ": rounds 1 and 2 and the looks of round 3 are untouched");
                Check(Kept(bank, i) || !rules.Edges[2][mine[2].From].Any(e => rules.Layers[3][e.To].Bank == bank), "a balance that can be left is left");
            }
        var csv = new StringBuilder("carry_after_round_3,seeds,feasible,infeasible,mean,scored_18\n");
        for (int bank = 0; bank < 3; bank++)
        {
            int[] scores = Enumerable.Range(0, games).Where(i => Kept(bank, i)).Select(i => Score(match, copies[bank][i])).ToArray();
            string mean = scores.Length == 0 ? "" : scores.Average().ToString("F4"), top = scores.Length == 0 ? "" : (scores.Count(s => s == 18) / (double)scores.Length).ToString("F4");
            csv.AppendLine($"{bank},{stamp},{scores.Length},{games - scores.Length},{mean},{top}");
            Console.WriteLine($"{bank} EP after round 3: mean {mean}, 18 in {top}, feasible in {scores.Length} of {games}");
        }
        int[] all = Enumerable.Range(0, games).Where(i => Enumerable.Range(0, 3).All(bank => Kept(bank, i))).ToArray();
        var pairs = new StringBuilder("round_3_state,games,mean_0,mean_1,mean_2\n");
        foreach (var group in all.GroupBy(i => free[i][2].From).OrderByDescending(g => g.Count()))
            pairs.AppendLine($"{Named(rules.T, rules.Layers[2][group.Key].Mask)} with {rules.Layers[2][group.Key].Bank} EP kept,{group.Count()},{string.Join(",", Enumerable.Range(0, 3).Select(bank => group.Average(i => Score(match, copies[bank][i])).ToString("F4")))}");
        Write(folder, ("third-round-" + stamp, csv), ("third-round-states-" + stamp, pairs));
    }

    static bool Same(RoundTrace a, RoundTrace b) => a.From == b.From && a.To == b.To && a.Seen == b.Seen && a.Confirmed == b.Confirmed && a.Looks.SequenceEqual(b.Looks) && a.Reported.SequenceEqual(b.Reported);

    static void Write(string folder, params (string name, StringBuilder text)[] tables)
    {
        foreach (var (name, text) in tables) File.WriteAllText(Path.Combine(folder, name + ".csv"), text.ToString());
        Console.WriteLine("Wrote " + string.Join(", ", tables.Select(table => table.name + ".csv")) + " to " + folder);
    }
}
