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
    /// unknown branch totals, player labels, private notes and the support requests built from it.
    /// </summary>
    public static class ObservationRunTests
    {
        private static string AssetPath => Path.Combine(TestRunner.RepoRoot, "Assets", "Scenario Data", "S3_CedarValley.asset");
        private static string PresetPath => Path.Combine(TestRunner.RepoRoot, "Tools", "MapBalance", "CedarFour", "V3", "preset.json");

        public static ScenarioSpec Scored()
        {
            var errors = new List<string>();
            ScenarioSpec spec = ScenarioAssetLoader.LoadScored(AssetPath, errors);
            Assert.True(spec != null && errors.Count == 0, "scored run builds: " + string.Join("; ", errors));
            return spec;
        }

        private static List<Leg> Go(params string[] shown) => shown.Select(label => new Leg(SiteNames.Cedar.Id(label), 0)).ToList();

        private static ObservationRelease Look(RescueSimulation sim, params string[] shown)
        {
            for (int p = 0; p < 3; p++)
            {
                if (p >= shown.Length || shown[p] == null) { sim.SkipObservation(p); continue; }
                Assert.Equal(ObservationError.None, sim.BeginObservation(p, SiteNames.Cedar.Id(shown[p])), "look at " + shown[p]);
                Assert.True(sim.CompleteObservation(p), "look completes");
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
            Assert.Equal(StudyProtocol.StandardRuleset, spec.RulesetId, "the ruleset every record names");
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
                Assert.True(sim.BeginObservation(p, "W2") == ObservationError.None && sim.CompleteObservation(p), "B2 again");
                Assert.True(sim.View().Nodes.All(n => !n.ObservedByTeam && n.BranchSitesObserved == 0), "nothing public before the release");
            }
            sim.ReleaseObservations();
            PublicView view = sim.View();
            Assert.Equal("W2", string.Join(",", view.Nodes.Where(n => n.ObservedByTeam).Select(n => n.Id)), "one mark");
            Assert.True(view.Get("W1").BranchSitesObserved == 1 && view.Get("W1").BranchObservationsNeeded == 3 && !view.Get("W1").BranchVerified, "1/3");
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

        [Test]
        public static void NotesBelongToOnePlayer()
        {
            var notes = new PlayerNotes();
            notes.Set(0, "W3", 0);
            notes.Set(1, "W3", 3);
            Assert.True(notes.Get(0, "W3") == 0 && notes.Get(1, "W3") == 3 && notes.Get(2, "W3") == null, "each player has their own number, and zero is one");
            notes.Set(1, "W3", 100);
            notes.Set(1, "W3", -1);
            notes.Set(7, "W3", 1);
            Assert.True(notes.Get(1, "W3") == 3 && notes.Get(7, "W3") == null, "nothing else is accepted");
            notes.Set(0, "W3", null);
            Assert.True(notes.Get(0, "W3") == null && notes.Get(1, "W3") == 3, "clearing one leaves the other");
            notes.Reset();
            Assert.True(notes.Get(1, "W3") == null, "reset");
            // the store has one reader: the note screen itself
            foreach (string path in Directory.GetFiles(Path.Combine(TestRunner.RepoRoot, "Assets/Scripts"), "*.cs", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(path), source = File.ReadAllText(path);
                if (name == "PlayerNotes.cs" || name == "ReviewStudyFlow.Notes.cs" || name == "ReviewStudyFlow.ModeVerification.cs" || /* Editor-only check hooks */ path.Contains(Path.DirectorySeparatorChar + "Dev" + Path.DirectorySeparatorChar)) continue;
                Assert.True(!Regex.IsMatch(source, @"PlayerNotes\b|notes\.(Get|Set)\("), name + " does not read notes");
            }
            string screen = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.Notes.cs");
            Assert.True(!Regex.IsMatch(screen, @"\b(LogEvent|Record|Capture|CountRemaining|Debug\.)"), "the note screen records and compares nothing");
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
                Look(sim, looks[r]);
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
                Assert.True(!Regex.IsMatch(json, "note\"|sight|telescope|player|scoped|figures", RegexOptions.IgnoreCase) || snapshots.Contains(json), "nothing private");
            }
            JsonElement first = JsonDocument.Parse(requests[0].json).RootElement.GetProperty("input");
            Assert.True(first.GetProperty("board").GetProperty("branches").EnumerateArray().All(b => b.GetProperty("estimate").ValueKind == JsonValueKind.Null), "no starting estimate");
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
from backend.stage5.choices import Analysis
from backend.stage5.contract import SupportRequest
from backend.stage5.prompt import model_input
from backend.support import build_mock_response
data = json.load(sys.stdin)
services = {c: SupportService(SimulationProvider()) for c in ('direct_recommendation', 'constructive_dissent')}
for raw in data['requests']:
    status, body = services[raw['condition']].answer(raw)
    assert status == 200, (raw['round'], body)
    assert body['prompt_version'] == 'cedar-v3.rules-2.roles-1.schema-2.cedar-catalog-2'
    assert ' LP' not in body['message'] and 'stimate' not in body['message'], body['message']
    seen = json.dumps(model_input(Analysis(SupportRequest(raw))))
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
