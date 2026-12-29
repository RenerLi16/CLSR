using CLSR.Simulation;
using static CedarFour.Terrain;

namespace CedarFour;

// Independent checks use the same RoutePricing and RescueSimulation compiled by Unity.
// Replays exercise the live telescope gate and carry limit as well as pricing.
static class Audit
{
    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("Check failed: " + why);
    }

    public static void Run(Experiment x, bool balanced)
    {
        var rules = x.Rules; var y = x.Truth; var t = rules.T;
        var spec = y.Layout.Spec(Program.Source);
        if (balanced)
        {
            var errors = new List<string>();
            spec = CLSR.Offline.ScenarioAssetLoader.LoadFourRound(
                Path.Combine(Program.Dir, "../../../Assets/Scenario Data/S3_CedarValley.asset"), errors);
            Check(spec != null && errors.Count == 0 && spec.TelescopeVerification &&
                spec.RulesetId == StudyProtocol.EstimateRuleset && spec.CarryLimit == rules.Cap &&
                spec.RoundGrants.SequenceEqual(rules.Grants) &&
                spec.Branches.Select(b => b.ReportedSurvivors).SequenceEqual(y.Layout.Estimates) &&
                Enumerable.Range(0, 16).All(i => spec.Get(t.Ids[i]).Difficulty == y.Layout.Costs[i] &&
                    spec.Get(t.Ids[i]).Survivors == y.Layout.Survivors[i]), "serialized standard preset");
        }
        Check(t.Sets.Length == 1152 && t.Need.SequenceEqual(new[] { 3, 3, 3, 2 }), "Cedar tree / majority");
        Check(spec.TotalSurvivors == 21 && y.Best == 18 && y.Ceiling[1].Length == 15 &&
              y.Ceiling[1].Min() == 18, "opening safety");
        Check(y.Totals.Zip(y.Layout.Estimates, (a, b) => b - a).SequenceEqual(new[] { 0, 3, 0, -3 }), "estimates");
        var full = spec.WithSharedRounds(new[] { t.Cost[All] }, "", spec.Branches, Array.Empty<IntelReportSpec>());
        var sim = new RescueSimulation(full);
        foreach (int mask in t.Sets)
        {
            sim.Reset();
            var legs = Legs(t, 0, mask);
            var day = sim.Submit(legs, 1);
            Check(day != null && day.PointsSpent == t.Cost[mask] && sim.TotalRescued == y.Saved[mask] &&
                day.NewSites.Count == Count(mask), "shared paths " + t.List(mask));
            for (int i = 0; i < 16; i++)
            {
                int newSites = spec.PathFromCamp(t.Ids[i]).Count(g => !sim.IsReached(g.Id));
                Check(((t.Visible[mask] & (1 << i)) != 0) == (newSites > 0 && newSites <= 2), "telescope reach");
            }
        }

        foreach (var p in Policy.Main.Concat(new[] { Policy.Private, Policy.Efficiency, Policy.Blind, Policy.Coverage, Policy.Premium, Policy.Random }))
            for (int seed = 1; seed <= 64; seed++) Replay(x, spec, x.Play(seed, p));
        Replay(x, spec, x.Play(33, Policy.Planner, duplicateFirst: true));
        var first = x.Play(33, Policy.Planner, duplicateFirst: true).Days[0];
        Check(Count(first.Seen) == 1 && first.Verified == 0, "repeat sightings");
        Check(x.Play(1, Policy.Planner with { Verify = false }).Days.All(d => d.Verified == 0), "verification off");
        int idle = 0;
        for (int r = 0; r < 3; r++) idle = rules.Edges[r][idle].Single(m => m.Spent == 0).To;
        Check(rules.Layers[3][idle].Bank == 2 && y.Ceiling[3][idle] < y.Best, "cannot save everything");
        if (!balanced) return;
        int worst = Enumerable.Range(0, rules.Layers[2].Length).Where(i =>
        {
            var p = rules.Layers[2][i]; return t.Cost[p.Mask] + p.Bank == 4;
        }).Min(i => y.Ceiling[2][i]);
        Check(worst == 16 && y.Ceiling[2].Min() == 16, "R2 recovery");
        var clean = rules.Layers[2].Select((p, i) => (p, ceiling: y.Ceiling[2][i]))
            .Where(e => t.Cost[e.p.Mask] + e.p.Bank == 4).ToArray();
        Check(clean.Length == 65 && clean.Count(e => e.ceiling == 18) == 55 &&
            clean.Single(e => e.ceiling == 16).p.Mask == t.Mask("W4"), "R2 distribution");
        Check(rules.Widest.Select(m => y.Saved[m]).Order().SequenceEqual(new[] { 11, 14, 14, 15 }),
            "all maximum-coverage routes");
        Check(rules.Premium.Average(m => y.Saved[m]) <= 14, "expensive-site shortcut");
        Check(y.Ceiling[3][idle] == 11, "wait through R3");
        var best = rules.Layers[4].Where(p => y.Saved[p.Mask] == y.Best).ToArray();
        Check(best.Select(p => p.Mask).ToHashSet().SetEquals(new[] {
            t.Mask("N2", "W3", "R5", "C3"),t.Mask("N4","W3","R4","C3") }), "both optimal site sets");
        Check(rules.Grants.SequenceEqual(new[] { 2, 2, 4, 6 }) && rules.Cap == 2, "selected grant schedule");
        // Verify the sightings and decisions in the designer walkthrough against the asset.
        int reached = 0, scoped = 0;
        var looks = new[] { "C1 W2 N2", "C2 W3 W4", "R2 R4 N1", "R3 R5 C3" };
        var targets = new[] { "W1 C1", "C2 R1", "W3 R2", "N2 R5 C3" };
        for (int r = 0; r < 4; r++)
        {
            foreach (string id in looks[r].Split(' '))
            {
                int bit = 1 << Array.IndexOf(t.Ids, id);
                Check((t.Visible[reached] & bit) != 0 && (scoped & bit) == 0, "example observation " + id);
                scoped |= bit;
            }
            if (r == 1)
            {
                Check(Count(scoped & t.Branch[1]) == 3 && Count(scoped & t.Branch[3]) == 2, "example corrections");
                Check(y.Totals[3] - y.Saved[t.Mask("C2")] == 4, "deducible C3");
            }
            int next = reached | t.Mask(targets[r].Split(' '));
            Check(t.Cost[next] - t.Cost[reached] == rules.Grants[r], "example price");
            reached = next;
        }
        Check(y.Saved[reached] == y.Best, "example finish");
        // W1 + C1, then C2 + R1. Three continuations cost four and save four each.
        int start = t.Mask("W1", "C2", "R1");
        int index = Array.IndexOf(rules.Layers[2], new Position(start, 0));
        Check(index >= 0 && y.Saved[start] == 2, "worked opening");
        foreach (var (plan, finish, goal) in new[] {
            ("W4+C3", "W3+R5", 16), ("N1+R3+C3", "N4+R5", 17), ("W3+R2", "N2+R5+C3", 18) })
        {
            int after = start | t.Mask(plan.Split('+'));
            var move = rules.Edges[2][index].Single(m => rules.Layers[3][m.To].Mask == after);
            Check(move.Spent == 4 && y.Saved[after] == 6 && y.Ceiling[3][move.To] == goal, plan);
            int final = after | t.Mask(finish.Split('+'));
            Check(t.Cost[final] - t.Cost[after] <= 6 && y.Saved[final] == goal, finish);
        }
    }

    static Leg[] Legs(Terrain t, int a, int b)
    {
        int tips = t.Tips[b] & ~a;
        return t.Ids.Where((id, i) => (tips & (1 << i)) != 0).Select(id => new Leg(id, 0)).ToArray();
    }

    static void Replay(Experiment x, ScenarioSpec spec, Trial run)
    {
        var rules = x.Rules; var t = rules.T;
        var sim = new RescueSimulation(spec);
        var seen = new HashSet<string>();
        for (int r = 0; r < 4; r++)
        {
            var day = run.Days[r]; var p = rules.Layers[r][day.State];
            var q = rules.Layers[r + 1][day.Next];
            Check(sim.Pool == p.Bank + rules.Grants[r], "bank");
            for (int a = 0; a < 3; a++)
            {
                int i = day.Looks[a];
                if (i < 0) continue; // a strategy without a look: the slot stays open and adds nothing. A player could not do that
                string id = t.Ids[i]; seen.Add(id);
                Check(sim.BeginObservation(a, id) == ObservationError.None && sim.CompleteObservation(a) && sim.SubmitReport(a, SightAnswer.Unsure), "runtime scope");
                Check(!sim.IsReached(id) && spec.PathFromCamp(id).Count(n => !sim.IsReached(n.Id)) <= 2 &&
                      sim.RemainingHere(id) == day.Counts[a], "observation");
            }
            sim.ReleaseObservations();
            for (int b = 0; b < 4; b++)
            {
                var branch = spec.Branches[b];
                var nodes = spec.Nodes.Where(n => n.Id != "Camp" && spec.PathFromCamp(n.Id)[0].Id == branch.RootId).ToArray();
                bool v = nodes.Count(n => seen.Contains(n.Id)) * 2 > nodes.Length;
                Check(sim.IsBranchVerified(branch.RootId) == v && v == ((day.Verified & (1 << b)) != 0), "verification");
                if (v) Check(x.Truth.Totals[b] == sim.RemainingInSubtree(branch.RootId) + sim.RescuedInBranch(branch.RootId), "confirmed count");
            }
            var step = sim.Submit(Legs(t, p.Mask, q.Mask), r + 1);
            Check(step != null && step.PointsSpent <= p.Bank + rules.Grants[r] &&
                  sim.TotalRescued == x.Truth.Saved[q.Mask], "dispatch");
            Check(day.Expired == step.PointsExpired && (r == 3 || q.Bank == step.PointsCarried), "overflow and bank");
        }
        Check(sim.GameOver && sim.TotalRescued == run.Score &&
              run.Days.Sum(d => d.Lost) == x.Truth.Best - run.Score, "score / loss decomposition");
    }
}
