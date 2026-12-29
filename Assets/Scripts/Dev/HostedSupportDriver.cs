#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The web build's support route in Play Mode, OFFLINE: the same setup button, route, request, reply check and
/// screens, against a stand-in on this computer that never contacts OpenAI. Covers success, control paths, every
/// kind of failure, and what happens when a game ends while a request is waiting.
/// Started by Tools > CLSR Modes > Run Hosted Support Check (offline). Output: Logs/Cedar13/hosted-support.
/// </summary>
public sealed class HostedSupportDriver : MonoBehaviour
{
    private const int Port = 8791;
    private readonly StringBuilder report = new StringBuilder();
    private int failures, shot;
    private string root, data, previousProvider;
    private StandIn service;

    private static ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;
    private static string Id(string label) => SiteNames.Cedar.Id(label);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!UnityEditor.SessionState.GetBool("CLSR.HostedSupport", false)) return;
        UnityEditor.SessionState.SetBool("CLSR.HostedSupport", false);
        var go = new GameObject("Hosted Support Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<HostedSupportDriver>();
    }

    private void Start()
    {
        // nothing here may reach a live local service, whatever the Editor menu says
        previousProvider = UnityEditor.SessionState.GetString(ReviewStudyFlow.Stage5SettingKey, "");
        UnityEditor.SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, "");
        Loc.Use(Languages.English, null); // the checks read English words; the saved language is left alone
        Application.runInBackground = true;
        root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "Cedar13", "hosted-support"));
        Directory.CreateDirectory(root);
        data = Path.Combine(Application.temporaryCachePath, "clsr-hosted-support", DateTime.Now.ToString("MMdd-HHmmss"));
        Directory.CreateDirectory(data);
        ReviewStudyFlow.AutomatedResearchFolder = data;
        Application.logMessageReceived += Console;
        StartCoroutine(Run());
    }

    private void OnDestroy()
    {
        Application.logMessageReceived -= Console;
        ReviewStudyFlow.HostedTestOrigin = null;
        ReviewStudyFlow.AutomatedResearchFolder = null;
        if (previousProvider != null) UnityEditor.SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, previousProvider);
        service?.Dispose();
    }

    private void Console(string text, string stack, LogType type)
    {
        if (text.StartsWith("GUI Error: You are pushing more GUIClips")) return; // Unity's remark about scripted events
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) Check(false, "console: " + text + "\n" + stack);
    }

    private bool Check(bool ok, string what)
    {
        if (!ok) failures++;
        report.AppendLine((ok ? "PASS " : "FAIL ") + what);
        File.WriteAllText(Path.Combine(root, "report.txt"), report.ToString());
        return ok;
    }

    private static IEnumerator Until(Func<bool> condition, float seconds = 20f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }
    private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
    private static bool Words(string part) => FrostUi.Drawn.Any(line => line.text.Contains(part));

    private IEnumerator Shot(string name)
    {
        yield return Frames(3);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(root, $"{++shot:00}-{name}.png"));
        yield return Frames(2);
    }

    // ------------------------------------------------------------------ steps
    private IEnumerator Press(string key)
    {
        yield return new WaitForSecondsRealtime(.7f);
        if (Flow.DevFormAnchor(key, out Rect rect)) yield return GameViewInput.Click(rect.center); else Check(false, "no target " + key);
        yield return Frames(2);
    }

    private IEnumerator Menu()
    {
        if (SceneManager.GetActiveScene().name != GameModes.MenuScene) GameModes.ReturnToMenu();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        yield return Frames(4);
    }

    /// <summary>From the menu through the real setup screen into the first scored round.</summary>
    private IEnumerator Begin(string title, int condition, bool record, bool participant = false)
    {
        report.AppendLine("== " + title);
        yield return Menu();
        FindAnyObjectByType<StartMenuController>().StartGame(!participant);
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Setup");
        yield return Frames(6);
        if (participant)
        {
            Check(Words("This demo doesn’t save a survey record. AI rounds send public game history and anonymous proposals, including reason choices, to the game server and OpenAI."), "players read the notice before they start");
            Check(!FrostUi.Drawn.Any(line => Regex.IsMatch(line.text, "Recommendation|Dissent|No AI|mock", RegexOptions.IgnoreCase)), "and nothing about conditions");
            yield return Shot("before-you-start");
        }
        else
        {
            Check(!Words("local mock") && !Words("local service") && Words("AI support:"), "researcher setup names the hosted support, never a local mock");
            yield return Press("condition:" + condition);
            yield return Press("toggle:skip");
            if (record) yield return Press("toggle:research");
        }
        yield return new WaitForSecondsRealtime(.7f);
        yield return GameViewInput.Click(Flow.DevPanelAction.center);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null && Flow.DevInPractice);
        yield return Frames(6);
        Check(service.Posts.Count == service.Mark, "nothing is sent at the start or in practice");
        if (!participant) Check(ReviewStudyFlow.DevCondition == condition && ReviewStudyFlow.DevRecording == record, "the chosen settings reach the session");
        Flow.DevSkipPractice();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Observe");
        yield return Frames(4);
    }

    private static void Answer()
    {
        foreach (string question in Flow.DevQuestions)
        {
            SurveyItem item = CedarSurvey.Item(question);
            if (item.Kind == SurveyKind.Text) Flow.DevWrite(question, "Invented PRIVATEWORD answer");
            else Flow.DevChoose(question, item.Choices.First().Code);
        }
    }

    /// <summary>Three private turns, then a team plan on the board. Nothing may be sent by any of it.</summary>
    private IEnumerator Plan(params string[] labels)
    {
        int before = service.Posts.Count;
        Flow.DevStartJudgments();
        for (int p = 0; p < 3; p++)
        {
            yield return Until(() => Flow.DevPhase == "Handoff", 5f);
            Flow.DevLoseLook();
            yield return Frames(1);
        }
        for (int p = 0; p < 3; p++)
        {
            yield return Until(() => Flow.DevPhase == "Handoff", 5f);
            Flow.DevOpenForm();
            yield return Until(() => Flow.DevPhase == "Initial", 5f);
            Answer();
            Flow.DevFinishInitial();
            yield return Frames(1);
        }
        yield return Until(() => Flow.DevPhase == "Discuss", 5f);
        foreach (string label in labels) Flow.DevToggleDestination(Id(label));
        yield return Frames(2);
        Check(Flow.DevPhase == "Discuss" && service.Posts.Count == before, "  drafts and private turns send nothing");
    }

    /// <summary>From the shown message to the next round, through the ratings.</summary>
    private IEnumerator Finish(bool ai)
    {
        int before = service.Posts.Count;
        Flow.DevContinueIntervention();
        Flow.DevToFinalPlan();
        Flow.DevAdvanceBoard();
        bool asked = false;
        for (int p = 0; p < 3; p++)
        {
            Flow.DevOpenForm();
            yield return Frames(1);
            asked |= Flow.DevQuestions.Any(q => CedarSurvey.Item(q).NeedsMessage);
            Answer();
            Flow.DevFinishPreOutcomes();
            yield return Frames(1);
        }
        yield return Until(() => Flow.DevPhase == "Result", 5f);
        Flow.DevAdvanceBoard();
        for (int p = 0; p < 3; p++)
        {
            Flow.DevOpenForm();
            yield return Frames(1);
            asked |= Flow.DevQuestions.Any(q => CedarSurvey.Item(q).NeedsMessage);
            Answer();
            Flow.DevFinishPostOutcomes();
            yield return Frames(1);
        }
        yield return Until(() => Flow.DevPhase == "Observe" || Flow.DevPhase == "ScenarioResult", 5f);
        Check(asked == ai, "  questions about the message appear only after a shown message (" + asked + ")");
        Check(Flow.DevPhase == "Observe" || Flow.DevPhase == "ScenarioResult", "  the game goes on: " + Flow.DevPhase);
        Check(service.Posts.Count == before, "  final lock, results and forms send nothing");
    }

    private IEnumerator Message(float seconds = 20f)
    {
        yield return Until(() => Flow.DevPhase == "Intervention", seconds);
        yield return Frames(3);
    }

    private void Unavailable(string what)
    {
        Check(Flow.DevPhase == "Intervention" && Flow.DevInterventionLabel == "Support unavailable" && Flow.DevMessage == "No support message was shown. Continue with the team plan." && !Flow.DevAiShown,
            "  " + what + ": the fixed notice [" + Flow.DevInterventionLabel + "] " + Flow.DevMessage);
    }

    private static readonly string[] Codes = { "", "neutral", "direct", "dissent" };

    // ------------------------------------------------------------------ the run
    private IEnumerator Run()
    {
        yield return Until(() => FindAnyObjectByType<StartMenuController>() != null);
        service = new StandIn(Port);
        string origin = "http://127.0.0.1:" + Port;

        // a build without an address: hosted intent, no request, no sample
        ReviewStudyFlow.HostedTestOrigin = "";
        yield return Begin("No address in the build", 3, false);
        yield return Plan("D1");
        Flow.DevAdvanceBoard();
        yield return Message();
        Unavailable("no address");
        Check(service.Posts.Count == 0 && service.Ends.Count == 0 && !ReviewStudyFlow.DevLog.Contains("intervention_requested") && ReviewStudyFlow.DevLog.Contains("support_unconfigured"), "  nothing was attempted, and the log says why");
        yield return Shot("unconfigured");
        yield return Finish(false);

        ReviewStudyFlow.HostedTestOrigin = origin;
        yield return Begin("Players' own way in", 0, false, true);
        yield return Control();
        yield return Healthy(2);
        yield return Healthy(3);
        yield return Failures();
        yield return Interrupted();
        yield return SamplesStayInTheEditor();

        yield return Menu();
        Check(service.Hosts.All(host => host == "127.0.0.1:" + Port), "every request went to the one address");
        Check(service.Bodies.All(body => !Regex.IsMatch(body, "PRIVATEWORD|confidence|\"(N|W|R)[1-5]\"|player|slot", RegexOptions.IgnoreCase)), "no answer, confidence, player or internal site ID is in any request");
        Check(service.HeaderNames.All(name => new[] { "host", "content-type", "content-length", "user-agent", "accept", "accept-encoding", "connection", "x-unity-version" }.Contains(name.ToLowerInvariant())), "no cookie, credential or mock header: " + string.Join(", ", service.HeaderNames));
        report.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(root, "report.txt"), report.ToString());
        Debug.Log("[hosted support] " + (failures == 0 ? "ALL CHECKS PASSED" : failures + " FAILED"));
        UnityEditor.EditorApplication.ExitPlaymode();
    }

    private IEnumerator Control()
    {
        service.Reset("ok");
        yield return Begin("No AI, four rounds", 1, true);
        foreach (string[] plan in new[] { new[] { "D2" }, new[] { "C1" }, new[] { "B4" }, new[] { "A4" } })
        {
            yield return Plan(plan);
            Flow.DevAdvanceBoard();
            yield return Message(3f);
            Check(Flow.DevInterventionLabel == "Neutral message" && Flow.DevMessage == StudyProtocol.NeutralMessage && !Flow.DevAiShown, "  neutral message");
            yield return Finish(false);
        }
        List<ResearchRow> rows = ResearchCsv.Read(ReviewStudyFlow.DevResearchCsv);
        Check(rows.Where(r => r.EventType == "message_shown").All(r => r["message_source"] == "neutral" && r["message_status"] == "neutral" && r["failure_code"] == ""), "  neutral is never recorded as an outage");
        Check(service.Posts.Count == 0 && service.Ends.Count == 0, "  a whole No AI game contacts nothing");
    }

    private IEnumerator Healthy(int condition)
    {
        service.Reset("ok");
        yield return Begin("Four healthy rounds, " + Codes[condition], condition, true);
        string[][] plans = { new[] { "D2" }, new string[0], new[] { "B4" }, new[] { "A2" } }; // round 2: a confirmed empty plan
        for (int r = 0; r < 4; r++)
        {
            yield return Plan(plans[r]);
            if (r == 0)
            {
                Flow.DevToggleDestination(Id("A4"));
                Flow.DevAdvanceBoard();
                yield return Frames(3);
                Check(Flow.DevPhase == "Discuss" && service.Posts.Count == 0, "  a plan the team cannot pay for sends nothing");
                Flow.DevToggleDestination(Id("A4"));
            }
            Flow.DevAdvanceBoard();
            Check(Flow.DevPhase == "WaitForSupport", "  waiting");
            Flow.DevAdvanceBoard(); // a second press while waiting
            Flow.DevPressAction();
            yield return Message();
            Check(Flow.DevInterventionLabel == "AI message" && Flow.DevAiShown && (condition == 2 ? Flow.DevMessage.StartsWith("I recommend ") : Flow.DevMessage.EndsWith("?")), "  round " + (r + 1) + ": [" + Flow.DevInterventionLabel + "] " + Flow.DevMessage);
            Check(service.Posts.Count == r + 1, "  one request for this lock (" + service.Posts.Count + ")");
            if (r == 0) yield return Shot("message-" + Codes[condition]);
            yield return Finish(true);
        }
        yield return Until(() => service.Ends.Count > 0, 5f);
        yield return Menu();
        yield return new WaitForSecondsRealtime(.5f);
        Check(service.Posts.Count == 4 && service.Ends.Count == 1, $"  four requests and one end ({service.Posts.Count}, {service.Ends.Count})");
        string csv = File.ReadAllText(Path.Combine(data, ResearchStore.DatasetName));
        List<ResearchRow> shown = ResearchCsv.Read(csv).Where(r => r.EventType == "message_shown" && r["message_source"] == "openai" && r["message_status"] == "shown").ToList();
        Check(shown.Count >= 4 && shown.All(r => r["ai_shown"] == "true" && r["provider"] == "openai" && r["model"] == StandIn.Model && r["prompt_version"] == StandIn.Prompt && r["latency_ms"] != "" && r["message_text"].Length > 10), "  the record names source, model, prompt version, text and latency");
    }

    private IEnumerator Failures()
    {
        service.Reset("ok");
        yield return Begin("Outages, then recovery", 3, true);
        (string mode, string code)[] rounds = { ("quota", "quota_exhausted"), ("html", "protocolerror_502"), ("hang", "client_timeout"), ("ok", null) };
        for (int r = 0; r < rounds.Length; r++)
        {
            service.Mode = rounds[r].mode;
            yield return Plan(r == 0 ? new[] { "D2" } : r == 1 ? new[] { "C1" } : r == 2 ? new[] { "B4" } : new[] { "A2" });
            string[] plan = Flow.DevDraft;
            float started = Time.realtimeSinceStartup;
            Flow.DevAdvanceBoard();
            yield return Message(16f);
            float took = Time.realtimeSinceStartup - started;
            if (rounds[r].code == null) Check(Flow.DevAiShown && Flow.DevInterventionLabel == "AI message", "  a later round works again, with the complete history");
            else
            {
                Unavailable(rounds[r].mode);
                ResearchRow row = ResearchCsv.Read(ReviewStudyFlow.DevResearchCsv).Last(x => x.EventType == "message_shown");
                Check(row["message_source"] == "openai" && row["message_status"] == "unavailable" && row["ai_shown"] == "false" && row["failure_code"] == rounds[r].code && row["provider"] == "" && row["model"] == "" && row["prompt_version"] == "",
                    "  recorded as " + row["failure_code"] + ", with no invented metadata");
                if (rounds[r].mode == "hang") Check(took > 11f && took < 14f, $"  the wait ends by itself after {took:0.0} s");
                if (r == 0) yield return Shot("unavailable");
            }
            Check(Flow.DevDraft.SequenceEqual(plan), "  the plan is untouched");
            Check(service.Posts.Count == r + 1, "  one try only (" + service.Posts.Count + ")");
            yield return Finish(rounds[r].code == null);
        }

        foreach ((string mode, string code) in new[] { ("wrong-game", "mismatched_reply"), ("other-role", "invalid_question"), ("simulation", "provider_mismatch"), ("catalog", "catalog_mismatch"), ("huge", "invalid_reply"), ("redirect", ""), ("words", "protocolerror_503") })
        {
            service.Reset(mode);
            yield return Begin("Reply: " + mode, 3, true);
            yield return Plan("D1");
            Flow.DevAdvanceBoard();
            yield return Message(16f);
            Unavailable(mode);
            string got = ResearchCsv.Read(ReviewStudyFlow.DevResearchCsv).Last(x => x.EventType == "message_shown")["failure_code"];
            Check(code == "" ? got != "" : got == code, "  recorded as " + got);
            Check(service.Posts.Count == 1 && service.Followed == 0, "  one request, and no redirect is followed");
            Flow.DevStop("stopped");
        }
    }

    private IEnumerator Interrupted()
    {
        service.Reset("slow");
        yield return Begin("The stop page is open when the reply arrives", 3, true);
        yield return Plan("D1");
        Flow.DevAdvanceBoard();
        yield return Frames(3);
        Flow.DevStopPage(true);
        yield return new WaitForSecondsRealtime(3f);
        Check(Flow.DevPhase == "WaitForSupport" && !Flow.DevAiShown, "  nothing is shown behind it");
        Flow.DevStopPage(false);
        yield return Message(3f);
        Check(Flow.DevAiShown, "  shown once the page is closed");
        ResearchRow row = ResearchCsv.Read(ReviewStudyFlow.DevResearchCsv).Last(x => x.EventType == "message_shown");
        Check(long.Parse(row["latency_ms"]) < 2600, "  the time behind the page is not latency (" + row["latency_ms"] + " ms)");
        Flow.DevStop("stopped");

        service.Reset("slow");
        yield return Begin("A player withdraws while waiting", 2, true);
        yield return Plan("D1");
        Flow.DevAdvanceBoard();
        yield return Frames(3);
        Flow.DevStop("withdrawn");
        yield return new WaitForSecondsRealtime(3f);
        Check(Flow.DevPhase == "Complete" && !Flow.DevAiShown, "  the reply is dropped");
        int ends = service.Ends.Count(end => end.Contains(service.Games.Last())); // the previous game's own end may still arrive
        Check(service.Posts.Count == 1 && ends == 1, "  one request, one end (" + service.Posts.Count + ", " + ends + ")");

        service.Reset("slow");
        yield return Begin("Back to the menu while waiting, then a new game", 3, false);
        yield return Plan("D1");
        Flow.DevAdvanceBoard();
        yield return Frames(3);
        string first = service.Games.LastOrDefault();
        yield return Menu();
        yield return new WaitForSecondsRealtime(2.5f);
        Check(service.Ends.Count == 1, "  one end for the abandoned game (" + service.Ends.Count + ")");
        service.Mode = "ok";
        service.Mark = service.Posts.Count;
        yield return Begin("The new game", 2, false);
        yield return Plan("D2");
        Flow.DevAdvanceBoard();
        yield return Message();
        Check(Flow.DevAiShown && Flow.DevMessage.StartsWith("I recommend ") && service.Games.Last() != first, "  it has its own identity and its own answer");
        yield return Menu();
    }

    private IEnumerator SamplesStayInTheEditor()
    {
        service.Reset("ok");
        ReviewStudyFlow.HostedTestOrigin = null;
        report.AppendLine("== Editor with support Off, and scripted starts");
        yield return Menu();
        FindAnyObjectByType<StartMenuController>().StartGame(true);
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Setup");
        yield return Frames(4);
        ReviewStudyFlow.HostedTestOrigin = "http://127.0.0.1:" + Port; // even with a hosted address set
        yield return new WaitForEndOfFrame(); // after this frame's screen, as a real press is
        Flow.DevStartPractice(3);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null && Flow.DevInPractice);
        Flow.DevSkipPractice();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Observe");
        yield return Plan("D1");
        Flow.DevAdvanceBoard();
        yield return Message(3f);
        Check(Flow.DevInterventionLabel == "Sample AI message (offline preview)" && service.Posts.Count == 0, "  a scripted start uses the offline sample and sends nothing");
        ReviewStudyFlow.HostedTestOrigin = null;
    }

    /// <summary>Stands in for the hosted service. Never contacts OpenAI.</summary>
    private sealed class StandIn : IDisposable
    {
        public const string Model = "stand-in-model", Prompt = "cedar-v3.rules-2.roles-1.schema-2.cedar-catalog-2";
        public readonly List<string> Posts = new List<string>(), Ends = new List<string>(), Bodies = new List<string>(), Hosts = new List<string>(), Games = new List<string>();
        public readonly HashSet<string> HeaderNames = new HashSet<string>();
        public volatile string Mode = "ok";
        public int Mark, Followed;
        private readonly HttpListener listener = new HttpListener();

        public StandIn(int port)
        {
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            new Thread(() =>
            {
                while (true)
                {
                    HttpListenerContext call;
                    try { call = listener.GetContext(); } catch (Exception) { return; }
                    ThreadPool.QueueUserWorkItem(_ => { try { Handle(call); } catch (Exception) { /* the game hung up */ } });
                }
            }) { IsBackground = true }.Start();
        }

        public void Reset(string mode)
        {
            Mode = mode;
            Posts.Clear();
            Ends.Clear();
            Mark = Followed = 0;
        }

        private void Handle(HttpListenerContext call)
        {
            string body, path = call.Request.Url.AbsolutePath, mode = Mode;
            using (var reader = new StreamReader(call.Request.InputStream, Encoding.UTF8)) body = reader.ReadToEnd();
            lock (Posts)
            {
                Hosts.Add(call.Request.UserHostName);
                Bodies.Add(body);
                foreach (string name in call.Request.Headers.AllKeys) HeaderNames.Add(name);
                if (path == "/v3/support/end") Ends.Add(body);
                else if (path == "/v3/support") { Posts.Add(body); Games.Add(Field(body, "game")); }
                else Followed++;
            }
            if (path == "/v3/support/end") { Send(call, 200, "{\"ended\":true}"); return; }
            string good = Answer(body);
            switch (mode)
            {
                case "slow": Thread.Sleep(1800); Send(call, 200, good); break;
                case "hang": Thread.Sleep(20000); Send(call, 200, good); break;
                case "quota": Send(call, 429, "{\"error\":\"quota_exhausted\"}"); break;
                case "html": Send(call, 502, "<html><body>Bad gateway: secret host name</body></html>"); break;
                case "words": Send(call, 503, "{\"error\":\"something a proxy wrote\"}"); break;
                case "redirect": call.Response.AddHeader("Location", "/elsewhere"); Send(call, 307, ""); break;
                case "huge": Send(call, 200, good.Replace("\"message\":\"", "\"message\":\"" + new string('x', 60000))); break;
                case "wrong-game": Send(call, 200, good.Replace(Field(body, "game"), GameHistory.NewToken())); break;
                case "simulation": Send(call, 200, good.Replace("\"provider\":\"openai\"", "\"provider\":\"simulation\"")); break;
                case "catalog": Send(call, 200, good.Replace("\"catalog_version\":\"cedar-catalog-2\"", "\"catalog_version\":\"cedar-catalog-1\"")); break;
                case "other-role": Send(call, 200, Regex.Replace(good, "\"message\":\"[^\"]*\"", "\"message\":\"I recommend D1 for 1 EP.\"")); break;
                default: Send(call, 200, good); break;
            }
        }

        private static void Send(HttpListenerContext call, int status, string body)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            call.Response.StatusCode = status;
            call.Response.ContentType = body.StartsWith("<") ? "text/html" : "application/json";
            call.Response.ContentLength64 = bytes.Length;
            call.Response.OutputStream.Write(bytes, 0, bytes.Length);
            call.Response.Close();
        }

        private static string Field(string body, string name) => Regex.Match(body, "\"" + name + "\":\"?([^\",}]*)").Groups[1].Value;

        /// <summary>The team's own plan as the recommendation, or a fixed question, in the service's reply format.</summary>
        private static string Answer(string body)
        {
            Match plan = Regex.Match(body, "\"provisional\":\\{\"targets\":\\[([^\\]]*)\\],\"cost\":([0-9]+)\\},\"proposals\"");
            string condition = Field(body, "condition"), names = plan.Groups[1].Value.Replace("\"", "").Replace(",", " and ");
            string head = "{\"version\":\"" + Field(body, "version") + "\",\"game\":\"" + Field(body, "game") + "\",\"request_id\":\"" + Field(body, "request_id") + "\",\"lock_id\":\"" + Field(body, "lock_id") + "\",\"round\":" + Field(body, "round") +
                ",\"locale\":\"en\",\"condition\":\"" + condition + "\",\"provider\":\"openai\",\"model\":\"" + Model + "\",\"prompt_version\":\"" + Prompt + "\",\"catalog_version\":\"cedar-catalog-2\",\"usage\":{\"reported\":true,\"input_tokens\":1,\"cached_input_tokens\":0,\"output_tokens\":1},";
            string reply = condition == StudyProtocol.DirectRecommendation
                ? head + "\"question_id\":null,\"plan_id\":\"p1\",\"reason_id\":\"keeps_current_plan\",\"limit_id\":\"sites_left\",\"targets\":[" + plan.Groups[1].Value + "],\"cost\":" + plan.Groups[2].Value + ",\"message\":\"" + (names == "" ? "I recommend sending no one this round." : "I recommend " + names + " for " + plan.Groups[2].Value + " EP.") + " It matches the team's current plan.\"}"
                : head + "\"question_id\":\"evidence_change\",\"phrasing_id\":\"a\",\"targets\":[],\"cost\":0,\"message\":\"What evidence would most change your assessment of the current plan?\"}";
            return Regex.Replace(reply, "\"message\":\"([^\"]*)\"", "$0,\"display_message\":\"$1\"");
        }

        public void Dispose() { try { listener.Close(); } catch (Exception) { /* already closed */ } }
    }
}
#endif
