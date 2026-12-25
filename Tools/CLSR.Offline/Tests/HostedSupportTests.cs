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
    /// The hosted support path without Unity: address rules, route choice, reply checks and error codes, and whole
    /// games through the hosted Python service. OFFLINE integration: the real OpenAI adapter runs with a fake transport.
    /// </summary>
    public static class HostedSupportTests
    {
        private static readonly JsonSerializerOptions Fields = new JsonSerializerOptions { IncludeFields = true };

        [Test]
        public static void OnlyAPublicHttpsAddressIsAccepted()
        {
            foreach ((string given, string kept) in new[]
                { ("https://clsr-support.onrender.com", "https://clsr-support.onrender.com"), ("https://Support.School.org/", "https://support.school.org"), ("https://a.b.co:8443", "https://a.b.co:8443"), ("https://a.b.co:443", "https://a.b.co") })
                Assert.Equal(kept, HostedOrigin.Release(given, out _), given);
            foreach (string bad in new[]
            {
                null, "", " ", "support.school.org", "//support.school.org", "http://support.school.org", "HTTPS://support.school.org", "https:/support.school.org", "https:\\\\support.school.org",
                "https://support.school.org/v3", "https://support.school.org//", "https://support.school.org?x=1", "https://support.school.org#x", "https://me:pw@support.school.org", "https://support.school.org@evil.org",
                "https://support.school.org:0", "https://support.school.org:99999", "https://support.school.org:", "https://support.school.org\n", " https://support.school.org", "https://support..school.org", "https://-a.school.org", "https://support.school.org.",
                "https://localhost", "https://127.0.0.1", "https://10.0.0.4", "https://192.168.1.9:8788", "https://2130706433", "https://0x7f.1", "https://[::1]", "https://1.1.1.1", "https://intranet", "https://mac.local", "https://a.localhost", "https://db.internal",
                "https://support.example.invalid", "https://example.com", "https://support.example.com", "https://support.example", "https://a.test", "https://api.openai.com", "https://openai.com", "https://sch\u00f6ol.org", "ftp://support.school.org", "javascript:alert(1)",
            })
                Assert.True(HostedOrigin.Release(bad, out string why) == null && !string.IsNullOrEmpty(why), "refused: " + bad);
            Assert.True(HostedOrigin.Release("https://school-openai.com.org", out _) != null, "only OpenAI's own domain is refused by that rule");
            Assert.Equal("http://127.0.0.1:8790", HostedOrigin.Loopback("http://127.0.0.1:8790/", out _), "fixture");
            foreach (string bad in new[] { "http://127.0.0.1", "https://127.0.0.1:1", "http://support.school.org:80", "http://localhost.evil.org:80", "http://127.0.0.1:70000" })
                Assert.True(HostedOrigin.Loopback(bad, out _) == null, "fixture refused: " + bad);
        }

        [Test]
        public static void ARouteKeepsItsIntent()
        {
            SupportRoute hosted = SupportRoute.Hosted("https://support.school.org/");
            Assert.True(hosted.Provider == "openai" && hosted.SupportUrl == "https://support.school.org/v3/support" && hosted.EndUrl == "https://support.school.org/v3/support/end" && hosted.Problem == null && !hosted.IsFixture, "both exact addresses");
            foreach (string none in new[] { null, "", "http://127.0.0.1:8788", "https://support.example.invalid" })
            {
                SupportRoute broken = SupportRoute.Hosted(none);
                Assert.True(broken.Place == SupportPlace.Hosted && broken.Provider == "openai" && broken.SupportUrl == null && broken.EndUrl == null && broken.Problem == "support_unconfigured", "unconfigured stays hosted: " + none);
            }
            Assert.True(SupportRoute.Local("openai").SupportUrl == "http://127.0.0.1:8788/v3/support" && SupportRoute.Local("simulation").Provider == "simulation", "local service unchanged");
            Assert.True(SupportRoute.Local(null) == SupportRoute.Off && SupportRoute.Local("mock") == SupportRoute.Off && SupportRoute.Off.Provider == null && SupportRoute.Off.Problem == null, "off");
            Assert.True(SupportRoute.Fixture("https://support.school.org").SupportUrl == null, "a fixture never leaves this computer");
            Assert.True(typeof(SupportRoute).GetProperties().All(p => !p.CanWrite), "nothing changes a route");
        }

        [Test]
        public static void TheUnityFlowUsesTheRoute()
        {
            string flow = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.cs"), stage5 = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.Stage5.cs"),
                hosted = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.Hosted.cs"), support = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.Support.cs"), dev = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.ModeVerification.cs");
            Assert.True(Regex.Matches(flow + stage5 + hosted + support, @"127\.0\.0\.1").Count == 1 && support.Contains("http://127.0.0.1:8787/v1/support"), "only the v2 mock names a loopback address in the flow");
            Assert.True(!Regex.IsMatch(hosted, @"absoluteURL|PlayerPrefs|GetCommandLineArgs|SendMessage|DllImport|isDebugBuild"), "no page address, storage, argument or message decides the route");
            Assert.True(Regex.IsMatch(dev, @"StartPracticeSession\(false, SupportRoute\.Off\)"), "scripted starts stay offline");
            int neutral = support.IndexOf("session.Condition == 1"), practice = support.IndexOf("if (InPractice)"), send = support.IndexOf("StartStage5Support();"), web = support.IndexOf("if (WebPlayer)"), sample = support.IndexOf("BuildSampleMessage()");
            Assert.True(practice >= 0 && practice < neutral && neutral < send && send < web && web < sample, "practice and No AI return before any support; a web player never reaches the sample");
            Assert.True(!Regex.IsMatch(stage5, "Authorization|MockOnlyHeader|Cookie"), "no credential or mock header");
        }

        [Test]
        public static void ErrorCodesAreFiniteAndSharedWithTheService()
        {
            string python = TestRunner.Source("backend/stage5/web.py");
            string table = Regex.Match(python, @"CODES = \{(.*?)\n\}", RegexOptions.Singleline).Groups[1].Value;
            var hosted = Regex.Matches(table, "\"([a-z_]+)\": [0-9]+").Select(m => m.Groups[1].Value).ToHashSet();
            Assert.True(hosted.Count > 30 && hosted.IsSubsetOf(SupportFailure.ServiceCodes), "every hosted code is known to the game: " + string.Join(",", hosted.Except(SupportFailure.ServiceCodes)));
            Assert.Equal("local_only", string.Join(",", SupportFailure.ServiceCodes.Except(hosted)), "the private listener's own code");
            Assert.True(SupportFailure.ServiceCodes.All(code => ResearchFacts.Code(code) == code), "each fits the record unchanged");
            Assert.Equal("quota_exhausted", SupportFailure.Of("quota_exhausted", "ProtocolError", 429, false), "known");
            Assert.Equal("ProtocolError:502", SupportFailure.Of("<html>Ada wrote</html>", "ProtocolError", 502, false), "unknown words are dropped");
            Assert.Equal("ProtocolError:502", SupportFailure.Of(null, "ProtocolError", 502, false), "a proxy's page");
            Assert.Equal("client_timeout", SupportFailure.Of(null, "ConnectionError", 0, true), "timeout");
            Assert.Equal("connectionerror", ResearchFacts.Code(SupportFailure.Of(null, "ConnectionError", 0, false)), "network or CORS");
        }

        [Test]
        public static void FixturesComeFromTheRealSerializer()
        {
            ScenarioSpec spec = ObservationRunTests.Scored();
            Assert.Equal(SupportFixtures.Board(spec), TestRunner.Source(SupportFixtures.BoardFile), "public board of the hosted service (rewrite with: fixtures)");
            string requests = SupportFixtures.Requests(spec);
            Assert.Equal(requests, TestRunner.Source(SupportFixtures.RequestsFile), "requests of the Python tests (rewrite with: fixtures)");
            Assert.True(!Regex.IsMatch(TestRunner.Source(SupportFixtures.BoardFile), "surviv|people|total|rescued", RegexOptions.IgnoreCase), "no population data on the server");
        }

        [Test]
        public static void PlayerOrderNeverReachesTheRequest()
        {
            ScenarioSpec spec = ObservationRunTests.Scored();
            string Inputs(bool swapped)
            {
                var all = new List<string>();
                SupportFixtures.Run(spec, SupportFixtures.Plays[0], (history, sim) => all.Add(JsonDocument.Parse(SupportEnvelope.Build(history, StudyProtocol.DirectRecommendation, "openai", GameHistory.NewToken())).RootElement.GetProperty("input").GetRawText()), swapped);
                return string.Join("\n", all);
            }
            Assert.Equal(Inputs(false), Inputs(true), "the same three proposals from other players");
        }

        // ------------------------------------------------------------------ whole games through the hosted service
        private sealed class Service : IDisposable
        {
            private readonly Process process;
            public Service()
            {
                var start = new ProcessStartInfo("python3") { WorkingDirectory = TestRunner.RepoRoot, RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
                foreach (string arg in new[] { "-B", "backend/tests/hosted_support.py", "lines" }) start.ArgumentList.Add(arg);
                start.Environment.Remove("OPENAI_API_KEY"); // the fixture has its own dummy; nothing real is ever read
                start.Environment.Remove("CLSR_ALLOW_LIVE");
                process = Process.Start(start);
            }
            public (int status, int calls, string body) Ask(string json)
            {
                process.StandardInput.WriteLine(json);
                process.StandardInput.Flush();
                string line = process.StandardOutput.ReadLine();
                Assert.True(line != null, "the service answers");
                JsonElement reply = JsonDocument.Parse(line).RootElement;
                return (reply.GetProperty("status").GetInt32(), reply.GetProperty("calls").GetInt32(), reply.GetProperty("body").GetRawText());
            }
            public void Dispose() { process.StandardInput.Close(); process.WaitForExit(5000); process.Dispose(); }
        }

        private static Stage5Reply Parse(string body) => JsonSerializer.Deserialize<Stage5Reply>(body, Fields);

        [Test]
        public static void FourRoundsOfBothRolesPassTheWholePath() => WholePath("en");

        [Test]
        public static void AndInChinese()
        {
            Language chinese = Languages.SimplifiedChinese;
            try
            {
                Assert.True(Loc.Use(chinese, TestRunner.Source("Assets/Resources/" + chinese.Catalog + ".txt")), "the Chinese text loads");
                WholePath(chinese.Code);
            }
            finally { Loc.Use(Languages.English, null); }
        }

        private static void WholePath(string locale)
        {
            using var service = new Service();
            int calls = 0;
            foreach (SupportFixtures.Play play in SupportFixtures.Plays)
                foreach (string condition in new[] { StudyProtocol.DirectRecommendation, StudyProtocol.ConstructiveDissent })
                    SupportFixtures.Run(ObservationRunTests.Scored(), play, (history, sim) =>
                    {
                        int round = history.Current.Round;
                        string lockId = history.Current.LockId, request = GameHistory.NewToken(), where = play.Name + " " + condition + " " + round;
                        string json = SupportEnvelope.Build(history, condition, "openai", request, locale);
                        (int status, int made, string body) = service.Ask(json);
                        Assert.True(status == 200 && made == ++calls, where + ": one attempt for this lock, " + body);
                        Assert.True(service.Ask(json) is var again && again.status == 200 && again.calls == calls && again.body == body, where + ": a replay is the same answer and no new attempt");
                        Assert.True(service.Ask(json.Replace(lockId, GameHistory.NewToken())) is var other && other.status == 409 && other.calls == calls, where + ": another lock for this round buys nothing");

                        string Check(Stage5Reply r, string p = "openai") => SupportReplyCheck.Problem(r, history, p, condition, request, lockId, round, sim.View(), SiteNames.Cedar, locale);
                        Stage5Reply reply = Parse(body);
                        Assert.Null(Check(reply), where + " is shown");
                        Assert.True(reply.model == "gpt-5.4-mini" && reply.usage.reported && reply.usage.cached_input_tokens == 1000 && reply.usage.input_tokens == 1500, where + ": model and usage");
                        Refused(reply, condition, r => Check(r), where, body);
                        history.Pin(reply.prompt_version, reply.model);
                        history.NoteIntervention(round, "openai", "shown", null);
                        history.NoteSelection(reply.question_id, reply.phrasing_id, reply.plan_id, reply.reason_id, reply.limit_id);
                        Stage5Reply later = Parse(body);
                        later.model = "gpt-5.4-mini-2026-03-17";
                        Assert.Equal("version_changed", Check(later), where + ": the model is pinned");
                        if (Environment.GetEnvironmentVariable("CLSR_SHOW") == "1") Console.WriteLine(where + ": " + reply.Shown);
                    });
            Assert.Equal(16, calls, "four attempts per healthy four-round game");
        }

        /// <summary>Every way a reply can be wrong is refused with a code.</summary>
        private static void Refused(Stage5Reply good, string condition, Func<Stage5Reply, string> check, string where, string body)
        {
            void Expect(string code, Action<Stage5Reply> damage)
            {
                Stage5Reply bad = Parse(body);
                damage(bad);
                Assert.Equal(code, check(bad), where);
            }
            Assert.Equal("invalid_reply", check(null), where);
            Expect("mismatched_reply", r => r.version = "rescue-support-v2");
            Expect("mismatched_reply", r => r.game = GameHistory.NewToken());
            Expect("mismatched_reply", r => r.request_id = GameHistory.NewToken());
            Expect("mismatched_reply", r => r.lock_id = GameHistory.NewToken());
            Expect("mismatched_reply", r => r.round++);
            Expect("mismatched_reply", r => r.condition = condition == StudyProtocol.DirectRecommendation ? StudyProtocol.ConstructiveDissent : StudyProtocol.DirectRecommendation);
            Expect("provider_mismatch", r => r.provider = "simulation");
            Expect("unlabelled_reply", r => r.model = null);
            Expect("unlabelled_reply", r => r.prompt_version = "");
            Expect("catalog_mismatch", r => r.catalog_version = null);
            Expect("catalog_mismatch", r => r.catalog_version = "cedar-catalog-1");
            Expect("locale_mismatch", r => r.locale = good.locale == "en" ? "zh-Hans" : "en");
            Expect(good.locale == "en" ? "invalid_message" : "invalid_translation", r => r.display_message += " Go to A1.");
            Expect("invalid_message", r => r.display_message = "");
            Expect("invalid_message", r => r.message = " ");
            Expect("invalid_message", r => r.message += "<b>");
            Expect("invalid_message", r => r.message = r.message.PadRight(361, 'x'));
            if (condition == StudyProtocol.ConstructiveDissent)
            {
                Expect("invalid_question", r => r.message = "Send a team to D3.");
                Expect("invalid_question", r => r.question_id = null);
                Expect("invalid_question", r => r.targets = new[] { "D2" });
                return;
            }
            Expect("invalid_recommendation", r => r.message = "What would change your mind?");
            Expect("invalid_recommendation", r => r.cost++);
            Expect("invalid_recommendation", r => r.reason_id = "");
            Expect("invalid_recommendation", r => r.targets = new[] { "N1" });               // an internal ID is not a label
            Expect("invalid_recommendation", r => { r.targets = new[] { "Z9" }; r.cost = 0; });
            Expect("invalid_recommendation", r => { r.targets = new[] { "A4", "B4", "C5", "D3" }; r.cost = 20; }); // not affordable
            if (good.targets.Length > 0) Expect("invalid_recommendation", r => r.targets = r.targets.Append(r.targets[0]).ToArray());
        }

        [Test]
        public static void ARecommendationUsesEachLabelOnce()
        {
            // the label C1 is internal R1, and the label D1 is internal C1: translated once, never twice
            Assert.Equal("R1,C1", string.Join(",", SupportReplyCheck.Targets(new Stage5Reply { targets = new[] { "C1", "D1" } }, SiteNames.Cedar)), "labels to IDs");
            SupportFixtures.Run(ObservationRunTests.Scored(), SupportFixtures.Plays[0], (history, sim) =>
            {
                if (history.Current.Round != 2) return; // D1 and D2 were reached in round 1; C1 was not
                Stage5Reply Reply(string label, int cost) => new Stage5Reply { version = SupportEnvelope.Version, game = history.Token, request_id = "r", lock_id = history.Current.LockId, round = 2, condition = StudyProtocol.DirectRecommendation, provider = "openai",
                    model = "m", prompt_version = "p", catalog_version = "cedar-catalog-2", message = "I recommend " + label + ".", plan_id = "p1", reason_id = "r", limit_id = "l", targets = new[] { label }, cost = cost };
                string Check(Stage5Reply reply) => SupportReplyCheck.Problem(reply, history, "openai", StudyProtocol.DirectRecommendation, "r", history.Current.LockId, 2, sim.View(), SiteNames.Cedar);
                Assert.Null(Check(Reply("C1", 1)), "C1 costs 1 and is new");
                Assert.Equal("invalid_recommendation", Check(Reply("D1", 0)), "D1 is already reached");
            });
        }
    }
}
