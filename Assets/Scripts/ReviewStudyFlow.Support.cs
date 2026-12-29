using System;
using System.Collections;
using System.Linq;
using System.Text;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class ReviewStudyFlow
{
    private const string SupportUrl = "http://127.0.0.1:8787/v1/support";
    private const string MockOnlyHeader = "X-CLSR-Mock-Only";

    private bool showedSupportMessage;
    private UnityWebRequest supportRequest;

    [Serializable]
    private sealed class SupportReply
    {
        public string version, condition, provider, message, model, prompt_version;
    }

    // English and the language on screen are both built from the same decided facts, never one from the other.
    private static string NeutralText => Loc.T("neutral.538", StudyProtocol.NeutralMessage);
    private static string UnavailableTitle => Loc.T("ai.405", "Support unavailable");
    private static string UnavailableText => Loc.T("ai.406", "No support message was shown. Continue with the team plan.");

    /// <summary>One decided message in each language, all from the same facts and put into words once.</summary>
    private static Func<Wording, string> InEveryLanguage(Func<string> build) => LanguageSettings.Texts(build);

    private void StartIntervention()
    {
        showedSupportMessage = false;
        if (InPractice)
        {
            // the same neutral text in every condition; nothing is requested or recorded
            ShowIntervention(() => Loc.T("ai.399", "Tutorial message"), InEveryLanguage(() => PracticeMessage), false);
            return;
        }
        if (session.Condition == 1)
        {
            ShowIntervention(() => Loc.T("ai.400", "Neutral message"), InEveryLanguage(() => NeutralText), false);
            LogIntervention("neutral", "none", null, null, 0, null);
            RecordMessage("neutral", "neutral", null, null, null, 0, null);
            return;
        }
        if (session.Stage5Provider != null)
        {
            StartStage5Support();
            return;
        }
        if (WebPlayer)
        {
            // Never reached by a normal start, which always has the hosted route. Whatever led here, a web
            // player's AI condition shows the notice, not a sample.
            Stage5Unavailable(SupportRoute.OpenAi, 0, "support_unconfigured");
            return;
        }
        if (!session.UseMockBackend)
        {
            ShowIntervention(() => Loc.T("ai.401", "Sample AI message (offline preview)"), InEveryLanguage(BuildSampleMessage), true);
            LogIntervention("shown", "offline_sample", null, null, 0, null);
            RecordMessage("shown", "offline_sample", null, null, null, 0, null);
            return;
        }

        string condition = session.Condition == 2 ? "direct_recommendation" : "constructive_dissent";
        var roots = scenario.CurrentScenario.nodes.Where(n => n.parentNodeId == "Camp").ToArray();
        string[] branchLabels = BranchChoices();
        var judgments = initialResponses.Select(response =>
        {
            int branch = Array.IndexOf(branchLabels, response.Branch);
            return new ReviewSupportSnapshot.Judgment
            {
                Branch = branch >= 0 ? roots[branch].nodeId : null,
                Reason = SupportReason(response.Reason),
                Plan = response.Plan
            };
        });
        var caches = FindObjectsByType<StorageCampMarker>(FindObjectsSortMode.None)
            .Where(marker => marker.isActiveAndEnabled).Select(marker => marker.NodeId).ToHashSet();
        string payload = ReviewSupportSnapshot.Build(condition, scenario, game, provisional, judgments, caches);
        Go(Phase.WaitForSupport); // Leave the submit phase before sending; no second click can resend.
        LogEvent("intervention_requested", "condition", condition, "day", game.CurrentDay,
            "payload_bytes", Encoding.UTF8.GetByteCount(payload));
        RecordMessageRequested();
        StartCoroutine(RequestSupport(condition, payload));
    }

    private IEnumerator RequestSupport(string condition, string payload)
    {
        double requestedAt = SessionClock;
        var request = new UnityWebRequest(SupportUrl, "POST");
        supportRequest = request;
        request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(payload));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        request.SetRequestHeader(MockOnlyHeader, "1");
        request.timeout = 5;
        request.redirectLimit = 0;
        UnityWebRequestAsyncOperation pending = null;
        try { pending = request.SendWebRequest(); }
        catch (InvalidOperationException) { /* Network disabled in this editor/build. */ }
        if (pending != null) yield return pending;
        string failure = pending == null ? "network_unavailable" :
            request.result != UnityWebRequest.Result.Success
                ? request.result.ToString() + (request.responseCode > 0 ? ":" + request.responseCode : "") : null;
        var reply = failure == null ? ParseSupport(request.downloadHandler.text) : null;
        request.Dispose();
        supportRequest = null;
        double latency = SessionClock - requestedAt;

        Func<Wording, string> texts = null;
        if (reply != null && reply.version == ReviewSupportSnapshot.Version &&
            reply.condition == condition && reply.provider == "mock" &&
            !string.IsNullOrWhiteSpace(reply.message) && (texts = InEveryLanguage(() => MockText(condition, reply.message)))(OnScreen) != null)
        {
            ShowIntervention(() => Loc.T("ai.404", "Mock AI message (local backend)"), texts, true);
            LogIntervention("shown", reply.provider, reply.model, reply.prompt_version, latency, null);
            RecordMessage("shown", "local_mock", reply.provider, reply.model, reply.prompt_version, latency, null);
        }
        else
        {
            // Protocol-defined failure: show a fixed notice, never a substitute message.
            ShowUnavailable();
            LogIntervention("unavailable", reply?.provider, reply?.model, reply?.prompt_version, latency,
                failure ?? (reply == null ? "invalid_reply" : "rejected_reply"));
            RecordMessage("unavailable", "local_mock", null, null, null, latency, failure ?? (reply == null ? "invalid_reply" : "rejected_reply"));
        }
    }

    /// <summary>
    /// The mock's reply in the language being spoken. The mock answers in English and its text follows from the locked plan, so
    /// what is read is built from that same plan. A reply that does not fit the plan is shown only as the English it is, and not
    /// at all (null) in another language.
    /// </summary>
    private string MockText(string condition, string reply) => MockWords(condition, reply) ?? (Loc.Current.IsSource ? reply : null);

    private string MockWords(string condition, string reply)
    {
        const string question = "Test discussion prompt: what assumption about route difficulty or survivor distribution would change your plan?";
        if (condition == StudyProtocol.ConstructiveDissent) return reply == question && Loc.TryT("mock.question", question, out string asked) ? asked : null;
        if (condition != StudyProtocol.DirectRecommendation || !reply.StartsWith("Test recommendation: ", StringComparison.Ordinal)) return null;
        bool sends = provisional.Count > 0;
        string text;
        if (SharedRounds && sends)
        {
            int cost = PlanCost(provisional);
            if (reply.IndexOf(" for " + cost + (cost == 1 ? " point." : " points."), StringComparison.Ordinal) < 0) return null;
            return Loc.TryT("mock.shared", "Test recommendation: send teams to {targets} for {cost} LP. Reached trail is free; each new site counts once.", out text,
                Loc.Joined(Targets(provisional).Select(Shown)), cost) ? text : null;
        }
        if (SharedRounds && FourRounds)
            return Loc.TryT("mock.carry", "Test recommendation: send no teams this round. At most {carry} unspent LP carry into the next round; the rest expire.", out text, scenario.Spec.CarryLimit) ? text : null;
        if (SharedRounds) return Loc.TryT("mock.save", "Test recommendation: send no teams this round and keep the balance for later rounds.", out text) ? text : null;
        if (sends) return Loc.TryT("mock.route", "Test recommendation: send {options}. Unknown route difficulties could still stop an expedition.", out text, Describe(provisional)) ? text : null;
        return Loc.TryT("mock.none", "Test recommendation: launch no expeditions and retain today's unspent LP.", out text) ? text : null;
    }

    private static SupportReply ParseSupport(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > 8192) return null;
        try { return JsonUtility.FromJson<SupportReply>(json); }
        catch (ArgumentException) { return null; }
    }

    private void ShowUnavailable() => ShowIntervention(() => UnavailableTitle, InEveryLanguage(() => UnavailableText), false);

    private void ShowIntervention(Func<string> title, Func<Wording, string> texts, bool shown)
    {
        interventionTitle = InEveryLanguage(title);
        interventionWords = texts;
        showedSupportMessage = shown;
        Timed(Phase.Intervention, StudyProtocol.InterventionReadingSeconds);
    }

    private void OnDestroy()
    {
        if (game != null)
        {
            game.DayResolved -= CaptureOutcome;
            game.DayResolved -= LogDayResolved;
            game.DayResolved -= RecordRoundResult;
        }
        strokes.Dispose();
        sightMask.Dispose();
        groupStrokes.Dispose();
        rangeRings.Dispose();
        if (liteArrowMask != null) Destroy(liteArrowMask);
        if (liteArrowEtch != null) Destroy(liteArrowEtch);
        if (liteLogisticsMask != null) Destroy(liteLogisticsMask);
        if (liteEdgeShade != null) Destroy(liteEdgeShade);
        if (tooltipFrame != null) Destroy(tooltipFrame);
        if (dispatchFrame != null) Destroy(dispatchFrame);
        if (tooltipPointer != null) Destroy(tooltipPointer);
        if (dispatchShell != null) Destroy(dispatchShell);
        if (dispatchTab != null) Destroy(dispatchTab);
        if (dispatchPlaque != null) Destroy(dispatchPlaque);
        if (supportRequest != null)
        {
            // Unity destroys this screen on scene change. Stop the now-irrelevant request.
            supportRequest.Abort();
            supportRequest.Dispose();
            supportRequest = null;
        }
    }
}
