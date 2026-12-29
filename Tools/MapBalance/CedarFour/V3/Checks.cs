using CLSR.Simulation;
using static CedarFour.Terrain;
using System.Text.Json;

namespace CedarFour;

static partial class Information
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    // Replay through Unity's engine-independent game model, never the solver's pricing logic.
    static void Verify()
    {
        var preset = JsonSerializer.Deserialize<CedarBalance>(File.ReadAllText(Path.Combine(Home, "preset.json")),
            new JsonSerializerOptions { IncludeFields = true });
        var errors = new List<string>();
        var spec = preset.Build(Program.Source, errors);
        Check(spec != null && errors.Count == 0, string.Join(" ", errors));
        var x = Make(Preset);
        var rules = x.Rules; var y = x.Y; var t = rules.T;
        Check(spec.RulesetId == CedarBalance.Ruleset && spec.TelescopeVerification &&
            spec.RoundGrants.SequenceEqual(rules.Grants) && spec.CarryLimit == rules.Cap &&
            spec.TotalSurvivors == 21 && t.Need.SequenceEqual(new[] { 3, 3, 3, 2 }), "preset");
        Check(t.Sets.Length == 1152 && y.Best == 18 && Divergence(y, rules) >= 2 &&
            y.Ceiling[1].Count(v => v == 18) == 6 && y.Ceiling[1].Min() == 16, "balance");
        var old = CLSR.Offline.ScenarioAssetLoader.LoadFourRound(
            Path.Combine(Program.Dir, "../../../Assets/Scenario Data/S3_CedarValley.asset"), errors);
        var original = new RescueSimulation(old).View();
        Check(old.RulesetId == StudyProtocol.EstimateRuleset && old.Branches.All(b =>
            original.Get(b.RootId).BranchEstimate == b.ReportedSurvivors) &&
            t.Ids.Select(id => old.Get(id).Survivors).SequenceEqual(Source.Survivors) &&
            t.Ids.Select(id => old.Get(id).Difficulty).SequenceEqual(Source.Costs) &&
            old.RoundGrants.SequenceEqual(rules.Grants) && old.CarryLimit == rules.Cap, "legacy asset or baseline mismatch");
        var shipped = CLSR.Offline.ScenarioAssetLoader.LoadObservationRun(
            Path.Combine(Program.Dir, "../../../Assets/Scenario Data/S3_CedarValley.asset"));
        Check(shipped != null && shipped.rulesetId == preset.rulesetId && shipped.initialEstimates == preset.initialEstimates &&
            shipped.carry == preset.carry && shipped.grants.SequenceEqual(preset.grants) && shipped.ids.SequenceEqual(preset.ids) &&
            shipped.costs.SequenceEqual(preset.costs) && shipped.survivors.SequenceEqual(preset.survivors), "scored asset differs from the preset");
        var initial = new RescueSimulation(spec).View();
        Check(spec.Branches.All(b => initial.Get(b.RootId).BranchEstimate == null) &&
            t.Ids.Select(id => initial.Get(id).SiteCost).SequenceEqual(t.Ids.Select(id => (int?)spec.Get(id).Difficulty)),
            "initial public costs and hidden totals");

        Leg[] Dispatch(int mask) => t.Ids.Where((id, i) => (mask & (1 << i)) != 0).Select(id => new Leg(id, 0)).ToArray();
        var full = spec.WithSharedRounds(new[] { t.Cost[All] }, "", spec.Branches, Array.Empty<IntelReportSpec>());
        var sim = new RescueSimulation(full);
        foreach (int mask in t.Sets)
        {
            sim.Reset();
            var step = sim.Submit(Dispatch(t.Tips[mask]), 1);
            Check(step != null && step.PointsSpent == t.Cost[mask] && sim.TotalRescued == y.Saved[mask] &&
                step.NewSites.Count == Count(mask), "site set " + mask);
            for (int i = 0; i < 16; i++)
            {
                int distance = spec.PathFromCamp(t.Ids[i]).Count(n => !sim.IsReached(n.Id));
                Check(((t.Visible[mask] & (1 << i)) != 0) == (distance > 0 && distance <= 2), "reach");
            }
        }
        var report = new List<string>{
            "PASS  Archived V2 run matches the baseline and still exposes its original estimates.",
            "PASS  The scored V3 run in the scenario asset equals preset.json.",
            "PASS  V3 preview preset, public site costs, hidden initial totals, 21 survivors, maximum 18.",
            VerifyMarkers(spec),
            $"PASS  {t.Sets.Length} connected site sets, including path prices, rescues and every two-edge visibility mask.",
            "PASS  Six of seven openings retain 18. Worst opening retains 16. Two optimal sets differ by two rescues."
        };
        var counts = File.ReadLines(Path.Combine(Home, "results", "distribution.csv"))
            .Where(line => line.StartsWith("selected,")).Select(line => line.Split(','))
            .ToDictionary(a => (a[1], int.Parse(a[2])), a => int.Parse(a[3]));
        var summary = new string[Profiles.Length];
        Parallel.For(0, Profiles.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, p =>
        {
            var game = new RescueSimulation(spec);
            var log = new RoundTrace[4];
            var observed = new int[y.Best + 1];
            int total = 0;
            for (int j = 0; j < Sample; j++)
            {
                game.Reset();
                var run = x.Play(Profiles[p], FirstTest + j, log);
                int seen = 0;
                for (int r = 0; r < 4; r++)
                {
                    var day = log[r];
                    var from = rules.Layers[r][day.From]; var to = rules.Layers[r + 1][day.To];
                    Check(game.Pool == from.Bank + rules.Grants[r], "pool");
                    for (int slot = 0; slot < 3; slot++)
                    {
                        int i = day.Looks[slot];
                        if (i < 0) continue; // a strategy without a look: the slot stays open and adds nothing. A player could not do that
                        string id = t.Ids[i];
                        Check(game.BeginObservation(slot, id) == ObservationError.None && game.CompleteObservation(slot) && game.SubmitReport(slot, day.Reported[slot] < 0 ? SightAnswer.Unsure : day.Reported[slot])
                            && game.RemainingHere(id) == y.Layout.Survivors[i], "private look");
                        Check(game.WasScoped(id) == ((seen & (1 << i)) != 0), "premature release");
                    }
                    game.ReleaseObservations();
                    seen = day.Seen;
                    var view = game.View();
                    for (int b = 0; b < 4; b++)
                    {
                        var root = view.Get(spec.Branches[b].RootId);
                        bool confirmed = (day.Confirmed & (1 << b)) != 0;
                        int? expected = confirmed ? y.Totals[b] : null;
                        Check(root.InitialBranchReport == null && root.BranchVerified == confirmed &&
                            root.BranchEstimate == expected && root.BranchRemaining == expected - root.RescuedInBranch &&
                            root.BranchSitesObserved == Count(t.Branch[b] & seen), "branch public information");
                    }
                    var result = game.Submit(Dispatch(t.Tips[to.Mask] & ~from.Mask), r + 1);
                    Check(result != null && result.PointsSpent == day.Cost && result.PointsExpired == day.Expired &&
                        (r == 3 || result.PointsCarried == to.Bank) && game.TotalRescued == y.Saved[to.Mask], "dispatch");
                }
                Check(game.GameOver && game.TotalRescued == run.Score, "final score");
                observed[game.TotalRescued]++;
                total += game.TotalRescued;
            }
            for (int k = 0; k <= y.Best; k++)
                Check(observed[k] == counts.GetValueOrDefault((Profiles[p].Name, k)), "report disagreement");
            summary[p] = $"PASS  {Profiles[p].Name,-30} {Sample} runs, mean {total / (double)Sample:F4}";
        });
        report.AddRange(summary);
        report.Add($"PASS  {Sample * Profiles.Length} V3 replays through RescueSimulation ({4 * Sample * Profiles.Length} rounds), seeds {FirstTest}–{FirstTest + Sample - 1}.");
        Directory.CreateDirectory(Path.Combine(Home, "results"));
        File.WriteAllLines(Path.Combine(Home, "results", "audit.txt"), report);
        Console.WriteLine(report.Last());
    }
}
