using System.Collections.Generic;
using CLSR.Simulation;
using UnityEngine;

// A player's own handwritten number on a site label. It can be read and changed only on that player's own map
// turn. Every other screen draws the labels as if no note existed. The game never fills in, checks or passes on a
// note, and nothing about it goes to a log, the research record or the support service.
public sealed partial class ReviewStudyFlow
{
    // One store per map scene: a practice restart, a new game and the menu all start without notes.
    private readonly PlayerNotes notes = new PlayerNotes();
    private string noteSite, noteText = "", notePressed;
    private bool noteFresh, noteRelease; // noteRelease: the press that closed the editor still owns its release
    private float noteClosedAt = -10f;
    private Rect noteRect;
    private readonly List<(string key, Rect rect)> noteKeys = new List<(string, Rect)>();

    /// <summary>The site names players read on this map, for stable IDs. Translate only when text is drawn.</summary>
    private SiteNames Names => scenario != null && scenario.Spec != null ? SiteNames.For(scenario.Spec.RulesetId) : SiteNames.Stable;
    /// <summary>A1 and the like are the same in every language; the older maps name their sites in words.</summary>
    private string Shown(string id) => Loc.Authored(Names.Site(id));

    /// <summary>One player alone with the map: before the look, or while proposing.</summary>
    private bool OwnMapTurn => FourRounds && UsesHud && !stopOpen && (phase == Phase.TelescopeSelect || phase == Phase.Initial);
    private bool NotesOpen => OwnMapTurn && !helpOpen && !GuideGuards;
    private int? NoteOn(string id) => OwnMapTurn ? notes.Get(player, id) : null;

    private string BadgeAt(Vector2 pointer)
    {
        foreach (var badge in siteBadges) if (badge.Value.Contains(pointer)) return badge.Key;
        return null;
    }

    private void OpenNote(string id)
    {
        if (!NotesOpen || id == null) return;
        noteSite = id;
        noteText = notes.Get(player, id)?.ToString() ?? "";
        noteFresh = true;
        notePressed = null;
        guidePressed = null; // nothing of the lesson card is half pressed when it comes back
        FrostUi.ResetFocus();
    }

    /// <summary>Leaves the editor. Every change of step calls it without saving, so no focus or text reaches another screen.</summary>
    private void CloseNote(bool save)
    {
        if (save && noteSite != null && OwnMapTurn)
            notes.Set(player, noteSite, int.TryParse(noteText, out int value) ? value : (int?)null);
        if (noteSite != null) noteClosedAt = Time.unscaledTime;
        noteSite = notePressed = null;
        noteText = "";
        noteRect = default;
        noteKeys.Clear();
    }

    private void TypeNote(char digit)
    {
        noteText = noteFresh || noteText.Length >= 2 || noteText == "0" ? digit.ToString() : noteText + digit;
        noteFresh = false;
    }

    private void UseNoteKey(string key)
    {
        if (key == "done") CloseNote(true);
        else if (key == "clear") { noteText = ""; CloseNote(true); }
        else TypeNote(key[0]);
    }

    /// <summary>Before any other keyboard handling: while a note is open, every key belongs to it. N opens the focused site's note.</summary>
    private void GuardNoteKeys()
    {
        Event input = Event.current;
        if (input.type != EventType.KeyDown) return;
        if (noteSite == null)
        {
            if (input.keyCode != KeyCode.N || focusedSite == null || !NotesOpen) return;
            OpenNote(focusedSite);
            input.Use();
            return;
        }
        KeyCode key = input.keyCode;
        if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9) TypeNote((char)('0' + (key - KeyCode.Alpha0)));
        else if (key >= KeyCode.Keypad0 && key <= KeyCode.Keypad9) TypeNote((char)('0' + (key - KeyCode.Keypad0)));
        else if (key == KeyCode.Backspace || key == KeyCode.Delete)
        {
            noteText = noteFresh || noteText.Length < 2 ? "" : noteText.Substring(0, 1);
            noteFresh = false;
        }
        else if (key == KeyCode.Return || key == KeyCode.KeypadEnter) CloseNote(true);
        else if (key == KeyCode.Escape) CloseNote(false);
        input.Use();
    }

    /// <summary>Before the map and the controls: while a note is open, a press uses the pad or, anywhere else, only finishes the note.</summary>
    private void GuardNoteInput()
    {
        Event input = Event.current;
        if (noteSite == null)
        {
            // the end of the press that closed the editor, or the second half of a double click there, reaches nothing underneath
            if (input.type == EventType.MouseDown) noteRelease = pressBurst && Time.unscaledTime - noteClosedAt < StepSettle;
            if (!noteRelease || !input.isMouse) return;
            if (input.type == EventType.MouseUp) noteRelease = false;
            input.Use();
            return;
        }
        if (!NotesOpen) { CloseNote(false); return; }
        if (!input.isMouse && input.type != EventType.ScrollWheel) return;
        string at = noteKeys.Find(k => k.rect.Contains(input.mousePosition)).key;
        if (input.type == EventType.MouseDown)
        {
            notePressed = at;
            noteRelease = false;
            if (!noteRect.Contains(input.mousePosition)) { CloseNote(true); noteRelease = true; }
        }
        else if (input.type == EventType.MouseUp && at != null && at == notePressed) UseNoteKey(at);
        input.Use();
    }

    private void DrawNoteEditor()
    {
        if (Event.current.type != EventType.Repaint) return;
        noteKeys.Clear();
        if (noteSite == null) { noteRect = default; DrawNoteHint(); return; }
        float s = FrostUi.S, pad = 11f * s, gap = 4f * s, key = Mathf.Max(34f, Mathf.Round(34f * s)), head = Mathf.Max(30f, Mathf.Round(30f * s)), foot = FrostUi.HudSmall.fontSize * 1.6f;
        // inside the map where it is large enough, and always inside the window
        Rect area = Rect.MinMaxRect(HudMapRect.x, HudTop, HudMapRect.xMax, Screen.height - 8f * s), window = new(8f, 8f, Screen.width - 16f, Screen.height - 16f);
        // a site that left the view with a resized window keeps its open editor, in the middle of the map
        if (!siteBadges.TryGetValue(noteSite, out Rect badge)) badge = new Rect(area.center, Vector2.zero);
        string heading = Loc.T("hud.note", "My note for {site}", Shown(noteSite)), privacy = Loc.T("notes.256", "Only you can see this.");
        string clear = Loc.T("notes.255", "Clear"), done = Loc.T("guide.137", "Done");
        // the heading, the number field beside it, the two words and the reminder all fit, however long they are in this language
        float w = Mathf.Max(5f * key + 4f * gap, FrostUi.Measure(heading, FrostUi.HudStrong).x + 12f * s + key, FrostUi.Measure(privacy, FrostUi.HudSmall).x + 4f,
            2f * Mathf.Max(FrostUi.Measure(clear, FrostUi.HudStrong).x, FrostUi.Measure(done, FrostUi.HudStrong).x) + 32f * s + gap) + 2f * pad;
        float rest = pad + head + gap + 2f * gap + 5f * s + foot + pad * .6f, wide = (w - 2f * pad - 4f * gap) / 5f;
        key = Mathf.Min(key, Mathf.Max(24f, (window.height - rest) / 3f));
        float h = rest + 3f * key;
        if (area.width < w || area.height < h) area = window;
        var spots = new[]
        {
            new Rect(badge.xMax + 8f * s, badge.center.y - h * .5f, w, h), new Rect(badge.x - SiteMark * 3f - w, badge.center.y - h * .5f, w, h),
            new Rect(badge.center.x - w * .5f, badge.yMax + 14f * s, w, h), new Rect(badge.center.x - w * .5f, badge.y - 14f * s - h, w, h),
        };
        Rect mark = sitePoints.TryGetValue(noteSite, out Vector2 point) ? Joined(badge, Disc(point)) : badge;
        float least = float.MaxValue;
        foreach (Rect spot in spots)
        {
            Rect at = Within(spot, area);
            float cost = Overlap(at, mark) * 10f + Overlap(at, HudActionRect) + (at.position - spot.position).magnitude;
            if (cost >= least) continue;
            least = cost;
            noteRect = at;
        }
        FrostUi.Fill(new Rect(noteRect.x + 3f * s, noteRect.y + 4f * s, w, h), new Color(0, 0, 0, .3f));
        FrostUi.Fill(noteRect, FrostUi.Surface);
        FrostUi.Border(noteRect, FrostUi.NextBlue, Mathf.Max(1.5f, 1.5f * s));
        float x = noteRect.x + pad, y = noteRect.y + pad;
        FrostUi.Text(new Rect(x, y, w, head), heading, new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleLeft, wordWrap = false });
        float box = Mathf.Max(key, 34f * s);
        var field = new Rect(noteRect.xMax - pad - box, y, box, head);
        FrostUi.Fill(field, FrostUi.SurfaceSunken);
        FrostUi.Border(field, FrostUi.Line);
        FrostUi.Text(field, noteText, new GUIStyle(FrostUi.HudCount) { alignment = TextAnchor.MiddleCenter, wordWrap = false }, FrostUi.NextBlue);
        y += head + gap;
        Vector2 pointer = frostPopupPointer ?? new Vector2(-1f, -1f);
        void Key(string id, string label, Rect rect)
        {
            noteKeys.Add((id, rect));
            FrostUi.Fill(rect, rect.Contains(pointer) ? FrostUi.SurfaceHover : FrostUi.SurfaceRaised);
            FrostUi.Text(rect, label, new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false }, id == "done" ? FrostUi.Amber : FrostUi.Enamel);
            Anchor("note:" + id, rect);
        }
        for (int i = 0; i < 10; i++)
        {
            string digit = ((i + 1) % 10).ToString();
            Key(digit, digit, new Rect(x + i % 5 * (wide + gap), y + i / 5 * (key + gap), wide, key));
        }
        y += 2f * (key + gap);
        float half = (w - 2f * pad - gap) * .5f;
        Key("clear", clear, new Rect(x, y, half, key));
        Key("done", done, new Rect(x + half + gap, y, half, key));
        FrostUi.Text(new Rect(x, y + key + 5f * s, w, foot), privacy, FrostUi.HudSmall, FrostUi.Frost);
        Anchor("note:editor", noteRect);
    }

    /// <summary>A label under the pointer says what a press does there. The marker keeps its own action.</summary>
    private void DrawNoteHint()
    {
        if (!NotesOpen || mapDragging || !(frostPopupPointer is Vector2 pointer) || !IsPointerOverMap(pointer) || !(BadgeAt(pointer) is string id)) return;
        Rect badge = siteBadges[id];
        FrostUi.Border(badge, FrostUi.NextBlue, Mathf.Max(1.5f, 1.5f * FrostUi.S));
        string text = NoteOn(id).HasValue ? Loc.T("notes.257", "Change my note") : Loc.T("notes.258", "Add my note");
        float s = FrostUi.S;
        Vector2 size = FrostUi.Measure(text, FrostUi.HudSmall) + new Vector2(12f, 6f) * s;
        Rect tag = Within(new Rect(badge.x, badge.yMax + 3f * s, size.x, size.y), HudMapRect);
        FrostUi.Fill(tag, FrostUi.SurfaceHover);
        FrostUi.Text(tag, text, new GUIStyle(FrostUi.HudSmall) { alignment = TextAnchor.MiddleCenter });
    }
}
