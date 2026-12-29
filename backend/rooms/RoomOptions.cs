using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    /// <summary>A setting that stops the start. The message names the setting and never shows its value.</summary>
    public sealed class BadSettingException : Exception
    {
        public BadSettingException(string message) : base(message) { }
    }

    /// <summary>
    /// Everything the operator decides, read once from the environment. No request can change any of it. Without a
    /// setting the service is a disposable local demo: nothing on disk, no recording, no AI service.
    /// </summary>
    public sealed class RoomOptions
    {
        public const string Demo = "demo", Synthetic = "synthetic", Pilot = "pilot", Study = "study";

        public string Profile = Demo;
        public bool Recording, Volatile, Extended, SkipTimers, TrustProxy, AllowNoOrigin, Draining;
        public string StorePath, Condition, SessionMode = "unknown", OperatorToken;
        public byte[] DataKey;
        public IReadOnlyList<string> Origins = Array.Empty<string>(), ClientBuilds = Array.Empty<string>();
        /// <summary>The board of every room of this process, the release board by default. Pilot and study rooms have no other. Development boards exist for demo and synthetic rooms only, the final-round one only on this computer.</summary>
        public string Board = CedarBalance.Release;
        public string Listen = "http://127.0.0.1:8791";

        // support
        public Uri AiOrigin;
        public string AiCredential, AiProvider;
        public bool AiLoopback;

        // research delivery
        public string Bucket, Region, Prefix = "online/v1", KmsKey, VerifyRole, LocalSink;

        // connectivity: operating defaults, separate from every game clock
        public int LobbySeconds = 900, AdmissionSeconds = 30, DisconnectSeconds = 20, GraceSeconds = 120;
        public int SettleSeconds = 15, LookAllowanceSeconds = 10, SupportSeconds = 12, DrainSeconds = 15;
        public int MaxRooms = 200, MaxStoreMegabytes = 512;
        public int UploadAttempts = 14, ReceiptDays = 30, ClosedMinutes = 10, CompleteMinutes = 60;

        public bool AiEnabled => AiOrigin != null;
        /// <summary>A six-digit invitation never authorizes recorded or billable play. Those need an open enrollment window.</summary>
        public bool NeedsEnrollment => Profile == Pilot || Profile == Study || AiEnabled && !AiLoopback;
        public string RunKind => Profile switch { Pilot => ResearchSessionInfo.Pilot, Study => ResearchSessionInfo.Study, Synthetic => ResearchSessionInfo.Automated, _ => ResearchSessionInfo.Demonstration };
        public string Notice => Recording ? "recorded" : "demo";

        private static readonly Regex Host = new(@"\A([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]*[a-z0-9]\z");
        private static readonly Regex BucketName = new(@"\A[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]\z");
        private static readonly Regex PrefixText = new(@"\A[a-z0-9_-]+(/[a-z0-9_-]+)*\z");

        public static RoomOptions FromEnvironment() => From(Environment.GetEnvironmentVariable);

        public static RoomOptions From(Func<string, string> env)
        {
            string Text(string name) => (env(name) ?? "").Trim();
            bool Flag(string name) => Text(name) switch
            {
                "" or "0" or "off" => false,
                "1" or "on" => true,
                _ => throw new BadSettingException(name + " must be on or off."),
            };
            int Number(string name, int fallback, int least, int most)
            {
                string text = Text(name);
                if (text.Length == 0) return fallback;
                return int.TryParse(text, out int value) && value >= least && value <= most ? value
                    : throw new BadSettingException($"{name} must be a whole number from {least} to {most}.");
            }

            var o = new RoomOptions();
            o.Profile = Text("CLSR_ROOM_PROFILE") is { Length: > 0 } profile ? profile : Demo;
            if (o.Profile is not (Demo or Synthetic or Pilot or Study)) throw new BadSettingException("CLSR_ROOM_PROFILE must be demo, synthetic, pilot or study.");
            o.Recording = Flag("CLSR_ROOM_RECORDING");
            if (Text("CLSR_ROOM_BOARD") is { Length: > 0 } board) o.Board = CedarBalance.IsBoard(board) ? board : throw new BadSettingException("CLSR_ROOM_BOARD is not a known board.");
            if (o.Board != CedarBalance.Release && o.Profile is not (Demo or Synthetic))
                throw new BadSettingException("CLSR_ROOM_BOARD names " + (o.Board == CedarBalance.Ruleset ? "an earlier board" : "a development board") + ". Pilot and study rooms use " + CedarBalance.Release + ".");

            string store = Text("CLSR_ROOM_STORE");
            o.Volatile = store.Length == 0 || store == "volatile";
            if (!o.Volatile)
            {
                o.StorePath = store;
                if (!Path.IsPathRooted(store) || Directory.Exists(store)) throw new BadSettingException("CLSR_ROOM_STORE must be the full path of a file on a persistent disk, or \"volatile\".");
                string folder = Path.GetDirectoryName(Path.GetFullPath(store));
                if (!Directory.Exists(folder)) throw new BadSettingException("The folder of CLSR_ROOM_STORE does not exist.");
                if (new[] { "/tmp", "/var/tmp", "/dev", "/proc", "/run" }.Any(t => folder == t || folder.StartsWith(t + "/", StringComparison.Ordinal)))
                    throw new BadSettingException("CLSR_ROOM_STORE points to temporary storage. Use a persistent disk, or \"volatile\" for a preview.");
                o.DataKey = Key(Text("CLSR_ROOM_DATA_KEY"));
            }

            string condition = Text("CLSR_ROOM_CONDITION");
            o.Condition = condition is "" or "random" ? null : condition;
            if (o.Condition != null && o.Condition is not (StudyProtocol.NoAi or StudyProtocol.DirectRecommendation or StudyProtocol.ConstructiveDissent))
                throw new BadSettingException("CLSR_ROOM_CONDITION must be random, no_ai, direct_recommendation or constructive_dissent.");
            if (Text("CLSR_ROOM_SESSION_MODE") is { Length: > 0 } mode)
                o.SessionMode = mode is "unknown" or "in_person" or "remote" ? mode : throw new BadSettingException("CLSR_ROOM_SESSION_MODE must be unknown, in_person or remote.");
            o.Extended = Flag("CLSR_ROOM_EXTENDED_SURVEY");
            o.SkipTimers = Flag("CLSR_ROOM_SKIP_TIMERS");
            if (o.SkipTimers && (o.Profile is Pilot or Study)) throw new BadSettingException("CLSR_ROOM_SKIP_TIMERS is for demo and synthetic rooms only.");
            o.Draining = Flag("CLSR_ROOM_DRAINING");

            string port = Text("PORT");
            // The final-round candidate is for this computer: a deployed service, which is given a PORT, never opens it.
            if (port.Length > 0 && o.Board == CedarBalance.FinalRound) throw new BadSettingException("CLSR_ROOM_BOARD names a board for this computer only. Remove PORT, or use " + CedarBalance.Release + ".");
            if (port.Length > 0) o.Listen = "http://0.0.0.0:" + Number("PORT", 0, 1, 65535);
            o.TrustProxy = Flag("CLSR_ROOM_TRUST_PROXY");
            o.OperatorToken = Text("CLSR_ROOM_OPERATOR_TOKEN") is { Length: > 0 } token ? token : null;
            if (o.OperatorToken != null && o.OperatorToken.Length < 32) throw new BadSettingException("CLSR_ROOM_OPERATOR_TOKEN needs at least 32 characters.");

            o.Origins = List(Text("CLSR_ROOMS_ALLOWED_ORIGINS"));
            // Without PORT the service listens on this computer only. There, disposable and synthetic rooms also accept the Unity
            // Editor and native builds, which send no Origin, and pages from this computer.
            bool local = port.Length == 0 && (o.Volatile || o.Profile == Synthetic);
            foreach (string origin in o.Origins) CheckOrigin(origin, local);
            o.AllowNoOrigin = local;
            if (o.Origins.Count == 0 && !o.AllowNoOrigin) throw new BadSettingException("CLSR_ROOMS_ALLOWED_ORIGINS is empty. Name the exact origin of the game's page.");
            o.ClientBuilds = List(Text("CLSR_ROOM_CLIENT_BUILDS"));

            o.ReadSupport(Text);
            o.ReadDelivery(Text);

            o.LobbySeconds = Number("CLSR_ROOM_LOBBY_SECONDS", o.LobbySeconds, 60, 7200);
            o.AdmissionSeconds = Number("CLSR_ROOM_ADMISSION_SECONDS", o.AdmissionSeconds, 10, 300);
            o.DisconnectSeconds = Number("CLSR_ROOM_DISCONNECT_SECONDS", o.DisconnectSeconds, 12, 120);
            o.GraceSeconds = Number("CLSR_ROOM_GRACE_SECONDS", o.GraceSeconds, 10, 1800);
            o.MaxRooms = Number("CLSR_ROOM_MAX_ROOMS", o.MaxRooms, 1, 2000);
            o.MaxStoreMegabytes = Number("CLSR_ROOM_MAX_STORE_MB", o.MaxStoreMegabytes, 16, 100_000);
            o.UploadAttempts = Number("CLSR_RESEARCH_UPLOAD_ATTEMPTS", o.UploadAttempts, 1, 100);
            o.ReceiptDays = Number("CLSR_RESEARCH_RECEIPT_DAYS", o.ReceiptDays, 1, 3650);
            return o;
        }

        private void ReadSupport(Func<string, string> text)
        {
            string origin = text("CLSR_ROOM_AI_ORIGIN");
            AiProvider = text("CLSR_ROOM_AI_PROVIDER") is { Length: > 0 } provider ? provider : SupportRoute.OpenAi;
            if (AiProvider is not (SupportRoute.OpenAi or SupportRoute.Simulation)) throw new BadSettingException("CLSR_ROOM_AI_PROVIDER must be openai or simulation.");
            if (origin.Length == 0) return;
            string usable = HostedOrigin.Loopback(origin, out _);
            AiLoopback = usable != null;
            usable ??= HostedOrigin.Release(origin, out _);
            if (usable == null) throw new BadSettingException("CLSR_ROOM_AI_ORIGIN must be the https origin of the Stage 5 service, without a path.");
            AiOrigin = new Uri(usable);
            AiCredential = text("CLSR_ROOM_AI_CREDENTIAL");
            if (!Regex.IsMatch(AiCredential, @"\A[!-~]{32,256}\z")) throw new BadSettingException("CLSR_ROOM_AI_CREDENTIAL needs 32 to 256 printable characters.");
            if (AiProvider == SupportRoute.Simulation && !AiLoopback) throw new BadSettingException("The simulated provider is only for a Stage 5 service on this computer.");
            if (Volatile && AiProvider == SupportRoute.OpenAi) throw new BadSettingException("A disposable room service cannot use live AI. Set CLSR_ROOM_STORE, or CLSR_ROOM_AI_PROVIDER=simulation.");
            if ((Profile is Pilot or Study) && AiProvider == SupportRoute.Simulation) throw new BadSettingException("Pilot and study rooms cannot use the simulated provider.");
        }

        private void ReadDelivery(Func<string, string> text)
        {
            if (!Recording)
            {
                if (Profile is Pilot or Study) throw new BadSettingException("CLSR_ROOM_PROFILE is pilot or study, but CLSR_ROOM_RECORDING is off.");
                return;
            }
            if (Profile == Demo) throw new BadSettingException("CLSR_ROOM_RECORDING needs CLSR_ROOM_PROFILE synthetic, pilot or study. A demo is never recorded.");
            if (Volatile) throw new BadSettingException("CLSR_ROOM_RECORDING needs a durable CLSR_ROOM_STORE.");
            if (text("CLSR_RESEARCH_PREFIX") is { Length: > 0 } prefix) Prefix = PrefixText.IsMatch(prefix) ? prefix : throw new BadSettingException("CLSR_RESEARCH_PREFIX must be lower-case words separated by slashes.");
            string sink = text("CLSR_RESEARCH_LOCAL_SINK");
            if (sink.Length > 0)
            {
                if (Profile != Synthetic) throw new BadSettingException("CLSR_RESEARCH_LOCAL_SINK is only for synthetic rooms.");
                if (!Path.IsPathRooted(sink)) throw new BadSettingException("CLSR_RESEARCH_LOCAL_SINK must be a full path.");
                LocalSink = sink;
                return;
            }
            Bucket = text("CLSR_RESEARCH_BUCKET");
            Region = text("AWS_REGION");
            if (!BucketName.IsMatch(Bucket)) throw new BadSettingException("CLSR_RESEARCH_BUCKET is missing or not a bucket name.");
            if (!Regex.IsMatch(Region, @"\A[a-z]{2}(-[a-z]+)+-[0-9]\z")) throw new BadSettingException("AWS_REGION is missing or not a region.");
            KmsKey = text("CLSR_RESEARCH_KMS_KEY_ID") is { Length: > 0 } key ? key : null;
            VerifyRole = text("CLSR_RESEARCH_VERIFY_ROLE_ARN") is { Length: > 0 } role ? role : null;
        }

        private static byte[] Key(string text)
        {
            byte[] key = null;
            try { key = Convert.FromBase64String(text); }
            catch (FormatException) { }
            return key != null && key.Length == 32 ? key : throw new BadSettingException("CLSR_ROOM_DATA_KEY must be 32 random bytes in base64 (openssl rand -base64 32).");
        }

        private static List<string> List(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        /// <summary>Exact origins as a browser writes them. Plain http only for this computer, and only in a disposable service.</summary>
        private static void CheckOrigin(string origin, bool local)
        {
            if (local && HostedOrigin.Loopback(origin, out _) == origin) return;
            string rest = origin.StartsWith("https://", StringComparison.Ordinal) ? origin.Substring(8) : "";
            string[] parts = rest.Split(':');
            bool port = parts.Length == 1 || parts.Length == 2 && int.TryParse(parts[1], out int n) && n is > 0 and < 65536 && n != 443 && parts[1][0] != '0';
            if (!Host.IsMatch(parts[0]) || !port) throw new BadSettingException("CLSR_ROOMS_ALLOWED_ORIGINS must be exact https origins, separated by commas. No wildcard, path or \"null\".");
        }
    }
}
