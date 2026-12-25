using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace CLSR.Simulation
{
    /// <summary>Where a game's support service runs.</summary>
    public enum SupportPlace { Off, Local, Hosted }

    /// <summary>
    /// Where support runs and which provider is asked for, chosen once when a standard game starts and never
    /// changed afterwards. A hosted route without a usable address keeps its intent: it leads to the
    /// "Support unavailable" notice, never to a sample or another provider.
    /// </summary>
    public sealed class SupportRoute
    {
        public const string SupportPath = "/v3/support", EndPath = "/v3/support/end";
        public const string OpenAi = "openai", Simulation = "simulation";
        private const string LocalOrigin = "http://127.0.0.1:8788";

        /// <summary>No Stage 5 support: offline samples or the v2 mock, in the Editor and native development only.</summary>
        public static readonly SupportRoute Off = new SupportRoute(SupportPlace.Off, null, null, false);

        private SupportRoute(SupportPlace place, string provider, string origin, bool fixture)
        {
            Place = place;
            Provider = provider;
            Origin = origin;
            IsFixture = fixture;
        }

        public SupportPlace Place { get; }
        /// <summary>The provider named in every request, or null when this path is off.</summary>
        public string Provider { get; }
        /// <summary>Scheme and host only, or null when a hosted build has no usable address.</summary>
        public string Origin { get; }
        /// <summary>A nonproduction build or an Editor check that talks to a stand-in on this computer.</summary>
        public bool IsFixture { get; }

        public string SupportUrl => Origin == null ? null : Origin + SupportPath;
        public string EndUrl => Origin == null ? null : Origin + EndPath;
        /// <summary>Why no request can be sent, or null.</summary>
        public string Problem => Place == SupportPlace.Hosted && Origin == null ? "support_unconfigured" : null;

        /// <summary>The loopback service on the researcher's own computer. An unknown or missing provider means off.</summary>
        public static SupportRoute Local(string provider) =>
            provider == OpenAi || provider == Simulation ? new SupportRoute(SupportPlace.Local, provider, LocalOrigin, false) : Off;

        /// <summary>The public service. Always asks for OpenAI; an address that fails the release rules is not used.</summary>
        public static SupportRoute Hosted(string origin) =>
            new SupportRoute(SupportPlace.Hosted, OpenAi, HostedOrigin.Release(origin, out _), false);

        /// <summary>The hosted path against a stand-in on this computer. Callers exist only in the Editor and in fixture builds.</summary>
        public static SupportRoute Fixture(string origin) =>
            new SupportRoute(SupportPlace.Hosted, OpenAi, HostedOrigin.Loopback(origin, out _), true);
    }

    /// <summary>
    /// Checks the one public address that a web build may contain. The build step and the running game use the
    /// same rules. Parsed here instead of with System.Uri, which repairs and reinterprets many odd addresses.
    /// </summary>
    public static class HostedOrigin
    {
        private static readonly Regex Https = new Regex(@"\Ahttps://([A-Za-z0-9.\-]{1,253})(:[0-9]{1,5})?/?\z");
        private static readonly Regex Local = new Regex(@"\Ahttp://(127\.0\.0\.1|localhost):([0-9]{1,5})/?\z");
        private static readonly Regex Label = new Regex(@"\A[a-z0-9]([a-z0-9\-]{0,61}[a-z0-9])?\z");
        // names that never lead to a public service, and names reserved for examples
        private static readonly string[] Reserved = { "invalid", "example", "test", "localhost", "local", "internal", "lan", "home", "arpa", "onion" };
        private static readonly string[] Samples = { "example.com", "example.org", "example.net" };

        /// <summary>"https://host[:port]" without a trailing slash, or null and the reason it is refused.</summary>
        public static string Release(string value, out string problem)
        {
            Match match = Https.Match(value ?? "");
            if (string.IsNullOrEmpty(value)) return Refuse("no address is set", out problem);
            if (!match.Success) return Refuse("it must be https:// and a host name, with no path, sign-in, query or fragment", out problem);
            string host = match.Groups[1].Value.ToLowerInvariant();
            string[] labels = host.Split('.');
            if (!labels.All(label => Label.IsMatch(label))) return Refuse("the host name is not valid", out problem);
            string top = labels[labels.Length - 1];
            if (top[0] >= '0' && top[0] <= '9') return Refuse("use a host name, not an IP address", out problem);
            if (Reserved.Contains(top)) return Refuse("the host name is a placeholder or a private name", out problem);
            if (labels.Length < 2) return Refuse("the host name is not public", out problem);
            if (Under(host, Samples)) return Refuse("the host name is a placeholder", out problem);
            if (Under(host, "openai.com")) return Refuse("the game never contacts OpenAI itself; use the address of the game server", out problem);
            if (!Port(match.Groups[2].Value.TrimStart(':'), out string port)) return Refuse("the port is not valid", out problem);
            problem = null;
            return "https://" + host + (port == "" || port == "443" ? "" : ":" + port);
        }

        /// <summary>An address on this computer, for nonproduction builds and checks only.</summary>
        public static string Loopback(string value, out string problem)
        {
            Match match = Local.Match(value ?? "");
            if (!match.Success || !Port(match.Groups[2].Value, out string port)) return Refuse("a fixture address must be http://127.0.0.1:PORT or http://localhost:PORT", out problem);
            problem = null;
            return "http://" + match.Groups[1].Value + ":" + port;
        }

        private static bool Under(string host, params string[] names) => names.Any(name => host == name || host.EndsWith("." + name, StringComparison.Ordinal));

        private static bool Port(string digits, out string port)
        {
            port = "";
            if (digits.Length == 0) return true;
            int number = int.Parse(digits); // at most five digits
            port = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return number >= 1 && number <= 65535;
        }

        private static string Refuse(string reason, out string problem)
        {
            problem = reason;
            return null;
        }
    }
}
