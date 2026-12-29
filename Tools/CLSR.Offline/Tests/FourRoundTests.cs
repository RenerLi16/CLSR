using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using CLSR.Simulation;

namespace CLSR.Offline.Tests
{
    /// <summary>
    /// The archived four-round Cedar Valley run with estimates (V2), checked through the runtime specification the game
    /// builds from the asset and the runtime transitions (RescueSimulation, PublicView,
    /// SupportSnapshot). The recovery ceilings are developer-only: they read hidden counts.
    /// </summary>
    public static class FourRoundTests
    {
        private static string AssetPath => Path.Combine(TestRunner.RepoRoot, "Assets", "Scenario Data", "S3_CedarValley.asset");
        private static string PresetPath => Path.Combine(TestRunner.RepoRoot, "Tools", "MapBalance", "CedarFour", "balanced.json");

        public static ScenarioSpec Cedar4()
        {
            var errors = new List<string>();
            ScenarioSpec spec = ScenarioAssetLoader.LoadFourRound(AssetPath, errors);
            Assert.True(spec != null && errors.Count == 0, "four-round run builds: " + string.Join("; ", errors));
            return spec;
        }

        private static List<Leg> Go(params string[] targets) => targets.Select(t => new Leg(t, 0)).ToList();

        private static DayOutcome Commit(RescueSimulation sim, params string[] targets)
        {
            DayOutcome outcome = sim.Submit(Go(targets), sim.Day);
            Assert.NotNull(outcome, "plan " + string.Join("+", targets) + " accepted in round " + sim.Day);
            return outcome;
        }

        /// <summary>Each player looks at one site (completed sightings), then the team discussion releases them.</summary>
        private static ObservationRelease Look(RescueSimulation sim, params string[] sites)
        {
            for (int p = 0; p < sites.Length; p++)
            {
                if (sites[p] == null) { SupportFixtures.Lose(sim, p); continue; }
                Assert.Equal(ObservationError.None, sim.BeginObservation(p, sites[p]), "player " + (p + 1) + " observes " + sites[p]);
                Assert.True(sim.CompleteObservation(p) && sim.SubmitReport(p, SightAnswer.Unsure), "sighting of " + sites[p] + " completes");
            }
            return sim.ReleaseObservations();
        }

        private static string Legal(RescueSimulation sim) => string.Join(",", sim.ObservableSites());

        // ------------------------------------------------------------------ data and import

        private sealed class Preset
        {
            public string Name { get; set; }
            public int[] Grants { get; set; }
            public int Carry { get; set; }
            public int[] Estimates { get; set; }
            public string[] Ids { get; set; }
            public int[] Costs { get; set; }
            public int[] Survivors { get; set; }
        }

        [Test]
        public static void RuntimeSpecMatchesTheBalancedPreset()
        {
            var preset = JsonSerializer.Deserialize<Preset>(File.ReadAllText(PresetPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            ScenarioSpec spec = Cedar4();
            Assert.Equal(string.Join(",", preset.Grants), string.Join(",", spec.RoundGrants), "grants");
            Assert.Equal(preset.Carry, spec.CarryLimit, "carry limit");
            Assert.Equal(StudyProtocol.ScoredRounds, spec.TotalDays, "four scored rounds");
            Assert.Equal(4, StudyProtocol.ScoredRounds, "study protocol");
            Assert.True(spec.SharedPathPricing && spec.TelescopeVerification && spec.LocalRevealOnly, "telescope shared-path rules");
            Assert.Equal(StudyProtocol.EstimateRuleset, spec.RulesetId, "archived ruleset id");
            Assert.Equal(preset.Ids.Length + 1, spec.Nodes.Count, "16 sites plus Camp");
            Assert.True(spec.Get("Camp").Difficulty == 0 && spec.Get("Camp").Survivors == 0, "Camp is free and empty");
            for (int i = 0; i < preset.Ids.Length; i++)
            {
                NodeSpec node = spec.Get(preset.Ids[i]);
                Assert.NotNull(node, preset.Ids[i]);
                Assert.Equal(preset.Costs[i], node.Difficulty, node.Id + " cost");
                Assert.Equal(preset.Survivors[i], node.Survivors, node.Id + " people");
                Assert.Equal(0, node.CacheReward, node.Id + " has no reward");
            }
            Assert.Equal("N1,W1,R1,C1", string.Join(",", spec.Branches.Select(b => b.RootId)), "branch order");
            Assert.Equal(string.Join(",", preset.Estimates), string.Join(",", spec.Branches.Select(b => b.ReportedSurvivors)), "estimates");
            Assert.Equal(21, spec.TotalSurvivors, "population");
            Assert.Equal(0, spec.Reports.Count, "no scheduled reports");
            Assert.True(spec.IsLeaf("N3") && spec.Get("N3").CacheReward == 0, "N3 is a regular site");

            // Parent links come from the authored terrain; the base map and archived run are unchanged.
            ScenarioSpec authored = Scenarios.Cedar();
            foreach (NodeSpec node in authored.Nodes)
                Assert.Equal(node.ParentId, spec.Get(node.Id).ParentId, node.Id + " parent");
            Assert.Equal(5, authored.Get("N3").CacheReward, "base map keeps its N3 cache for other modes");
            Assert.Equal(2, authored.Get("N3").Survivors, "base map keeps its own placements");
            Assert.Equal(6, SixRoundTests.Cedar6().TotalDays, "archived six-round run still loads");

            string publicText = spec.Briefing + " " + string.Join(" ", spec.Branches.Select(b => b.Note));
            foreach (string word in new[] { "cache", "storage", "supply", "report", "six", "+5", "daily", "C3", "four people", "18" })
                Assert.True(publicText.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0, "public text mentions " + word);
        }

        private static RunDefinition ValidDefinition()
        {
            RunDefinition run = ScenarioAssetLoader.ParseFourRoundDefinition(File.ReadAllText(AssetPath));
            Assert.NotNull(run, "asset defines the run");
            return run;
        }

        private static List<string> BuildErrors(Func<RunDefinition, RunDefinition> change)
        {
            var errors = new List<string>();
            ScenarioSpec spec = StandardRun.Build(Scenarios.Cedar(), change(ValidDefinition()), errors);
            Assert.True(spec == null && errors.Count > 0, "invalid run refused");
            return errors;
        }

        [Test]
        public static void InvalidOverridesFailClearly()
        {
            var good = new List<string>();
            Assert.NotNull(StandardRun.Build(Scenarios.Cedar(), ValidDefinition(), good), "valid run: " + string.Join(";", good));

            static RunDefinition Sites(RunDefinition run, List<SiteOverride> sites) { run.Sites = sites; return run; }
            Assert.True(BuildErrors(r => Sites(r, r.Sites.Concat(new[] { new SiteOverride("W3", 2, 1) }).ToList()))
                .Any(e => e.Contains("Duplicate site ID W3")), "duplicate site");
            Assert.True(BuildErrors(r => Sites(r, r.Sites.Concat(new[] { new SiteOverride("X9", 1, 1) }).ToList()))
                .Any(e => e.Contains("Unknown site ID X9")), "unknown site");
            Assert.True(BuildErrors(r => Sites(r, r.Sites.Where(s => s.Id != "R4").ToList()))
                .Any(e => e.Contains("Missing site R4")), "missing site");
            Assert.True(BuildErrors(r => Sites(r, r.Sites.Select(s => s.Id == "C3" ? new SiteOverride("C3", 1, 5) : s).ToList()))
                .Any(e => e.Contains("C3 must hold 0 to 4")), "too many people for the telescope");
            Assert.True(BuildErrors(r => Sites(r, r.Sites.Select(s => s.Id == "N1" ? new SiteOverride("N1", 0, 0) : s).ToList()))
                .Any(e => e.Contains("N1 must need at least 1 LP")), "free site");
            Assert.True(BuildErrors(r => Sites(r, r.Sites.Concat(new[] { new SiteOverride("Camp", 0, 0) }).ToList()))
                .Any(e => e.Contains("Camp cannot be overridden")), "camp override");
            Assert.True(BuildErrors(r => { r.Branches = r.Branches.Where(b => b.RootId != "C1").ToList(); return r; })
                .Any(e => e.Contains("Missing estimate for branch C1")), "missing estimate");
            Assert.True(BuildErrors(r => { r.Branches = r.Branches.Concat(new[] { new BranchEstimateOverride("N2", 3) }).ToList(); return r; })
                .Any(e => e.Contains("Unknown branch root N2")), "unknown branch root");
            Assert.True(BuildErrors(r => { r.Branches = r.Branches.Concat(new[] { new BranchEstimateOverride("W1", 3) }).ToList(); return r; })
                .Any(e => e.Contains("Duplicate branch root W1")), "duplicate branch root");
            Assert.True(BuildErrors(r => { r.RoundGrants = new int[0]; return r; }).Any(e => e.Contains("round grant")), "no grants");
            Assert.True(BuildErrors(r => { r.CarryLimit = -5; return r; }).Any(e => e.Contains("Carry limit")), "bad carry");
        }

        [Test]
        public static void EverySiteHasATelescopeMarkerWithFourFigures()
        {
            string scene = Path.Combine(TestRunner.RepoRoot, "Assets", "Scenes", "CedarValley.unity");
            string meta = File.ReadAllText(Path.Combine(TestRunner.RepoRoot, "Assets", "Scripts", "Telescope", "TelescopeSite.cs.meta"));
            string guid = Regex.Match(meta, @"guid: ([0-9a-f]{32})").Groups[1].Value;
            var capacity = new Dictionary<string, int>();
            foreach (string doc in File.ReadAllText(scene).Split("\n--- "))
            {
                if (!doc.Contains("guid: " + guid)) continue;
                string id = Regex.Match(doc, @"\n  nodeId: (\S+)").Groups[1].Value;
                int figures = 0;
                bool inList = false;
                foreach (string line in doc.Split('\n'))
                {
                    if (line.StartsWith("  survivors:")) { inList = true; continue; }
                    if (inList && line.StartsWith("  - {fileID")) figures++;
                    else if (inList) inList = false;
                }
                capacity[id] = figures;
            }
            foreach (NodeSpec node in Cedar4().Nodes.Where(n => n.Id != ScenarioSpec.CampId))
            {
                Assert.True(capacity.ContainsKey(node.Id), "telescope marker for " + node.Id);
                Assert.True(capacity[node.Id] >= node.Survivors && capacity[node.Id] >= StandardRun.MaxSurvivorsPerSite,
                    node.Id + " can show " + node.Survivors + " people (" + capacity[node.Id] + " figures)");
            }
        }

        // ------------------------------------------------------------------ points

        [Test]
        public static void SkippingEveryRoundBanksAtMostTwo()
        {
            var sim = new RescueSimulation(Cedar4());
            int[] opening = { 2, 4, 6, 8 }, expired = { 0, 2, 4 };
            for (int round = 1; round <= 4; round++)
            {
                Assert.Equal(round, sim.Day, "round");
                Assert.Equal(opening[round - 1], sim.Pool, "round " + round + " opens with");
                Assert.Equal(opening[round - 1], sim.OpeningBalance, "opening balance recorded");
                PublicView view = sim.View();
                if (round < 4)
                {
                    Assert.Equal(Math.Min(2, opening[round - 1]), view.CarriedAfter(0), "preview: carried");
                    Assert.Equal(expired[round - 1], view.ExpiringAfter(0), "preview: expiring");
                }
                else Assert.True(view.CarriedAfter(0) == 0 && view.ExpiringAfter(0) == 0 && view.NextGrant == 0, "last round: no carry, no grant");
                DayOutcome outcome = Commit(sim);
                if (round < 4)
                {
                    Assert.Equal(expired[round - 1], outcome.PointsExpired, "expired before round " + (round + 1));
                    Assert.Equal(Math.Min(2, opening[round - 1]), outcome.PointsCarried, "carried");
                    Assert.Equal(Cedar4().RoundGrants[round], outcome.PointsGranted, "grant");
                }
                else Assert.True(outcome.GameOver && outcome.PointsGranted == 0 && outcome.UnusedAtEnd == 8, "ends with 8 unused, no fifth grant");
            }
            Assert.True(sim.GameOver && sim.TotalRescued == 0 && sim.Pool == 8 && sim.PointsExpired == 6, "zero rescues, 8 unused, 6 expired");
            Assert.Null(sim.Submit(Go(), 4), "no fifth round");
            Assert.Null(sim.Submit(Go()), "game over");
            Assert.Equal(14, sim.PointsGranted, "14 points granted in all");
        }

        [Test]
        public static void SharedPricingAndAtomicRejection()
        {
            var sim = new RescueSimulation(Cedar4());
            PublicView view = sim.View();
            Assert.Equal(4, view.StandalonePrice("W3"), "W3 alone");
            Assert.Equal(4, view.StandalonePrice("W4"), "W4 alone");
            Assert.Equal(6, view.Quote(new[] { "W3", "W4" }).Total, "together");
            Assert.Equal(2, view.MarginalPrice(new[] { "W3" }, "W4"), "adding the second");
            Assert.Equal(2, view.MarginalPrice(new[] { "W4" }, "W3"), "either order");
            Assert.Equal(6 - 2, view.Quote(new[] { "W3", "W4" }).Total - sim.Pool, "round 1 pair is 4 over budget");
            string before = TestRunner.Dump(sim.View());
            Assert.Equal(PlanError.OverPool, sim.Validate(Go("W3", "W4")), "over budget");
            Assert.Null(sim.Submit(Go("W3", "W4"), 1), "rejected atomically");
            Assert.Equal(before, TestRunner.Dump(sim.View()), "rejection changes nothing");
            Assert.True(sim.History.Count == 0 && sim.Pool == 2 && !sim.IsReached("W1"), "no spend, visits or round");
            Assert.Equal(4, view.Quote(new[] { "W4" }).Total, "removing W3 leaves a 4-point draft");
            Assert.True(sim.Scenario.Nodes.All(n => !sim.IsReached(n.Id)), "zero visits");
            Commit(sim);
            Commit(sim);
            Assert.True(sim.Day == 3 && sim.Pool == 6, "round 3 opens with 6");
            DayOutcome pair = Commit(sim, "W4", "W3");
            Assert.True(pair.PointsSpent == 6 && pair.Rescued == 5, "the pair fits in round 3 and rescues 5");

            var other = new RescueSimulation(Cedar4());
            Commit(other);
            Commit(other);
            Commit(other, "W3");
            Assert.Equal(2, other.View().StandalonePrice("W4"), "after reaching W3, W4 costs 2");
        }

        [Test]
        public static void MultipleRoutesResolveOnceInEitherOrder()
        {
            string Run(string[] order, out RescueSimulation sim)
            {
                sim = new RescueSimulation(Cedar4());
                Commit(sim); Commit(sim); Commit(sim);
                Assert.Equal(8, sim.Pool, "after waiting three rounds");
                Assert.Equal(8, sim.View().Quote(order).Total, "W3 + W4 + N1 + C1 costs exactly 8");
                DayOutcome outcome = sim.Submit(Go(order), 4);
                Assert.NotNull(outcome, "confirmed once");
                Assert.Null(sim.Submit(Go(order), 4), "a second confirmation is ignored");
                return TestRunner.Dump(outcome) + TestRunner.Dump(sim.View());
            }
            string forward = Run(new[] { "W3", "W4", "N1", "C1" }, out RescueSimulation a);
            string reverse = Run(new[] { "C1", "N1", "W4", "W3" }, out RescueSimulation b);
            Assert.Equal(forward, reverse, "reversing the target order gives the same result");
            Assert.True(a.GameOver && a.Pool == 0 && a.TotalRescued == 5 && a.History.Count == 4, "one charge, one transition");
            Assert.Equal("N1,W1,W2,W3,W4,C1", string.Join(",", a.History[3].NewSites), "each new site once");

            var revisit = new RescueSimulation(Cedar4());
            Commit(revisit, "W1");
            int rescued = revisit.TotalRescued;
            DayOutcome again = Commit(revisit, "W1");
            Assert.True(again.PointsSpent == 0 && again.Rescued == 0 && again.Expeditions[0].Revisit && revisit.TotalRescued == rescued,
                "a revisit costs and rescues nothing");
        }

        [Test]
        public static void BranchAveragesUseCommittedVisits()
        {
            var sim = new RescueSimulation(Cedar4());
            PublicView view = sim.View();
            Assert.Equal("2 destinations left · average 3.5 LP.", view.Outlook("N1").Text, "North");
            Assert.Equal("2 destinations left · average 4 LP.", view.Outlook("W1").Text, "West");
            Assert.Equal("2 destinations left · average 4 LP.", view.Outlook("R1").Text, "River");
            Assert.Equal("1 destination left · 3 LP.", view.Outlook("C1").Text, "Cliff");
            Commit(sim); Commit(sim);
            Commit(sim, "W3");
            Assert.Equal("1 destination left · 2 LP.", sim.View().Outlook("W1").Text, "West after W3");
            Commit(sim, "W4");
            BranchOutlook done = sim.View().Outlook("W1");
            Assert.True(done.AllReached && done.AveragePrice == 0 && done.Text == "All destinations reached.", "complete branch");
        }

        // ------------------------------------------------------------------ telescope

        [Test]
        public static void TelescopeRangeFollowsReachedTrail()
        {
            var sim = new RescueSimulation(Cedar4());
            Assert.Equal("N1,N2,W1,W2,R1,R2,C1,C2", Legal(sim), "from Camp");
            Assert.Equal(ObservationError.OutOfRange, sim.CheckObservable("W3"), "W3 is three edges out");
            Assert.Equal(ObservationError.UnknownSite, sim.CheckObservable("Camp"), "Camp is not a target");
            sim.View().Quote(new[] { "W1" });
            Assert.Equal("N1,N2,W1,W2,R1,R2,C1,C2", Legal(sim), "drafting W1 changes nothing");
            Commit(sim, "W1");
            Assert.Equal("N1,N2,W2,W3,W4,R1,R2,C1,C2", Legal(sim), "reaching W1 brings W3 and W4 into range");
            Assert.Equal(ObservationError.AlreadyReached, sim.CheckObservable("W1"), "reached sites are ineligible");
            Assert.Equal(ObservationError.OutOfRange, sim.BeginObservation(0, "N3"), "out of range refused");
            Assert.Equal(ObservationSlot.Open, sim.SlotState(0), "a refused target does not use the opportunity");
            sim.TelescopeSites = new HashSet<string>(sim.Scenario.Nodes.Select(n => n.Id).Where(id => id != "W4"));
            Assert.Equal(ObservationError.NoView, sim.CheckObservable("W4"), "no view, no sighting");
            sim.TelescopeSites = null;
            Assert.Equal(3, sim.Pool, "sightings and range checks never spend: 1 carried + 2 granted");
        }

        [Test]
        public static void OpportunitiesLockOnceAndCountOnlyCompletedSightings()
        {
            var sim = new RescueSimulation(Cedar4());
            Assert.Equal(ObservationError.None, sim.BeginObservation(0, "W2"), "player 1 starts");
            Assert.Equal(ObservationError.AlreadyUsed, sim.BeginObservation(0, "W1"), "one opportunity per player");
            Assert.True(sim.CompleteObservation(0) && !sim.CompleteObservation(0) && sim.SubmitReport(0, 2), "completion counts once");
            Assert.True(!sim.SettleWithoutTarget(1) && sim.SlotState(1) == ObservationSlot.Open, "with sites in range nobody can pass");
            SupportFixtures.Lose(sim, 1);
            Assert.Equal(ObservationError.AlreadyUsed, sim.BeginObservation(1, "W1"), "no second look after a lost one");
            Assert.Equal(ObservationError.None, sim.BeginObservation(2, "C1"), "player 3 starts but never finishes");
            Assert.Equal(ObservationError.InvalidPlayer, sim.BeginObservation(3, "C1"), "three players");
            PublicView beforeRelease = sim.View();
            Assert.True(beforeRelease.Get("W1").BranchSitesObserved == 0, "nothing is public before the release");
            ObservationRelease release = sim.ReleaseObservations();
            Assert.True(release.Completed == 1 && release.NoTarget == 0 && release.Unfinished == 2 && release.NewDistinctSites == 1,
                "one completed sighting, two unfinished");
            Assert.True(!sim.CompleteObservation(2), "a late callback after the release adds nothing");
            Assert.Equal(ObservationError.Released, sim.BeginObservation(2, "C1"), "no sightings after discussion opens");
            ObservationRelease twice = sim.ReleaseObservations();
            Assert.True(twice.Completed == 0 && twice.NewlyVerified.Count == 0, "release is idempotent");
            Assert.True(sim.View().Get("W1").BranchSitesObserved == 1 && sim.View().Get("C1").BranchSitesObserved == 0,
                "W2 counts; the unfinished C1 does not");
            Assert.True(sim.Pool == 2 && sim.TotalRescued == 0 && !sim.IsReached("W2"), "sightings never spend, rescue or open trail");
            Commit(sim);
            Assert.True(sim.SlotState(0) == ObservationSlot.Open && sim.SlotState(1) == ObservationSlot.Open &&
                sim.SlotState(2) == ObservationSlot.Open && !sim.ObservationsReleased, "fresh opportunities next round");
        }

        [Test]
        public static void MajorityVerificationConfirmsOriginalTotals()
        {
            // Three looks at one site: one credit.
            var sim = new RescueSimulation(Cedar4());
            Look(sim, "W2", "W2", "W2");
            Assert.Equal(1, sim.View().Get("W1").BranchSitesObserved, "repeated site counts once");

            // Two unique West sites leave 8 estimated; the third confirms 5.
            sim = new RescueSimulation(Cedar4());
            Look(sim, "W1", "W2", null);
            PublicNode west = sim.View().Get("W1");
            Assert.True(west.BranchEstimate == 8 && !west.BranchVerified && west.BranchSitesObserved == 2 && west.BranchObservationsNeeded == 3,
                "2 of 3 sites observed: still the estimate of 8");
            Commit(sim, "W1");
            Look(sim, "W3", null, null);
            west = sim.View().Get("W1");
            Assert.True(west.BranchVerified && west.BranchEstimate == 5 && west.InitialBranchReport == 8,
                "third distinct site confirms the original 5 and keeps 8 for history");
            Assert.Equal<int?>(4, west.BranchRemaining, "the earlier rescue at W1 leaves 4");
            Assert.Equal(2, sim.VerifiedInRound("W1"), "confirmed in round 2");

            // C1 and C2 confirm Cliff at 5 without exposing C3.
            sim = new RescueSimulation(Cedar4());
            ObservationRelease cliff = Look(sim, "C1", "C2", null);
            PublicView view = sim.View();
            Assert.True(cliff.NewlyVerified.SequenceEqual(new[] { "C1" }) && view.Get("C1").BranchEstimate == 5, "Cliff confirmed at 5");
            Assert.True(view.Get("C3").RescuedHere == null && view.Get("C3").KnownRemainingHere == null &&
                view.Get("C2").KnownRemainingHere == null && view.Nodes.All(n => n.KnownRemainingBeyond == null && n.KnownBranchRemaining == null),
                "no site count or inferred total is released");

            // Accurate branches confirm too; simultaneous confirmations apply once.
            sim = new RescueSimulation(Cedar4());
            Look(sim, "N1", "N2", "R1");
            Commit(sim, "N1", "R1");
            ObservationRelease both = Look(sim, "N3", "R2", "R3");
            view = sim.View();
            Assert.True(both.NewlyVerified.SequenceEqual(new[] { "N1", "R1" }), "North and River confirmed together");
            Assert.True(view.Get("N1").BranchVerified && view.Get("N1").BranchEstimate == 5 && view.Get("R1").BranchEstimate == 6,
                "a confirmation of an accurate estimate");
            Assert.True(view.Get("R1").BranchRemaining == 6 && view.Get("N1").BranchRemaining == 5, "remaining subtracts rescues once");
            Commit(sim);
            Look(sim, "N4", null, null);
            Assert.True(sim.View().Get("N1").BranchEstimate == 5 && sim.VerifiedInRound("N1") == 2, "verification is permanent and applied once");

            // Dispatch alone gives no credit; zero sightings and skips confirm nothing; a run with no corrections still ends.
            sim = new RescueSimulation(Cedar4());
            Look(sim, null, null, null);
            Commit(sim, "C1", "C2");
            Assert.True(sim.View().Get("C1").BranchSitesObserved == 0 && !sim.View().Get("C1").BranchVerified, "reaching sites is not a sighting");
            Commit(sim);
            Commit(sim, "W1", "W2", "W4");
            DayOutcome last = Commit(sim, "N1", "N2", "R1", "R2");
            Assert.True(last.GameOver && sim.Scenario.Branches.All(b => !sim.IsBranchVerified(b.RootId)), "an entire game without corrections");
            Assert.Equal(2, sim.View().Get("C1").BranchEstimate, "unverified estimates stay estimates");

            // A count of zero on an unverified branch remains an estimate; remaining never drops below zero.
            sim = new RescueSimulation(Cedar4());
            Commit(sim, "C1", "C2");
            Commit(sim, "C3");
            PublicNode cliffRoot = sim.View().Get("C1");
            Assert.True(!cliffRoot.BranchVerified && cliffRoot.BranchEstimate == 2 && cliffRoot.RescuedInBranch == 5 && cliffRoot.BranchRemaining == 0,
                "remaining is max(0, estimate − rescues) and the branch stays an estimate");
        }

        [Test]
        public static void PrivateTurnsSeeOnePublicSnapshot()
        {
            var sim = new RescueSimulation(Cedar4());
            Look(sim, "C1", "W2", "N2");
            Commit(sim, "W1", "C1");
            var judgments = new List<SupportJudgment> { new SupportJudgment { Plan = Go() }, new SupportJudgment { Plan = Go() }, new SupportJudgment { Plan = Go() } };
            string view = TestRunner.Dump(sim.View());
            string payload = SupportSnapshot.Build(StudyProtocol.DirectRecommendation, sim.View(), Go(), judgments);
            string[] looks = { "C2", "W3", "W4" };
            for (int p = 0; p < 3; p++)
            {
                Assert.Equal(view, TestRunner.Dump(sim.View()), "player " + (p + 1) + " sees the same public view");
                Assert.Equal(ObservationError.None, sim.BeginObservation(p, looks[p]), "look");
                Assert.True(sim.CompleteObservation(p) && sim.SubmitReport(p, 1), "complete");
                Assert.Equal(payload, SupportSnapshot.Build(StudyProtocol.DirectRecommendation, sim.View(), Go(), judgments),
                    "support sees nothing private before the release");
            }
            sim.ReleaseObservations();
            string released = SupportSnapshot.Build(StudyProtocol.ConstructiveDissent, sim.View(), Go(), judgments);
            Assert.True(released.Contains("\"carry_limit\":2") && released.Contains("\"branch_verified\":true"), "released totals reach support");
            Assert.True(!Regex.IsMatch(released, "\"(sighted|scoped|observed|sightings?)\":") && !released.Contains("telescope"),
                "no per-site sighting field: progress is a count per branch");
            Assert.True(Regex.IsMatch(released, "\"id\":\"W3\"[^}]*\"sites_observed\":null"), "non-root sites carry no progress");
            Assert.True(Regex.IsMatch(released, "\"id\":\"C3\"[^}]*\"known_remaining_here\":null[^}]*\"rescued_here\":null"), "C3 stays unknown");
            Assert.True(Regex.IsMatch(released, "\"id\":\"C1\"[^}]*\"branch_estimate\":5[^}]*\"branch_remaining\":5"), "Cliff 5, 5 remaining");
            Assert.True(Regex.IsMatch(released, "\"id\":\"W1\"[^}]*\"branch_estimate\":5[^}]*\"branch_remaining\":4"), "West 5, 4 remaining");
        }

        // ------------------------------------------------------------------ walkthrough

        [Test]
        public static void MandatoryWalkthroughReaches18()
        {
            var sim = new RescueSimulation(Cedar4());
            string[][] looks = { new[] { "C1", "W2", "N2" }, new[] { "C2", "W3", "W4" }, new[] { "R2", "R4", "N1" }, new[] { "R3", "R5", "C3" } };
            string[][] targets = { new[] { "W1", "C1" }, new[] { "C2", "R1" }, new[] { "W3", "R2" }, new[] { "N2", "R5", "C3" } };
            int[] spent = { 2, 2, 4, 6 }, rescued = { 1, 1, 4, 12 }, total = { 1, 2, 6, 18 };
            for (int r = 0; r < 4; r++)
            {
                PublicView start = sim.View();
                ObservationRelease release = Look(sim, looks[r]);
                if (r == 1)
                {
                    PublicView discussion = sim.View();
                    Assert.True(start.Get("C1").BranchEstimate == 2 && start.Get("W1").BranchEstimate == 8, "before: Cliff 2, West 8");
                    Assert.True(discussion.Get("C1").BranchEstimate == 5 && discussion.Get("W1").BranchEstimate == 5 &&
                        discussion.Get("C1").BranchVerified && discussion.Get("W1").BranchVerified, "round 2 discussion: Cliff 5, West 5");
                    Assert.Equal<int?>(4, discussion.Get("W1").BranchRemaining, "West has four remaining (W1 yielded one)");
                    Assert.Equal<int?>(5, discussion.Get("C1").BranchRemaining, "Cliff has five remaining (C1 held zero)");
                    Assert.Equal(2, discussion.Get("C1").BranchSitesObserved, "the round-1 look at C1 still counts");
                    Assert.True(release.NewlyVerified.SequenceEqual(new[] { "W1", "C1" }), "both corrections released together");
                    Assert.True(discussion.Get("C3").RescuedHere == null && discussion.Get("C3").KnownRemainingHere == null, "C3 is never stated");
                    Assert.True(Branch3Alternatives(sim), "three round-3 plans");
                }
                Assert.Equal(spent[r], sim.Pool, "round " + (r + 1) + " opens with " + spent[r]);
                DayOutcome outcome = Commit(sim, targets[r]);
                Assert.Equal(spent[r], outcome.PointsSpent, "round " + (r + 1) + " spend");
                Assert.Equal(rescued[r], outcome.Rescued, "round " + (r + 1) + " rescues");
                Assert.Equal(total[r], sim.TotalRescued, "running total");
                Assert.Equal(0, outcome.PointsExpired, "nothing expires");
            }
            Assert.True(sim.GameOver && sim.TotalRescued == 18 && sim.View().FinalTotalSurvivors == 21, "18 of 21");
            Assert.True(sim.IsBranchVerified("W1") && sim.IsBranchVerified("C1") && sim.IsBranchVerified("R1") && !sim.IsBranchVerified("N1"),
                "West and Cliff confirmed in round 2, River in round 4; North (2 of 3 seen) stays an estimate");
            Assert.Equal(4, sim.VerifiedInRound("R1"), "River confirmed at the start of round 4 discussion");
        }

        /// <summary>From the round-2 result: three 4-point plans rescue four now and allow 16, 17 and 18.</summary>
        private static bool Branch3Alternatives(RescueSimulation atRound2)
        {
            var history = new List<List<Leg>> { Go("W1", "C1") };
            var after = new List<List<Leg>>(history) { Go("C2", "R1") };
            foreach ((string[] plan, int best) in new[] { (new[] { "W4", "C3" }, 16), (new[] { "N1", "R3", "C3" }, 17), (new[] { "W3", "R2" }, 18) })
            {
                RescueSimulation sim = Replay(after);
                int before = sim.TotalRescued;
                DayOutcome round3 = sim.Submit(Go(plan), 3);
                Assert.True(round3 != null && round3.PointsSpent == 4 && round3.Rescued == 4 && sim.TotalRescued - before == 4,
                    string.Join("+", plan) + " spends 4 and rescues 4");
                var search = new Recovery(Cedar4());
                int ceiling = search.Ceiling(new List<List<Leg>>(after) { Go(plan) });
                Assert.Equal(best, ceiling, string.Join("+", plan) + " best finish");
            }
            return true;
        }

        private static ScenarioSpec cached;

        private static RescueSimulation Replay(List<List<Leg>> plans)
        {
            var sim = new RescueSimulation(cached ??= Cedar4());
            foreach (List<Leg> plan in plans) Assert.NotNull(sim.Submit(plan, sim.Day), "replay");
            return sim;
        }

        // ------------------------------------------------------------------ recovery (developer-only, reads hidden counts)

        /// <summary>
        /// Exact best final score from a state, by enumerating every connected set of sites the
        /// team could hold after each round. Every transition is the runtime Submit (prices,
        /// carry and expiry included), replayed from the start.
        /// </summary>
        private sealed class Recovery
        {
            private readonly ScenarioSpec spec;
            private readonly List<string> ids;
            private readonly List<int> sets = new List<int>();
            private readonly Dictionary<(int, int, int), int> memo = new Dictionary<(int, int, int), int>();
            public int Transitions;

            public Recovery(ScenarioSpec spec)
            {
                this.spec = spec;
                ids = spec.Nodes.Where(n => n.Id != ScenarioSpec.CampId).Select(n => n.Id).ToList();
                var frontier = new List<int> { 0 };
                var seen = new HashSet<int> { 0 };
                while (frontier.Count > 0)
                {
                    var next = new List<int>();
                    foreach (int mask in frontier)
                        for (int i = 0; i < ids.Count; i++)
                        {
                            if ((mask & (1 << i)) != 0) continue;
                            string parent = spec.Get(ids[i]).ParentId;
                            if (parent != ScenarioSpec.CampId && (mask & (1 << ids.IndexOf(parent))) == 0) continue;
                            if (seen.Add(mask | (1 << i))) next.Add(mask | (1 << i));
                        }
                    frontier = next;
                }
                sets.AddRange(seen);
            }

            public int SetCount => sets.Count;

            public int Mask(RescueSimulation sim)
            {
                int mask = 0;
                for (int i = 0; i < ids.Count; i++) if (sim.IsReached(ids[i])) mask |= 1 << i;
                return mask;
            }

            private int Cost(int mask)
            {
                int cost = 0;
                for (int i = 0; i < ids.Count; i++) if ((mask & (1 << i)) != 0) cost += spec.Get(ids[i]).Difficulty;
                return cost;
            }

            private List<Leg> PlanFor(int from, int to)
            {
                var legs = new List<Leg>();
                for (int i = 0; i < ids.Count; i++) if ((to & ~from & (1 << i)) != 0) legs.Add(new Leg(ids[i], 0));
                return legs;
            }

            /// <summary>Every distinct state after the next transition: (plan, simulation after it).</summary>
            public IEnumerable<(List<List<Leg>> history, RescueSimulation sim)> Successors(List<List<Leg>> history)
            {
                RescueSimulation start = Replay(history);
                int from = Mask(start), pool = start.Pool;
                foreach (int to in sets)
                {
                    if ((to & from) != from || Cost(to) - Cost(from) > pool) continue;
                    var plan = PlanFor(from, to);
                    RescueSimulation sim = Replay(history);
                    Transitions++;
                    DayOutcome outcome = sim.Submit(plan, sim.Day);
                    Assert.True(outcome != null && outcome.PointsSpent == Cost(to) - Cost(from), "runtime accepts and charges the joint price");
                    yield return (new List<List<Leg>>(history) { plan }, sim);
                }
            }

            public int Ceiling(List<List<Leg>> history)
            {
                RescueSimulation sim = Replay(history);
                if (sim.GameOver) return sim.TotalRescued;
                var key = (sim.Day, Mask(sim), sim.Pool);
                if (memo.TryGetValue(key, out int known)) return known;
                int best = 0;
                foreach (var next in Successors(history)) best = Math.Max(best, Ceiling(next.history));
                memo[key] = best;
                return best;
            }
        }

        [Test]
        public static void RecoveryCeilingsMatchTheBalancedDesign()
        {
            var search = new Recovery(Cedar4());
            Assert.Equal(1152, search.SetCount, "connected site sets");
            var start = new List<List<Leg>>();
            Assert.Equal(18, search.Ceiling(start), "maximum attainable score");

            var openings = new Dictionary<int, List<List<Leg>>>();
            foreach (var next in search.Successors(start)) openings[search.Mask(next.sim)] = next.history;
            Assert.Equal(15, openings.Count, "distinct opening positions");
            foreach (var opening in openings)
                Assert.Equal(18, search.Ceiling(opening.Value), "opening " + string.Join("+", opening.Value[0].Select(l => l.Target)) + " still allows 18");

            var round2 = new Dictionary<(int, int), (List<List<Leg>> history, int expired)>();
            foreach (var opening in openings.Values)
                foreach (var next in search.Successors(opening))
                    round2[(search.Mask(next.sim), next.sim.Pool)] = (next.history, next.sim.PointsExpired);
            Assert.Equal(70, round2.Count, "round 2 states");
            var clean = round2.Values.Where(s => s.expired == 0).Select(s => search.Ceiling(s.history)).ToList();
            Assert.Equal(65, clean.Count, "round 2 states with no expired LP");
            Assert.Equal(64, clean.Count(c => c >= 17), "64 of 65 clean positions still allow 17 or 18");
            var limited = round2.Values.Single(s => s.expired == 0 && search.Ceiling(s.history) == 16);
            Assert.True(Replay(limited.history).IsReached("W4"), "only committing to W4 this early caps a clean opening at 16");
            Assert.Equal(55, clean.Count(c => c == 18), "states that still allow 18");
            Assert.True(round2.Values.All(s => search.Ceiling(s.history) >= 16), "even the worst round 2 state allows 16");
            Assert.Equal(11, search.Ceiling(new List<List<Leg>> { Go(), Go(), Go() }), "waiting through round 3 caps the team at 11");
        }

        // ------------------------------------------------------------------ support contract

        [Test]
        public static void SupportSnapshotsPassTheBackendContract()
        {
            var sim = new RescueSimulation(Cedar4());
            var judgments = new List<SupportJudgment>
            {
                new SupportJudgment { Branch = "W1", Reason = "access", Plan = Go("W3", "W4") },
                new SupportJudgment { Branch = "C1", Reason = "branch_count", Plan = Go("C1") },
                new SupportJudgment { Plan = Go() },
            };
            var log = new System.Text.StringBuilder();
            void Emit(string label, string condition, List<Leg> plan) => log.Append("CLSR_SNAPSHOT ").Append(label).Append(' ')
                .Append(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                    SupportSnapshot.Build(condition, sim.View(), plan, judgments)))).Append('\n');
            Look(sim, "C1", "W2", "N2");
            Emit("day1", StudyProtocol.DirectRecommendation, Go("W1", "C1"));
            Assert.NotNull(sim.Submit(Go("W1", "C1"), 1), "round 1");
            Emit("pending", StudyProtocol.DirectRecommendation, Go());
            Look(sim, "C2", "W3", "W4");
            Emit("day2", StudyProtocol.DirectRecommendation, Go("W2", "N1"));
            Assert.NotNull(sim.Submit(Go("W2", "N1"), 2), "round 2");
            Assert.NotNull(sim.Submit(Go(), 3), "round 3 saved");
            Emit("day4", StudyProtocol.ConstructiveDissent, Go());
            sim.Reset();
            Emit("reset", StudyProtocol.DirectRecommendation, Go());

            string script = "import sys; from backend.tests.run_unity_harness import check_snapshots; check_snapshots(sys.stdin.read()); print('ok')";
            var start = new ProcessStartInfo("python3", "-B -c \"" + script + "\"")
            {
                WorkingDirectory = TestRunner.RepoRoot,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using Process process = Process.Start(start);
            process.StandardInput.Write(log.ToString());
            process.StandardInput.Close();
            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(20000);
            Assert.True(process.ExitCode == 0 && output.Trim().EndsWith("ok"), "backend accepts the four-round snapshots: " + output);
        }
    }
}
