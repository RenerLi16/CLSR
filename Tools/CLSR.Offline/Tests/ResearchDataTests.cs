using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CLSR.Presentation;
using CLSR.Simulation;

namespace CLSR.Offline.Tests
{
    /// <summary>The questionnaire against its specification document.</summary>
    public static class QuestionnaireTests
    {
        internal static string[][] Table(string file, string firstHeader)
        {
            string[] lines = TestRunner.Source(file).Split('\n');
            int at = Array.FindIndex(lines, l => l.StartsWith("| " + firstHeader + " |"));
            Assert.True(at >= 0, file + " has a table starting with " + firstHeader);
            return lines.Skip(at + 2).TakeWhile(l => l.StartsWith("|"))
                .Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray()).ToArray();
        }

        private static string Id(string cell) => cell.Trim('`');

        [Test]
        public static void WordingLabelsAndCodesMatchTheSpecification()
        {
            const string spec = "CEDAR_SURVEY_REVIEW.md";
            string[][] questions = Table(spec, "When"), extended = Table(spec, "Item ID");
            Assert.Equal(9, questions.Length, "standard items");
            foreach (string[] row in questions)
            {
                SurveyItem item = CedarSurvey.Item(Id(row[1]));
                Assert.NotNull(item, row[1]);
                Assert.Equal(row[2], item.Text, row[1] + " wording");
                Assert.Equal(row[3], item.Source, row[1] + " source");
                Assert.Equal(row[0].Contains("AI was shown"), item.NeedsMessage, row[1] + " exposure rule");
                Assert.True(!item.ExtendedOnly, row[1] + " is in the standard version");
            }
            Assert.True(CedarSurvey.Items.Select(i => i.Id).SequenceEqual(questions.Select(r => Id(r[1])).Concat(extended.Select(r => Id(r[0])))), "order of the specification");
            foreach (string[] row in extended)
            {
                SurveyItem item = CedarSurvey.Item(Id(row[0]));
                Assert.Equal(row[1], item.Text, row[0] + " wording");
                Assert.True(item.ExtendedOnly && item.MaxLength == 1000 && item.Scope == "scenario", row[0] + " extended, 1,000 characters");
            }
            foreach (string[] row in Table(spec, "Item"))
            {
                SurveyItem item = CedarSurvey.Item(Id(row[0]));
                for (int v = 1; v <= 5; v++)
                {
                    SurveyOption option = item.Options.Single(o => o.Value == v);
                    Assert.Equal(row[v], option.Label, row[0] + " label " + v);
                    Assert.Equal(v, item.Options.ToList().IndexOf(option) + 1, row[0] + " keeps category order");
                }
                SurveyOption[] extra = item.Options.Where(o => !o.Value.HasValue).ToArray();
                Assert.Equal(row[6] == "—" ? "" : row[6], string.Join("|", extra.Select(o => o.Label)), row[0] + " extra choice, without a number");
            }
            string[][] reasons = Table(spec, "Choice");
            SurveyItem reason = CedarSurvey.Item("proposal_reason");
            Assert.Equal(string.Join("\n", reasons.Select(r => r[0] + "|" + Id(r[1]) + "|" + (r[2] == "null" ? "" : Id(r[2])))),
                string.Join("\n", reason.Options.Select(o => o.Label + "|" + o.Code + "|" + o.SupportCode)), "reason labels, research codes and mock codes");
            Assert.Equal(600, CedarSurvey.Item("last_round_reflection").MaxLength, "This round limit");
            Assert.Equal(1000, CedarSurvey.Item("decisive_choice").MaxLength, "Whole game limit");
            string text = TestRunner.Source(spec);
            foreach (string fixedText in new[] { CedarSurvey.PrivacyReminder, CedarSurvey.SkipLabel, CedarSurvey.StandardVersion, CedarSurvey.ExtendedVersion })
                Assert.True(text.Contains(fixedText), "specification contains " + fixedText);
        }

        [Test]
        public static void TelescopeAnswerIsItsOwnCategoryAndReachesSupportAsOther()
        {
            SurveyItem reason = CedarSurvey.Item("proposal_reason");
            SurveyOption look = reason.Option("telescope_observation");
            Assert.True(look != null && look.Label == "What I saw through the telescope" && !look.Value.HasValue && look.Status == SurveyStatus.Answered, "an answered category without a number");
            Assert.Equal(1, reason.Options.ToList().IndexOf(look), "directly after the number of survivors");
            // the v2 list, typed here: taking the new answer out must leave exactly this
            Assert.Equal("survivor_estimate=branch_count,route_costs=difficulty,trail_access=access,prior_information=previous_search,rounds_left=days_left,points_available=logistics,other_uncertain=other,prefer_not_to_answer=",
                string.Join(",", reason.Options.Where(o => o != look).Select(o => o.Code + "=" + o.SupportCode)), "every earlier answer keeps its code, order and support code");
            Assert.Equal("other", look.SupportCode, "the existing generic support code");
            Assert.True(reason.Options.Select(o => o.Code).Distinct().Count() == 9 && reason.Options.Select(o => o.Label).Distinct().Count() == 9, "nine different answers");

            var a = new SurveyAnswers();
            a.Open(SurveyForm.Proposal, false, false, false);
            Assert.True(a.Selected("proposal_reason") == null, "never preselected");
            a.Choose("proposal_reason", "telescope_observation", 5);
            SurveyRecord record = a.Submit(null)[1];
            Assert.Equal("answered|telescope_observation|What I saw through the telescope|", $"{record.Status}|{record.Code}|{record.Label}|{record.Value}", "recorded as itself");

            // both support paths read the chosen option's own code; neither keeps a list by position
            foreach (string path in new[] { "Support", "Stage5" })
            {
                string source = TestRunner.Source("Assets/Scripts/ReviewStudyFlow." + path + ".cs");
                Assert.True(source.Contains("SupportReason(response.Reason)") && !source.Contains("ReasonCodes"), path + " maps the reason from the option");
            }
        }

        /// <summary>Offered and recorded items for a player whose rounds showed a message or not.</summary>
        private static (int offered, int recorded, int written) Count(bool extended, params bool[] shown)
        {
            int offered = 0, recorded = 0, written = 0;
            for (int round = 0; round < 4; round++)
                foreach (SurveyForm form in new[] { SurveyForm.Proposal, SurveyForm.PreOutcome, SurveyForm.PostOutcome })
                {
                    var answers = new SurveyAnswers();
                    answers.Open(form, round == 3, extended, shown[round]);
                    List<SurveyRecord> records = answers.Submit("neutral_condition");
                    recorded += records.Count;
                    offered += records.Count(r => r.Shown);
                    written += records.Count(r => r.Item.Kind == SurveyKind.Text);
                    Assert.True(records.All(r => r.Shown ? r.Status == SurveyStatus.Unanswered && r.SkipReason == null
                        : r.Status == SurveyStatus.NotShown && r.SkipReason == "neutral_condition"), "untouched and suppressed items stay distinct");
                    Assert.True(records.Select(r => r.Order).SequenceEqual(Enumerable.Range(1, records.Count)), "order");
                }
            return (offered, recorded, written);
        }

        [Test]
        public static void OfferedItemCountsMatchTheSpecification()
        {
            string[][] counts = Table("CEDAR_SURVEY_REVIEW.md", "Per player");
            bool[][] exposures = { new[] { false, false, false, false }, new[] { true, false, true, false }, new[] { true, true, true, true } };
            for (int version = 0; version < 2; version++)
                for (int k = 0; k < 3; k++)
                {
                    var (offered, recorded, written) = Count(version == 1, exposures[k]);
                    string[] row = counts.Single(r => r[0] == (version == 0 ? "Standard Stage 4" : "Extended Stage 4"));
                    Assert.Equal(int.Parse(row[k + 1]), offered, row[0] + ", column " + (k + 1));
                    Assert.Equal(int.Parse(row[4]), written, row[0] + ", written items");
                    Assert.Equal(version == 0 ? 90 : 96, 3 * recorded, "records per team");
                }
        }

        [Test]
        public static void EveryKindOfResponseIsRecordedOnceWithItsOwnStatus()
        {
            var a = new SurveyAnswers();
            a.Open(SurveyForm.Proposal, false, false, false);
            a.Choose("proposal_confidence", "low_confidence", 900);
            a.Choose("proposal_confidence", "low_confidence", 950); // the same choice again is not a change
            a.Choose("proposal_confidence", "high_confidence", 1500);
            a.Choose("proposal_reason", "prefer_not_to_answer", 2000);
            List<SurveyRecord> r = a.Submit(null);
            Assert.Equal("answered|high_confidence|High confidence|4|1|900", $"{r[0].Status}|{r[0].Code}|{r[0].Label}|{r[0].Value}|{r[0].ChangeCount}|{r[0].FirstResponseMs}", "4 of 5, one change");
            Assert.Equal("declined||prefer_not_to_answer", $"{r[1].Status}|{r[1].Value}|{r[1].Code}", "declining has no number");

            a.Open(SurveyForm.PreOutcome, false, false, false);
            Assert.True(a.Selected("proposal_confidence") == null && a.AnsweredCount == 0, "nothing carries into the next form");
            a.Choose("concerns_addressed", "no_concerns", 10);
            a.Choose("team_confidence", "very_confident", 10);
            a.Skip("team_confidence", 20);
            r = a.Submit(null);
            Assert.True(r[0].Status == "no_concerns" && !r[0].Value.HasValue && r[0].Label == "I did not raise any concerns", "no concerns is its own answer");
            Assert.True(r[1].Status == "skipped" && !r[1].Value.HasValue && r[1].Code == null && r[1].SkipReason == "participant_skip" && r[1].ChangeCount == 1, "an explicit skip replaces the choice");

            a.Open(SurveyForm.PostOutcome, true, false, true);
            a.Choose("ai_usefulness", "unable_to_judge", 5);
            a.Choose("ai_reliance", "relied_a_little", 5);
            a.Choose("ai_reliance", "extremely_useful", 6); // a code of another question is refused
            a.Write("last_round_reflection", "First line\n=SUM(A1)", 40);
            a.Write("decisive_choice", new string('x', 999) + "😀", 40);
            r = a.Submit(null);
            Assert.Equal("unanswered,unable_to_judge,answered,answered,answered", string.Join(",", r.Select(x => x.Status)), "statuses");
            Assert.Equal(2, r[2].Value, "reliance stays separate from usefulness");
            Assert.Equal("First line\n=SUM(A1)", r[3].Text, "text exactly as written");
            Assert.Equal(999, r[4].TextLength, "the limit never leaves half an emoji");
            a.Close();
            Assert.True(!a.IsOpen && a.Submit(null).Count == 0 && a.TextOf("last_round_reflection") == "", "closed forms hold nothing");
        }

        [Test]
        public static void PreviousQuestionnaireStaysOnlyAsAReference()
        {
            foreach (var (oldKey, _, newId) in CedarSurvey.PreviousPreview)
                Assert.True(newId == null || CedarSurvey.Item(newId) != null, oldKey + " maps to a current item");
            string screens = string.Join("\n", Directory.GetFiles(Path.Combine(TestRunner.RepoRoot, "Assets/Scripts"), "ReviewStudyFlow*.cs").Select(File.ReadAllText));
            foreach (string removed in new[] { "agree with the team", "most influenced your final judgment", "Which branch should your team", "Phase.Reasoning" })
                Assert.True(!screens.Contains(removed), "removed question still in a screen: " + removed);
        }
    }

    /// <summary>Schema, CSV text, merging, storage and recovery of the research file.</summary>
    public static class ResearchDataTests
    {
        internal const string Nasty = "  =1+1, \"quoted\"\r\nZoë at 雪山 said:\n'fine' 🏔️, −5\t";

        [Test]
        public static void OldAndNewQuestionnairesShareOneFile()
        {
            ResearchRecorder Of(string version, string code, string label)
            {
                ResearchSessionInfo info = Info();
                info.SurveyVersion = version;
                var r = new ResearchRecorder(info);
                r.Add("session_start", 0);
                r.Add("survey_item", 1).Set("round", 1).Set("player_slot", 1).Set("form_id", "r1_p1_proposal").Set("question_id", "proposal_reason")
                    .Set("shown", true).Set("response_status", "answered").Set("response_code", code).Set("response_label", label);
                r.Finish("completed", null, 2, 4, 0);
                return r;
            }
            ResearchRecorder old = Of("cedar_short_v2", "survivor_estimate", "Number of survivors in a branch"),
                now = Of(CedarSurvey.StandardVersion, "telescope_observation", "What I saw through the telescope");
            List<ResearchRow> both = ResearchDataset.Merge(old.Rows, now.Rows).Rows;
            ResearchDataset.Validate(both);
            List<ResearchRow> back = ResearchCsv.Read(ResearchCsv.Write(both));
            Assert.Equal("cedar_short_v2:survivor_estimate," + CedarSurvey.StandardVersion + ":telescope_observation",
                string.Join(",", back.Where(r => r.EventType == "survey_item").Select(r => r["survey_version"] + ":" + r["response_code"])), "each session keeps its own version and answer");

            // the kept v2 example still reads, unchanged, with the current reader
            string kept = TestRunner.Source("Tools/ResearchData/synthetic_cedar_research.csv");
            Assert.Equal(ResearchSchema.TableV1, ResearchFiles.FormatOf(kept), "recognised as the earlier format");
            List<ResearchRow> rows = ResearchCsv.Read(kept, ResearchSchema.TableV1);
            ResearchDataset.Validate(rows);
            Assert.True(rows.All(r => r["survey_version"].StartsWith("cedar_short_v2")) && !rows.Any(r => r["response_code"] == "telescope_observation"), "a v2 file stays a v2 file");
            Assert.Equal(kept, ResearchCsv.Write(rows, ResearchSchema.TableV1), "and writes back byte for byte");
            Refuses(() => ResearchCsv.Read(kept), "header", "it is not a file of the current format");
            Refuses(() => ResearchDataset.Merge(now.Rows, rows), "schema version", "and the two never mix: a missing column is not a skipped count");
        }

        private static ResearchSessionInfo Info(string kind = "automated", bool skip = false) => new ResearchSessionInfo
        {
            RunKind = kind, SessionMode = "in_person", Condition = "no_ai", ConditionSource = "random", BuildVersion = "1.0", PlatformClass = "editor", SkipTimers = skip,
        };

        /// <summary>A small finished session with one awkward text.</summary>
        private static ResearchRecorder Session(string kind = "automated", string status = "completed", bool skip = false, int rounds = 4, bool practice = true)
        {
            var r = new ResearchRecorder(Info(kind, skip));
            r.Add("session_start", 0).Set("actor", "system");
            r.Add("practice_start", .5);
            if (practice) r.PracticeCompleted();
            r.ScenarioId = "cedar_valley";
            r.Add("proposal_submit", 3.25).Set("round", 1).Set("player_slot", 2).Set("targets_after", new string[0]).Set("empty_plan", true).Set("plan_cost", 0);
            r.Add("survey_item", 3.25).Set("round", 4).Set("player_slot", 2).Set("form_id", "r4_p2_post").Set("question_id", "decisive_choice")
                .Set("shown", true).Set("response_status", "answered").Set("response_text", Nasty).Set("text_length", Nasty.Length);
            r.Add("look_focus", 4).Set("focus_start", 65.5).Set("focus_end", 81.1234567).Set("cost_delta", -2);
            r.Finish(status, null, 5, rounds, 1);
            return r;
        }

        private static void Refuses(Action act, string part, string what)
        {
            try { act(); }
            catch (Exception e) when (e is ResearchDataException || e is IOException || e is ArgumentException || e is InvalidOperationException || e is UnauthorizedAccessException)
            {
                Assert.True(e.Message.Contains(part), what + ": message was " + e.Message);
                Assert.True(!e.Message.Contains("quoted") && !e.Message.Contains("fine"), what + ": the message shows no private text");
                return;
            }
            throw new TestFailure(what + ": was accepted");
        }

        private static string TempFolder()
        {
            string path = Path.Combine(Path.GetTempPath(), "clsr-research-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        [Test]
        public static void HeaderMatchesTheSpecificationInOrder()
        {
            var expected = new List<string>();
            foreach (string[] row in QuestionnaireTests.Table("CEDAR_RESEARCH_CSV.md", "Group"))
                expected.AddRange(Regex.Matches(row[1], "`([a-z_]+)`").Select(m => m.Groups[1].Value));
            Assert.Equal(string.Join("\n", expected), string.Join("\n", ResearchSchema.Header), "columns of the specification table");
            Assert.Equal(expected.Count, expected.Distinct().Count(), "no repeated column");
        }

        [Test]
        public static void DataDictionaryIsCurrent()
        {
            foreach ((string file, string text) in ResearchFiles.Dictionaries())
                Assert.Equal(text, TestRunner.Source("Tools/ResearchData/" + file).Replace("\r\n", "\n"), file + ", run: dotnet run -c Release -- research dictionary");
        }

        [Test]
        public static void EveryKindOfObservationStaysDistinct()
        {
            var r = new ResearchRecorder(Info());
            r.Add("session_start", 0);
            void Look(string type, SightReport state, int? count, string site) => r.Add(type, 1).Set("round", 1).Set("player_slot", 1).Set("site_id", site)
                .Set("report_status", ResearchFacts.ReportStatus(state)).Set("reported_count", count);
            Look("look_report", SightReport.Submitted, 0, "C1");
            Look("look_report", SightReport.Unsure, null, "C1");
            Look("look_report", SightReport.Skipped, null, "C1"); // an old record keeps its own word
            Look("look_skip", SightReport.None, null, null);
            Look("look_interrupted", SightReport.None, null, "C2");
            Look("look_finish", SightReport.Pending, null, "C1"); // seen, and the count prompt still open: nothing is claimed
            r.Finish("completed", null, 2, 4, 0);
            List<ResearchRow> back = ResearchCsv.Read(r.ToCsv()).Skip(1).Take(6).ToList();
            Assert.Equal("look_report:submitted:0|look_report:unsure:|look_report:report_skipped:|look_skip:no_opportunity:|look_interrupted:no_opportunity:|look_finish::",
                string.Join("|", back.Select(x => x["event_type"] + ":" + x["report_status"] + ":" + x["reported_count"])), "six different facts");
            Assert.True(back.All(x => x["observation_protocol"] == StudyProtocol.ObservationProtocol), "every row names the procedure");
        }

        [Test]
        public static void ThePublicStateHoldsReportsWithoutPlayers()
        {
            var sim = new RescueSimulation(ObservationRunTests.Scored());
            string[] looks = { "W2", "W2", "C1" };
            SightAnswer[] counts = { 2, 0, SightAnswer.Unsure };
            for (int p = 0; p < 3; p++) Assert.True(sim.BeginObservation(p, looks[p]) == ObservationError.None && sim.CompleteObservation(p) && sim.SubmitReport(p, counts[p]), "look");
            string before = ResearchFacts.PublicState(sim.View());
            Assert.True(!Regex.IsMatch(before, "\"values\""), "nothing before the release");
            sim.ReleaseObservations();
            string after = ResearchFacts.PublicState(sim.View());
            Assert.True(after.Contains("\"reports\":[{\"round\":1,\"values\":[0,2],\"unsure_count\":0}]") && after.Contains("\"reports\":[{\"round\":1,\"values\":[],\"unsure_count\":1}]"), "both counts, sorted, and the Unsure as itself");
            Assert.True(!Regex.IsMatch(after, "player|slot|seat"), "without a player");
        }

        [Test]
        public static void AwkwardTextSurvivesARoundTrip()
        {
            ResearchRecorder session = Session();
            string csv = session.ToCsv();
            List<ResearchRow> back = ResearchCsv.Read(csv);
            Assert.Equal(session.Rows.Count, back.Count, "rows");
            for (int i = 0; i < back.Count; i++) Assert.True(back[i].SameAs(session.Rows[i]), "row " + (i + 1) + " identical after decoding");
            ResearchRow item = back.Single(r => r.EventType == "survey_item");
            Assert.Equal(Nasty, item["response_text"], "exact text");
            Assert.Equal("", back[0]["targets_after"], "a missing plan is blank");
            ResearchRow proposal = back.Single(r => r.EventType == "proposal_submit");
            Assert.True(proposal["targets_after"] == "[]" && proposal["empty_plan"] == "true" && proposal["plan_cost"] == "0", "an empty plan is a value");
            Assert.True(csv.Contains("\"'  =1+1") && csv.Contains("\"[\"\"response_text\"\"]\""), "the formula is defused and marked");
            Assert.Equal("81.123", back.Single(r => r.EventType == "look_focus")["focus_end"], "invariant decimals");
            Assert.Equal(csv, ResearchCsv.Write(back), "writing the decoded rows gives the same file");
        }

        [Test]
        public static void FormulaEscapingIsReversible()
        {
            foreach (string text in new[] { "=A1", "+1", "-1", "@cmd", " \t=x", "\t", "\n-x", "＝A1", "'=A1", "'plain", "a=b", "1-2", "\u00A0@x", "", "é", "'" })
            {
                var r = new ResearchRecorder(Info());
                r.Add("session_start", 0).Set("question_text", text);
                r.Finish("completed", null, 0, 0, 0);
                ResearchRow back = ResearchCsv.Read(r.ToCsv())[0];
                Assert.Equal(text, back["question_text"], "decoded " + JsonSerializer.Serialize(text));
                string raw = ResearchCsv.Split(r.ToCsv())[1][ResearchSchema.IndexOf("question_text")];
                Assert.True(!ResearchCsv.LooksLikeFormula(raw), "defused " + JsonSerializer.Serialize(text));
            }
        }

        [Test]
        public static void AnIndependentParserReadsTheSameValues()
        {
            ResearchRecorder session = Session();
            string path = Path.Combine(TempFolder(), "x.csv");
            File.WriteAllText(path, session.ToCsv(), new UTF8Encoding(false));
            const string script = "import csv,json,sys; rows=list(csv.DictReader(open(sys.argv[1],encoding='utf-8',newline=''))); print(json.dumps([[r['seq'],r['event_type'],r['response_text'],r['escaped_fields']] for r in rows]))";
            var start = new ProcessStartInfo("python3") { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (string arg in new[] { "-I", "-c", script, path }) start.ArgumentList.Add(arg);
            using Process process = Process.Start(start);
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(20000);
            using JsonDocument json = JsonDocument.Parse(output);
            Assert.Equal(session.Rows.Count, json.RootElement.GetArrayLength(), "Python csv sees every row");
            JsonElement item = json.RootElement[3];
            Assert.Equal("survey_item", item[1].GetString(), "event");
            Assert.Equal("[\"response_text\"]", item[3].GetString(), "marker");
            Assert.Equal(Nasty, item[2].GetString().Substring(1), "text after removing one apostrophe");
        }

        [Test]
        public static void MalformedFilesAreRefusedWithoutQuotingThem()
        {
            string good = Session().ToCsv(), header = ResearchCsv.HeaderLine;
            Refuses(() => ResearchCsv.Read(good.Replace("schema_version,", "schema,")), "header", "another header");
            Refuses(() => ResearchCsv.Read(good.Replace(header, header + ",extra")), "header", "an extra column");
            Refuses(() => ResearchCsv.Read(good + "a,b\n"), "fields instead of", "a short record");
            Refuses(() => ResearchCsv.Read(good + "\"open"), "never closed", "an open quote");
            Refuses(() => ResearchDataset.Validate(ResearchCsv.Read(good.Replace(ResearchSchema.Version, "cedar_research_v0"))), "schema version", "another version");
            List<ResearchRow> rows = ResearchCsv.Read(good);
            Refuses(() => ResearchDataset.Validate(rows.Take(rows.Count - 1).ToList()), "session_complete", "a missing terminal row");
            Refuses(() => ResearchDataset.Validate(rows.Where(r => r.Seq != 3).ToList()), "sequence", "a gap in the sequence");
            Refuses(() => ResearchDataset.Validate(rows.Take(3).Concat(rows.Skip(2)).ToList()), "sequence", "a duplicate row in place");
            Refuses(() => ResearchDataset.Validate(rows.Concat(new[] { rows[2] }).ToList()), "last row", "a duplicate row after the end");
            var recorder = new ResearchRecorder(Info());
            Refuses(() => recorder.Add("phase_enter", 0), "session_start", "an event before the start");
            recorder.Add("session_start", 0);
            Refuses(() => recorder.Add("anything", 0), "Unknown", "an unlisted event");
            Refuses(() => recorder.Rows[0].Set("notes", "x"), "Unknown", "an unlisted column");
            Refuses(() => recorder.Rows[0].Set("status", "Some words"), "Not a code", "words in a code column");
            Refuses(() => recorder.Rows[0].Set("round", "1"), "Wrong value type", "text in a number column");
        }

        [Test]
        public static void MergingIsRepeatableAndStopsAtConflicts()
        {
            ResearchRecorder a = Session(), b = Session();
            var first = ResearchDataset.Merge(new List<ResearchRow>(), a.Rows);
            var both = ResearchDataset.Merge(first.Rows, b.Rows);
            var again = ResearchDataset.Merge(both.Rows, a.Rows);
            Assert.True(both.Added == b.Rows.Count && both.Sessions == 2, "two sessions");
            Assert.True(again.Added == 0 && again.AlreadyPresent == a.Rows.Count, "re-importing adds nothing");
            Assert.Equal(ResearchCsv.Write(both.Rows), ResearchCsv.Write(again.Rows), "identical result when merged twice");
            List<ResearchRow> changed = ResearchCsv.Read(a.ToCsv());
            changed[2].Set("plan_cost", 7);
            Refuses(() => ResearchDataset.Merge(both.Rows, changed), "conflicting copies of seq 3", "same key, other contents");
        }

        [Test]
        public static void EligibilityAndStatusCoverTheWholeSession()
        {
            bool Eligible(ResearchRecorder r)
            {
                Assert.Equal(1, r.Rows.Select(x => x["main_analysis_eligible"] + x["session_status"]).Distinct().Count(), "one value on every row");
                return r.Rows[0]["main_analysis_eligible"] == "true";
            }
            Assert.True(Eligible(Session("study")), "a completed study run");
            Assert.True(!Eligible(Session("pilot")) && !Eligible(Session("demonstration")) && !Eligible(Session("automated")), "other kinds never qualify");
            Assert.True(!Eligible(Session("study", skip: true)), "skipped clocks do not qualify");
            Assert.True(!Eligible(Session("study", rounds: 3)) && !Eligible(Session("study", practice: false)), "ending is not enough");
            foreach (string status in new[] { "withdrawn", "stopped", "interrupted" })
            {
                ResearchRecorder left = Session("study", status, rounds: 2);
                Assert.True(!Eligible(left) && left.Rows.Count == 2, status + ": only the first and last row stay");
                Assert.True(!left.ToCsv().Contains("雪山") && !left.ToCsv().Contains("survey_item") && !left.ToCsv().Contains("proposal_submit"), status + ": no private content");
                Assert.Equal("2", left.Rows[1]["completed_rounds"], "progress is still known");
                ResearchDataset.Validate(left.Rows);
            }
            Refuses(() => Session().Add("help", 9), "already closed", "an event after the end");
        }

        [Test]
        public static void SavingSurvivesFailuresAndCrashes()
        {
            string folder = TempFolder();
            var store = new ResearchStore(folder);
            ResearchRecorder one = Session();
            store.Commit(one);
            string saved = File.ReadAllText(store.DatasetPath);
            Assert.Equal(one.ToCsv(), saved, "first session");
            Assert.Equal(0, Directory.GetFiles(Path.Combine(folder, "staging_v2")).Length, "nothing left staged");
            store.Commit(one);
            Assert.Equal(saved, File.ReadAllText(store.DatasetPath), "saving the same session again changes nothing");

            // another program holds the file: the dataset stays as it was and the session waits, complete
            ResearchRecorder two = Session();
            using (new FileStream(Path.Combine(folder, ".cedar_research.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                Refuses(() => store.Commit(two), "Another program", "a locked dataset");
            Assert.Equal(saved, File.ReadAllText(store.DatasetPath), "a failed save leaves the dataset untouched");
            Assert.Equal(1, Directory.GetFiles(Path.Combine(folder, "staging_v2")).Length, "the finished session is still staged");
            ResearchStore.Recovery recovery = new ResearchStore(folder).RecoverStaged();
            Assert.True(recovery.Saved == 1 && recovery.Interrupted == 0, "the next start saves it");
            Assert.Equal(saved + two.ToCsv().Substring(ResearchCsv.HeaderLine.Length + 1), File.ReadAllText(store.DatasetPath), "whole, after the first");

            // a crash in the middle: only a status record is kept, even with a half-written last line
            var three = new ResearchRecorder(Info("study"));
            three.Add("session_start", 0);
            store.Stage(three);
            three.Add("round_result", 60).Set("round", 1);
            three.Add("survey_item", 61).Set("response_text", "private words");
            store.Stage(three);
            string staged = Directory.GetFiles(Path.Combine(folder, "staging_v2")).Single();
            Assert.True(File.ReadAllText(staged).Contains("private words"), "staged while running");
            File.AppendAllText(staged, ResearchSchema.Version + ",\"cut off");
            recovery = new ResearchStore(folder).RecoverStaged();
            Assert.Equal(1, recovery.Interrupted, "recovered as interrupted");
            List<ResearchRow> all = ResearchCsv.Read(File.ReadAllText(store.DatasetPath));
            ResearchRow last = all[all.Count - 1];
            Assert.True(last["session_status"] == "interrupted" && last["completed_rounds"] == "1" && last["main_analysis_eligible"] == "false", "status only");
            Assert.True(!File.ReadAllText(store.DatasetPath).Contains("private words") && Directory.GetFiles(Path.Combine(folder, "staging_v2")).Length == 0, "no private content left behind");

            // a damaged or foreign dataset is never overwritten
            File.WriteAllText(store.DatasetPath, "a,b\n1,2\n");
            Refuses(() => store.Commit(Session()), "header", "a foreign file");
            Assert.Equal("a,b\n1,2\n", File.ReadAllText(store.DatasetPath), "left as found");
            Refuses(() => new ResearchStore(Path.Combine(TestRunner.RepoRoot, "Logs"), TestRunner.RepoRoot), "outside the project", "a folder in the repository");
            Refuses(() => new ResearchStore("relative"), "full path", "a relative folder");
        }

        [Test]
        public static void PrivateRecordsNeverReachOtherChannels()
        {
            foreach (string file in new[] { "Logging", "Support", "Hud", "MapLabels", "Help", "Reports" })
            {
                string source = TestRunner.Source("Assets/Scripts/ReviewStudyFlow." + file + ".cs");
                Assert.True(!Regex.IsMatch(source, @"ToCsv\(|\.Rows\b|ResearchCsv|TextOf\("), file + " reads the private record");
            }
            string research = TestRunner.Source("Assets/Scripts/ReviewStudyFlow.Research.cs");
            Assert.True(!Regex.IsMatch(research, @"UnityWebRequest|LogEvent\(|Debug\.Log\([^)]*(ToCsv|Text)|JsonUtility"), "the research path has no network, general log or object dump");
        }
    }

    public static class BinocularSightTests
    {
        [Test]
        public static void ApertureIsTheUnionOfTwoTrueCircles()
        {
            foreach (var (w, h) in new[] { (1280f, 720f), (1920f, 1080f), (960f, 600f), (1024f, 768f), (2560f, 1080f), (700f, 992f) })
            {
                var s = new BinocularSight(w, h);
                string at = w + "x" + h + ": ";
                Assert.True(Math.Abs(s.RightX - s.LeftX - s.Radius) < .01f && Math.Abs((s.LeftX + s.RightX) * .5f - w * .5f) < .01f, at + "centres half a radius either side");
                Assert.True(s.LeftX - s.Radius >= 0 && s.CenterY - s.Radius >= 0, at + "fits the window");
                Assert.True(Math.Abs(s.Distance(s.LeftX - s.Radius, s.CenterY)) < .01f && Math.Abs(s.Distance(s.LeftX, s.CenterY - s.Radius)) < .01f, at + "round, not stretched");
                float notch = s.EdgeAt(Math.PI / 2);
                Assert.True(Math.Abs(notch - s.Radius * Math.Sqrt(.75)) < .01f && notch < s.Radius, at + "shallow notch at the top and bottom");
                Assert.True(s.Contains(w * .5f, h * .5f) && s.Contains(w * .5f, s.CenterY - notch + 1f), at + "one uninterrupted overlap");
                for (double a = 0; a < 2 * Math.PI; a += .1)
                {
                    float e = s.EdgeAt(a);
                    Assert.True(Math.Abs(s.Distance((float)(w * .5 + e * Math.Cos(a)), (float)(s.CenterY + e * Math.Sin(a)))) < .05f, at + "mask edge and framing test agree");
                }
                List<BinocularSight.Mark> marks = s.Marks();
                Assert.True(marks.Count > 30 && marks.All(m => s.Contains(m.X0, m.Y0) && s.Contains(m.X1, m.Y1)), at + "marks stay inside");
                Assert.True(marks.All(m => Math.Abs(m.X0 - w * .5f) > s.Radius || Math.Min(m.Y0, m.Y1) > s.CenterY + .7f * s.Radius), at + "the middle stays open");
            }
        }
    }
}
