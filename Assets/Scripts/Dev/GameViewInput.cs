#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Pointer and key events for Play Mode checks that must run while the Editor is in the background
/// (the Game view drops operating-system style input then). Each queued event is dispatched through the
/// running screen's own OnGUI, with its own layout pass, so hit testing, hot controls, event consumption,
/// keyboard focus and raycast picking all run as they do for a player's event. GUI pixels, y down.
/// </summary>
public static class GameViewInput
{
    private static readonly Queue<Event> queue = new Queue<Event>();

    private static GameObject layoutOwner;
    /// <summary>The scripted pointer while a driver is in control; the real mouse is then ignored.</summary>
    public static Vector2? Pointer { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        queue.Clear();
        Pointer = null;
        Held = false;
    }

    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static object guiState;
    private static Event current;
    private static Func<Rect> visible;

    // Runs the screen inside its own IMGUI container, whose clip stack takes the event's own pointer.
    private static void Contained(Event e, Action body)
    {
        guiState ??= Activator.CreateInstance(typeof(GUIUtility).Assembly.GetType("UnityEngine.ObjectGUIState"), true);
        Event outer = Event.current;
        Event.current = e;
        typeof(GUIUtility).GetMethod("BeginContainer", Any).Invoke(null, new[] { guiState });
        try { body(); }
        finally
        {
            typeof(GUIUtility).GetMethod("Internal_EndContainer", Any).Invoke(null, null);
            Event.current = outer;
        }
    }

    private static Func<Vector2, Vector2> clip;

    /// <summary>
    /// Clip areas recompute an event's pointer from the hardware mouse; while a driver is in control this
    /// puts the scripted pointer back, in the current area's coordinates, before each control is tested.
    /// </summary>
    public static void AimPointer()
    {
        if (!Pointer.HasValue || Event.current == null) return;
        clip ??= (Func<Vector2, Vector2>)Delegate.CreateDelegate(typeof(Func<Vector2, Vector2>),
            typeof(GUI).Assembly.GetType("UnityEngine.GUIClip").GetMethod("Clip", Any, null, new[] { typeof(Vector2) }, null));
        Event.current.mousePosition = clip(Pointer.Value);
    }

    private static Rect pressed;

    /// <summary>
    /// Buttons inside a clip area: Unity marks the event ignored there because the hardware mouse is
    /// elsewhere, so the scripted press and release are paired here with the button's own rectangle.
    /// </summary>
    public static bool ClippedPress(Rect rect, bool enabled)
    {
        // called before the control sees the event; an event a shield has already used stays used
        if (current == null || Event.current.type != EventType.Ignore && Event.current.type != current.rawType) return false;
        visible ??= (Func<Rect>)Delegate.CreateDelegate(typeof(Func<Rect>),
            typeof(GUI).Assembly.GetType("UnityEngine.GUIClip").GetProperty("visibleRect", Any).GetGetMethod(true));
        bool inside = enabled && rect.Contains(Event.current.mousePosition) && visible().Contains(Event.current.mousePosition);
        if (inside && (Event.current.type is EventType.MouseDown or EventType.MouseUp))
        {
            if (current.rawType == EventType.MouseDown) pressed = rect;
            bool done = current.rawType == EventType.MouseUp && pressed == rect;
            if (done) pressed = default;
            Event.current.Use();
            return done;
        }
        if (current.rawType == EventType.MouseDown && inside) pressed = rect;
        if (current.rawType != EventType.MouseUp) return false;
        bool clicked = inside && pressed == rect;
        if (clicked) pressed = default;
        return clicked;
    }

    /// <summary>A rectangle of the current clip area that is at least partly in sight (not scrolled away).</summary>
    public static bool InSight(Rect local)
    {
        visible ??= (Func<Rect>)Delegate.CreateDelegate(typeof(Func<Rect>),
            typeof(GUI).Assembly.GetType("UnityEngine.GUIClip").GetProperty("visibleRect", Any).GetGetMethod(true));
        return visible().Overlaps(local);
    }

    /// <summary>A scripted wheel notch over a scroll area, with Unity's own step: the area itself would test the hardware mouse.</summary>
    public static void ClippedWheel(Rect window, ref Vector2 scroll)
    {
        if (current == null || current.rawType != EventType.ScrollWheel || Event.current.type == EventType.Used || !Pointer.HasValue || !window.Contains(Pointer.Value)) return;
        scroll.y = Mathf.Max(0f, scroll.y + current.delta.y * 20f);
        Event.current.Use();
    }

    /// <summary>A scripted mouse event is being dispatched: only visible controls may take it (see ClippedPress).</summary>
    public static bool Dispatching => current != null && // rawType: inside a clip area the type reads as ignored
        current.rawType is EventType.MouseDown or EventType.MouseUp or EventType.MouseMove or EventType.MouseDrag;

    /// <summary>A screen's OnGUI body: draws, then dispatches one queued event per frame through the same code.</summary>
    public static void Run(Action screen)
    {
        bool repaint = Event.current.type == EventType.Repaint;
        if (!Pointer.HasValue) screen();
        else if (repaint || Event.current.type == EventType.Layout) // a driver owns the input: hardware events are ignored
            Contained(new Event { type = Event.current.type, mousePosition = Pointer.Value }, screen);
        if (!repaint || queue.Count == 0) return;

        Type layout = typeof(GUILayoutUtility);
        MethodInfo begin = layout.GetMethod("Begin", Any), solve = layout.GetMethod("Layout", Any);
        FieldInfo cache = layout.GetField("current", Any);
        Event sent = queue.Dequeue();
        GameViewInput.current = new Event(sent);
        object kept = cache.GetValue(null);
        if (layoutOwner == null) layoutOwner = new GameObject("Scripted input layout") { hideFlags = HideFlags.HideAndDontSave };
        object[] id = { layoutOwner.GetEntityId() }; // a layout cache of its own
        Contained(new Event { type = EventType.Layout, mousePosition = sent.mousePosition }, () =>
        {
            begin.Invoke(null, id);
            screen();
            solve.Invoke(null, null);
        });
        Contained(sent, () =>
        {
            begin.Invoke(null, id);
            screen();
        });
        cache.SetValue(null, kept);
        GameViewInput.current = null;
    }

    private static void Send(EventType type, Vector2 at, int button = 0, Vector2 delta = default, KeyCode key = KeyCode.None, EventModifiers modifiers = EventModifiers.None)
    {
        if (type != EventType.KeyDown && type != EventType.KeyUp) Pointer = at;
        queue.Enqueue(new Event
        {
            type = type, mousePosition = Pointer ?? at, button = button, delta = delta, keyCode = key, modifiers = modifiers, clickCount = 1
        });
    }

    private static IEnumerator Settle()
    {
        float end = Time.realtimeSinceStartup + 5f;
        while (queue.Count > 0 && Time.realtimeSinceStartup < end) yield return null;
        yield return null;
        yield return null;
    }

    public static IEnumerator MoveTo(Vector2 at)
    {
        Send(EventType.MouseMove, at);
        yield return Settle();
    }

    /// <summary>The scripted button is down (screens draw their pressed state from it).</summary>
    public static bool Held { get; private set; }

    public static IEnumerator Press(Vector2 at)
    {
        yield return MoveTo(at);
        Send(EventType.MouseDown, at);
        Held = true;
        yield return Settle();
    }

    public static IEnumerator Release(Vector2 at)
    {
        Send(EventType.MouseUp, at);
        Held = false;
        yield return Settle();
    }

    public static IEnumerator Click(Vector2 at)
    {
        yield return MoveTo(at);
        Send(EventType.MouseDown, at);
        yield return Settle();
        Send(EventType.MouseUp, at);
        yield return Settle();
    }

    /// <summary>Several presses with no pause between them.</summary>
    public static IEnumerator RapidClicks(Vector2 at, int count)
    {
        yield return MoveTo(at);
        for (int i = 0; i < count; i++)
        {
            Send(EventType.MouseDown, at);
            Send(EventType.MouseUp, at);
        }
        yield return Settle();
    }

    public static IEnumerator Drag(Vector2 from, Vector2 to, int steps = 8)
    {
        yield return MoveTo(from);
        Send(EventType.MouseDown, from);
        for (int i = 1; i <= steps; i++) Send(EventType.MouseDrag, Vector2.Lerp(from, to, i / (float)steps), 0, (to - from) / steps);
        Send(EventType.MouseUp, to);
        yield return Settle();
    }

    /// <summary>A wheel notch: through OnGUI, then to the map camera if the screen lets the wheel reach it.</summary>
    public static IEnumerator Wheel(Vector2 at, float notches)
    {
        yield return MoveTo(at);
        Send(EventType.ScrollWheel, at, 0, new Vector2(0f, -notches));
        yield return Settle();
        GraphCameraFraming framing = Camera.main != null ? Camera.main.GetComponent<GraphCameraFraming>() : null;
        if (framing != null && framing.enabled && (GraphCameraFraming.AllowWheelZoomAt == null || GraphCameraFraming.AllowWheelZoomAt(at)))
            framing.ZoomTo(framing.ZoomLevel + notches * .5f, new Vector2(at.x, Screen.height - at.y));
    }

    /// <summary>Text typed into whatever field has the keyboard, one character event at a time.</summary>
    public static IEnumerator Type(string text)
    {
        foreach (char c in text)
        {
            queue.Enqueue(new Event { type = EventType.KeyDown, mousePosition = Pointer ?? default, character = c });
            if (queue.Count > 20) yield return Settle();
        }
        yield return Settle();
    }

    public static IEnumerator Key(KeyCode key, bool shift = false)
    {
        EventModifiers m = shift ? EventModifiers.Shift : EventModifiers.None;
        Send(EventType.KeyDown, default, 0, default, key, m);
        Send(EventType.KeyUp, default, 0, default, key, m);
        yield return Settle();
    }
}
#endif
