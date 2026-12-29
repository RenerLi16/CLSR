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

    /// <summary>The body of a rescue-support-v5 answer, as the local and the hosted service send it.</summary>
    [Serializable]
    public sealed class Stage5Reply
    {
        public string version, game, request_id, lock_id, condition, provider, model, prompt_version, catalog_version;
        /// <summary>message is the canonical English; display_message is the same selection in the game's language.</summary>
        public string locale, display_message;
        /// <summary>Which verified comparison the message is about, and the limitation a recommendation names.</summary>
        public string message, insight_id, limit_id, error;
        /// <summary>Which of the approved wordings the question has. Empty for a recommendation.</summary>
        public string phrasing_id;
        public string[] targets;
        /// <summary>What the message fills into its approved sentences, typed, so that the game can check every one.</summary>
        public SupportValue[] values;
        public int round, cost;
        public bool matches_provisional;
        public Stage5Usage usage;

        /// <summary>What players read. A service that does not know about languages sends only the English message.</summary>
        public string Shown => string.IsNullOrEmpty(locale) ? message : display_message;
    }

    /// <summary>One value of a message: destinations or a branch's first site by label, or a number (-1 when there is none).</summary>
    [Serializable]
    public sealed class SupportValue
    {
        public string name = "";
        public string[] sites = Array.Empty<string>();
        public int number = -1;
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
        public static string Catalog(string ruleset) => CedarBalance.IsBoard(ruleset) ? "cedar-catalog-5" : null;

        /// <summary>The service speaks in the labels players see. Back to stable IDs, once; an unknown label becomes an invalid target.</summary>
        public static string[] Targets(Stage5Reply reply, SiteNames names) =>
            (reply.targets ?? Array.Empty<string>()).Select(label => names.Id(label) ?? "").ToArray();

        /// <summary>Null when the reply answers exactly this request and its content fits the role, else a short code.</summary>
        /// <param name="locale">The language the request named. The player may read another one by now.</param>
        /// <param name="words">The text of that language. Without it, it has to be the language on screen.</param>
        public static string Problem(Stage5Reply reply, GameHistory history, string provider, string condition,
            string requestId, string lockId, int round, PublicView view, SiteNames names, string locale = "en", Wording words = null)
        {
            if (reply == null) return "invalid_reply";
            if (reply.version != SupportEnvelope.Version || reply.game != history.Token || reply.request_id != requestId ||
                reply.lock_id != lockId || reply.round != round || reply.condition != condition) return "mismatched_reply";
            if ((string.IsNullOrEmpty(reply.locale) ? Languages.English.Code : reply.locale) != locale) return "locale_mismatch";
            if (reply.provider != provider) return "provider_mismatch";
            if (string.IsNullOrEmpty(reply.prompt_version) || string.IsNullOrEmpty(reply.model) == (provider == SupportRoute.OpenAi)) return "unlabelled_reply";
            string catalog = Catalog(history.Ruleset);
            if (catalog == null || reply.catalog_version != catalog || !string.IsNullOrEmpty(reply.insight_id) && !SupportText.Knows(reply.insight_id)) return "catalog_mismatch";
            if (!history.Accepts(reply.prompt_version, reply.model)) return "version_changed";
            return Role(reply, history, condition, view, names) ?? SupportFacts.Problem(reply, history, condition, view, names) ??
                Text(reply.message, SupportText.Build(Languages.English, reply, condition, view, names), true) ??
                (string.IsNullOrEmpty(reply.locale) ? null : Text(reply.display_message,
                    words != null && words.Language.Code == locale ? SupportText.Build(words, reply, condition, view, names) : SupportText.Build(Languages.Find(locale), reply, condition, view, names),
                    Languages.Find(locale).IsSource));
        }

        /// <summary>The shape of an answer: a complete recommendation, or a question without any plan of its own.</summary>
        private static string Role(Stage5Reply reply, GameHistory history, string condition, PublicView view, SiteNames names)
        {
            string[] targets = reply.targets ?? Array.Empty<string>();
            if (string.IsNullOrEmpty(reply.insight_id)) return "invalid_reply";
            if (condition == StudyProtocol.ConstructiveDissent)
                return string.IsNullOrEmpty(reply.limit_id) && targets.Length == 0 && reply.cost == 0 && reply.phrasing_id == SupportText.Phrasing(history, reply.insight_id) ? null : "invalid_question";
            if (string.IsNullOrEmpty(reply.limit_id) || !string.IsNullOrEmpty(reply.phrasing_id)) return "invalid_recommendation";
            string[] ids = Targets(reply, names);
            RouteQuote quote = view.Quote(ids); // the same price rule the final dispatch pays
            return quote.IsValid && !ids.Any(id => view.Get(id).IsReached) && quote.Total == reply.cost && quote.Total <= view.Pool
                ? null : "invalid_recommendation";
        }

        /// <summary>
        /// The text must be exactly the approved sentences of its language, filled with the checked values. Nothing that the
        /// service or a model wrote freely can pass, in either language.
        /// </summary>
        private static string Text(string shown, string expected, bool source)
        {
            if (string.IsNullOrWhiteSpace(shown) || shown.Length > MaxMessage) return "invalid_message";
            return expected != null && shown == expected ? null : source ? "invalid_message" : "invalid_translation";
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
