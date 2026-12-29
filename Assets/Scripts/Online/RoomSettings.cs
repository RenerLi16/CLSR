using System;
using CLSR.Simulation;
using UnityEngine;

namespace CLSR.Online
{
    /// <summary>
    /// Whether this build plays in online rooms, and the one public address of its room service. A web build reads both from
    /// Resources/CLSRWeb/room-origin, which ClsrWebBuild writes only into a build for online rooms; the Editor from
    /// Tools > CLSR Modes > Online Rooms; a native development build from -clsrRooms ADDRESS. A player cannot change it, and no credential is ever part of it.
    /// </summary>
    public static class RoomSettings
    {
        [Serializable]
        private sealed class Built
        {
            public string origin = "", build = "", protocol = "";
            public bool fixture;
        }

        public const string Resource = "CLSRWeb/room-origin", EditorKey = "CLSR.Rooms.Origin";
        /// <summary>One name for the Editor and native development builds, so that they can share a room.</summary>
        private const string Local = "local";
        private static Built found;

        /// <summary>Start Game leads to the rooms. True also when the address is unusable: a failure never turns into offline play.</summary>
        public static bool Enabled => Read() != null;
        /// <summary>Null when there is no usable address.</summary>
        public static string Origin => Read()?.origin is { Length: > 0 } origin ? origin : null;
        public static string Build => Read()?.build is { Length: > 0 } build ? build : "dev-" + Application.version;
        /// <summary>The service runs on this computer.</summary>
        public static bool Fixture => Read()?.fixture == true;

        private static Built Read()
        {
#if UNITY_EDITOR
            string chosen = Application.isBatchMode ? "" : UnityEditor.SessionState.GetString(EditorKey, "");
            return chosen.Length == 0 ? null : new Built { origin = HostedOrigin.Loopback(chosen, out _) ?? "", build = Local, fixture = true };
#elif UNITY_WEBGL
            if (found != null) return found.protocol.Length > 0 ? found : null;
            found = new Built();
            var file = Resources.Load<TextAsset>(Resource);
            if (file == null) return null; // an ordinary one-device build
            try { found = JsonUtility.FromJson<Built>(file.text) ?? new Built(); }
            catch (ArgumentException) { /* damaged: rooms without an address */ }
            found.protocol = RoomProtocol.Version;
            string origin = null;
#if CLSR_WEB_FIXTURE
            if (found.fixture) origin = HostedOrigin.Loopback(found.origin, out _);
#else
            found.fixture = false;
#endif
            found.origin = origin ?? HostedOrigin.Release(found.origin, out _) ?? "";
            return found;
#else
            if (!Debug.isDebugBuild) return null;
            string[] args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-clsrRooms");
            return at < 0 || at + 1 >= args.Length ? null : new Built { origin = HostedOrigin.Loopback(args[at + 1], out _) ?? "", build = Local, fixture = true };
#endif
        }
    }
}
