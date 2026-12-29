using System;
using System.Security.Cryptography;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace CLSR.Online
{
    /// <summary>
    /// The browser's part of the rooms (Plugins/WebGL/ClsrRooms.jslib), with plain stand-ins for the Editor and native builds.
    /// The seat's key lives in this tab's session storage or, without one, only in memory. Never in PlayerPrefs.
    /// </summary>
    internal static class RoomBrowser
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int ClsrRoomStore(string value);
        [DllImport("__Internal")] private static extern string ClsrRoomStored();
        [DllImport("__Internal")] private static extern string ClsrRoomRandom(int bytes);
        [DllImport("__Internal")] private static extern void ClsrRoomPresence(string url, string credential, string lease);
        [DllImport("__Internal")] private static extern void ClsrRoomCopy(string text);
        [DllImport("__Internal")] private static extern int ClsrRoomCopyState();
        [DllImport("__Internal")] private static extern void ClsrRoomFieldOpen(string text, string label, int reading);
        [DllImport("__Internal")] private static extern void ClsrRoomFieldPlace(float x, float y, float w, float h, float size);
        [DllImport("__Internal")] private static extern string ClsrRoomFieldRead();
        [DllImport("__Internal")] private static extern void ClsrRoomFieldWrite(string text);
        [DllImport("__Internal")] private static extern int ClsrRoomFieldFocused();
        [DllImport("__Internal")] private static extern int ClsrRoomFieldLeft();
        [DllImport("__Internal")] private static extern void ClsrRoomFieldClose();
        /// <summary>A browser gives the canvas neither pasted text nor a phone keyboard, so a real input lies over the digits.</summary>
        public const bool HasField = true;
#else
        private static string kept = "";
        private static int ClsrRoomStore(string value) { kept = value; return 1; }
        private static string ClsrRoomStored() => kept;
        private static string ClsrRoomRandom(int bytes) => "";
        private static void ClsrRoomPresence(string url, string credential, string lease) { }
        private static void ClsrRoomCopy(string text) => GUIUtility.systemCopyBuffer = text;
        private static int ClsrRoomCopyState() => 1;
        private static void ClsrRoomFieldOpen(string text, string label, int reading) { }
        private static void ClsrRoomFieldPlace(float x, float y, float w, float h, float size) { }
        private static string ClsrRoomFieldRead() => "";
        private static void ClsrRoomFieldWrite(string text) { }
        private static int ClsrRoomFieldFocused() => 0;
        private static int ClsrRoomFieldLeft() => 0;
        private static void ClsrRoomFieldClose() { }
        public static readonly bool HasField = false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget() => kept = "";
#endif

        /// <summary>False when a reload would lose the seat.</summary>
        public static bool Store(string value) => ClsrRoomStore(value ?? "") != 0;
        public static string Stored() => ClsrRoomStored() ?? "";

        /// <summary>Lower-case hex from the platform's secure generator.</summary>
        public static string Random(int bytes)
        {
            string hex = ClsrRoomRandom(bytes);
            if (!string.IsNullOrEmpty(hex)) return hex;
            var numbers = new byte[bytes];
            using (var source = RandomNumberGenerator.Create()) source.GetBytes(numbers);
            return BitConverter.ToString(numbers).Replace("-", "").ToLowerInvariant();
        }

        public static void Presence(string url, string credential, string lease) => ClsrRoomPresence(url, credential, lease);
        public static void NoPresence() => ClsrRoomPresence("", "", "");

        public static void Copy(string text) => ClsrRoomCopy(text);
        /// <summary>0 waiting, 1 copied, 2 not possible here.</summary>
        public static int CopyState => ClsrRoomCopyState();

        public static bool FieldOpen { get; private set; }

        public static void OpenField(string text, string label, bool reading)
        {
            FieldOpen = true;
            ClsrRoomFieldOpen(text, label, reading ? 1 : 0);
            Keys(false);
        }

        public static void PlaceField(Rect at, float size)
        {
            if (FieldOpen) ClsrRoomFieldPlace(at.x / Screen.width, at.y / Screen.height, at.width / Screen.width, at.height / Screen.height, size / Screen.height);
        }

        public static string FieldText { get => ClsrRoomFieldRead() ?? ""; set => ClsrRoomFieldWrite(value); }
        public static bool FieldFocused => ClsrRoomFieldFocused() != 0;
        /// <summary>1 Enter, 2 Escape, 3 Tab, 4 Shift+Tab, once.</summary>
        public static int FieldLeft() => FieldOpen ? ClsrRoomFieldLeft() : 0;

        public static void CloseField()
        {
            if (!FieldOpen) return;
            FieldOpen = false;
            ClsrRoomFieldClose();
            Keys(true);
        }

        private static void Keys(bool game)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            WebGLInput.captureAllKeyboardInput = game;
#endif
        }
    }
}
