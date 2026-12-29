using System.Text;
using System.Text.Json;
using CLSR.Simulation;
using static CedarFour.Terrain;
namespace CedarFour;

/// <summary>
/// The scored V3 prices against the development candidate, with matched seeds. Policies see public facts and counts that
/// a team shared; only this offline evaluator knows the placements. Simulated policies are not the study's conditions.
///   v3 compare check                          exact arithmetic and the worked sequences, both boards, no simulation
///   v3 compare [--first SEED] [--games N]     the matched comparison; writes V4Dev/results
/// </summary>
static partial class Information
{
    const int CompareFirst = 3270000, CompareGames = 5000;
    static string CandidateHome => Path.Combine(Program.Dir, "V4Dev");
    static readonly (string Name, string File)[] Versions = { ("V3", "V3/preset.json"), ("candidate", "V4Dev/preset.json") };
    static Layout Board(string file) => Layout.Read(Path.Combine(Program.Dir, file)) with { Estimates = new int[4] };

    static IEnumerable<Profile> Policies()
    {
        yield return Plan with { Name = "spend now", Style = Strategy.SpendNow };
        yield return Plan with { Name = "incidental carry", Style = Strategy.Incidental };
        yield return Plan with { Name = "plan ahead" };
        yield return Plan with { Name = "V3 spend control", Style = Strategy.Spend };
        yield return Plan with { Name = "V3 bank control", Style = Strategy.Bank };
        // Every fixed schedule. 100, 010 and 001 save once, 111 saves 1 every round, 222 keeps 2 whenever it can.
        for (int a = 0; a <= 2; a++) for (int b = 0; b <= 2; b++) for (int c = 0; c <= 2; c++)
            yield return Plan with { Name = $"fixed {a}{b}{c}", Style = Strategy.Fixed, Carry = $"{a}{b}{c}" };
    }

    /// <summary>How the three players look and talk. The same for every policy of one comparison.</summary>
    static readonly (string Name, Func<Profile, Profile> Apply)[] Teams =
    {
        ("coordinated, accurate", p => p),
        ("own choice of targets", p => p with { Arrange = false }),
        ("15% of reports skipped", p => p with { Share = .85 }),
        ("10% count errors", p => p with { Error = .1 }),
        ("ordinary: own targets, no focus, 15% skipped, 5% errors", p => p with { Arrange = false, Focus = false, Share = .85, Error = .05 }),
        ("no looks", p => p with { Look = false }),
    };

    record struct GameRun(int Score, int Banks, int Expired, int Missed, int Opening, int Final, int Early2, int Early3, int Costly, int Free);

    static void Compare(string[] args)
    {
        CompareChecks();
        if (args.Length > 0 && args[0] == "check") return;
        int first = CompareFirst, games = CompareGames;
        for (int i = 0; i + 1 < args.Length; i += 2)
            if (args[i] == "--first") first = int.Parse(args[i + 1]);
            else if (args[i] == "--games") games = int.Parse(args[i + 1]);
            else throw new ArgumentException("Use v3 compare [check] [--first SEED] [--games N].");

        var policies = Policies().ToArray();
        var matches = Versions.Select(v => Make(Board(v.File))).ToArray();
        string folder = Path.Combine(CandidateHome, "results");
        Directory.CreateDirectory(folder);
        string stamp = $"{first}-{first + games - 1}";
        var summary = new StringBuilder("board,team,policy,seeds,mean,sd,at_least_16,score_18,better_than_spend_now,same,worse,mean_change,banked_rounds,expired_ep,infeasible_rounds,rescued_by_round_2,rescued_by_round_3,rounds_where_this_choice_lowered_the_ceiling,rounds_with_equally_good_spend_and_save\n");
        var scores = new StringBuilder("board,team,policy,score,games\n");
        var changes = new StringBuilder("board,team,policy,spend_now_score,policy_score,games\n");
        var banks = new StringBuilder("board,team,policy,banks_after_rounds_1_2_3,games\n");
        var openings = new StringBuilder("board,team,policy,round_1_dispatch,games,mean\n");
        var endings = new StringBuilder("board,team,policy,final_sites,score,games\n");
        for (int b = 0; b < Versions.Length; b++)
            foreach (var (team, apply) in Teams)
            {
                GameRun[] baseline = null;
                foreach (Profile policy in policies)
                {
                    var match = matches[b]; var player = apply(policy); var runs = new GameRun[games];
                    Parallel.For(0, games, new ParallelOptions { MaxDegreeOfParallelism = 4 }, () => new RoundTrace[4], (i, _, log) =>
                    {
                        runs[i] = Record(match, player, first + i, log);
                        return log;
                    }, _ => { });
                    baseline ??= runs; // spend now is the first policy
                    string key = $"{Versions[b].Name},\"{team}\",{policy.Name}";
                    double mean = runs.Average(x => x.Score), sd = Math.Sqrt(runs.Sum(x => (x.Score - mean) * (x.Score - mean)) / Math.Max(1, games - 1));
                    double Share(Func<GameRun, bool> which) => runs.Count(which) / (double)games;
                    int better = 0, same = 0, worse = 0;
                    for (int i = 0; i < games; i++) { int d = runs[i].Score - baseline[i].Score; if (d > 0) better++; else if (d < 0) worse++; else same++; }
                    summary.AppendLine($"{key},{stamp},{mean:F4},{sd:F4},{Share(x => x.Score >= 16):F4},{Share(x => x.Score == 18):F4},{better},{same},{worse},{mean - baseline.Average(x => x.Score):F4}," +
                        $"{runs.Average(x => x.Banks.ToString("000").Count(c => c != '0')):F4},{runs.Average(x => x.Expired):F4},{runs.Average(x => x.Missed):F4},{runs.Average(x => x.Early2):F4},{runs.Average(x => x.Early3):F4},{runs.Average(x => x.Costly):F4},{runs.Average(x => x.Free):F4}");
                    foreach (var g in runs.GroupBy(x => x.Score).OrderBy(g => g.Key)) scores.AppendLine($"{key},{g.Key},{g.Count()}");
                    foreach (var g in Enumerable.Range(0, games).GroupBy(i => (baseline[i].Score, runs[i].Score)).OrderBy(g => g.Key)) changes.AppendLine($"{key},{g.Key.Item1},{g.Key.Item2},{g.Count()}");
                    foreach (var g in runs.GroupBy(x => x.Banks).OrderBy(g => g.Key)) banks.AppendLine($"{key},{g.Key:000},{g.Count()}");
                    foreach (var g in runs.GroupBy(x => x.Opening).OrderByDescending(g => g.Count())) openings.AppendLine($"{key},{Named(match, g.Key)},{g.Count()},{g.Average(x => x.Score):F4}");
                    foreach (var g in runs.GroupBy(x => x.Final).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(12)) endings.AppendLine($"{key},{Named(match, g.Key)},{match.Y.Saved[g.Key]},{g.Count()}");
                    if (team == Teams[0].Name && (policy.Style != Strategy.Fixed || policy.Carry == "111"))
                        Console.WriteLine($"{Versions[b].Name,-10} {policy.Name,-18} mean {mean:F2}  18: {Share(x => x.Score == 18):P2}  16+: {Share(x => x.Score >= 16):P1}  better/same/worse {better}/{same}/{worse}");
                }
            }
        foreach (var (name, text) in new[] { ("summary", summary), ("scores", scores), ("changes", changes), ("banks", banks), ("openings", openings), ("endings", endings) })
            File.WriteAllText(Path.Combine(folder, $"{name}-{stamp}.csv"), text.ToString());
        File.WriteAllText(Path.Combine(folder, "structure.csv"), Structure(matches));
        Console.WriteLine($"Seeds {stamp}. Wrote V4Dev/results. A preliminary run of the brief is in V4Dev/README.md; report any difference.");
    }

    static string Named(Match match, int mask) => mask == 0 ? "none" : string.Join("+", match.Rules.T.Ids.Where((_, i) => (match.Rules.T.Tips[mask] & 1 << i) != 0).Select(SiteNames.Cedar.Site));

    static GameRun Record(Match match, Profile p, int seed, RoundTrace[] log)
    {
        var rules = match.Rules; var y = match.Y;
        int score = match.Play(p, seed, log).Score, banks = 0, expired = 0, missed = 0, two = 0, three = 0, costly = 0, free = 0;
        for (int r = 0; r < 3; r++)
        {
            var day = log[r];
            int bank = rules.Layers[r + 1][day.To].Bank, most = rules.Edges[r][day.From].Max(e => e.Spent);
            banks = 10 * banks + bank;
            expired += day.Expired;
            if (p.Style == Strategy.Fixed && bank + day.Expired != p.Carry[r] - '0') missed++;
            if (r < 2) two += day.People;
            three += day.People;
            // Ceilings use the placements: an evaluation of the choice, never something a policy saw.
            int best = y.Ceiling[r][day.From];
            if (y.Ceiling[r + 1][day.To] < best) costly++;
            var good = rules.Edges[r][day.From].Where(e => y.Ceiling[r + 1][e.To] == best);
            if (good.Any(e => e.Spent == most) && good.Any(e => e.Spent < most)) free++;
        }
        return new(score, banks, expired, missed, rules.Layers[1][log[0].To].Mask, rules.Layers[4][log[3].To].Mask, two, three, costly, free);
    }

    /// <summary>What the prices alone decide, with the placements known: ceilings, endings and openings.</summary>
    static string Structure(Match[] matches)
    {
        var csv = new StringBuilder("board,fact,value\n");
        for (int b = 0; b < matches.Length; b++)
        {
            var rules = matches[b].Rules; var y = matches[b].Y; string name = Versions[b].Name;
            void Row(string fact, object value) => csv.AppendLine($"{name},{fact},{value}");
            Row("highest score", y.Best);
            var best = rules.Layers[4].Where(p => y.Saved[p.Mask] == y.Best).Select(p => p.Mask).Distinct().ToArray();
            Row("different final site sets with the highest score", best.Length);
            Row("of these without one that contains it", best.Count(m => !best.Any(o => o != m && (o & m) == o)));
            foreach (int m in best.Where(m => !best.Any(o => o != m && (o & m) == o))) Row("smallest best ending", Named(matches[b], m) + " for " + rules.T.Cost[m]);
            for (int r = 1; r <= 3; r++)
                foreach (var g in y.Ceiling[r].GroupBy(v => v).OrderByDescending(g => g.Key)) Row($"states after round {r} that can still reach {g.Key}", g.Count());
            for (int e = 0; e < rules.Edges[0][0].Length; e++)
            {
                var move = rules.Edges[0][0][e];
                Row("opening " + Named(matches[b], rules.Layers[1][move.To].Mask) + " for " + move.Spent, "can still reach " + y.Ceiling[1][move.To]);
            }
            // the same best score with and without unspent points somewhere on the way
            int[][] spends = { Reach(rules, y, all: true), Reach(rules, y, all: false) };
            Row("highest score when every round spends the most it can", spends[0].Max());
            Row("highest score", spends[1].Max());
        }
        return csv.ToString();
    }

    static int[] Reach(Rules rules, Truth y, bool all)
    {
        int[] next = y.Ceiling[4];
        for (int r = 3; r >= 0; r--)
            next = rules.Edges[r].Select(edges => { int most = edges.Max(e => e.Spent); return edges.Where(e => !all || e.Spent == most).Max(e => next[e.To]); }).ToArray();
        return next;
    }

    /// <summary>The worked rows of the brief, replayed through the game's own rules on both boards. Throws on any difference.</summary>
    static void CompareChecks()
    {
        foreach (var (name, file) in Versions)
        {
            var preset = JsonSerializer.Deserialize<CedarBalance>(File.ReadAllText(Path.Combine(Program.Dir, file)), new JsonSerializerOptions { IncludeFields = true });
            var errors = new List<string>();
            var spec = preset.Build(Program.Source, errors);
            Check(spec != null && errors.Count == 0 && spec.TotalSurvivors == 21, name + ": " + string.Join(" ", errors));
            var match = Make(Board(file)); var t = match.Rules.T;
            Check(match.Y.Best == 18 && t.Ids.All(id => spec.Get(id).Difficulty == match.Y.Layout.Costs[Array.IndexOf(t.Ids, id)] && spec.Get(id).Survivors == match.Y.Layout.Survivors[Array.IndexOf(t.Ids, id)]), name + ": one table for the game and the evaluator, and a ceiling of 18");
            Leg[] Go(string plan) => plan.Split('+', StringSplitOptions.RemoveEmptyEntries).Select(label => new Leg(SiteNames.Cedar.Id(label), 0)).ToArray();
            int Best(RescueSimulation sim) // the evaluator's ceiling in the state the game is in
            {
                int mask = t.Ids.Where(sim.IsReached).Aggregate(0, (m, id) => m | 1 << Array.IndexOf(t.Ids, id)), r = sim.Day - 1;
                return match.Y.Ceiling[r][Array.FindIndex(match.Rules.Layers[r], p => p.Mask == mask && p.Bank == sim.Pool - match.Rules.Grants[r])];
            }
            RescueSimulation Play(params (string plan, int cost)[] rounds)
            {
                var sim = new RescueSimulation(spec);
                foreach (var (plan, cost) in rounds)
                {
                    var step = sim.Submit(Go(plan), sim.Day);
                    Check(step != null && step.PointsSpent == cost && step.PointsExpired == 0, name + ": " + plan + " costs " + cost);
                }
                return sim;
            }
            var saved = Play(("D2", 2), ("C1", 1), ("B4", 4));
            var spent = Play(("D2", 2), ("C1", 1), ("B3+B4", 5));
            Check(saved.TotalRescued == spent.TotalRescued && saved.Pool == 7 && spent.Pool == 6, name + ": the same rescues, 7 or 6 EP");
            Check(Best(saved) == 18 && Best(spent) == (name == "V3" ? 16 : 14), name + ": 18 with the carried point, else 16 or 14");
            Check(saved.Submit(Go("A4"), 4) is { PointsSpent: 7 } && saved.TotalRescued == 18, name + ": A4 completes it");
            var all = Play(("B1", 2), ("D2", 2), ("A1+C1", 4), ("A4+B4", 6));
            Check(all.GameOver && all.TotalRescued == 18, name + ": spending everything can be just as good");
            // the shared example: a third-round draft and what it leaves
            var third = Play(("D2", 2), ("B1", 2));
            foreach (var (plan, cost, pool, route) in new[] { ("B3+B4+C1", 4, 6, 7), ("B4+C1", 3, 7, 7), ("A1+C1", 4, 6, 4) })
            {
                PublicView view = third.View();
                string[] ids = Go(plan).Select(leg => leg.Target).ToArray();
                int price = view.Quote(ids).Total;
                Check(price == cost && view.NextGrant + view.CarriedAfter(price) == pool && view.Quote(ids.Append(SiteNames.Cedar.Id("A4")).ToArray()).Total - price == route, name + ": " + plan);
            }
            // prices never pass under the other board's name
            preset.rulesetId = name == "V3" ? CedarBalance.Candidate : CedarBalance.Ruleset;
            Check(preset.Build(Program.Source, new List<string>()) == null, name + ": a mismatched name is refused");
        }
        Console.WriteLine("PASS  Worked sequences, the third-round example and the name check on both boards.");
    }
}
