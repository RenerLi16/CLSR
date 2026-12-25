using System;
using System.Collections.Generic;
using System.Linq;

namespace CLSR.Simulation
{
    [Serializable]
    public sealed class Stage5Usage
    {
        public bool reported;
        public int input_tokens, cached_input_tokens, output_tokens;
    }

    /// <summary>The body of a rescue-support-v3 answer, as the local and the hosted service send it.</summary>
    [Serializable]
    public sealed class Stage5Reply
    {
        public string version, game, request_id, lock_id, condition, provider, model, prompt_version, catalog_version;
        /// <summary>message is the canonical English; display_message is the same selection in the game's language.</summary>
        public string locale, display_message;
        public string message, question_id, phrasing_id, plan_id, reason_id, limit_id, error;
        public string[] targets;
        public int round, cost;
        public bool matches_provisional;
        public Stage5Usage usage;

        /// <summary>What players read. A service that does not know about languages sends only the English message.</summary>
        public string Shown => string.IsNullOrEmpty(locale) ? message : display_message;
    }

    /// <summary>
    /// Decides whether an answer may be shown. The same checks apply to the local and the hosted service, and
    /// they need nothing from the engine, so the offline tests run them on real service output.
    /// </summary>
    public static class SupportReplyCheck
    {
        /// <summary>Characters of JSON the game reads, and the bytes it accepts before it stops a download.</summary>
        public const int MaxCharacters = 8192, MaxBytes = 4 * MaxCharacters;
        public const int MaxMessage = 360;

        /// <summary>The reviewed player-facing text that belongs to each ruleset (backend/stage5/versions.py).</summary>
        public static string Catalog(string ruleset) =>
            ruleset == CedarBalance.Ruleset ? "cedar-catalog-2" : ruleset == StudyProtocol.EstimateRuleset ? "cedar-catalog-1" : null;

        /// <summary>The service speaks in the labels players see. Back to stable IDs, once; an unknown label becomes an invalid target.</summary>
        public static string[] Targets(Stage5Reply reply, SiteNames names) =>
            (reply.targets ?? Array.Empty<string>()).Select(label => names.Id(label) ?? "").ToArray();

        /// <summary>Null when the reply answers exactly this request and its content fits the role, else a short code.</summary>
        public static string Problem(Stage5Reply reply, GameHistory history, string provider, string condition,
            string requestId, string lockId, int round, PublicView view, SiteNames names, string locale = "en")
        {
            if (reply == null) return "invalid_reply";
            if (reply.version != SupportEnvelope.Version || reply.game != history.Token || reply.request_id != requestId ||
                reply.lock_id != lockId || reply.round != round || reply.condition != condition) return "mismatched_reply";
            if ((string.IsNullOrEmpty(reply.locale) ? Languages.English.Code : reply.locale) != locale) return "locale_mismatch";
            if (reply.provider != provider) return "provider_mismatch";
            if (string.IsNullOrEmpty(reply.prompt_version) || string.IsNullOrEmpty(reply.model) == (provider == SupportRoute.OpenAi)) return "unlabelled_reply";
            string catalog = Catalog(history.Ruleset);
            if (catalog == null || reply.catalog_version != catalog) return "catalog_mismatch";
            if (!history.Accepts(reply.prompt_version, reply.model)) return "version_changed";
            // The role rules read the canonical message in every language; the shown one must then be the same selection.
            return Canonical(reply, condition, view, names) ?? Display(reply, history, condition, names);
        }

        private static string Display(Stage5Reply reply, GameHistory history, string condition, SiteNames names)
        {
            string shown = reply.Shown;
            if (string.IsNullOrWhiteSpace(shown) || shown.Length > MaxMessage || shown.IndexOfAny(new[] { '<', '>', '{', '}', '\n', '\r' }) >= 0) return "invalid_message";
            if (string.IsNullOrEmpty(reply.locale) || reply.locale == Languages.English.Code) return shown == reply.message ? null : "invalid_message";
            return SupportText.Fits(shown, history.Ruleset, new SupportSelection
            {
                Condition = condition, QuestionId = reply.question_id, PhrasingId = reply.phrasing_id, ReasonId = reply.reason_id, LimitId = reply.limit_id, Cost = reply.cost,
                Targets = (condition == StudyProtocol.ConstructiveDissent
                    ? history.Sites.Select(site => site.Id).Where(history.Current.Provisional.Targets.Contains) // the service names them in map order
                    : Targets(reply, names)).Select(id => names.Site(id)).ToArray(),
            }) ? null : "invalid_translation";
        }

        private static string Canonical(Stage5Reply reply, string condition, PublicView view, SiteNames names)
        {
            string text = reply.message;
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxMessage || text.IndexOfAny(new[] { '<', '>', '\n' }) >= 0) return "invalid_message";
            string[] targets = reply.targets ?? Array.Empty<string>();
            if (condition == StudyProtocol.ConstructiveDissent)
                return text.EndsWith("?", StringComparison.Ordinal) && !string.IsNullOrEmpty(reply.question_id) && string.IsNullOrEmpty(reply.plan_id) && targets.Length == 0
                    ? null : "invalid_question";
            if (!text.StartsWith("I recommend ", StringComparison.Ordinal) || string.IsNullOrEmpty(reply.plan_id) || string.IsNullOrEmpty(reply.reason_id) ||
                string.IsNullOrEmpty(reply.limit_id) || !string.IsNullOrEmpty(reply.question_id)) return "invalid_recommendation";
            string[] ids = Targets(reply, names);
            RouteQuote quote = view.Quote(ids); // the same price rule the final dispatch pays
            return quote.IsValid && !ids.Any(id => view.Get(id).IsReached) && quote.Total == reply.cost && quote.Total <= view.Pool
                ? null : "invalid_recommendation";
        }
    }

    /// <summary>
    /// The finite list of error codes a support service may send (backend/stage5/web.py, CODES). Anything else,
    /// such as a proxy's HTML page or an unknown word, is recorded only as the transport's own result.
    /// </summary>
    public static class SupportFailure
    {
        public const string Timeout = "client_timeout", Network = "network_unavailable";

        public static readonly IReadOnlyCollection<string> ServiceCodes = new HashSet<string>
        {
            "invalid_support_request", "invalid_content_length", "incomplete_body", "unsupported_board",             // 400
            "origin_denied", "host_denied", "preflight_denied", "local_only",                                        // 403
            "not_found", "method_not_allowed", "request_timeout",                                                    // 404, 405, 408
            "provider_mismatch", "version_changed", "model_changed", "game_changed", "stale_round",
            "history_changed", "lock_conflict", "reused_id", "round_already_used",                                   // 409
            "game_ended", "body_too_large", "expected_json", "no_supported_choice",                                  // 410, 413, 415, 422
            "quota_exhausted", "rate_limited",                                                                       // 429
            "internal_error",                                                                                        // 500
            "provider_rejected", "provider_unavailable", "provider_incomplete", "provider_refused",
            "invalid_provider_output",                                                                               // 502
            "support_disabled", "storage_unavailable", "too_many_games", "busy",                                     // 503
            "provider_timeout",                                                                                      // 504
        };

        /// <summary>A bounded code for a request that did not succeed. `result` is the transport's own word for it.</summary>
        public static string Of(string serviceError, string result, long status, bool timedOut) =>
            serviceError != null && ServiceCodes.Contains(serviceError) ? serviceError :
            timedOut ? Timeout : result + (status > 0 ? ":" + status : "");
    }
}
