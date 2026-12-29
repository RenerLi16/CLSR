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
/// Plays recorded sessions through the real screens with scripted pointer and key events, in every study
/// condition, and keeps its own account of what it did: which sites it pressed, which answers it chose,
/// when each step began and ended by its own clock. The account (truth.json) never reads the research
/// record; Tools/ResearchData/check_research_csv.py compares the two. All answers are invented.
/// Two sessions give every answer to "What most influenced" once through each support path. A listener on this
/// computer stands in for the services: it keeps what was sent and answers "unavailable". Nothing live is called.
/// Started by Tools > CLSR Modes > Run Research Data Check. Output: Logs/CedarRefinement/08/TAG/research.
/// </summary>
public sealed class ResearchRunDriver : MonoBehaviour
{
    [Serializable] private sealed class Truth { public string note = "Scripted fictional sessions. No real participants."; public List<Play> sessions = new(); }
    [Serializable] private sealed class Play
    {
        public string label, session_id, condition, end;
        public bool extended, recorded, skip_timers;
        public int rescued;
        public List<StepTime> steps = new();
        public List<Edit> edits = new();
        public List<Look> looks = new();
        public List<PlanMade> plans = new();
        public List<Reply> replies = new();
        public List<Round> rounds = new();
        public List<Pause> pauses = new();
    }
    [Serializable] private sealed class StepTime { public string phase; public int slot; public float seconds; }
    [Serializable] private sealed class Edit { public int round, slot; public string phase, site; public bool added; }
    [Serializable] private sealed class Look { public int round, slot; public string site; public bool lost; public int wheel; public int count = -1; public bool unsure; }
    [Serializable] private sealed class PlanMade { public int round, slot; public string stage; public string[] targets; public int cost; }
    [Serializable] private sealed class Reply { public int round, slot; public string form, question, status, code, text; }
    [Serializable] private sealed class Round { public int round, opening, spent, rescued, total; public string message; public bool ai_shown; }
    [Serializable] private sealed class Pause { public string phase; public float seconds; }

    /// <summary>One round of a script. Null look = skip. Plans are the sites pressed, in order.</summary>
    private sealed class Script
    {
        public string[] Looks, Discuss, Reconsider = Array.Empty<string>();
        public string[][] Private;
        public bool Mock, SkipForms;
        /// <summary>The reason each player gives: an option code, "skip", or "" to leave the question alone.</summary>
        public string[] Reasons;
    }

    private readonly StringBuilder report = new StringBuilder();
    private readonly Truth truth = new Truth();
    private Play play;
    private int failures, shot, round;
    private string root, folder, data;
    private string watched;
    private int watchedSlot;
    private float watchedSince;
    private bool shots;
    private string[] reasons;

    private static ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!UnityEditor.SessionState.GetBool("CLSR.ResearchRun", false)) return;
        UnityEditor.SessionState.SetBool("CLSR.ResearchRun", false);
        var go = new GameObject("Research Run Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<ResearchRunDriver>();
    }

    private void Start()
    {
        Application.runInBackground = true;
        root = CheckOutput.Folder("research");
        folder = Path.Combine(root, "run-" + DateTime.Now.ToString("MMdd-HHmmss"));
        data = Path.Combine(Application.temporaryCachePath, "clsr-research-check", Path.GetFileName(folder)); // the store refuses folders inside the project
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(data);
        ReviewStudyFlow.AutomatedResearchFolder = data;
        StartCoroutine(Run());
    }

    private void OnDestroy() => ReviewStudyFlow.AutomatedResearchFolder = null;

    /// <summary>The driver's own stopwatch over the steps a team goes through.</summary>
    private void Update()
    {
        if (play == null || Flow == null || Flow.DevInPractice) { watched = null; return; }
        string now = Flow.DevPhase;
        int slot = Flow.DevPlayer + 1;
        if (now == watched && slot == watchedSlot) return;
        float at = Time.realtimeSinceStartup;
        if (watched != null && watched != "Setup" && watched != "ScenarioResult" && watched != "Complete")
            play.steps.Add(new StepTime { phase = watched, slot = watchedSlot, seconds = at - watchedSince });
        watched = now;
        watchedSlot = slot;
        watchedSince = at;
    }

    private void Check(bool ok, string what, bool quiet = false)
    {
        if (ok && quiet) return;
        if (!ok) failures++;
        report.AppendLine((ok ? "PASS " : "FAIL ") + what);
        Save();
    }

    private void Save()
    {
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        File.WriteAllText(Path.Combine(folder, "truth.json"), JsonUtility.ToJson(truth, true));
        File.WriteAllText(Path.Combine(root, "latest.txt"), folder);
    }

    private static IEnumerator Until(Func<bool> condition, float seconds = 30f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }

    private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

    private IEnumerator Shot(string name)
    {
        if (!shots) yield break;
        yield return Frames(3);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, $"{play?.label ?? "x"}-{++shot:00}-{name}.png"));
        yield return Frames(2);
    }

    private static Rect Anchor(string key) => Flow.DevAnchor(key, out Rect rect) ? rect : default;

    private static IEnumerator Settled() { yield return new WaitForSecondsRealtime(.7f); } // new screens ignore the end of a click burst

    private IEnumerator Action()
    {
        yield return Settled();
        yield return GameViewInput.Click(Anchor("action").center);
        yield return Frames(2);
    }

    private IEnumerator PanelAction()
    {
        yield return Settled();
        yield return GameViewInput.Click(Flow.DevPanelAction.center);
        yield return Frames(2);
    }

    private IEnumerator Ready()
    {
        yield return Until(() => Flow.DevPhase == "Handoff", 8f);
        yield return Settled();
        yield return GameViewInput.Click(Flow.DevHandoffReady.center);
        yield return Until(() => Flow.DevPhase != "Handoff", 5f);
        yield return Frames(3);
    }

    private IEnumerator Marker(string site, bool counts = true)
    {
        bool had = Flow.DevDraft.Contains(site);
        yield return GameViewInput.Click(Anchor("marker:" + site).center);
        yield return Frames(1);
        bool has = Flow.DevDraft.Contains(site);
        if (!counts) yield break;
        Check(has != had, $"  {site} {(had ? "leaves" : "joins")} the plan in {Flow.DevPhase}");
        play.edits.Add(new Edit { round = round, slot = Flow.DevPhase == "Initial" ? Flow.DevPlayer + 1 : 0, phase = Flow.DevPhase, site = site, added = has });
    }

    private void Note(string stage) => play.plans.Add(new PlanMade
    {
        round = round, slot = stage == "private" ? Flow.DevPlayer + 1 : 0, stage = stage, targets = Flow.DevDraft, cost = Flow.DevDraftCost
    });

    // ------------------------------------------------------------------ forms
    private IEnumerator ScrollTo(string key)
    {
        for (int i = 0; i < 40; i++)
        {
            if (!Flow.DevFormAnchor(key, out Rect rect)) { yield return Frames(2); continue; }
            Rect view = Flow.DevFormViewport;
            if (rect.yMin >= view.yMin && rect.yMax <= view.yMax) yield break;
            float off = rect.yMax > view.yMax ? rect.yMax - view.yMax : rect.yMin - view.yMin;
            yield return GameViewInput.Wheel(new Vector2(view.xMax - 24f, view.center.y), -Mathf.Sign(off) * Mathf.Clamp(Mathf.Abs(off) / 20f, 1f, 8f));
            yield return Frames(1);
        }
    }

    private IEnumerator Choose(string question, string code)
    {
        for (int attempt = 0; attempt < 3 && Flow.DevSelectedAnswer(question) != code; attempt++)
        {
            yield return ScrollTo(question + ":" + code);
            if (Flow.DevFormAnchor(question + ":" + code, out Rect rect)) yield return GameViewInput.Click(rect.center);
            yield return Frames(1);
        }
        if (Flow.DevSelectedAnswer(question) != code) Check(false, $"  could not select {question} = {code} ({Flow.DevSelectedAnswer(question)})");
    }

    private const string Sentence = "Fictional answer, slot {0}: \"wait, then go\";\n=second line, with a comma and é.";

    private IEnumerator Form(string form, bool skipAll)
    {
        int slot = Flow.DevPlayer + 1, index = 0;
        string[] page = Flow.DevQuestions.Where(q => CedarSurvey.Item(q).Kind != SurveyKind.Text).ToArray();
        Check(page.All(q => Flow.DevSelectedAnswer(q) == ""), $"  round {round} player {slot} {form}: nothing is preselected ({string.Join(", ", Flow.DevQuestions)})");
        foreach (string question in page)
        {
            SurveyOption[] options = CedarSurvey.Item(question).Options.ToArray();
            int turn = (round - 1) * 3 + slot - 1, pick = (turn + index * 2) % options.Length;
            var reply = new Reply { round = round, slot = slot, form = form, question = question };
            if (question == "proposal_reason" && reasons != null)
            {
                string code = reasons[slot - 1];
                if (code == "") reply.status = "unanswered";
                else
                {
                    yield return Choose(question, code);
                    SurveyOption chosen = CedarSurvey.Item(question).Option(code);
                    reply.status = code == "skip" ? "skipped" : chosen.Status;
                    reply.code = chosen?.Code;
                }
            }
            else if (skipAll) { reply.status = "skipped"; yield return Choose(question, "skip"); }
            else if ((turn + index) % 11 == 7) reply.status = "unanswered"; // left alone
            else
            {
                if (turn % 4 == 0 && options.Length > 1) yield return Choose(question, options[(pick + 1) % options.Length].Code); // a change of mind
                yield return Choose(question, options[pick].Code);
                reply.status = options[pick].Status;
                reply.code = options[pick].Code;
            }
            play.replies.Add(reply);
            index++;
        }
        if (round == 1 && slot == 1) yield return Shot(form + "-answered");
        string[] written = Flow.DevQuestions.Where(q => CedarSurvey.Item(q).Kind == SurveyKind.Text).ToArray();
        if (written.Length == 0) yield break;
        yield return PanelAction(); // to the written questions
        yield return Frames(3);
        if (slot == 1) yield return Shot(form + "-written");
        foreach (string question in written)
        {
            var reply = new Reply { round = round, slot = slot, form = form, question = question };
            if (skipAll) { reply.status = "skipped"; yield return Choose(question, "skip"); }
            else if (slot == 3 && question == written[0]) reply.status = "unanswered";
            else
            {
                string text = string.Format(Sentence, slot);
                yield return ScrollTo(question + ":text");
                Flow.DevFormAnchor(question + ":text", out Rect field);
                yield return GameViewInput.Click(field.center);
                yield return GameViewInput.Type(text);
                if (Flow.DevTextAnswer(question) != text) { report.AppendLine("     typed text did not arrive through the field (" + Flow.DevTextAnswer(question).Length + " of " + text.Length + " characters); entered through the form's own handler"); Flow.DevWrite(question, text); }
                reply.status = "answered";
                reply.text = text;
            }
            play.replies.Add(reply);
        }
        if (slot == 1) yield return Shot(form + "-written-done");
    }

    // ------------------------------------------------------------------ one session
    private IEnumerator Open(string label, int condition, bool record, bool extended, bool skipTimers, Vector2Int size)
    {
        UnityEditor.PlayModeWindow.SetCustomRenderingResolution((uint)size.x, (uint)size.y, "CLSR " + size.x + "x" + size.y);
        yield return Frames(6);
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        FindAnyObjectByType<StartMenuController>().StartGame(true); // the researcher setup has the settings these checks press
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Setup");
        yield return Frames(4);
        report.AppendLine($"== {label}: condition {condition}, {size.x}x{size.y}");
        play = new Play { label = label, condition = StudyProtocol.ConditionCode(condition), recorded = record, extended = extended, skip_timers = skipTimers };
        truth.sessions.Add(play);
        yield return Shot("setup-default");
        yield return Press("condition:" + condition);
        if (skipTimers) yield return Press("toggle:skip");
        if (record) yield return Press("toggle:research");
        yield return Frames(3);
        if (record && extended) yield return Press("toggle:extended");
        yield return Shot("setup-chosen");
        if (label == "A")
        {
            // a folder inside the project is refused, and then the game must not start as if it were recording
            ReviewStudyFlow.AutomatedResearchFolder = folder;
            yield return PanelAction();
            yield return Frames(10);
            Check(Flow.DevPhase == "Setup" && !ReviewStudyFlow.DevRecording && ReviewStudyFlow.DevResearchProblem != "", "no start without a usable folder: " + ReviewStudyFlow.DevResearchProblem);
            yield return Shot("setup-refused");
            ReviewStudyFlow.AutomatedResearchFolder = data;
        }
        yield return PanelAction();
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null && Flow.DevGuideStep == "mission");
        yield return Frames(4);
        play.session_id = ReviewStudyFlow.DevSessionId;
        Check(ReviewStudyFlow.DevCondition == condition && ReviewStudyFlow.DevRecording == record && ReviewStudyFlow.DevSkipTimers == skipTimers, "Setup choices arrive in the session");
    }

    private IEnumerator Press(string key)
    {
        yield return Settled();
        if (Flow.DevFormAnchor(key, out Rect rect)) yield return GameViewInput.Click(rect.center);
        else Check(false, "no target " + key);
        yield return Frames(2);
    }

    /// <summary>The guided round with ordinary clicks, following whatever the guide lights.</summary>
    private IEnumerator Practice()
    {
        float end = Time.realtimeSinceStartup + 400f;
        while (Flow.DevPhase != "PracticeResult" && Time.realtimeSinceStartup < end)
        {
            string step = Flow.DevGuideStep, phase = Flow.DevPhase;
            Check(phase != "Handoff" && !Flow.DevSurveyOpen, "  practice step " + step + ": one learner, no form", true);
            if (phase == "TelescopeView") yield return Frames(5);
            else if (step.StartsWith("count-")) { yield return Settled(); yield return GameViewInput.Click(Anchor("report:0").center); }
            else if (step == "branch" || step == "branch-B" || step == "result") { yield return Settled(); yield return GameViewInput.Click(Anchor(step == "branch-B" ? "branch:B" : "branch:A").center); }
            else if (step == "range-ask") { yield return Settled(); yield return GameViewInput.Click(Anchor("marker:G").center); }
            else if ((step.StartsWith("choose-") || step.StartsWith("look-")) && Flow.DevSelectedSite == null) { yield return Settled(); yield return GameViewInput.Click(Anchor("marker:" + step.Substring(step.Length - 1)).center); }
            else if (step.StartsWith("draft-") || step.EndsWith("-D")) { yield return Settled(); yield return GameViewInput.Click(Anchor("marker:" + step.Substring(step.Length - 1)).center); }
            else if (Flow.DevGuideButton("next", out Rect next)) { yield return Settled(); yield return GameViewInput.Click(next.center); }
            else yield return Action();
            yield return Frames(2);
        }
        Check(Flow.DevPhase == "PracticeResult" && Flow.DevTotalRescued == 2 && Flow.DevReachedSites.OrderBy(id => id).SequenceEqual(new[] { "A", "C", "D" }), "guided practice played with clicks: 2 rescued, A, C and D reached");
        yield return Action();
        string record = ReviewStudyFlow.DevResearchCsv;
        Check(record.Contains("practice_complete") && !record.Contains("survey_item") && !record.Contains("proposal_submit") && !record.Contains("look_") && !record.Contains("final_lock"), "the record holds nothing of what was done in practice");
    }

    private IEnumerator SkipPractice()
    {
        yield return Settled();
        if (Flow.DevGuideButton("skip", out Rect rect)) yield return GameViewInput.Click(rect.center);
        else Check(false, "reviewer skip missing");
    }

    private IEnumerator Cedar()
    {
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Observe");
        yield return Frames(6);
        Check(Flow.DevPhase == "Observe" && Flow.DevRound == 1 && Flow.DevBalance == 2, "Cedar Valley round 1");
    }

    private IEnumerator PrivateTurns(Script script)
    {
        yield return Action(); // Private turns
        for (int p = 0; p < 3; p++)
        {
            yield return Ready();
            Check(Flow.DevPhase == "TelescopeSelect" && Flow.DevPlayer == p, $"  round {round} player {p + 1} at the telescope");
            string site = script.Looks[p];
            var seen = new Look { round = round, slot = p + 1, site = site ?? Flow.DevLegalTargets[0], lost = site == null };
            play.looks.Add(seen);
            if (site == null) // begun and cut short: nobody can pass a look
            {
                yield return GameViewInput.Click(Anchor("marker:" + seen.site).center);
                yield return Action();
                yield return Frames(3);
                Flow.DevInterruptLook();
                yield return Frames(2);
            }
            else
            {
                yield return GameViewInput.Click(Anchor("marker:" + site).center);
                yield return Action();
                yield return Until(() => Flow.DevSightingViewing, 15f);
                Rect dial = Flow.DevDial;
                yield return GameViewInput.Drag(dial.center, dial.center + new Vector2(0f, -dial.height * .3f), 5);
                yield return GameViewInput.Wheel(new Vector2(Screen.width * .5f, Screen.height * .5f), 2f);
                yield return new WaitForSecondsRealtime(.6f);
                yield return GameViewInput.Wheel(new Vector2(Screen.width * .5f, Screen.height * .5f), -1f);
                seen.wheel = 3; // three separate gestures
                yield return Shot("look-" + site);
                yield return Until(() => Flow.DevPhase == "TelescopeReport", 20f);
                yield return Settled();
                // invented answers: some right, some wrong, some unsure
                seen.unsure = (round + p) % 4 == 3;
                if (!seen.unsure) seen.count = (round * 2 + p) % 5;
                yield return GameViewInput.Click(Anchor(seen.unsure ? "report:unsure" : "report:" + seen.count).center);
            }
            yield return Frames(3);
        }
        for (int p = 0; p < 3; p++)
        {
            yield return Ready();
            Check(Flow.DevPhase == "Initial" && Flow.DevActionLabel == (round == 4 ? "Propose no dispatch" : "Propose saving LP"), "  empty proposal reads \"" + Flow.DevActionLabel + "\"");
            foreach (string target in script.Private[p]) yield return Marker(target);
            yield return Form("proposal", script.SkipForms);
            Note("private");
            yield return Action();
        }
        yield return Until(() => Flow.DevPhase == "Discuss", 8f);
    }

    /// <summary>Lock and continue; an empty plan needs the second, separate press.</summary>
    private IEnumerator Lock(string stage, string leaving)
    {
        Note(stage);
        bool empty = Flow.DevDraft.Length == 0;
        yield return Action();
        if (!empty) yield break;
        Check(Flow.DevPhase == leaving && Flow.DevActionLabel == "Send no one", "  an empty team plan asks once more");
        yield return Shot("empty-confirm");
        yield return Action();
    }

    private IEnumerator Rounds(Script[] scripts, int[] totals, Action beforeSaving = null)
    {
        for (int r = 0; r < scripts.Length; r++)
        {
            Script script = scripts[r];
            round = r + 1;
            yield return Until(() => Flow.DevPhase == "Observe" && Flow.DevRound == round, 10f);
            Flow.DevMockBackend(script.Mock);
            var made = new Round { round = round, opening = Flow.DevBalance };
            play.rounds.Add(made);
            yield return Shot("round-" + round);
            reasons = script.Reasons;
            yield return PrivateTurns(script);
            reasons = null;
            yield return Shot("discussion");
            foreach (string site in script.Discuss) yield return Marker(site);
            if (round == 2) // the window loses focus for a moment while the team talks
            {
                float from = Time.realtimeSinceStartup;
                Flow.DevAppFocus(false);
                yield return new WaitForSecondsRealtime(1.5f);
                Flow.DevAppFocus(true);
                play.pauses.Add(new Pause { phase = "Discuss", seconds = Time.realtimeSinceStartup - from });
            }
            yield return Lock("provisional", "Discuss");
            yield return Until(() => Flow.DevPhase == "Intervention", 40f);
            yield return Frames(3);
            made.message = Flow.DevMessage;
            made.ai_shown = Flow.DevAiShown;
            Check(Flow.DevPhase == "Intervention" && made.ai_shown == (play.condition != "no_ai" && !script.Mock), $"  message in round {round}: AI shown {made.ai_shown}");
            yield return Shot("message");
            yield return Action();
            yield return Until(() => Flow.DevPhase == "Reconsider", 5f);
            foreach (string site in script.Reconsider) yield return Marker(site);
            Note("reconsidered");
            yield return Action();
            yield return Until(() => Flow.DevPhase == "FinalPlan", 5f);
            made.spent = Flow.DevDraftCost;
            Note("final");
            bool empty = Flow.DevDraft.Length == 0;
            yield return Settled();
            yield return GameViewInput.RapidClicks(Anchor("action").center, 3); // an impatient team
            if (empty) { yield return Frames(2); if (Flow.DevPhase == "FinalPlan") yield return Action(); }
            yield return Frames(3);
            Check(Flow.DevPhase == "Handoff" && !Flow.DevStopOpen, "  extra presses on the lock reach nothing on the next page");
            for (int p = 0; p < 3; p++)
            {
                yield return Ready();
                Check(Flow.DevPhase == "PreOutcome" && Flow.DevPlayer == p, $"  round {round} player {p + 1}: private ratings");
                if (p == 0) yield return Shot("pre-outcome");
                yield return Form("pre_outcome", script.SkipForms);
                yield return PanelAction();
            }
            yield return Until(() => Flow.DevPhase == "Result", 5f);
            yield return Frames(3);
            made.rescued = Flow.DevLastOutcome.Rescued;
            made.total = Flow.DevTotalRescued;
            Check(Flow.DevPhase == "Result" && Flow.DevTotalRescued == totals[r] && Flow.DevLastOutcome.Round == round && Flow.DevLastOutcome.Spent == made.spent,
                $"  round {round} resolved once: {made.rescued} rescued, {made.total} in all (expected {totals[r]})");
            yield return Shot("result");
            yield return Action();
            for (int p = 0; p < 3; p++)
            {
                yield return Ready();
                Check(Flow.DevPhase == "PostOutcome" && Flow.DevPlayer == p, $"  round {round} player {p + 1}: private evaluation");
                if (p == 0) yield return Shot("post-outcome");
                yield return Form(round == 4 ? "post_outcome_final" : "post_outcome", script.SkipForms);
                if (round == 4 && p == 2) beforeSaving?.Invoke(); // the last private form closes and saves the session
                yield return PanelAction();
            }
        }
        yield return Until(() => Flow.DevPhase == "ScenarioResult", 5f);
        Check(Flow.DevPhase == "ScenarioResult" && ReviewStudyFlow.DevScores.Length == 1, "round 4 leads straight to the scenario result (" + string.Join(",", ReviewStudyFlow.DevScores) + ")");
        play.rescued = Flow.DevTotalRescued;
        yield return Shot("scenario-result");
    }

    private IEnumerator Leave()
    {
        yield return PanelAction();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && FindAnyObjectByType<StartMenuController>() != null);
        play = null;
        yield return Frames(4);
    }

    private string Dataset => File.Exists(Path.Combine(data, ResearchStore.DatasetName)) ? File.ReadAllText(Path.Combine(data, ResearchStore.DatasetName)) : "";

    private static Script R(string[] looks, string[][] own, string[] discuss, string[] reconsider = null, bool mock = false, bool skipForms = false) =>
        new Script { Looks = looks, Private = own, Discuss = discuss, Reconsider = reconsider ?? Array.Empty<string>(), Mock = mock, SkipForms = skipForms };
    private static string[] S(params string[] sites) => sites;

    // ------------------------------------------------------------------ every reason, through both support paths
    /// <summary>What each answer must become in a support request, typed here from CEDAR_SURVEY_REVIEW.md.</summary>
    private static readonly Dictionary<string, string> SupportCodes = new Dictionary<string, string>
    {
        ["survivor_estimate"] = "branch_count", ["telescope_observation"] = "other", ["route_costs"] = "difficulty", ["trail_access"] = "access", ["prior_information"] = "previous_search",
        ["rounds_left"] = "days_left", ["points_available"] = "logistics", ["other_uncertain"] = "other", ["prefer_not_to_answer"] = null, ["skip"] = null, [""] = null,
    };

    /// <summary>Stands in for both support services on this computer: keeps each request and answers 503.</summary>
    private sealed class Loopback : IDisposable
    {
        public readonly List<string> Bodies = new List<string>();
        private readonly HttpListener listener = new HttpListener();
        public Loopback(int port)
        {
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        HttpListenerContext call = listener.GetContext();
                        string body;
                        using (var reader = new StreamReader(call.Request.InputStream, Encoding.UTF8)) body = reader.ReadToEnd();
                        if (!call.Request.Url.AbsolutePath.EndsWith("/end")) lock (Bodies) Bodies.Add(body);
                        byte[] reply = Encoding.UTF8.GetBytes("{\"error\":\"provider_disabled\"}");
                        call.Response.StatusCode = 503;
                        call.Response.ContentType = "application/json";
                        call.Response.OutputStream.Write(reply, 0, reply.Length);
                        call.Response.Close();
                    }
                }
                catch (Exception) { /* the listener was closed */ }
            }) { IsBackground = true }.Start();
        }
        public void Dispose() => listener.Close();
    }

    /// <summary>Twelve proposals: nine answers, one skip, one left alone, and the telescope answer again. The other questions are answered as usual.</summary>
    private IEnumerator EveryReason(string label, int condition, bool extended, bool stage5, Vector2Int size)
    {
        string[] codes = CedarSurvey.Item("proposal_reason").Options.Select(o => o.Code).Concat(new[] { "skip", "", "telescope_observation" }).ToArray();
        if (stage5) Array.Reverse(codes);
        Check(codes.Length == 12 && codes.All(SupportCodes.ContainsKey), label + ": every answer has an expected support code");
        string kept = UnityEditor.SessionState.GetString(ReviewStudyFlow.Stage5SettingKey, "");
        UnityEditor.SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, stage5 ? ReviewStudyFlow.Stage5Simulation : "");
        using (var service = new Loopback(stage5 ? 8788 : 8787))
        {
            yield return Open(label, condition, true, extended, true, size);
            yield return SkipPractice();
            yield return Cedar();
            var scripts = Enumerable.Range(0, 4).Select(r => new Script
            {
                Looks = S(null, null, null), Private = new[] { S(), S(), S() }, Discuss = S(), Mock = true, Reasons = codes.Skip(3 * r).Take(3).ToArray(),
            }).ToArray();
            yield return Rounds(scripts, new[] { 0, 0, 0, 0 });
            string[] bodies;
            lock (service.Bodies) bodies = service.Bodies.ToArray();
            File.WriteAllLines(Path.Combine(folder, "support-requests-" + (stage5 ? "v3" : "v2") + ".jsonl"), bodies);
            Check(bodies.Length == 4, label + ": one support request a round (" + bodies.Length + ")");
            for (int r = 0; r < bodies.Length && r < 4; r++)
            {
                string[] sent = Regex.Matches(bodies[r], "\"reason\":(null|\"([a-z_]+)\")").Cast<Match>().Select(m => m.Groups[2].Success ? m.Groups[2].Value : "null").ToArray();
                string[] want = scripts[r].Reasons.Select(c => SupportCodes[c] ?? "null").ToArray();
                if (stage5) { Array.Sort(sent, StringComparer.Ordinal); Array.Sort(want, StringComparer.Ordinal); } // sent without saying who proposed what
                Check(sent.SequenceEqual(want), $"  {label} round {r + 1}: {string.Join(", ", scripts[r].Reasons.Select(c => c == "" ? "left alone" : c))} reach the {(stage5 ? "v3" : "v2")} request as {string.Join(", ", sent)}");
                Check(!bodies[r].Contains("telescope_observation") && !bodies[r].Contains("through the telescope"), "  the private answer itself is not in the request");
            }
        }
        UnityEditor.SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, kept);
        yield return PanelAction();
        yield return Until(() => Flow.DevPhase == "Complete", 5f);
        play.end = "completed";
        yield return Leave();
    }

    /// <summary>Only the failed save and its retry, after two rounds of saves by quick sessions.</summary>
    private IEnumerator RetryOnly()
    {
        shots = true;
        string before = null;
        FileStream busy = null;
        foreach (string label in new[] { "R1", "R2" })
        {
            yield return Open(label, 1, true, false, true, new Vector2Int(1280, 720));
            yield return SkipPractice();
            yield return Cedar();
            if (label == "R2")
            {
                before = Dataset;
                busy = new FileStream(Path.Combine(data, ".cedar_research.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            for (int r = 0; r < 4; r++)
            {
                Flow.DevOpenRoundBoard();
                Flow.DevCompleteRound();
                Flow.DevAfterResult();
                yield return Frames(2);
            }
            yield return Until(() => Flow.DevPhase == "ScenarioResult", 5f);
            if (label == "R2")
            {
                Check(ReviewStudyFlow.DevUnsaved == 1 && Dataset == before, "a blocked save changes nothing and is reported: " + ReviewStudyFlow.DevResearchProblem);
                yield return Press("retry");
                Check(ReviewStudyFlow.DevUnsaved == 1 && Dataset == before, "a retry while it is still blocked keeps waiting");
                busy.Dispose();
                yield return Press("retry");
                yield return Frames(4);
                Check(ReviewStudyFlow.DevUnsaved == 0 && Dataset.StartsWith(before, StringComparison.Ordinal) && Dataset.Contains(play.session_id), "one press on Try saving again adds the session after the ones already there");
                yield return Shot("save-retried");
            }
            yield return PanelAction();
            yield return Until(() => Flow.DevPhase == "Complete", 5f);
            yield return Leave();
        }
        report.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
        Save();
        UnityEditor.EditorApplication.ExitPlaymode();
    }

    private IEnumerator Run()
    {
        if (UnityEditor.SessionState.GetBool("CLSR.ResearchRun.RetryOnly", false))
        {
            UnityEditor.SessionState.SetBool("CLSR.ResearchRun.RetryOnly", false);
            yield return RetryOnly();
            yield break;
        }
        // 1. the whole game: guided practice, real clocks, twelve real looks, extended questionnaire
        shots = true;
        yield return Open("A", 3, true, true, false, new Vector2Int(1280, 720));
        yield return Practice();
        yield return Cedar();
        yield return Rounds(new[]
        {
            R(S("C1", "W2", "N2"), new[] { S("C1"), S(), S("W1", "N1") }, S("W1", "N1", "N1", "C1")),
            R(S("C2", "W3", "W4"), new[] { S("C2"), S("R1", "C2", "C2"), S("C2") }, S("C2"), S("R1")),
            R(S("R2", "R4", "N1"), new[] { S("W3"), S("R2"), S() }, S("W3", "R2")),
            R(S("R3", "R5", "C3"), new[] { S("C3"), S("N2", "R5"), S() }, S("N2", "R5"), S("C3")),
        }, new[] { 1, 2, 6, 18 });
        yield return PanelAction();
        yield return Until(() => Flow.DevPhase == "Complete", 5f);
        yield return Shot("complete");
        play.end = "completed";
        Check(ReviewStudyFlow.DevUnsaved == 0 && Dataset.Contains(play.session_id), "session A is in the dataset");
        yield return Leave();

        // 2. straight after it: direct recommendations that fail to arrive in two rounds, some looks skipped, saving in round 1
        yield return Open("B", 2, true, false, true, new Vector2Int(960, 600));
        yield return SkipPractice();
        yield return Cedar();
        yield return Rounds(new[]
        {
            R(S(null, null, "N1"), new[] { S(), S(), S("N1") }, S(), null, true),
            R(S("W1", null, null), new[] { S("W1"), S("W2"), S() }, S("W1", "R1"), null, true),
            R(S(null, "C2", null), new[] { S("C1"), S(), S() }, S("C1", "N1"), S("N1")),
            R(S(null, null, null), new[] { S(), S("R2"), S("W3") }, S("W3", "W4")),
        }, new[] { 0, 1, 1, 5 });
        yield return PanelAction();
        yield return Until(() => Flow.DevPhase == "Complete", 5f);
        play.end = "completed";
        yield return Leave();

        // 3. no assistant, every question skipped, nobody ever sent; the save fails once and is tried again
        yield return Open("C", 1, true, false, true, new Vector2Int(1366, 768));
        yield return SkipPractice();
        yield return Cedar();
        FileStream busy = null;
        string before = null;
        Script idle = R(S(null, null, null), new[] { S(), S(), S() }, S(), null, false, true);
        yield return Rounds(new[] { idle, idle, idle, idle }, new[] { 0, 0, 0, 0 }, () =>
        {
            before = Dataset;
            busy = new FileStream(Path.Combine(data, ".cedar_research.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        });
        Check(ReviewStudyFlow.DevUnsaved == 1 && Dataset == before, "a blocked save changes nothing and is reported: " + ReviewStudyFlow.DevResearchProblem);
        yield return Shot("save-failed");
        yield return Press("retry");
        Check(ReviewStudyFlow.DevUnsaved == 1 && Dataset == before, "a retry while it is still blocked keeps waiting");
        busy.Dispose();
        yield return Press("retry");
        yield return Frames(4);
        Check(ReviewStudyFlow.DevUnsaved == 0 && Dataset.StartsWith(before, StringComparison.Ordinal) && Dataset.Contains(play.session_id), "the retry adds the session after the ones already there");
        yield return Shot("save-retried");
        yield return PanelAction();
        yield return Until(() => Flow.DevPhase == "Complete", 5f);
        play.end = "completed";
        yield return Leave();

        // 4. a player withdraws in round 2: only the fact stays
        shots = false;
        yield return Open("D", 3, true, true, true, new Vector2Int(1280, 720));
        shots = true;
        yield return SkipPractice();
        yield return Cedar();
        round = 1;
        yield return PrivateTurns(R(S(null, null, null), new[] { S("W1"), S("C1"), S("R1") }, S()));
        yield return Marker("C1");
        yield return Settled();
        yield return GameViewInput.Click(Anchor("help").center);
        yield return Frames(3);
        yield return Shot("help-stop");
        yield return Settled();
        yield return GameViewInput.Click(Anchor("helpstop").center);
        yield return Frames(3);
        Check(Flow.DevStopOpen, "Stop session asks first");
        yield return Shot("stop");
        Flow.DevStop("withdrawn");
        yield return Until(() => Flow.DevPhase == "Complete", 5f);
        yield return Shot("withdrawn");
        play.end = "withdrawn";
        Check(Dataset.Contains(play.session_id) && Directory.GetFiles(Path.Combine(data, "staging")).Length == 0, "the withdrawn session keeps a status record and no staged file");
        yield return Leave();

        // 5. the ordinary, non-recording game leaves no trace
        string settled = Dataset;
        shots = false;
        yield return Open("E", 2, false, false, true, new Vector2Int(1280, 720));
        yield return SkipPractice();
        yield return Cedar();
        round = 1;
        yield return PrivateTurns(R(S(null, null, null), new[] { S("W1"), S(), S() }, S()));
        while (Flow.DevPhase == "Discuss" && Flow.DevRound <= 4)
        {
            Flow.DevCompleteRound();
            Flow.DevAfterResult();
            Flow.DevOpenRoundBoard();
            yield return null;
        }
        Flow.DevFinishRun();
        play.end = "not recorded";
        Check(Flow.DevPhase == "Complete" && Dataset == settled && ReviewStudyFlow.DevResearchCsv == "" && Directory.GetFiles(Path.Combine(data, "staging")).Length == 0, "a session without recording writes nothing");
        yield return Leave();

        // 6 and 7. every answer to the reason question, standard and extended, through the v2 mock and the Stage 5 path
        yield return EveryReason("F", 2, false, false, new Vector2Int(960, 600));
        yield return EveryReason("G", 3, true, true, new Vector2Int(1280, 720));

        ResearchDataset.Validate(ResearchCsv.Read(Dataset)); // throws on any structural problem
        File.Copy(Path.Combine(data, ResearchStore.DatasetName), Path.Combine(folder, "cedar_research.csv"), true);
        report.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
        Save();
        Debug.Log("[research run] " + (failures == 0 ? "ALL CHECKS PASSED" : failures + " FAILED") + " " + folder);
        UnityEditor.EditorApplication.ExitPlaymode();
    }
}
#endif
