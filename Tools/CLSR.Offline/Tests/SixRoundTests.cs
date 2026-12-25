using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using CLSR.Simulation;

namespace CLSR.Offline.Tests
{
    /// <summary>The six-round Cedar Valley run: shared-path pricing, round grants and split reports.</summary>
    public static class SixRoundTests
    {
        public static ScenarioSpec Cedar6() =>
            ScenarioAssetLoader.LoadSixRound(Path.Combine(TestRunner.RepoRoot, "Assets", "Scenario Data", "S3_CedarValley.asset"));

        private static List<Leg> Go(params string[] targets) => targets.Select(t => new Leg(t, 0)).ToList();

        private static DayOutcome Commit(RescueSimulation sim, params string[] targets)
        {
            if (sim.HasPendingBranchReports) sim.AcknowledgeBranchReports();
            DayOutcome outcome = sim.Submit(Go(targets));
            Assert.NotNull(outcome, "plan " + string.Join("+", targets) + " accepted");
            return outcome;
        }

        [Test]
        public static void FrontierLabelsFollowCommittedVisits()
        {
            var sim = new RescueSimulation(Cedar6());
            string Labels() => string.Join(",", sim.Scenario.Nodes
                .Where(n => sim.FrontierSiteCost(n.Id).HasValue).Select(n => n.Id).OrderBy(id => id));

            Assert.Equal("C1,N1,R1,W1", Labels(), "start with just camp's neighbors");
            sim.View().Quote(new[] { "W2" });
            Assert.Equal("C1,N1,R1,W1", Labels(), "previewing a route reveals no new labels");
            Commit(sim, "W2");
            Assert.Equal("C1,N1,R1,W3,W4", Labels(), "show both forks and the other camp neighbors");
            Assert.Equal<int?>(1, sim.FrontierSiteCost("W3"), "W3 site price");
            Assert.Equal<int?>(2, sim.FrontierSiteCost("W4"), "W4 site price");
            Commit(sim, "W3");
            Assert.Equal("C1,N1,R1,W4", Labels(), "the unpaid sibling stays labeled");
        }

        [Test]
        public static void SixRoundRunKeepsTheTerrainAndDropsTheCache()
        {
            ScenarioSpec legacy = Scenarios.Cedar();
            ScenarioSpec spec = Cedar6();
            Assert.NotNull(spec, "six-round run defined");
            Assert.Equal(0, spec.Validate().Count, "valid: " + string.Join("; ", spec.Validate()));
            Assert.True(spec.SharedPathPricing, "shared pricing");
            Assert.Equal("4,2,2,2,2,2", string.Join(",", spec.RoundGrants), "grant table");
            Assert.Equal(6, spec.TotalDays, "six rounds");
            Assert.Equal(legacy.Nodes.Count, spec.Nodes.Count, "same sites");
            foreach (NodeSpec node in legacy.Nodes)
            {
                NodeSpec revised = spec.Get(node.Id);
                Assert.Equal(node.ParentId, revised.ParentId, node.Id + " trail");
                Assert.Equal(node.Difficulty, revised.Difficulty, node.Id + " cost");
                Assert.Equal(node.Survivors, revised.Survivors, node.Id + " survivors");
                Assert.Equal(0, revised.CacheReward, node.Id + " no reward");
            }
            Assert.Equal(21, spec.TotalSurvivors, "survivors");
            Assert.True(spec.IsLeaf("N3") && spec.PathFromCamp("N3").Count == 3, "N3 stays a searchable destination");
            Assert.Equal(5, legacy.Get("N3").CacheReward, "legacy/v16 rules keep their cache");

            string publicText = spec.Briefing + " " + string.Join(" ", spec.Branches.Select(b => b.Note)) + " " +
                string.Join(" ", spec.Reports.Select(r => r.Message));
            foreach (string promise in new[] { "cache", "storage", "supply camp", "+5", "grants +", "delivery", "daily", "per day" })
                Assert.True(publicText.IndexOf(promise, StringComparison.OrdinalIgnoreCase) < 0, "public text mentions " + promise);

            Assert.Equal(4, spec.FindBranch("N1").ReportedSurvivors, "North Ridge 4");
            Assert.Equal(5, spec.FindBranch("W1").ReportedSurvivors, "West Woods 5");
            Assert.Equal(6, spec.FindBranch("R1").ReportedSurvivors, "River Road 6");
            Assert.Equal(1, spec.FindBranch("C1").ReportedSurvivors, "Cliff Pass 1");
            Assert.Equal(2, spec.Reports.Count, "two separate corrections");
            IntelReportSpec river = spec.Reports.Single(r => r.AfterDay == 1);
            IntelReportSpec cliff = spec.Reports.Single(r => r.AfterDay == 3);
            Assert.Equal("R1=4", string.Join(",", river.Revisions.Select(r => r.RootId + "=" + r.ReportedSurvivors)), "round 1 correction");
            Assert.Equal("C1=7", string.Join(",", cliff.Revisions.Select(r => r.RootId + "=" + r.ReportedSurvivors)), "round 3 correction");
            Assert.True(river.Message.IndexOf("Cliff", StringComparison.OrdinalIgnoreCase) < 0 &&
                river.Message.IndexOf("upper pass", StringComparison.OrdinalIgnoreCase) < 0, "first report does not disclose the Cliff Pass finding");
        }

        [Test]
        public static void WestWoodsReferenceQuotes()
        {
            var sim = new RescueSimulation(Cedar6());
            PublicView view = sim.View();
            Assert.Equal(2, view.StandalonePrice("W2"), "shared approach Camp→W1→W2");
            Assert.Equal(3, view.StandalonePrice("W3"), "W3 alone");
            Assert.Equal(4, view.StandalonePrice("W4"), "W4 alone");
            Assert.Equal(5, view.Quote(new[] { "W3", "W4" }).Total, "both");
            Assert.Equal(5, view.Quote(new[] { "W4", "W3" }).Total, "both, reversed");
            Assert.Equal(5, sim.Quote(new[] { "W4", "W3" }).Total, "simulation agrees with the view");
            Assert.Equal(2, view.MarginalPrice(new[] { "W3" }, "W4"), "Add for 2 points with W3 drafted");
            Assert.Equal(0, view.MarginalPrice(new[] { "W3" }, "W3"), "already in the draft");
            Assert.Equal(1, view.StandalonePrice("N1"), "first-level site");

            // Drafts are not visits: removing W3 from a W3+W4 draft prices W4 alone, map still unexplored.
            Assert.Equal(4, view.Quote(new[] { "W4" }).Total, "W4 after removing W3 from the draft");
            Assert.True(sim.View().Nodes.All(n => n.Discovery == NodeDiscovery.Unexplored), "map unexplored");

            Commit(sim, "W3");
            Assert.Equal(2, sim.View().StandalonePrice("W4"), "W4 after W3 was reached");
            Assert.Equal(0, sim.View().StandalonePrice("W3"), "reached destination shows 0");
            Assert.Equal(0, sim.View().StandalonePrice("W2"), "reached junction shows 0");
        }

        [Test]
        public static void BranchAveragesUseCommittedVisits()
        {
            var sim = new RescueSimulation(Cedar6());
            Assert.Equal("2 destinations left · average 3.5 points.", sim.View().Outlook("W1").Text, "fresh West Woods");
            Assert.Equal("1 destination left · 3 points.", sim.View().Outlook("C1").Text, "Cliff Pass");
            Assert.Equal("2 destinations left · average 4 points.", sim.View().Outlook("R1").Text, "River Road R3 (3) + R5 (5)");
            Commit(sim, "W3");
            Assert.Equal("1 destination left · 2 points.", sim.View().Outlook("W1").Text, "after reaching W3");
            Commit(sim, "W4");
            Assert.Equal("All destinations reached.", sim.View().Outlook("W1").Text, "after both leaves");
            Assert.Equal("2.4 points", RoutePricing.FormatPoints(7 / 3.0 + .05), "one decimal at most");
            Assert.Equal("1 point", RoutePricing.FormatPoints(1.0), "singular");
        }

        [Test]
        public static void BankingAndThreeDispatchesAtSharedPrice()
        {
            var sim = new RescueSimulation(Cedar6());
            Assert.Equal(4, sim.Pool, "round 1 opens with 4");
            DayOutcome skip = Commit(sim);
            Assert.Equal(0, skip.PointsSpent, "empty plan spends nothing");
            Assert.Equal(2, sim.Day, "empty plan advances the round");
            Assert.Equal(6, sim.Pool, "round 2 opens with 6");

            // Standalone prices 3 + 4 + 1 = 8 exceed the balance; the joint plan costs exactly 6.
            DayOutcome round2 = Commit(sim, "W3", "W4", "N1");
            Assert.Equal(6, round2.PointsSpent, "shared-path charge");
            Assert.Equal(0, round2.BalanceAfterDispatch, "spent the whole balance (above the old cap)");
            Assert.Equal(3, round2.Expeditions.Count, "three dispatches");
            Assert.True(round2.Expeditions.All(e => e.ReachedTarget), "all resolve");
            Assert.Equal(5, round2.Rescued, "W2 2 + W3 1 + W4 2");
            Assert.Equal(6, round2.Expeditions.Sum(e => e.Points), "attributed shares sum to the charge");
            Assert.Equal(3, sim.Day, "round 3");
            Assert.Equal(2, sim.Pool, "round 3 starts with 2");
        }

        [Test]
        public static void OverBudgetPlanIsRejectedWithoutSideEffects()
        {
            foreach (bool reversed in new[] { false, true })
            {
                var sim = new RescueSimulation(Cedar6());
                string[] draft = reversed ? new[] { "W4", "W3" } : new[] { "W3", "W4" };
                PublicView view = sim.View();
                Assert.Equal(5, view.Quote(draft).Total, "draft total");
                Assert.Equal(1, view.Quote(draft).Total - view.Pool, "1-point shortfall");
                Assert.Equal(PlanError.OverPool, sim.Validate(Go(draft)), "too expensive");
                string before = TestRunner.Dump(sim.View());
                Assert.Null(sim.Submit(Go(draft)), "rejected");
                Assert.Equal(before, TestRunner.Dump(sim.View()), "rejected plan changes nothing");
                Assert.Equal(1, sim.Day, "no time passes");
                Assert.Equal(0, sim.TotalRescued, "no rescues");

                DayOutcome outcome = Commit(sim, "W4");
                Assert.Equal(4, outcome.PointsSpent, "W4 alone");
                Assert.Equal(1, sim.View().StandalonePrice("W3"), "W3 then costs 1");
            }
        }

        [Test]
        public static void SavingEveryRoundFollowsTheGrantTableAndReportSchedule()
        {
            var sim = new RescueSimulation(Cedar6());
            int[] opening = { 4, 6, 8, 10, 12, 14 };
            for (int round = 1; round <= 6; round++)
            {
                Assert.Equal(round, sim.Day, "round");
                Assert.Equal(opening[round - 1], sim.Pool, "opening balance round " + round);
                PublicView view = sim.View();
                Assert.Equal(round >= 2 ? 4 : 6, view.Get("R1").BranchEstimate, "River Road estimate in round " + round);
                Assert.Equal(round >= 4 ? 7 : 1, view.Get("C1").BranchEstimate, "Cliff Pass estimate in round " + round);
                Assert.Equal(round >= 4 ? 2 : round >= 2 ? 1 : 0, view.ReleasedReports.Count, "released reports in round " + round);
                DayOutcome outcome = sim.Submit(Go());
                Assert.NotNull(outcome, "empty plan round " + round);
                Assert.Equal(round == 1 || round == 3, outcome.BranchReportsPending, "report pending after round " + round);
                if (round == 1)
                {
                    string message = string.Join(" ", sim.PendingBranchReportMessages());
                    Assert.True(message.Contains("River Road: 6 → 4") && !message.Contains("Cliff"), "first report alone: " + message);
                    Assert.Equal(PlanError.PendingBranchReports, sim.Validate(Go()), "planning waits for acknowledgment");
                }
                if (round == 3)
                    Assert.True(string.Join(" ", sim.PendingBranchReportMessages()).Contains("Cliff Pass: 1 → 7"), "second report");
                if (sim.HasPendingBranchReports) sim.AcknowledgeBranchReports();
                Assert.Equal(round == 6 ? 0 : 2, outcome.PointsGranted, "grant after round " + round);
            }
            Assert.True(sim.GameOver, "ends after the sixth result");
            Assert.Equal(14, sim.Pool, "ends with 14 points");
            Assert.Equal(14, sim.PointsGranted, "no seventh grant");
            Assert.Equal(2, sim.ReleasedReports.Count, "each update once");
            Assert.Null(sim.Submit(Go()), "nothing after the last round");

            sim.Reset();
            Assert.Equal(1, sim.Day, "fresh run round 1");
            Assert.Equal(4, sim.Pool, "fresh run 4 points");
            Assert.Equal(0, sim.ReleasedReports.Count, "fresh run reports");
            Assert.Equal(1, sim.View().Get("C1").BranchEstimate, "fresh estimates");
            Assert.True(sim.View().Nodes.All(n => !n.IsReached), "no previously reached sites");
        }

        [Test]
        public static void RevisitsCostNothingAndRescueNoOne()
        {
            var sim = new RescueSimulation(Cedar6());
            Commit(sim, "C2");
            int rescued = sim.TotalRescued;
            DayOutcome again = Commit(sim, "C2");
            Assert.Equal(0, again.PointsSpent, "revisit spend");
            Assert.Equal(0, again.Rescued, "no repeat rescue");
            Assert.True(again.Expeditions[0].Revisit && again.NewSites.Count == 0, "no new discovery");
            Assert.Equal(rescued, sim.TotalRescued, "total unchanged");
            Assert.Equal(4 - 2 + 2 - 0 + 2, sim.Pool, "balance carried");
        }

        [Test]
        public static void JointResultDoesNotDependOnRouteOrder()
        {
            string[] routes = { "R5", "R3", "C2", "R4" };   // River Road 6 (shared R1, R2, R4) + Cliff 2 = 8
            string reference = null;
            foreach (var order in new[] { routes, routes.Reverse().ToArray(), new[] { "R4", "C2", "R5", "R3" } })
            {
                var sim = new RescueSimulation(Cedar6());
                Commit(sim);                       // bank to 6
                Commit(sim);                       // bank to 8
                PublicView view = sim.View();
                RouteQuote quote = view.Quote(order);
                List<Leg> priced = view.PricedPlan(order);
                DayOutcome outcome = Commit(sim, order);
                Assert.Equal(quote.Total, outcome.PointsSpent, "charge equals quote");
                Assert.Equal(string.Join(",", priced), string.Join(",", outcome.Expeditions.Select(e => new Leg(e.Target, e.Points))), "preview shares");
                string summary = outcome.PointsSpent + "|" + outcome.Rescued + "|" + string.Join(",", outcome.NewSites.OrderBy(s => s)) + "|" +
                    string.Join(",", outcome.Expeditions.Select(e => e.Target + ":" + e.Points + ":" + e.Rescued)) + "|" + TestRunner.Dump(sim.View());
                reference ??= summary;
                Assert.Equal(reference, summary, "same result for order " + string.Join(",", order));
            }
        }

        [Test]
        public static void DuplicateConfirmationCannotAdvanceAnotherRound()
        {
            var sim = new RescueSimulation(Cedar6());
            int round = sim.Day;
            Assert.NotNull(sim.Submit(Go("N1"), round), "first confirmation");
            Assert.Null(sim.Submit(Go("N1"), round), "second confirmation of the same round");
            Assert.Null(sim.Submit(Go(), round), "an empty re-confirmation is refused too");
            Assert.Equal(2, sim.Day, "one round advanced");
            Assert.Equal(4 - 1 + 2, sim.Pool, "one charge, one grant");
            sim.AcknowledgeBranchReports();
            Assert.Equal(PlanError.DuplicateTarget, sim.Validate(Go("W3", "W3")), "same destination twice");
            Assert.Equal(PlanError.UnknownTarget, sim.Validate(Go("Camp")), "camp is not a destination");
        }

        [Test]
        public static void SupportRequestCarriesRouteQuotesAndTheReportSchedule()
        {
            var sim = new RescueSimulation(Cedar6());
            Commit(sim);                           // round 1: save
            sim.AcknowledgeBranchReports();
            var judgments = new List<SupportJudgment>
            {
                new SupportJudgment { Branch = "W1", Reason = "access", Plan = Go("W3", "W4") },
                new SupportJudgment { Branch = "N1", Reason = "logistics", Plan = Go("N3") },
                new SupportJudgment { Plan = Go() },
            };
            List<Leg> provisional = Go("W3", "W4", "N1");   // standalone 3+4+1 = 8 > 6, joint 6
            string round2 = SupportSnapshot.Build(StudyProtocol.DirectRecommendation, sim.View(), provisional, judgments);
            string dissent = SupportSnapshot.Build(StudyProtocol.ConstructiveDissent, sim.View(), provisional, judgments);
            Assert.Equal(round2.Replace(StudyProtocol.DirectRecommendation, "X"), dissent.Replace(StudyProtocol.ConstructiveDissent, "X"),
                "route quotes identical in every condition");
            using (JsonDocument json = JsonDocument.Parse(round2))
            {
                JsonElement context = json.RootElement.GetProperty("context");
                Assert.Equal(6, context.GetProperty("points_available").GetInt32(), "balance");
                Assert.Equal(6, context.GetProperty("provisional_plan_cost").GetInt32(), "joint plan cost");
                Assert.Equal("2,2,2,2", string.Join(",", context.GetProperty("upcoming_grants").EnumerateArray().Select(e => e.GetInt32())), "grants ahead");
                JsonElement Site(string id) => context.GetProperty("sites").EnumerateArray().First(s => s.GetProperty("id").GetString() == id);
                Assert.Equal(1, Site("C1").GetProperty("branch_estimate").GetInt32(), "round 2 still sees Cliff Pass at 1");
                Assert.Equal(4, Site("R1").GetProperty("branch_estimate").GetInt32(), "River Road corrected");
                Assert.Equal(4, Site("W4").GetProperty("route_quote").GetInt32(), "standalone quote");
                Assert.Equal(3.5, Site("W1").GetProperty("average_remaining_quote").GetDouble(), "branch average");
                Assert.Equal(JsonValueKind.Null, Site("C3").GetProperty("known_remaining_here").ValueKind, "unrevealed count");
                Assert.True(!round2.Contains("missed a group") && !round2.Contains("1 → 7"), "future report text withheld");
                Assert.Equal("W3,W4,N1", string.Join(",", context.GetProperty("provisional_plan").EnumerateArray()
                    .Select(e => e.GetProperty("target").GetString())), "destination list");
            }
            Validate(round2);

            Commit(sim);                           // round 2 → 3
            Commit(sim);                           // round 3 → 4, Cliff report pending
            sim.AcknowledgeBranchReports();
            string round4 = SupportSnapshot.Build(StudyProtocol.DirectRecommendation, sim.View(), Go("C3"), judgments);
            using (JsonDocument json = JsonDocument.Parse(round4))
            {
                var c1 = json.RootElement.GetProperty("context").GetProperty("sites").EnumerateArray()
                    .First(s => s.GetProperty("id").GetString() == "C1");
                Assert.Equal(7, c1.GetProperty("branch_estimate").GetInt32(), "round 4 sees the correction");
                Assert.Equal(2, json.RootElement.GetProperty("context").GetProperty("released_route_reports").GetArrayLength(), "both reports");
            }
            Validate(round4);
        }

        [Test]
        public static void HiddenSurvivorsNeverChangeTheSharedViewOrPayload()
        {
            ScenarioSpec spec = Cedar6();
            var nodes = spec.Nodes.Select(n => new NodeSpec(n.Id, n.ParentId, n.Depth, n.Difficulty,
                n.Id == "R3" ? 0 : n.Id == "R4" ? 2 : n.Id == "N4" ? 0 : n.Survivors, 0)).ToList();
            var altered = new ScenarioSpec(spec.Name, spec.TotalDays, spec.TotalPoints, spec.DailyCap, spec.MaxExpeditions,
                spec.Briefing, nodes, spec.Branches, spec.Reports, spec.CumulativeCosts, spec.RoundGrants);
            var a = new RescueSimulation(spec);
            var b = new RescueSimulation(altered);
            foreach (string[] plan in new[] { new[] { "W2" }, new[] { "R2", "C1" } })
            {
                Assert.Equal(TestRunner.Dump(a.View()), TestRunner.Dump(b.View()), "views before " + string.Join(",", plan));
                Assert.Equal(SupportSnapshot.Build(StudyProtocol.DirectRecommendation, a.View(), Go(plan), null),
                    SupportSnapshot.Build(StudyProtocol.DirectRecommendation, b.View(), Go(plan), null), "payload");
                Commit(a, plan);
                Commit(b, plan);
            }
        }

        /// <summary>
        /// The Unity support harness (backend/tests/run_unity_harness.py) plays this exact sequence in a
        /// project copy. Running its snapshot assertions on the same requests built here keeps the
        /// harness expectations in step with the C# rules even where Unity cannot be launched.
        /// </summary>
        [Test]
        public static void ArchivedSnapshotsStillPassTheBackendContract()
        {
            var sim = new RescueSimulation(Cedar6());
            var judgments = new List<SupportJudgment>
            {
                new SupportJudgment { Branch = "W1", Reason = "access", Plan = Go("W3", "W4") },
                new SupportJudgment { Branch = "N1", Reason = "branch_count", Plan = Go("N3") },
                new SupportJudgment { Plan = Go() },
            };
            var log = new System.Text.StringBuilder();
            void Emit(string label, string condition, List<Leg> plan) => log.Append("CLSR_SNAPSHOT ").Append(label).Append(' ')
                .Append(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                    SupportSnapshot.Build(condition, sim.View(), plan, judgments)))).Append('\n');
            Emit("day1", StudyProtocol.DirectRecommendation, Go("W4"));
            Assert.NotNull(sim.Submit(Go(), 1), "round 1 saved");
            Emit("pending", StudyProtocol.DirectRecommendation, Go());
            sim.AcknowledgeBranchReports();
            Emit("day2", StudyProtocol.DirectRecommendation, Go("W3", "W4", "N1"));
            Assert.NotNull(sim.Submit(Go("W3", "W4", "N1"), 2), "three dispatches");
            Assert.NotNull(sim.Submit(Go(), 3), "round 3 saved");
            sim.AcknowledgeBranchReports();
            Emit("day4", StudyProtocol.ConstructiveDissent, Go());
            sim.Reset();
            Emit("reset", StudyProtocol.DirectRecommendation, Go());

            // The Unity harness now checks the four-round standard run (FourRoundTests); the archived
            // six-round payloads must still satisfy the backend contract.
            string script = "import sys, json, base64; from backend.support import validate_request; " +
                "[validate_request(json.loads(base64.b64decode(l.split()[2]))) for l in sys.stdin.read().splitlines() if l.startswith('CLSR_SNAPSHOT ')]; print('ok')";
            try
            {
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
                Assert.True(output.Trim() == "ok", "harness snapshot checks failed: " + output);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Console.WriteLine("      (python3 not found; harness cross-check skipped)");
            }
        }

        /// <summary>The backend's own validator must accept the C# request.</summary>
        private static void Validate(string payload)
        {
            string script = "import json,sys; from backend.support import validate_request; validate_request(json.load(sys.stdin)); print('ok')";
            try
            {
                var start = new ProcessStartInfo("python3", "-B -c \"" + script + "\"")
                {
                    WorkingDirectory = TestRunner.RepoRoot,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                using Process process = Process.Start(start);
                process.StandardInput.Write(payload);
                process.StandardInput.Close();
                string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                process.WaitForExit(20000);
                Assert.True(output.Trim() == "ok", "backend validator rejected shared payload: " + output);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Console.WriteLine("      (python3 not found; backend cross-check skipped)");
            }
        }
    }
}
