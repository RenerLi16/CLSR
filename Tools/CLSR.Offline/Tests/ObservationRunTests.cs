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
    /// The scored Cedar Valley run, cedar_four_round_v3: loaded from the scenario asset like the game does, with
    /// unknown branch totals, player labels, shared reports and the support requests built from it.
    /// </summary>
    public static class ObservationRunTests
    {
        private static string AssetPath => Path.Combine(TestRunner.RepoRoot, "Assets", "Scenario Data", "S3_CedarValley.asset");
        private static string PresetPath => Path.Combine(TestRunner.RepoRoot, "Tools", "MapBalance", "CedarFour", "V3", "preset.json");

        public static ScenarioSpec Scored(string board = null)
        {
            var errors = new List<string>();
            ScenarioSpec spec = ScenarioAssetLoader.LoadScored(AssetPath, errors, board);
            Assert.True(spec != null && errors.Count == 0, "scored run builds: " + string.Join("; ", errors));
            return spec;
        }

        private static List<Leg> Go(params string[] shown) => shown.Select(label => new Leg(SiteNames.Cedar.Id(label), 0)).ToList();

        private static ObservationRelease Look(RescueSimulation sim, params string[] shown)
        {
            for (int p = 0; p < 3; p++)
            {
                if (p >= shown.Length || shown[p] == null) { SupportFixtures.Lose(sim, p); continue; }
                Assert.Equal(ObservationError.None, sim.BeginObservation(p, SiteNames.Cedar.Id(shown[p])), "look at " + shown[p]);
                Assert.True(sim.CompleteObservation(p) && sim.SubmitReport(p, SightAnswer.Unsure), "look completes, unsure of the count");
            }
            return sim.ReleaseObservations();
        }

        private static PublicNode Site(RescueSimulation sim, string shown) => sim.View().Get(SiteNames.Cedar.Id(shown));

        [Test]
        public static void AssetEqualsEveryPresetValue()
        {
            var preset = JsonSerializer.Deserialize<CedarBalance>(File.ReadAllText(PresetPath), new JsonSerializerOptions { IncludeFields = true });
            CedarBalance asset = ScenarioAssetLoader.LoadObservationRun(AssetPath);
            Assert.Equal(JsonSerializer.Serialize(preset, new JsonSerializerOptions { IncludeFields = true, IgnoreReadOnlyProperties = true }),
                JsonSerializer.Serialize(asset, new JsonSerializerOptions { IncludeFields = true, IgnoreReadOnlyProperties = true }), "serialized run");
            ScenarioSpec spec = Scored();
            for (int i = 0; i < preset.ids.Length; i++)
                Assert.True(spec.Get(preset.ids[i]).Difficulty == preset.costs[i] && spec.Get(preset.ids[i]).Survivors == preset.survivors[i], preset.ids[i]);
            Assert.Equal(CedarBalance.Ruleset, spec.RulesetId, "the asset still holds V3 under its own name");
            Assert.True(spec.TotalSurvivors == 21 && spec.TotalDays == StudyProtocol.ScoredRounds && spec.CarryLimit == 2, "population, rounds, carry");
            Assert.Equal(string.Join(",", PracticeRun.ScoredGrants), string.Join(",", spec.RoundGrants), "grants, and what practice says about them");
            Assert.True(PracticeRun.ScoredOpeningPoints == spec.RoundGrants[0] && PracticeRun.CarryLimit == spec.CarryLimit, "practice example");
            Assert.Equal("Alpine Ridge,Birch Woods,Creek Road,Drift Pass", string.Join(",", spec.Branches.Select(b => b.Name)), "branch names");

            ScenarioSpec old = FourRoundTests.Cedar4();
            Assert.True(old.RulesetId == "cedar_four_round_v2" && old.InitialEstimates && old.Get("N1").Difficulty == 1 && old.FindBranch("W1").ReportedSurvivors == 8 &&
                old.FindBranch("W1").Name == "West Woods", "V2 stays its own readable fixture, with its own names");
        }

        [Test]
        public static void DamagedDataIsRefusedWithAReason()
        {
            ScenarioSpec terrain = ScenarioAssetLoader.Load(AssetPath);
            foreach (Action<CedarBalance> damage in new Action<CedarBalance>[]
                { b => b.costs = null, b => b.survivors[0] = 9, b => b.ids[3] = "N3", b => b.rulesetId = "cedar_four_round_v2", b => b.initialEstimates = true, b => b.grants = new[] { 2, 2, 4 }, b => b.carry = 3 })
            {
                CedarBalance run = ScenarioAssetLoader.LoadObservationRun(AssetPath);
                damage(run);
                var errors = new List<string>();
                Assert.True(run.Build(terrain, errors) == null && errors.Count > 0, "refused");
            }
            var none = new List<string>();
            Assert.True(!new CedarBalance().IsAuthored && new CedarBalance().Build(terrain, none) == null && none.Count > 0, "missing data is refused too");
        }

        [Test]
        public static void NamesMapOnceInBothDirections()
        {
            SiteNames names = SiteNames.For(StudyProtocol.StandardRuleset);
            string[] ids = Scored().Nodes.Where(n => n.Id != "Camp").Select(n => n.Id).ToArray();
            Assert.Equal("A1 A2 A3 A4 B1 B2 B3 B4 C1 C2 C3 C4 C5 D1 D2 D3", string.Join(" ", ids.Select(names.Site)), "labels in map order");
            Assert.True(ids.All(id => names.Id(names.Site(id)) == id), "every label leads back to its own site");
            Assert.True(names.Site("C1") == "D1" && names.Site("R1") == "C1" && names.Id("C1") == "R1" && names.Id("D1") == "C1", "the two C1s stay apart");
            Assert.True(names.Site("Camp") == "Camp" && names.Id("N1") == null && names.Id("Z9") == null, "Camp keeps its name; stable IDs are not labels");
            Assert.Equal("A1 A2 A3 B1 B2 B3 B4", string.Join(" ", new[] { "A", "C", "D", "B", "E", "F", "G" }.Select(SiteNames.For(PracticeRun.RulesetId).Site)), "practice");
            Assert.True(SiteNames.For("cedar_four_round_v2").Site("C1") == "C1" && SiteNames.For("").Id("C1") == "C1", "older rules keep their own IDs");
        }

        [Test]
        public static void ReferenceRunSpendsAndRescuesAsDesigned()
        {
            var sim = new RescueSimulation(Scored());
            int[] opening = { 2, 2, 5, 7 }, spent = { 2, 1, 4, 7 }, rescued = { 5, 2, 5, 6 };
            string[] target = { "D2", "C1", "B4", "A4" };
            for (int r = 0; r < 4; r++)
            {
                Assert.Equal(opening[r], sim.Pool, "round " + (r + 1) + " opens with");
                DayOutcome outcome = sim.Submit(Go(target[r]), r + 1);
                Assert.True(outcome != null && outcome.PointsSpent == spent[r] && outcome.Rescued == rescued[r] && outcome.PointsExpired == 0, target[r] + " in round " + (r + 1));
            }
            Assert.True(sim.GameOver && sim.TotalRescued == 18, "18 in all");
        }

        [Test]
        public static void CarryOverlapAndRevisits()
        {
            var sim = new RescueSimulation(Scored());
            Assert.Equal(0, sim.Submit(Go(), 1).PointsExpired, "two unused points carry");
            Assert.Equal(4, sim.Pool, "2 carried + 2");
            DayOutcome second = sim.Submit(Go("D1"), 2);
            Assert.True(second.PointsSpent == 1 && second.PointsCarried == 2 && second.PointsExpired == 1 && sim.Pool == 6, "3 left: 2 carry, 1 expires, +4");
            Assert.True(sim.View().Quote(new[] { "W3", "W4" }).Total == 5 && sim.View().StandalonePrice("W3") + sim.View().StandalonePrice("W4") == 8, "B3 and B4 share B1 and B2, paid once");
            Assert.Equal(1, sim.View().StandalonePrice("C2"), "D1 is free now");
        }

        [Test]
        public static void ThreeLooksAtOneSiteGiveOneMarkAndOneCredit()
        {
            var sim = new RescueSimulation(Scored());
            for (int p = 0; p < 3; p++)
            {
                Assert.True(sim.BeginObservation(p, "W2") == ObservationError.None && sim.CompleteObservation(p) && sim.SubmitReport(p, p), "B2 again");
                Assert.True(sim.View().Nodes.All(n => !n.ObservedByTeam && n.BranchSitesObserved == 0 && n.Reports.Count == 0), "nothing public before the release");
            }
            sim.ReleaseObservations();
            PublicView view = sim.View();
            Assert.Equal("W2", string.Join(",", view.Nodes.Where(n => n.ObservedByTeam).Select(n => n.Id)), "one mark");
            Assert.True(view.Get("W1").BranchSitesObserved == 1 && view.Get("W1").BranchObservationsNeeded == 3 && !view.Get("W1").BranchVerified, "1/3");
            Assert.Equal("0,1,2", string.Join(",", view.Get("W2").Reports.Single().Values), "three counts, sorted, without a player");
            sim.Submit(Go("B1"), 1);
            Assert.True(!sim.View().Get("W1").ObservedByTeam && sim.View().Get("W1").IsReached && sim.View().Get("W1").BranchSitesObserved == 1, "reaching a site is not an observation");
        }

        [Test]
        public static void DriftPassConfirmsAndEveryOtherBranchStaysUnknown()
        {
            var sim = new RescueSimulation(Scored());
            Assert.True(sim.View().Nodes.All(n => n.BranchEstimate == null && n.InitialBranchReport == null && n.BranchRemaining == null), "no number at the start");
            ObservationRelease release = Look(sim, "D1", "D2", "A1");
            Assert.Equal("C1", string.Join(",", release.NewlyVerified), "only Drift Pass");
            Assert.True(Site(sim, "D1").BranchEstimate == 6 && Site(sim, "D1").BranchRemaining == 6, "6 confirmed");
            Assert.Equal(5, sim.Submit(Go("D2"), 1).Rescued, "through D2");
            Assert.True(Site(sim, "D1").BranchEstimate == 6 && Site(sim, "D1").BranchRemaining == 1, "6 stays, 1 remains");
            foreach (string root in new[] { "A1", "B1", "C1" })
                Assert.True(Site(sim, root).BranchEstimate == null && Site(sim, root).BranchRemaining == null && !Site(sim, root).BranchVerified, root + " unknown");
            Assert.True(Site(sim, "D3").RescuedHere == null, "D3 itself is never stated");
        }

        // ------------------------------------------------------------------ shared reports
        [Test]
        public static void NothingIsReleasedUntilEveryObserverIsReady()
        {
            var sim = new RescueSimulation(Scored());
            string before = TestRunner.Dump(sim.View());
            Assert.True(sim.BeginObservation(0, "C1") == ObservationError.None && sim.CompleteObservation(0), "D1 seen");
            Assert.True(sim.ReportState(0) == SightReport.Pending && !sim.ObservationSettled(0), "the look is over; its count is still open");
            Assert.True(sim.SubmitReport(0, 4) && !sim.SubmitReport(0, 1) && !sim.SubmitReport(1, 0), "one answer per completed look, and none without a look");
            SupportFixtures.Lose(sim, 1);
            Assert.True(sim.ObservationSettled(1), "a lost look needs no answer");
            Assert.True(!sim.AllObservationsSettled && TestRunner.Dump(sim.View()) == before, "two are ready: nothing is public");
            Assert.True(sim.BeginObservation(2, "W2") == ObservationError.None && sim.CompleteObservation(2), "B2 seen");
            Assert.True(!sim.SubmitReport(2, 5) && !sim.SubmitReport(2, -1) && !sim.SubmitReport(2, -2) && !sim.SubmitReport(2, default), "only 0 to 4 or Unsure: no other number, and no missing answer");
            bool refused = false;
            try { sim.ReleaseObservations(); } catch (InvalidOperationException) { refused = true; }
            Assert.True(refused && TestRunner.Dump(sim.View()) == before, "a release cannot overtake an open count");
            Assert.True(sim.SubmitReport(2, SightAnswer.Unsure) && !sim.SubmitReport(2, 0) && sim.ReportState(2) == SightReport.Unsure && sim.ReportedCount(2) == null && sim.AllObservationsSettled, "Unsure is an answer, given once");
            sim.ReleaseObservations();
            string after = TestRunner.Dump(sim.View());
            sim.ReleaseObservations();
            Assert.Equal(after, TestRunner.Dump(sim.View()), "a second release changes nothing");
            Assert.Equal("4", string.Join(",", Site(sim, "D1").Reports.Single().Values), "the entered count, although one person is there");
            Assert.True(Site(sim, "B2").ObservedByTeam && Site(sim, "B2").Reports.All(r => r.Values.Count == 0) && Site(sim, "B2").OpenCounts().Count == 0 && Site(sim, "B2").OpenUnsure() == 1, "unsure: observed, on record, and not a zero");
            Assert.True(sim.View().Nodes.All(n => n.Id == "C1" || n.Reports.All(r => r.Values.Count == 0)), "no other site has a number");
        }

        /// <summary>While a site is in range nothing but a look settles a player. Without one, the rules settle it once.</summary>
        [Test]
        public static void ALookCannotBeSkipped()
        {
            var sim = new RescueSimulation(Scored(CedarBalance.Release));
            string before = TestRunner.Dump(sim.View());
            for (int p = 0; p < 3; p++) Assert.True(!sim.SettleWithoutTarget(p) && sim.SlotState(p) == ObservationSlot.Open && !sim.ObservationSettled(p), "refused, and the look is still open");
            Assert.True(!sim.AllObservationsSettled && TestRunner.Dump(sim.View()) == before, "nothing moved");
            Assert.True(typeof(RescueSimulation).GetMethods().All(m => !m.Name.Contains("Skip")), "no way to skip under another name");
            sim.TelescopeSites = new HashSet<string>(); // nothing in view at all
            Assert.True(sim.SettleWithoutTarget(1) && !sim.SettleWithoutTarget(1) && sim.SlotState(1) == ObservationSlot.NoTarget && sim.ReportState(1) == SightReport.None, "settled once, and nothing is asked");
            Assert.True(!sim.AllObservationsSettled && sim.SettleWithoutTarget(0) && sim.SettleWithoutTarget(2) && sim.AllObservationsSettled, "the group goes on when all three are settled");
            ObservationRelease release = sim.ReleaseObservations();
            Assert.True(release.NoTarget == 3 && release.Completed == 0 && release.Sites.Count == 0 && sim.View().Nodes.All(n => !n.ObservedByTeam && n.Reports.Count == 0), "no report is made up");
        }

        /// <summary>0, 4, Unsure alone, Unsure twice, 2 with Unsure, 2 twice, and 1 against 4 in two rounds.</summary>
        [Test]
        public static void UnsureIsKeptApartFromEveryNumber()
        {
            SightAnswer unsure = SightAnswer.Unsure;
            (PublicNode site, PublicNode root, RescueSimulation sim) After(params SightAnswer[] answers)
            {
                var sim = new RescueSimulation(Scored(CedarBalance.Release));
                for (int p = 0; p < 3; p++)
                {
                    if (p >= answers.Length) { SupportFixtures.Lose(sim, p); continue; }
                    Assert.True(sim.BeginObservation(p, SiteNames.Cedar.Id("B2")) == ObservationError.None && sim.CompleteObservation(p) && sim.SubmitReport(p, answers[p]), "look");
                }
                sim.ReleaseObservations();
                return (Site(sim, "B2"), Site(sim, "B1"), sim);
            }
            string Told(PublicNode site) => string.Join(";", site.Reports.Select(r => r.Round + ":" + string.Join(",", r.Values) + "+" + r.Unsure)) + " " + site.HasConflictOrUnsure;
            Assert.Equal("1:0+0 False", Told(After(0).site), "zero is a clear number");
            Assert.Equal("1:4+0 False", Told(After(4).site), "four");
            Assert.Equal("1:+1 True", Told(After(unsure).site), "Unsure alone");
            Assert.Equal("1:+2 True", Told(After(unsure, unsure).site), "twice Unsure");
            Assert.Equal("1:2+1 True", Told(After(unsure, 2).site), "a number and an Unsure");
            Assert.Equal("1:2,2+0 False", Told(After(2, 2).site), "two equal counts are no conflict");
            foreach (SightAnswer[] one in new[] { new SightAnswer[] { 0 }, new[] { unsure }, new[] { unsure, unsure }, new SightAnswer[] { 2, 2 }, new[] { 2, unsure } })
                Assert.True(After(one).root.BranchSitesObserved == 1 && After(one).site.ObservedByTeam, "one distinct site, whatever was answered and however often");
            RescueSimulation sim = After(1).sim;
            sim.Submit(Go(), 1);
            Assert.True(sim.BeginObservation(0, SiteNames.Cedar.Id("B2")) == ObservationError.None && sim.CompleteObservation(0) && sim.SubmitReport(0, 4), "next round");
            sim.ReleaseObservations();
            Assert.Equal("1:1+0;2:4+0 True", Told(Site(sim, "B2")), "1 against 4 over two rounds");
            Assert.Equal("[{\"round\":1,\"values\":[1],\"unsure_count\":0},{\"round\":2,\"values\":[4],\"unsure_count\":0}]", ResearchFacts.Reports(Site(sim, "B2").Reports), "in the record");
            PublicView wire = CLSR.Online.OnlineBoard.ToView(CLSR.Online.OnlineBoard.From(After(unsure, 2, unsure).sim.View(), 21), "");
            Assert.Equal("1:2+2 True", Told(wire.Get(SiteNames.Cedar.Id("B2"))), "over the wire to every seat");
            // the visit answers the question: history stays, and the evidence no longer counts
            RescueSimulation reached = After(unsure, 2).sim;
            reached.Submit(Go(), 1);
            Assert.True(reached.Submit(Go("B1"), 2) != null && Site(reached, "B2").HasConflictOrUnsure, "a neighbour does not settle it");
            Assert.True(reached.Submit(Go("B2"), 3) != null && !Site(reached, "B2").HasConflictOrUnsure && Site(reached, "B2").OpenUnsure() == 0 && Site(reached, "B2").Reports.Single().Unsure == 1, "going there does");
        }

        [Test]
        public static void CountsChangeNoRescueAndNoConfirmation()
        {
            // the site whose visit confirms nothing more: D2 with its trail, or D1 where the pass holds one person at D2
            foreach (string board in CedarBalance.Boards)
            {
                bool final = CedarBalance.IsV5(board);
                string goal = final ? "D1" : "D2";
                int total = final ? 1 : 6, here = final ? 0 : 4;
                (string view, int rescued) Play(params SightAnswer[] counts)
                {
                    var sim = new RescueSimulation(Scored(board));
                    string[] looks = { "D1", "D2", "D1" };
                    for (int p = 0; p < 3; p++) Assert.True(sim.BeginObservation(p, SiteNames.Cedar.Id(looks[p])) == ObservationError.None && sim.CompleteObservation(p) && sim.SubmitReport(p, counts[p]), "look");
                    sim.ReleaseObservations();
                    Assert.True(Site(sim, "D1").BranchEstimate == total && Site(sim, "D1").BranchSitesObserved == 2 && sim.Pool == 2, board + ": confirmed by two sites, whatever was entered");
                    int rescuedNow = sim.Submit(Go(goal), 1).Rescued;
                    Assert.True(Site(sim, goal).OpenCounts().Count == 0 && Site(sim, goal).RescuedHere == here && Site(sim, goal).Reports.Count == 1, "the visit replaces the count, which stays on record");
                    return (string.Join(",", sim.View().Nodes.Select(n => n.Id + n.BranchEstimate + n.BranchRemaining + n.IsReached)), rescuedNow);
                }
                Assert.Equal(Play(1, 4, 1), Play(4, 0, SightAnswer.Unsure), "right or wrong counts, or Unsure: the same game");
            }
        }

        [Test]
        public static void AnInterruptedLookKeepsItsPlaceAndNoReport()
        {
            var sim = new RescueSimulation(Scored());
            Assert.True(sim.BeginObservation(0, "C1") == ObservationError.None && sim.InterruptObservation(0) && !sim.CompleteObservation(0) && !sim.SubmitReport(0, 1), "a lost view is neither completed nor reported");
            Assert.True(sim.ObservationSettled(0) && sim.BeginObservation(0, "C1") != ObservationError.None, "and not repeated");
            SupportFixtures.Lose(sim, 1); SupportFixtures.Lose(sim, 2);
            sim.ReleaseObservations();
            Assert.True(!Site(sim, "D1").ObservedByTeam && Site(sim, "D1").BranchSitesObserved == 0, "no mark, no credit");
        }

        [Test]
        public static void ThePriceCandidateIsAnotherBoardWithTheSamePeople()
        {
            ScenarioSpec study = Scored(), candidate = Scored(CedarBalance.Candidate);
            Assert.True(study.RulesetId == CedarBalance.Ruleset && candidate.RulesetId == CedarBalance.Candidate && candidate.RulesetId != study.RulesetId, "two names");
            var changed = study.Nodes.Where(n => n.Difficulty != candidate.Get(n.Id).Difficulty).Select(n => SiteNames.Cedar.Site(n.Id) + candidate.Get(n.Id).Difficulty);
            Assert.Equal("A23,A41", string.Join(",", changed), "A2 2 to 3 and A4 2 to 1, nothing else");
            Assert.True(study.Nodes.All(n => n.Survivors == candidate.Get(n.Id).Survivors) && study.RoundGrants.SequenceEqual(candidate.RoundGrants) && study.CarryLimit == 2 && candidate.CarryLimit == 2, "people, grants and the carry limit are the same");
            Assert.True(study.Nodes.Where(n => n.Id != "Camp").All(n => SiteNames.For(candidate.RulesetId).Site(n.Id) == SiteNames.Cedar.Site(n.Id)), "and the labels");
            // prices under the wrong name are refused in both directions
            ScenarioSpec terrain = ScenarioAssetLoader.Load(AssetPath);
            foreach (bool swap in new[] { false, true })
            {
                CedarBalance run = ScenarioAssetLoader.LoadObservationRun(AssetPath);
                if (swap) run = run.As(CedarBalance.Candidate);
                run.rulesetId = swap ? CedarBalance.Ruleset : CedarBalance.Candidate;
                var errors = new List<string>();
                Assert.True(run.Build(terrain, errors) == null && errors.Count > 0, "a mismatched name is refused");
            }
            string preset = File.ReadAllText(Path.Combine(TestRunner.RepoRoot, "Tools/MapBalance/CedarFour/V4Dev/preset.json"));
            var stored = JsonSerializer.Deserialize<CedarBalance>(preset, new JsonSerializerOptions { IncludeFields = true });
            Assert.True(stored.rulesetId == CedarBalance.Candidate && stored.ids.Select((id, i) => candidate.Get(id).Difficulty == stored.costs[i] && candidate.Get(id).Survivors == stored.survivors[i]).All(ok => ok), "the preset file is this board");
        }

        [Test]
        public static void TheFinalRoundCandidateHasItsOwnPricesAndItsOwnPeople()
        {
            ScenarioSpec study = Scored(), candidate = Scored(CedarBalance.FinalRound), terrain = ScenarioAssetLoader.Load(AssetPath);
            string[] ids = study.Nodes.Where(n => n.Id != "Camp").Select(n => n.Id).ToArray();
            Assert.Equal("3,1,1,1,3,2,1,1,1,5,2,2,1,2,1,2", string.Join(",", ids.Select(id => candidate.Get(id).Difficulty)), "prices in map order");
            Assert.Equal("2,3,2,2,0,0,0,0,1,4,0,2,4,0,1,0", string.Join(",", ids.Select(id => candidate.Get(id).Survivors)), "people in map order, not those of V3");
            Assert.True(candidate.TotalSurvivors == 21 && candidate.CarryLimit == 2 && candidate.RoundGrants.SequenceEqual(study.RoundGrants) &&
                ids.All(id => candidate.Get(id).ParentId == study.Get(id).ParentId && SiteNames.For(candidate.RulesetId).Site(id) == SiteNames.Cedar.Site(id)), "the same map, grants, carry limit, labels and population");
            var stored = JsonSerializer.Deserialize<CedarBalance>(File.ReadAllText(Path.Combine(TestRunner.RepoRoot, "Tools/MapBalance/CedarFour/V5Dev/preset.json")), new JsonSerializerOptions { IncludeFields = true });
            Assert.True(stored.rulesetId == CedarBalance.FinalRound && stored.ids.SequenceEqual(ids) && stored.costs.SequenceEqual(ids.Select(id => candidate.Get(id).Difficulty)) &&
                stored.survivors.SequenceEqual(ids.Select(id => candidate.Get(id).Survivors)), "the preset file is this board");
            Assert.Equal(CedarBalance.Ruleset, ScenarioAssetLoader.LoadObservationRun(AssetPath).rulesetId, "the asset still holds V3");

            // each table is refused under the wrong name, one at a time
            void Refused(string why, Action<CedarBalance> damage)
            {
                CedarBalance run = ScenarioAssetLoader.LoadObservationRun(AssetPath).As(CedarBalance.FinalRound);
                Assert.True(run.Build(terrain, new List<string>()) != null, "the undamaged board builds");
                damage(run);
                var errors = new List<string>();
                Assert.True(run.Build(terrain, errors) == null && errors.Count > 0, why);
            }
            Refused("the prices of V3", run => run.costs = CedarBalance.PublicCosts(CedarBalance.Ruleset).ToArray());
            Refused("the people of V3, although they are 21 too", run => run.survivors = ScenarioAssetLoader.LoadObservationRun(AssetPath).survivors);
            Refused("one person moved", run => { run.survivors[0]--; run.survivors[4]++; });
            Refused("its tables under the study's name", run => run.rulesetId = CedarBalance.Ruleset);
            Refused("its tables under the price candidate's name", run => run.rulesetId = CedarBalance.Candidate);
        }

        /// <summary>V5 as released: the default of new games, value for value the candidate, and never mixed up with an earlier board.</summary>
        [Test]
        public static void TheReleaseBoardIsTheDefaultAndEqualsItsCandidate()
        {
            Assert.True(CedarBalance.Release == "cedar_four_round_v5" && StudyProtocol.StandardRuleset == CedarBalance.Release && new ResearchSessionInfo().Ruleset == CedarBalance.Release, "new records name the release board");
            Assert.True(CedarBalance.Ruleset == "cedar_four_round_v3" && CedarBalance.Candidate == "cedar_four_round_v4_dev" && CedarBalance.FinalRound == "cedar_four_round_v5_dev", "the earlier names keep their meaning");
            Assert.True(CedarBalance.IsBoard(CedarBalance.Release) && !CedarBalance.IsBoard("cedar_four_round_v9") && !CedarBalance.IsBoard(null), "known names only");
            ScenarioSpec release = Scored(CedarBalance.Release), candidate = Scored(CedarBalance.FinalRound), terrain = ScenarioAssetLoader.Load(AssetPath);
            Assert.True(release.RulesetId == CedarBalance.Release && candidate.RulesetId == CedarBalance.FinalRound, "two names");
            Assert.True(release.Nodes.Count == 17 && release.Nodes.All(n => candidate.Get(n.Id) is NodeSpec c && c.ParentId == n.ParentId && c.Difficulty == n.Difficulty && c.Survivors == n.Survivors), "every price, person and trail");
            Assert.True(release.TotalSurvivors == 21 && release.CarryLimit == 2 && release.RoundGrants.SequenceEqual(new[] { 2, 2, 4, 6 }) && release.TelescopeVerification && !release.InitialEstimates, "population, carry limit, grants and information rules");
            var stored = JsonSerializer.Deserialize<CedarBalance>(File.ReadAllText(Path.Combine(TestRunner.RepoRoot, "Tools/MapBalance/CedarFour/V5Dev/preset.json")), new JsonSerializerOptions { IncludeFields = true });
            Assert.True(stored.ids.Select((id, i) => release.Get(id).Difficulty == stored.costs[i] && release.Get(id).Survivors == stored.survivors[i]).All(ok => ok), "the designer's file is this board");
            foreach (string earlier in new[] { CedarBalance.Ruleset, CedarBalance.Candidate })
            {
                foreach (CedarBalance wrong in new[] { ScenarioAssetLoader.LoadObservationRun(AssetPath).As(CedarBalance.Release).As(earlier), ScenarioAssetLoader.LoadObservationRun(AssetPath).As(earlier) })
                {
                    bool converted = wrong.survivors == null;
                    if (!converted) wrong.rulesetId = CedarBalance.Release; // an earlier board's tables under the release name
                    var errors = new List<string>();
                    Assert.True(wrong.Build(terrain, errors) == null && errors.Count > 0, earlier + (converted ? " never takes V5's people" : " is never served as V5"));
                }
            }
            // every build has the tables, and only the release name reaches them in a player
            string source = TestRunner.Source("Assets/Scripts/Core/CedarBalance.cs"), choice = TestRunner.Source("Assets/Scripts/DevelopmentBoard.cs");
            int closed = source.IndexOf("#endif");
            Assert.True(source.IndexOf("V5Costs =>") > closed && source.IndexOf("V5Survivors =>") > closed && source.IndexOf("#if", closed) < 0, "the tables stand outside every condition");
            Assert.True(Regex.IsMatch(choice, @"#else\s+return CedarBalance\.Release;\s+#endif"), "a player without a fixture define plays the release board");
        }

        /// <summary>The worked example of Cedar 17 and its two alternatives, through ordinary looks and dispatches.</summary>
        [Test]
        public static void TheLastTwoPointsDecideTheFinalRoundCandidate()
        {
            RescueSimulation Third()
            {
                var sim = new RescueSimulation(Scored(CedarBalance.FinalRound));
                Look(sim, "A1", "A2", "C1");
                Assert.True(sim.Submit(Go("C1"), 1) is { PointsSpent: 1, PointsCarried: 1, Rescued: 1 }, "round 1");
                Look(sim, "C2", "C3", "C4");
                Assert.True(Site(sim, "C1").BranchEstimate == 11 && Site(sim, "C1").BranchRemaining == 10, "Creek Road is confirmed by three looks");
                Assert.True(sim.Submit(Go("A1"), 2) is { PointsSpent: 3, PointsCarried: 0, Rescued: 2 }, "round 2");
                Look(sim, "A3", "A4", "D1");
                Assert.True(Site(sim, "A1").BranchEstimate == 9 && sim.Pool == 4, "Alpine Ridge too, and 4 EP");
                return sim;
            }
            foreach (var (plan, cost, now, pool, last, final) in new[]
            {
                (new[] { "A3", "D1" }, 4, 5, 6, new[] { "A4", "C2" }, 14),
                (new[] { "A3", "A4" }, 3, 7, 7, new[] { "C4" }, 16),
                (new[] { "A3" }, 2, 5, 8, new[] { "C5" }, 18),
                (new[] { "A4" }, 2, 5, 8, new[] { "C5" }, 18),
            })
            {
                string name = string.Join("+", plan);
                RescueSimulation sim = Third();
                Assert.True(sim.Submit(Go(plan), 3) is { PointsExpired: 0 } day && day.PointsSpent == cost && day.Rescued == now && sim.Pool == pool, name + " in round 3");
                int route = sim.View().Quote(new[] { SiteNames.Cedar.Id("C5") }).Total;
                Assert.True(route == 8 && route <= sim.Pool == (final == 18), name + ": C5 costs 8");
                Assert.True((sim.Submit(Go("C5"), 4) != null) == (final == 18), name + ": the rules agree");
                if (final != 18) sim.Submit(Go(last), 4);
                Assert.True(sim.GameOver && sim.TotalRescued == final, name + ": " + sim.TotalRescued + " in all");
            }
        }

        [Test]
        public static void OneReleaseBeforeTheProposalsInTheOneDeviceFlow()
        {
            string reports = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.Reports.cs");
            string all = string.Concat(Directory.GetFiles(Path.Combine(TestRunner.RepoRoot, "Assets/Scripts"), "ReviewStudyFlow*.cs").Select(File.ReadAllText));
            Assert.True(!Regex.IsMatch(all, @"PlayerNotes|KeyCode\.N\b"), "no note editor and no N shortcut");
            int release = reports.IndexOf("ReleaseSightings()"), forms = reports.IndexOf("BeginForms(Phase.Initial)");
            Assert.True(release >= 0 && forms > release, "and the proposals open after it");
        }

        /// <summary>A whole game through the history the game keeps, and every request it would send.</summary>
        private static List<(string condition, string json)> Requests(out List<string> snapshots)
        {
            var sim = new RescueSimulation(Scored());
            var history = new GameHistory(sim.Scenario.RulesetId, sim.View());
            var requests = new List<(string, string)>();
            snapshots = new List<string>();
            string[][] looks = { new[] { "D1", "D2", "C1" }, new[] { "B1", "B2", "A1" }, new[] { "C2", "C3", "A2" }, new[] { "B3", null, null } };
            string[] target = { "D2", "C1", "B4", "A4" };
            for (int r = 0; r < 4; r++)
            {
                for (int p = 0; p < 3; p++)
                {
                    if (looks[r][p] == null) { SupportFixtures.Lose(sim, p); continue; }
                    Assert.True(sim.BeginObservation(p, SiteNames.Cedar.Id(looks[r][p])) == ObservationError.None && sim.CompleteObservation(p) && sim.SubmitReport(p, (r + p) % 3 == 2 ? SightAnswer.Unsure : (r + p) % 3), "look and count");
                }
                sim.ReleaseObservations();
                Assert.True(history.Release(sim.View()), "release " + (r + 1) + " " + history.Problem);
                string stable = SiteNames.Cedar.Id(target[r]);
                var proposals = new[] { new SupportProposal(new[] { stable }, "access", null), new SupportProposal(new string[0], null, null), new SupportProposal(new[] { "R1" }, "other", "C1") };
                Assert.True(history.LockProvisional(sim.View(), new[] { stable }, proposals), "provisional " + history.Problem);
                foreach (string condition in new[] { StudyProtocol.DirectRecommendation, StudyProtocol.ConstructiveDissent })
                {
                    requests.Add((condition, SupportEnvelope.Build(history, condition, "simulation", GameHistory.NewToken())));
                    snapshots.Add(SupportSnapshot.Build(condition, sim.View(), Go(target[r]),
                        proposals.Select(p => new SupportJudgment { Plan = p.Targets.Select(t => new Leg(t, 0)).ToList(), Reason = p.Reason, Branch = p.Branch })));
                }
                Assert.True(history.LockFinal(sim.View(), new[] { stable }), "final");
                Assert.True(history.Resolve(sim.Submit(Go(target[r]), r + 1), sim.View()), "resolve " + history.Problem);
            }
            return requests;
        }

        [Test]
        public static void SupportSeesLabelsAndNoUnknownNumbers()
        {
            var requests = Requests(out List<string> snapshots);
            foreach (string json in requests.Select(r => r.json).Concat(snapshots))
            {
                Assert.True(!Regex.IsMatch(json, "\"(N[1-4]|W[1-4]|R[1-5]|C[6-9])\""), "no stable site ID");
                Assert.True(!Regex.IsMatch(json, "North Ridge|West Woods|River Road|Cliff Pass"), "no earlier branch name");
                Assert.True(!Regex.IsMatch(json, "note\"|sight|telescope|player|scoped|figures|estimate", RegexOptions.IgnoreCase) || snapshots.Contains(json), "nothing private");
            }
            JsonElement first = JsonDocument.Parse(requests[0].json).RootElement.GetProperty("input");
            Assert.Equal(21, first.GetProperty("board").GetProperty("population").GetInt32(), "the published number of people");
            Assert.Equal("[{\"id\":\"C1\",\"values\":[],\"unsure_count\":1},{\"id\":\"D1\",\"values\":[0],\"unsure_count\":0},{\"id\":\"D2\",\"values\":[1],\"unsure_count\":0}]", first.GetProperty("current").GetProperty("released").GetProperty("sites").GetRawText(), "the released answers by site: a number, a zero and an Unsure are three things");
            foreach (JsonElement b in first.GetProperty("current").GetProperty("state").GetProperty("branches").EnumerateArray())
            {
                bool drift = b.GetProperty("root").GetString() == "D1";
                Assert.True(drift ? b.GetProperty("total").GetInt32() == 6 : b.GetProperty("total").ValueKind == JsonValueKind.Null && b.GetProperty("remaining").ValueKind == JsonValueKind.Null, "only Drift Pass has a number");
            }
            Assert.Equal("D1", first.GetProperty("current").GetProperty("released").GetProperty("confirmed")[0].GetProperty("root").GetString(), "confirmed branch by its label");
        }

        [Test]
        public static void BothLocalServicesAcceptTheScoredGame()
        {
            var requests = Requests(out List<string> snapshots);
            const string script = @"
import json, re, sys
from backend.stage5.server import SupportService
from backend.stage5.providers import SimulationProvider
from backend.stage5.insights import ReportsAnalysis, model_input
from backend.stage5.contract import SupportRequest
from backend.stage5.versions import ANSWER_PROFILES
from backend.support import build_mock_response
data = json.load(sys.stdin)
services = {c: SupportService(SimulationProvider()) for c in ('direct_recommendation', 'constructive_dissent')}
for raw in data['requests']:
    status, body = services[raw['condition']].answer_answers(raw)
    assert status == 200, (raw['round'], body)
    assert body['prompt_version'] == ANSWER_PROFILES[raw['input']['board']['ruleset']].prompt_version
    assert ' EP' not in body['message'] and 'stimate' not in body['message'], body['message']
    seen = json.dumps(model_input(ReportsAnalysis(SupportRequest(raw))))
    assert 'stimate' not in seen and 'even_spread' not in seen
    print(raw['round'], body['message'])
for raw in data['snapshots']:
    build_mock_response(raw)
print('ok')";
            var start = new ProcessStartInfo("python3") { WorkingDirectory = TestRunner.RepoRoot, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string arg in new[] { "-B", "-c", script }) start.ArgumentList.Add(arg);
            using Process process = Process.Start(start);
            process.StandardInput.Write("{\"requests\":[" + string.Join(",", requests.Select(r => r.json)) + "],\"snapshots\":[" + string.Join(",", snapshots) + "]}");
            process.StandardInput.Close();
            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(20000);
            Assert.True(process.ExitCode == 0 && output.Trim().EndsWith("ok"), output);
            if (Environment.GetEnvironmentVariable("CLSR_SHOW") == "1") Console.WriteLine(output);
        }

        [Test]
        public static void PreviewIsASessionFlagNotARuleset()
        {
            string flow = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.cs"), preview = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.BalancePreview.cs");
            Assert.True(flow.Contains("BalancePreview => session != null && session.Preview;"), "decided by the session");
            int set = Directory.GetFiles(Path.Combine(TestRunner.RepoRoot, "Assets/Scripts"), "*.cs", SearchOption.AllDirectories).Sum(p => Regex.Matches(File.ReadAllText(p), @"\bPreview = true").Count);
            Assert.True(set == 1 && preview.TrimStart().StartsWith("#if UNITY_EDITOR") && preview.Contains("Preview = true"), "set in one place, which player builds leave out");
        }

        [Test]
        public static void ResearchFactsLeaveUnknownTotalsBlank()
        {
            var sim = new RescueSimulation(Scored());
            Look(sim, "D1", "D2", "B1");
            string state = ResearchFacts.PublicState(sim.View());
            Assert.True(Regex.IsMatch(state, "\"id\":\"W1\",\"name\":\"Birch Woods\",\"initial_estimate\":null,\"total\":null,\"verified\":false,\"observed\":1,\"needed\":3,\"sites\":4,\"rescued\":0,\"remaining\":null"), "stable ID, shown name, blanks");
            Assert.True(Regex.IsMatch(state, "\"id\":\"C1\",\"name\":\"Drift Pass\",\"initial_estimate\":null,\"total\":6,\"verified\":true"), "confirmed");
        }
    }
}
