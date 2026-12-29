using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;

namespace CLSR.Offline.Tests
{
    /// <summary>The guided practice round: its own four-point fixture on the training graph, isolated from Cedar Valley.</summary>
    public static class PracticeRunTests
    {
        private static ScenarioSpec Spec()
        {
            var errors = new List<string>();
            ScenarioSpec spec = PracticeRun.Build(Scenarios.Practice(), errors);
            Assert.True(spec != null && errors.Count == 0, "practice round builds: " + string.Join("; ", errors));
            return spec;
        }

        private static List<Leg> Go(params string[] targets) => targets.Select(t => new Leg(t, 0)).ToList();

        [Test]
        public static void FixtureTeachesOneCompleteRound()
        {
            ScenarioSpec spec = Spec();
            Assert.Equal(PracticeRun.RulesetId, spec.RulesetId, "ruleset");
            Assert.True(spec.RulesetId != StudyProtocol.StandardRuleset, "never logged as the scored rules");
            Assert.True(spec.TotalDays == 1 && spec.RoundGrants.Single() == 4 && spec.CarryLimit == 2 && spec.TelescopeVerification && spec.LocalRevealOnly, "one 4-point round with the standard rules");
            Assert.Equal(0, spec.Reports.Count, "no scheduled reports");
            Assert.True(spec.BranchSites("A").Count == 3 && spec.VerificationThreshold("A") == 2 && spec.OriginalBranchTotal("A") == 2, "branch A: two of three sites confirm 2");
            Assert.True(!spec.InitialEstimates && new RescueSimulation(spec).View().Nodes.All(n => n.BranchEstimate == null && n.InitialBranchReport == null && n.BranchRemaining == null), "no branch number before confirmation");
        }

        [Test]
        public static void OneRealLookAndTwoExamplesConfirmOnlyBranchAWhenReleasedTogether()
        {
            var sim = new RescueSimulation(Spec());
            Assert.Equal("A,C,B", string.Join(",", PracticeRun.Looks), "the learner's site, then the two example teammates'");
            for (int p = 0; p < 3; p++) // the learner looks first; the two examples are filled in with the release
            {
                Assert.Equal(ObservationError.None, sim.BeginObservation(p, PracticeRun.Looks[p]), PracticeRun.Looks[p] + " is in range");
                Assert.True(sim.CompleteObservation(p) && sim.SubmitReport(p, p == 0 ? 0 : PracticeRun.Reports[p]), "look " + (p + 1) + " completes with its report");
                Assert.True(!sim.IsBranchVerified("A") && sim.View().Get("A").BranchEstimate == null && sim.View().Get("A").BranchSitesObserved == 0, "private until the release");
            }
            ObservationRelease release = sim.ReleaseObservations();
            Assert.Equal("A", string.Join(",", release.NewlyVerified), "one synchronized confirmation");
            PublicNode a = sim.View().Get("A"), b = sim.View().Get("B");
            Assert.True(a.BranchEstimate == 2 && a.BranchSitesObserved == 2 && a.BranchObservationsNeeded == 2, "A confirmed at 2 with 2/2 observed");
            Assert.True(!b.BranchVerified && b.BranchEstimate == null && b.BranchSitesObserved == 1 && b.BranchObservationsNeeded == 3, "B still unknown at 1/3");
            Assert.True(!PracticeRun.Reports[0].IsValid && PracticeRun.Reports[2].IsUnsure && sim.View().Get("C").OpenCounts().Single() == 1 && b.ObservedByTeam && b.OpenCounts().Count == 0 && b.OpenUnsure() == 1, "the examples show one number and one Unsure, and the learner's own answer is not prepared");
            var repeat = new RescueSimulation(Spec());
            for (int p = 0; p < 3; p++) Assert.True(repeat.BeginObservation(p, "A") == ObservationError.None && repeat.CompleteObservation(p) && repeat.SubmitReport(p, SightAnswer.Unsure), "the same site again");
            repeat.ReleaseObservations();
            a = repeat.View().Get("A");
            Assert.True(a.BranchSitesObserved == 1 && !a.BranchVerified && a.BranchEstimate == null, "repeats alone leave A at 1/2");
        }

        [Test]
        public static void SharedTrailIsPaidOnce()
        {
            var sim = new RescueSimulation(Spec());
            PublicView view = sim.View();
            Assert.Equal(3, view.Quote(new[] { "C" }).Total, "C alone");
            Assert.Equal(1, view.MarginalPrice(new[] { "C" }, "D"), "D adds one");
            Assert.Equal(4, view.Quote(PracticeRun.Destinations).Total, "C and D together");
            DayOutcome outcome = sim.Submit(Go("C", "D"), 1);
            Assert.True(outcome != null && outcome.PointsSpent == 4 && outcome.Rescued == 2 && outcome.GameOver, "4 points, 2 people, one dispatch");
            Assert.True(sim.Submit(Go("D"), 1) == null, "a second practice dispatch is refused");
        }

        [Test]
        public static void TransitionTextMatchesTheScoredOpening()
        {
            ScenarioSpec cedar = FourRoundTests.Cedar4();
            Assert.Equal(cedar.RoundGrants[0], PracticeRun.ScoredOpeningPoints, "the scored game's first grant");
            Assert.Equal(cedar.TotalDays, PracticeRun.ScoredRounds, "rounds");
            Assert.Equal(cedar.Nodes.Count - 1, PracticeRun.ScoredSites, "sites without Camp");
            Assert.Equal(new RescueSimulation(cedar).ObservableSites().Count, PracticeRun.ScoredSitesInRange, "sites in range at the start");
            Assert.True(PracticeRun.Allowance == 4 && string.Join(",", cedar.RoundGrants) == "2,2,4,6" && cedar.CarryLimit == 2, "grants and carry limit under Help");
        }

        /// <summary>The training graph with a second round, so the real rule can be watched after each kind of action.</summary>
        private static RescueSimulation TwoRounds()
        {
            ScenarioSpec practice = Spec();
            var errors = new List<string>();
            var sites = practice.Nodes.Where(n => n.Id != ScenarioSpec.CampId).Select(n => new SiteOverride(n.Id, n.Difficulty, n.Survivors)).ToList();
            ScenarioSpec spec = StandardRun.Build(practice, new RunDefinition
            {
                RulesetId = "practice_range_fixture", RoundGrants = new[] { 4, 4 }, CarryLimit = 2, TelescopeVerification = true, Briefing = "Fixture.", Sites = sites,
                InitialEstimates = false,
            }, errors);
            Assert.True(spec != null && errors.Count == 0 && spec.TotalDays == 2, "two-round fixture builds: " + string.Join("; ", errors));
            return new RescueSimulation(spec);
        }

        private static string Range(RescueSimulation sim) => string.Join(",", sim.ObservableSites());

        [Test]
        public static void RangeExampleMatchesTheRealRule()
        {
            RescueSimulation sim = TwoRounds();
            PublicView view = sim.View();
            Assert.Equal("1,2,3", string.Join(",", RangeExample.Trail.Select(id => RangeExample.Steps(view, id))), "B, E and G from Camp");
            Assert.Equal("0,1,2", string.Join(",", RangeExample.Trail.Select(id => RangeExample.Steps(view, id, RangeExample.Reached))), "and beyond an imagined rescue at B");
            Assert.Equal("A,B,C,D,E,F", Range(sim), "the real opening range");
            Assert.Equal(Range(sim), string.Join(",", RangeExample.InRange(view)), "the first picture is the real opening range");
            string imagined = string.Join(",", RangeExample.InRange(view, RangeExample.Reached));
            Assert.Equal("A,C,D,E,F,G", imagined, "G comes in, B drops out, branch A is unchanged");
            Assert.True(!RangeExample.InRange(view).Contains(RangeExample.Answer) && RangeExample.Steps(view, "nowhere") == -1, "G is new; unknown sites are refused");
            Assert.Equal(TestRunner.Dump(sim.View()), TestRunner.Dump(view), "working out the example changes nothing public");

            // a draft: pricing B, or the long way to G, moves nothing
            Assert.True(view.Quote(new[] { "B" }).Total == 1 && view.Quote(new[] { "G" }).Total == 6, "draft prices");
            Assert.Equal("A,B,C,D,E,F", Range(sim), "a draft does not extend the range");

            // a look at B: information only
            Assert.Equal(ObservationError.None, sim.BeginObservation(0, "B"), "B can be observed");
            Assert.True(sim.CompleteObservation(0) && sim.SubmitReport(0, SightAnswer.Unsure) && sim.ReleaseObservations().NewDistinctSites == 1, "one new sighting");
            Assert.Equal("A,B,C,D,E,F", Range(sim), "a look does not extend the range");
            Assert.Equal(ObservationError.OutOfRange, sim.CheckObservable("G"), "G stays too far after a look at B");

            // the rescue itself: exactly the second picture, one round later
            Assert.NotNull(sim.Submit(Go("B"), 1), "a team reaches B");
            Assert.Equal(2, sim.Day, "next round");
            Assert.Equal(imagined, Range(sim), "the picture matches the range after a real dispatch");
            Assert.Equal(ObservationError.AlreadyReached, sim.CheckObservable("B"), "reached ground is not observed");
            Assert.True(sim.ObservedSitesInBranch("B") == 1 && sim.Scenario.VerificationThreshold("B") == 3 && !sim.IsBranchVerified("B"), "the visit adds no observation and the target stays 3");
        }

        [Test]
        public static void WhatCountsAsObserved()
        {
            RescueSimulation sim = TwoRounds();
            foreach (int p in new[] { 0, 1 }) Assert.True(sim.BeginObservation(p, "B") == ObservationError.None && sim.CompleteObservation(p) && sim.SubmitReport(p, SightAnswer.Unsure), "two looks at the same empty site");
            SupportFixtures.Lose(sim, 2);
            ObservationRelease first = sim.ReleaseObservations();
            Assert.True(first.Completed == 2 && first.NewDistinctSites == 1 && sim.View().Get("B").BranchSitesObserved == 1, "an empty site counts, once");
            Assert.NotNull(sim.Submit(Go(), 1), "no one is sent");
            Assert.True(sim.BeginObservation(0, "E") == ObservationError.None && sim.CompleteObservation(0) && sim.SubmitReport(0, 0) && sim.BeginObservation(2, "F") == ObservationError.None && sim.CompleteObservation(2) && sim.SubmitReport(2, 1), "other players, next round");
            sim.ReleaseObservations();
            Assert.True(sim.IsBranchVerified("B") && sim.View().Get("B").BranchEstimate == 2, "looks add up over players and rounds to more than half");
            int remaining = sim.View().Get("B").BranchRemaining.Value;
            Assert.NotNull(sim.Submit(Go("F"), 2), "a rescue at F");
            Assert.True(sim.View().Get("B").BranchEstimate == 2 && sim.View().Get("B").BranchRemaining == remaining - 1, "the confirmed total stays; the remaining count falls");
        }

        [Test]
        public static void ChangedTrainingMapIsRefused()
        {
            var errors = new List<string>();
            Assert.True(PracticeRun.Build(Scenarios.Cedar(), errors) == null && errors.Count > 0, "another map cannot stand in for the training graph");
        }

        [Test]
        public static void PracticeAsksForNoSupportAndLogsOnlyItsBoundaries()
        {
            string support = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.Support.cs");
            int practice = support.IndexOf("if (InPractice)"), payload = support.IndexOf("ReviewSupportSnapshot.Build(condition");
            Assert.True(practice > 0 && practice < support.IndexOf("if (session.Condition == 1)") && practice < payload, "practice returns before any condition or payload");
            string logging = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.Logging.cs");
            Assert.True(logging.Contains("\"session_start\", \"practice_start\", \"practice_complete\" }"), "practice may log only its start and completion");
        }
    }
}
