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
    /// <summary>English and Simplified Chinese without Unity: catalog, line breaks and support messages in the game's language.</summary>
    public static class LocalizationTests
    {
        private static readonly JsonSerializerOptions Fields = new JsonSerializerOptions { IncludeFields = true };
        private static string Catalog => TestRunner.Source("Assets/Resources/CLSRText/zh-Hans.txt");

        /// <summary>Runs with Chinese on screen and always goes back to English.</summary>
        private static void InChinese(Action run)
        {
            var missing = new List<string>();
            try
            {
                Assert.True(Loc.Use(Languages.SimplifiedChinese, Catalog), "the catalog loads");
                Loc.OnMissing = missing.Add;
                run();
            }
            finally
            {
                Loc.OnMissing = null;
                Loc.Use(Languages.English, null);
            }
            Assert.Equal("", string.Join(",", missing), "nothing fell back to English");
        }

        [Test]
        public static void UnknownLanguagesAndDamagedCatalogsMeanEnglish()
        {
            foreach (string code in new[] { null, "", "fr", "zh", "ZH-HANS", "简体中文" }) Assert.Equal("en", Languages.Find(code).Code, "unknown: " + code);
            Assert.Equal("zh-Hans", Languages.Find("zh-Hans").Code, "known");
            Assert.True(!Loc.Use(Languages.SimplifiedChinese, null) && Loc.Code == "en", "no catalog: English stays");
            Assert.True(!Loc.Use(Languages.SimplifiedChinese, "# only a comment\n") && Loc.Code == "en", "empty catalog: English stays");
        }

        [Test]
        public static void SlotsKeepTheirValuesInAnyOrder()
        {
            Assert.Equal("3 of 5, 3", Loc.T("t.x", "{done} of {all}, {done}", 3, 5), "names stand for the arguments in order of appearance");
            Assert.Equal("07", Loc.T("t.y", "{0:00}", 7), "format");
            Loc.Use(Languages.SimplifiedChinese, "t.x\t{all} 个中的 {done} 个\nt.z\t一\\n二\r\n");
            Assert.Equal("5 个中的 3 个", Loc.T("t.x", "{done} of {all}, {done}", 3, 5), "reordered");
            Assert.Equal("一\n二", Loc.T("t.z", "one"), "line break and CRLF");
            Assert.Equal("one 4", Loc.T("t.none", "one {0}", 4), "a missing key shows English, once reported");
            Assert.True(!Loc.TryT("t.none", "one", out string text) && text == null, "a support text never falls back");
            Loc.Use(Languages.English, null);
        }

        [Test]
        public static void SurveyAndMapTextIsCompleteAndCodesStay()
        {
            string codes = string.Join("|", CedarSurvey.Items.SelectMany(i => i.Choices.Select(o => i.Id + "." + o.Code + "." + o.Value)));
            InChinese(() =>
            {
                foreach (SurveyItem item in CedarSurvey.Items)
                {
                    Assert.True(Loc.T(item.Id, item.Text) != item.Text && Wide(Loc.T(item.Id, item.Text)), item.Id);
                    foreach (SurveyOption option in item.Choices) Assert.True(Wide(Loc.T(item.Id + "." + option.Code, option.Label)), item.Id + "." + option.Code);
                }
                foreach (string stored in AuthoredText.Keys.Keys) Assert.True(Wide(Loc.Authored(stored)), stored);
                Assert.Equal("A 高山岭", Loc.Branch("Alpine Ridge"), "branch");
                Assert.Equal("D3", Loc.Authored("D3"), "a site label is the same in both languages");
                Assert.Equal(codes, string.Join("|", CedarSurvey.Items.SelectMany(i => i.Choices.Select(o => i.Id + "." + o.Code + "." + o.Value))), "codes and values");
                Assert.Equal("A1、B2 和 C3", Loc.List(new[] { "A1", "B2", "C3" }), "list");
                Assert.True(!Regex.IsMatch(Catalog, "[０-９]"), "Arabic digits only");
            });
        }

        private static bool Wide(string text) => LineBreaks.HasWide(text);

        [Test]
        public static void ChineseLinesBreakBetweenCharactersOnly()
        {
            float Width(string text) => text.Sum(c => LineBreaks.IsWide(c) || "“”‘’…".IndexOf(c) >= 0 ? 2f : 1f);
            InChinese(() =>
            {
                foreach (string line in Catalog.Split('\n').Where(l => l.Contains('\t')).Select(l => l.Split('\t')[1].Replace("**", "").Replace("\\n", " ")))
                    foreach (float width in new[] { 16f, 23f, 40f })
                    {
                        string wrapped = LineBreaks.Wrap(line, width, Width);
                        Assert.Equal(line.Replace(" ", ""), wrapped.Replace("\n", "").Replace(" ", ""), "no character is lost");
                        foreach (string row in wrapped.Split('\n').Skip(1).Where(r => r.Length > 0))
                            Assert.True("，。、；：？！）》」”’％%".IndexOf(row[0]) < 0, "no line starts with punctuation: " + row + " <- " + line);
                        foreach (string row in wrapped.Split('\n').Where(r => r.Length > 1))
                            Assert.True("（《「“‘".IndexOf(row[row.Length - 1]) < 0, "no line ends with an opening mark: " + row);
                    }
            });
            Assert.Equal("还有 12 EP|可用", string.Join("|", LineBreaks.Wrap("还有 12 EP可用", 11, Width).Split('\n')), "a number keeps its unit");
            Assert.Equal("还有 12 LP|可用", string.Join("|", LineBreaks.Wrap("还有 12 LP可用", 11, Width).Split('\n')), "in the words of the screens too");
            Assert.Equal("影响|最大？", string.Join("|", LineBreaks.Wrap("影响最大？", 9, Width).Split('\n')), "no character stands alone on the last line");
        }

        [Test]
        public static void TheRequestNamesALanguageOnlyWhenAsked()
        {
            SupportFixtures.Run(ObservationRunTests.Scored(), SupportFixtures.Plays[1], (history, sim) =>
            {
                string request = GameHistory.NewToken();
                string plain = SupportEnvelope.Build(history, StudyProtocol.DirectRecommendation, "simulation", request), chinese = SupportEnvelope.Build(history, StudyProtocol.DirectRecommendation, "simulation", request, "zh-Hans");
                Assert.True(!plain.Contains("locale"), "earlier requests are unchanged");
                Assert.Equal(JsonDocument.Parse(plain).RootElement.GetProperty("input").GetRawText(), JsonDocument.Parse(chinese).RootElement.GetProperty("input").GetRawText(), "the model's input does not depend on it");
                Assert.Equal("zh-Hans", JsonDocument.Parse(chinese).RootElement.GetProperty("locale").GetString(), "locale");
            });
        }

        [Test]
        public static void ChineseSupportPassesTheWholePath()
        {
            var plays = SupportFixtures.Plays.Append(new SupportFixtures.Play
            {
                Name = "several", Looks = new[] { new[] { "D1", "D2", "C1" }, new[] { "B1", "B2", "A1" }, new[] { "C2", "C3", "A2" }, new string[] { null, null, null } },
                Plans = new[] { new[] { "D1", "C1" }, new string[0], new[] { "D2", "C3" }, new[] { "B2" } }, // not in map order
                Counts = new[] { new int?[] { 1, 3, 2 }, new int?[] { 0, 0, 0 }, new int?[] { 0, 1, 2 }, null },
            }).ToArray();
            const string script = "import json, sys\nfrom backend.stage5.server import SupportService\nfrom backend.stage5.providers import SimulationProvider\n" +
                "service = SupportService(SimulationProvider())\nfor line in sys.stdin:\n    print(json.dumps(service.answer_answers(json.loads(line))), flush=True)\n";
            var start = new ProcessStartInfo("python3") { WorkingDirectory = TestRunner.RepoRoot, RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
            foreach (string arg in new[] { "-B", "-c", script }) start.ArgumentList.Add(arg);
            using Process service = Process.Start(start);
            int shown = 0;
            InChinese(() =>
            {
                foreach (SupportFixtures.Play play in plays)
                    foreach (string condition in new[] { StudyProtocol.DirectRecommendation, StudyProtocol.ConstructiveDissent })
                        SupportFixtures.Run(ObservationRunTests.Scored(), play, (history, sim) =>
                        {
                            string request = GameHistory.NewToken(), where = play.Name + " " + condition + " " + history.Current.Round;
                            service.StandardInput.WriteLine(SupportEnvelope.Build(history, condition, "simulation", request, "zh-Hans"));
                            service.StandardInput.Flush();
                            JsonElement line = JsonDocument.Parse(service.StandardOutput.ReadLine()).RootElement;
                            string body = line[1].GetRawText();
                            Assert.Equal(200, line[0].GetInt32(), where + body);
                            Stage5Reply Parse() => JsonSerializer.Deserialize<Stage5Reply>(body, Fields);
                            string Check(Stage5Reply r, string locale = "zh-Hans") => SupportReplyCheck.Problem(r, history, "simulation", condition, request, history.Current.LockId, history.Current.Round, sim.View(), SiteNames.Cedar, locale);
                            Stage5Reply reply = Parse();
                            Assert.Null(Check(reply), where + ": " + reply.display_message);
                            Assert.True(reply.Shown == reply.display_message && Wide(reply.Shown) && !Regex.IsMatch(reply.Shown, "[a-z]"), where);
                            void Expect(string code, Action<Stage5Reply> damage) { Stage5Reply bad = Parse(); damage(bad); Assert.Equal(code, Check(bad), where + " " + code); }
                            Expect("locale_mismatch", r => r.locale = "en");
                            Expect("locale_mismatch", r => r.locale = null); // a service that does not know languages is never shown in English
                            Expect("invalid_message", r => r.display_message = null);
                            Expect("invalid_translation", r => r.display_message = r.message);
                            Expect("invalid_translation", r => r.display_message += "请选 D3。");
                            Expect("invalid_message", r => r.message = "?!");
                            if (condition == StudyProtocol.DirectRecommendation) Expect("invalid_message", r => r.limit_id = r.limit_id == "leaves_ground" ? "nothing_more" : "leaves_ground");
                            Assert.Equal("locale_mismatch", Check(reply, "en"), where);
                            // the player may read another language by now: the answer is still checked in the one the request named, and shown in the other
                            var english = new Wording(Languages.English, null);
                            var chinese = new Wording(Languages.SimplifiedChinese, Catalog);
                            Assert.Null(Loc.Speaking(english, () => SupportReplyCheck.Problem(reply, history, "simulation", condition, request, history.Current.LockId, history.Current.Round, sim.View(), SiteNames.Cedar, "zh-Hans", chinese)), where + " after a switch");
                            foreach (Wording words in new[] { english, chinese })
                            {
                                string said = SupportText.Shown(words, reply, condition, sim.View(), SiteNames.Cedar);
                                Assert.True(said != null && Wide(said) == (words == chinese) && !Regex.IsMatch(said, @"\bEP\b|\bcosts?\b|花费|费用|(?<!地)点数"), where + ": " + said);
                            }
                            history.Pin(reply.prompt_version, reply.model);
                            history.NoteSelection(reply.insight_id);
                            shown++;
                        });
            });
            service.StandardInput.Close();
            service.WaitForExit(5000);
            Assert.Equal(plays.Length * 8, shown, "every lock was answered");
        }
    }
}
