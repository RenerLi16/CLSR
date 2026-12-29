using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CLSR.Online;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    /// <summary>One claimed request. It leaves this service at most once.</summary>
    public sealed record SupportCall(Room Room, string RequestId, string Payload);

    /// <summary>What came back: a reply with its display texts, or a short failure code.</summary>
    public sealed class SupportAnswer
    {
        public string Failure;
        public Stage5Reply Reply;
        public Dictionary<string, string> Displays = new();
        public static SupportAnswer Failed(string code) => new() { Failure = code };
    }

    /// <summary>
    /// Decides whether an answer may be shown to the room. The canonical English passes the same check as in the
    /// single-device game; every other language must be the approved wording of the very same selection. One language
    /// that fails makes the pause unavailable for everyone.
    /// </summary>
    public static class SupportCheck
    {
        /// <param name="screen">Receives the checked selection in the words of the screens, one text for each language.</param>
        public static string Problem(SupportAnswer answer, GameHistory history, PublicView view, string provider, string condition, SupportJob job, IReadOnlyDictionary<string, Wording> languages, IDictionary<string, string> screen = null)
        {
            Stage5Reply reply = answer.Reply;
            SiteNames names = SiteNames.For(history.Ruleset);
            string problem = SupportReplyCheck.Problem(reply, history, provider, condition, job.RequestId, job.LockId, job.Round, view, names, Languages.English.Code);
            if (problem != null) return problem;
            foreach (Wording words in languages.Values)
            {
                if (!answer.Displays.TryGetValue(words.Language.Code, out string shown) || shown.Length > SupportReplyCheck.MaxMessage) return "invalid_translation";
                if (shown != SupportText.Build(words, reply, condition, view, names)) return "invalid_translation";
                string said = SupportText.Shown(words, reply, condition, view, names);
                if (said == null) return "invalid_translation";
                if (screen != null) screen[words.Language.Code] = said;
            }
            return null;
        }
    }

    /// <summary>
    /// The private line to the Stage 5 service: its pinned origin, the service credential, no redirects, no retry. It
    /// logs nothing. Without an origin the room decides "unavailable" itself and this class is never used.
    /// </summary>
    public sealed class SupportClient : IDisposable
    {
        public const string Envelope = "clsr-room-support-3";
        private const string SupportPath = "/internal/v3/rooms/support", EndPath = "/internal/v3/rooms/support/end";
        private readonly HttpClient http;

        public SupportClient(RoomOptions options)
        {
            if (!options.AiEnabled) return;
            http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(5) })
            {
                BaseAddress = options.AiOrigin, Timeout = TimeSpan.FromSeconds(options.SupportSeconds), MaxResponseContentBufferSize = 65536,
            };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.AiCredential);
        }

        public async Task<SupportAnswer> Ask(string payload, CancellationToken stop)
        {
            try
            {
                using var content = new StringContent(payload, new UTF8Encoding(false), "application/json");
                using HttpResponseMessage response = await http.PostAsync(SupportPath, content, stop);
                byte[] body = await response.Content.ReadAsByteArrayAsync(stop);
                return Read(body, (int)response.StatusCode);
            }
            catch (OperationCanceledException) { return SupportAnswer.Failed(SupportFailure.Timeout); }
            catch (HttpRequestException) { return SupportAnswer.Failed(SupportFailure.Network); }
        }

        private static SupportAnswer Read(byte[] body, int status)
        {
            try
            {
                using JsonDocument json = JsonDocument.Parse(body);
                JsonElement root = json.RootElement;
                if (status != 200)
                    return SupportAnswer.Failed(SupportFailure.Of(root.TryGetProperty("error", out JsonElement error) ? error.GetString() : null, "protocol_error", status, false));
                if (root.GetProperty("version").GetString() != Envelope) return SupportAnswer.Failed("mismatched_reply");
                var answer = new SupportAnswer { Reply = root.GetProperty("reply").Deserialize<Stage5Reply>(Room.Json) };
                foreach (JsonProperty display in root.GetProperty("displays").EnumerateObject()) answer.Displays[display.Name] = display.Value.GetString();
                return answer;
            }
            catch (Exception problem) when (problem is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return SupportAnswer.Failed(status == 200 ? "invalid_reply" : SupportFailure.Of(null, "protocol_error", status, false));
            }
        }

        /// <summary>Tells the service that a game is over, so its routing record can go. False when it could not be told.</summary>
        public async Task<bool> End(string game, CancellationToken stop)
        {
            try
            {
                string json = "{\"version\":" + SupportSnapshot.Quote(SupportEnvelope.Version) + ",\"game\":" + SupportSnapshot.Quote(game) + "}";
                using var content = new StringContent(json, new UTF8Encoding(false), "application/json");
                using HttpResponseMessage response = await http.PostAsync(EndPath, content, stop);
                return response.IsSuccessStatusCode;
            }
            catch (Exception problem) when (problem is OperationCanceledException or HttpRequestException) { return false; }
        }

        public void Dispose() => http?.Dispose();
    }
}
