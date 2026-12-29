using System;
using System.Collections;
using System.Linq;
using System.Text;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.Networking;

// Stage 5 AI support for the scored four-round Cedar run: the per-game history, and one request per
// provisional lock. A web player asks the hosted service of its build (ReviewStudyFlow.Hosted.cs). The
// Editor and native development builds use the separate loopback service (backend/stage5, port 8788),
// off unless a researcher selects a provider; offline samples and the v2 mock keep working exactly as before.
// The history is captured in every condition. Only the two AI conditions ever send it.
public sealed partial class ReviewStudyFlow
{
    public const string Stage5SettingKey = "CLSR.Stage5.Provider";
    public const string Stage5Simulation = SupportRoute.Simulation, Stage5OpenAi = SupportRoute.OpenAi;
    /// <summary>Longer than the service's own 9-second limit, so its answer or failure can arrive.</summary>
    private const int Stage5TimeoutSeconds = 12;

    // ------------------------------------------------------------------ configuration
    /// <summary>
    /// The provider chosen outside the participant screens, or null (off). Editor: Tools > CLSR Modes >
    /// Stage 5 AI Support, optionally remembered in UserSettings. Native development build: -clsrSupport NAME.
    /// Native release builds have no Stage 5 path. A web player never reads this: see <see cref="ChooseSupport"/>.
    /// </summary>
    private static string ConfiguredStage5Provider
    {
        get
        {
            if (!LocalBackendAvailable) return null;
#if UNITY_EDITOR
            string chosen = UnityEditor.SessionState.GetString(Stage5SettingKey, "");
            if (chosen == Stage5OpenAi && (AutomatedResearchFolder != null || Application.isBatchMode)) return null;
#else
            string[] args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-clsrSupport");
            string chosen = at >= 0 && at + 1 < args.Length ? args[at + 1] : "";
#endif
            return chosen == Stage5Simulation || chosen == Stage5OpenAi ? chosen : null;
        }
    }

    /// <summary>message_source code in the research record: what really produced the message.</summary>
    private static string Stage5Source(string provider) => provider == Stage5OpenAi ? "openai" : "local_simulation";

    private static string Stage5Label(string provider) => provider == Stage5OpenAi ? Loc.T("ai.408", "AI message") : Loc.T("ai.409", "Simulated AI message (no model)");

    // ------------------------------------------------------------------ the game's own history
    /// <summary>The scored game's timeline, or null in practice and under any other rules.</summary>
    private GameHistory History
    {
        get
        {
            if (session == null || OnlinePlay || InPractice || !FourRounds || BalancePreview) return null;
            return session.History ??= new GameHistory(scenario.Spec.RulesetId, scenario.View());
        }
    }

    /// <summary>A scored scene or a restart: whatever came before is closed, and the timeline is empty.</summary>
    private void BeginHistory()
    {
        if (session == null) return;
        CloseHistory();
        session.History = null;
        Capture(_ => { }); // creates it for a scored scene
    }

    /// <summary>
    /// One step of the timeline, in every condition and with AI off too. A problem here only makes the
    /// timeline unusable: play, the event log and the research record always continue.
    /// </summary>
    private void Capture(Action<GameHistory> step)
    {
        try
        {
            GameHistory history = History;
            if (history != null) step(history);
        }
        catch (Exception problem)
        {
            session?.History?.Abandon("capture_error");
            Debug.LogWarning("AI support history: " + problem.GetType().Name + ". This game continues without AI messages from Stage 5.");
        }
    }

    private void CaptureRelease() => Capture(history => history.Release(scenario.View()));

    private void CaptureProvisionalLock() => Capture(history =>
    {
        string[] roots = scenario.CurrentScenario.nodes.Where(n => n.parentNodeId == ScenarioSpec_CampId).Select(n => n.nodeId).ToArray();
        string[] labels = BranchChoices();
        history.LockProvisional(scenario.View(), Targets(provisional), initialResponses.Select(response =>
        {
            int branch = Array.IndexOf(labels, response.Branch);
            return new SupportProposal(Targets(response.Plan), SupportReason(response.Reason), branch >= 0 ? roots[branch] : null);
        }));
    });

    private void CaptureFinalLock() => Capture(history => history.LockFinal(scenario.View(), Targets(finalPlan)));

    private void CaptureOutcome(DayOutcome outcome) => Capture(history => history.Resolve(outcome, scenario.View()));

    /// <summary>Completion, withdrawal, restart or menu. Tells the service to forget the token, if it knows it.</summary>
    private static void CloseHistory()
    {
        GameHistory history = session?.History;
        if (history == null || history.Closed) return;
        history.Close();
        string url = session.Support.EndUrl; // the route outlives the game it belongs to
        if (!history.RemoteOpened || url == null) return;
        UnityWebRequest request = Stage5Post(url,
            "{\"version\":" + SupportSnapshot.Quote(SupportEnvelope.Version) + ",\"game\":" + SupportSnapshot.Quote(history.Token) + "}");
        request.timeout = 2;
        try { request.SendWebRequest().completed += _ => request.Dispose(); }
        catch (InvalidOperationException) { request.Dispose(); }
    }

    // ------------------------------------------------------------------ one request per provisional lock
    private static UnityWebRequest Stage5Post(string url, string json)
    {
        var request = new UnityWebRequest(url, "POST")
        {
            uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
            downloadHandler = new DownloadHandlerBuffer(),
            timeout = Stage5TimeoutSeconds,
            redirectLimit = 0,
        };
        request.SetRequestHeader("Content-Type", "application/json");
        return request;
    }

    private void StartStage5Support()
    {
        string provider = session.Stage5Provider, condition = StudyProtocol.ConditionCode(session.Condition);
        GameHistory history = History;
        string problem = session.Support.Problem ?? (history == null ? "history_missing" : history.Problem);
        if (problem != null)
        {
            Stage5Unavailable(provider, 0, problem);
            return;
        }
        string requestId = GameHistory.NewToken();
        string payload = SupportEnvelope.Build(history, condition, provider, requestId, session.Locale);
        Go(Phase.WaitForSupport); // Leave the submit phase before sending; no second click can resend.
        LogEvent("intervention_requested", "condition", condition, "day", game.CurrentDay,
            "source", Stage5Source(provider), "payload_bytes", Encoding.UTF8.GetByteCount(payload));
        RecordMessageRequested(Stage5Source(provider));
        StartCoroutine(RequestStage5(history, provider, condition, requestId, payload));
    }

    private IEnumerator RequestStage5(GameHistory history, string provider, string condition, string requestId, string payload)
    {
        string lockId = history.Current.LockId;
        int round = history.Current.Round;
        double requestedAt = SessionClock;
        UnityWebRequest request = Stage5Post(session.Support.SupportUrl, payload);
        supportRequest = request; // OnDestroy aborts it if the scene goes away
        UnityWebRequestAsyncOperation pending = null;
        try { pending = request.SendWebRequest(); }
        catch (InvalidOperationException) { /* Network disabled in this editor/build. */ }
        if (pending != null) history.RemoteOpened = true;
        // The transport has its own timeout. This clock also ends a wait that a browser or proxy leaves open,
        // and a body far beyond any valid answer. One try only: a request that is cut off is never repeated.
        double deadline = Time.realtimeSinceStartupAsDouble + Stage5TimeoutSeconds + .5;
        string cut = null;
        while (pending != null && !pending.isDone && cut == null)
        {
            if (request.downloadedBytes > SupportReplyCheck.MaxBytes) cut = "invalid_reply";
            else if (Time.realtimeSinceStartupAsDouble > deadline) cut = SupportFailure.Timeout;
            else yield return null;
        }
        if (cut != null) request.Abort();
        double latency = SessionClock - requestedAt;
        Stage5Reply reply = pending == null || cut != null ? null : ParseStage5(request.downloadHandler.text);
        string failure = pending == null ? SupportFailure.Network : cut ??
            (request.result == UnityWebRequest.Result.Success ? null :
                SupportFailure.Of(reply?.error, request.result.ToString(), request.responseCode, request.error == "Request timeout"));
        request.Dispose();
        if (supportRequest == request) supportRequest = null;

        // A reply belongs to one lock of one game. After a stop, restart or new game it is dropped unseen.
        bool Waiting() => session != null && session.History == history && !history.Closed &&
            history.Current?.LockId == lockId && phase == Phase.WaitForSupport;
        while (stopOpen && Waiting()) yield return null; // never counted as displayed behind another screen
        if (!Waiting()) yield break;

        PublicView view = scenario.View();
        failure = failure ?? SupportReplyCheck.Problem(reply, history, provider, condition,
            requestId, lockId, round, view, Names, session.Locale, LanguageSettings.Words(Languages.Find(session.Locale)));
        // The checked selection once more in the words of the screens, in every language: the player may read another one than
        // the request named, now or later. Nothing is asked again.
        Func<Wording, string> texts = null;
        if (failure == null)
        {
            var said = new System.Collections.Generic.Dictionary<string, string>();
            foreach (Language language in Languages.All)
                if (language.Available) said[language.Code] = SupportText.Shown(LanguageSettings.Words(language), reply, condition, view, Names);
            texts = words => said.TryGetValue(words.Language.Code, out string text) ? text : null;
            if (said.Values.Any(string.IsNullOrEmpty)) failure = "invalid_translation";
        }
        if (failure != null)
        {
            Stage5Unavailable(provider, latency, failure);
            yield break;
        }
        history.Pin(reply.prompt_version, reply.model);
        string model = string.IsNullOrEmpty(reply.model) ? null : reply.model;
        ShowIntervention(() => Stage5Label(provider), texts, true);
        LogIntervention("shown", provider, model, reply.prompt_version, latency, null);
        RecordMessage("shown", Stage5Source(provider), provider, model, reply.prompt_version, latency, null, reply.insight_id);
        history.NoteSelection(reply.insight_id);
        LogEvent("intervention_selection", "round", round, "catalog_version", reply.catalog_version,
            "insight", reply.insight_id, "limit", reply.limit_id, "recommended_targets", string.Join(",", SupportReplyCheck.Targets(reply, Names)),
            "recommended_cost", reply.cost, "matches_provisional", reply.matches_provisional);
        if (reply.usage != null && reply.usage.reported)
            LogEvent("support_usage", "round", round, "input_tokens", reply.usage.input_tokens,
                "cached_input_tokens", reply.usage.cached_input_tokens, "output_tokens", reply.usage.output_tokens);
    }

    /// <summary>The fixed notice. Never a substitute message, another provider or a second try.</summary>
    private void Stage5Unavailable(string provider, double latency, string failure)
    {
        ShowUnavailable();
        LogIntervention("unavailable", provider, null, null, latency, failure);
        RecordMessage("unavailable", Stage5Source(provider), null, null, null, latency, failure);
    }

    private static Stage5Reply ParseStage5(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > SupportReplyCheck.MaxCharacters) return null;
        try { return JsonUtility.FromJson<Stage5Reply>(json); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Stopping a session: the pending request ends now, and its coroutine finds nothing to show.</summary>
    private void CancelStage5Request()
    {
        if (session?.Stage5Provider != null) supportRequest?.Abort();
    }
}
