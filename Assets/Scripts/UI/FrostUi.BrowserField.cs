using CLSR.Simulation;
using UnityEngine;

// Written answers in a browser build. A canvas gets no composed text from an input method, so in a language that needs one
// the browser's own text area stands over the field while it is edited (Plugins/WebGL/ClsrTextField.jslib). Everything
// else about the field stays the same: its place, its limit, and the answer it hands back. Nothing is changed or sent.
internal static partial class FrostUi
{
    private static string browserField;
    private static int browserSeen;
    /// <summary>The window that scrolls the open form, in window pixels: the text area is cut where the form is.</summary>
    internal static Rect FieldWindow;

#if UNITY_WEBGL && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void ClsrFieldOpen(string text, int limit);
    [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void ClsrFieldPlace(float x, float y, float w, float h, float size, float padX, float padY, float cutTop, float cutBottom);
    [System.Runtime.InteropServices.DllImport("__Internal")] private static extern int ClsrFieldLeft();
    [System.Runtime.InteropServices.DllImport("__Internal")] private static extern string ClsrFieldRead();
    [System.Runtime.InteropServices.DllImport("__Internal")] private static extern string ClsrFieldClose();
    [System.Runtime.InteropServices.DllImport("__Internal")] private static extern int ClsrFieldCaret();
    [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void ClsrFieldAim(int caret);
    private static bool UsesBrowserField => Loc.Current.InputMethod;
    private static void CaptureKeys(bool game) => WebGLInput.captureAllKeyboardInput = game;
#else
    private static void ClsrFieldOpen(string text, int limit) { }
    private static void ClsrFieldPlace(float x, float y, float w, float h, float size, float padX, float padY, float cutTop, float cutBottom) { }
    private static int ClsrFieldLeft() => 0;
    private static string ClsrFieldRead() => "";
    private static string ClsrFieldClose() => "";
    private static int ClsrFieldCaret() => 0;
    private static void ClsrFieldAim(int caret) { }
    private static bool UsesBrowserField => false;
    private static void CaptureKeys(bool game) { }
#endif

    // ----- a field put aside while the language picker lies over the screen
    private static string heldField, heldText;
    private static int heldCaret;
    private static bool heldBack;

    /// <summary>
    /// Before the language picker opens: the field being written in is put aside, with its words, a half-composed one included,
    /// and its caret. Nothing is submitted, and the answer itself stays with the form.
    /// </summary>
    internal static void HoldField()
    {
        if (browserField != null)
        {
            heldField = browserField;
            heldText = CloseBrowserField();
            heldCaret = ClsrFieldCaret();
        }
        else if (focusTextField != null && GUIUtility.keyboardControl != 0)
        {
            heldField = focusTextField;
            heldText = null;
            heldCaret = ((TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl)).cursorIndex;
            GUIUtility.keyboardControl = 0;
            focusTextField = null;
        }
        else return;
        heldBack = false;
    }

    /// <summary>The picker is closed: writing goes on where it was, in the kind of field the language on screen now uses.</summary>
    internal static bool ReturnField() => heldBack = heldField != null;

    private static bool TakesFieldBack(string name) => heldBack && heldField == name && !LanguagePicker.Open;

    private static string BrowserField(string name, string value, int limit, Rect rect, int id)
    {
        Event input = Event.current;
        if (browserField == name)
        {
            int left = ClsrFieldLeft();
            bool away = input.type == EventType.MouseDown && !rect.Contains(input.mousePosition);
            if (left != 0 || away)
            {
                value = CloseBrowserField();
                if (left >= 2) Move(left == 2 ? 1 : -1);
            }
            else value = ClsrFieldRead();
        }
        else if (Press(rect) | TakeActivation(id, true) | (TakesFieldBack(name) && input.type == EventType.Repaint))
        {
            int caret = TakesFieldBack(name) ? heldCaret : -1;
            heldField = null;
            CloseBrowserField();
            browserField = name;
            browserSeen = Time.frameCount;
            focus = id;
            CaptureKeys(false);
            ClsrFieldOpen(value, limit);
            if (caret >= 0) ClsrFieldAim(caret);
        }
        if (input.type != EventType.Repaint) return value;
        bool editing = browserField == name;
        Fill(rect, SurfaceSunken);
        if (editing) PlaceBrowserField(ToScreen(rect));
        else FieldText.Draw(rect, new GUIContent(value), false, false, false, false);
        Border(rect, editing ? Amber : Line, editing ? Mathf.Max(1.5f, 1.5f * S) : 1f);
        if (IsFocused(id) && !editing) FocusRing(rect);
        return value;
    }

    private static void PlaceBrowserField(Rect at)
    {
        browserSeen = Time.frameCount;
        float w = Screen.width, h = Screen.height, edge = Mathf.Max(1.5f, 1.5f * S);
        at = Rect.MinMaxRect(at.x + edge, at.y + edge, at.xMax - edge, at.yMax - edge); // the frame around it stays in sight
        Rect window = FieldWindow.height > 0f ? FieldWindow : new Rect(0f, 0f, w, h);
        ClsrFieldPlace(at.x / w, at.y / h, at.width / w, at.height / h, FieldText.fontSize / h, FieldText.padding.left / w, FieldText.padding.top / h,
            Mathf.Max(0f, window.y - at.y) / h, Mathf.Max(0f, at.yMax - window.yMax) / h);
    }

    /// <summary>Hands back what was written, with any half-composed word committed.</summary>
    private static string CloseBrowserField()
    {
        if (browserField == null) return "";
        browserField = null;
        string text = ClsrFieldClose();
        CaptureKeys(true);
        return text;
    }

    /// <summary>A field that is no longer on screen must not stay behind. Call once per drawn frame.</summary>
    private static void DropStaleBrowserField()
    {
        if (browserField != null && Time.frameCount - browserSeen > 2) CloseBrowserField();
    }
}
