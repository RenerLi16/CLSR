using System;
using System.Linq;
using CLSR.Online;
using CLSR.Simulation;
using UnityEngine;

// The online way in: Create Room, Join Room and the waiting room, over the same landscape. It appears only in a build (or
// an Editor setting) that has a room service. The one-device game stays behind Researcher setup; a room that cannot be
// reached says so and never turns into offline play.
public sealed partial class StartMenuController
{
    private enum RoomPage { None, Entry, Join, Lobby }

    private RoomPage roomPage;
    private OnlineSession room;
    private string roomCode = "";
    private bool roomCodeRefused, roomConfirming, roomLeaving, roomFieldLeft;
    private float roomHeight, roomLeavingAt, roomCopiedAt = -1f, roomPageAt;
    private Vector2 roomScroll;
    private string roomShown = ""; // the invitation as last sent: the first game snapshot no longer has it, and a few frames may still be drawn
    private Action roomAction; // applied after the screen is drawn, so its controls stay the same within one event
    private Rect roomCodeRect;

    public bool RoomsOpen => roomPage != RoomPage.None;
    /// <summary>Where the pages' own controls are, for layout checks.</summary>
    public Rect RoomRect { get; private set; }

    // ------------------------------------------------------------------ moving between pages
    /// <summary>What Start Game does for participants.</summary>
    private void PressStart()
    {
        if (RoomSettings.Enabled) OpenRooms();
        else StartGame();
    }

    private void OpenRooms()
    {
        room = OnlineSession.Open();
        ShowRoomPage(RoomPage.Entry);
        room.Ask();
    }

    private void ShowRoomPage(RoomPage page)
    {
        roomPage = page;
        roomPageAt = Time.unscaledTime;
        roomScroll = Vector2.zero;
        roomConfirming = roomCodeRefused = roomFieldLeft = false;
        roomCopiedAt = -1f;
        if (page != RoomPage.Join) roomCode = "";
        RoomBrowser.CloseField();
        FrostUi.ResetFocus();
        FrostUi.SetFocus(0, false);
    }

    private void CloseRooms()
    {
        if (room != null) room.Quit();
        room = null;
        roomLeaving = false;
        ShowRoomPage(RoomPage.None);
    }

    /// <summary>Back to Create and Join with a clean connection.</summary>
    private void RestartRooms()
    {
        CloseRooms();
        OpenRooms();
    }

    private void Start()
    {
        if (RoomSettings.Enabled && OnlineSession.HasSeat) OpenRooms(); // this tab was reloaded during a game
    }

    private void Update()
    {
        if (room == null || launched) return;
        if (roomLeaving && Time.unscaledTime - roomLeavingAt > 4f) { RestartRooms(); return; } // the seat also ends by itself
        RoomSnapshot view = room.State == OnlineSession.Link.Joined ? room.View : null;
        if (view == null || roomLeaving) return;
        if (view.phase == RoomPhase.Lobby || view.phase == RoomPhase.Closed)
        {
            if (roomPage != RoomPage.Lobby) ShowRoomPage(RoomPage.Lobby);
            return;
        }
        // The third player is here. Every device starts from the same snapshot, also one that missed the moment itself.
        launched = true;
        RoomBrowser.CloseField();
        GameModes.StartOnline(room);
    }

    // ------------------------------------------------------------------ drawing
    // The pages stand directly on the landscape, like the start page they follow: shadowed text, one solid button for what
    // comes next, plain words for everything else. What keeps them readable is the screen-wide shade, never a surface.
    private void DrawRooms(float top)
    {
        float s = FrostUi.S, edge = Mathf.Round(8f * s), w = Mathf.Min(540f * s, Screen.width - 32f), bottom = Mathf.Round(14f * Mathf.Max(.8f, s));
        float free = Mathf.Max(1f, Screen.height - top - bottom), h = Mathf.Min(free, roomHeight);
        bool scrolls = roomHeight > free + 1f; // only a very small window with every notice at once
        RoomRect = new Rect(Mathf.Round((Screen.width - w) * .5f), Mathf.Round(top + (free - h) * .4f), w, h);
        FrostUi.Column(w);
        GUILayout.BeginArea(new Rect(RoomRect.x - edge, RoomRect.y, w + 2f * edge, scrolls ? h : free)); // the edge leaves room for a focus ring
        roomScroll = GUILayout.BeginScrollView(roomScroll, false, false, GUIStyle.none, scrolls ? GUI.skin.verticalScrollbar : GUIStyle.none, GUIStyle.none);
        GUILayout.BeginHorizontal();
        GUILayout.Space(edge);
        GUILayout.BeginVertical(GUILayout.Width(w));
        int first = FrostUi.ControlCount;
        switch (roomPage)
        {
            case RoomPage.Entry: DrawRoomEntry(); break;
            case RoomPage.Join: DrawRoomJoin(); break;
            case RoomPage.Lobby: DrawRoomLobby(); break;
        }
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint) roomHeight = GUILayoutUtility.GetLastRect().height;
        GUILayout.EndHorizontal();
        GUILayout.EndScrollView();
        GUILayout.EndArea();
        if (scrolls && FrostUi.FocusMovedInto(first, out Rect at))
        {
            if (at.y < RoomRect.y + edge) roomScroll.y = Mathf.Max(0f, roomScroll.y - (RoomRect.y + edge - at.y));
            else if (at.yMax > RoomRect.yMax - edge) roomScroll.y += at.yMax - (RoomRect.yMax - edge);
        }
        if (roomAction == null || Event.current.type == EventType.Layout) return;
        Action act = roomAction;
        roomAction = null;
        act();
    }

    // ------------------------------------------------------------------ words on the landscape
    /// <summary>Oxide, light enough to read as small text on snow and on trees.</summary>
    private static readonly Color RoomWarning = new Color32(255, 176, 160, 255);
    private static readonly Color RoomFrost = new Color32(214, 226, 233, 255);

    /// <summary>One centred paragraph with the shadow of the title, and the space after it.</summary>
    private static void RoomText(string text, GUIStyle style, Color ink, float after)
    {
        var centred = new GUIStyle(style) { alignment = TextAnchor.UpperCenter, wordWrap = true, clipping = TextClipping.Overflow };
        Rect rect = GUILayoutUtility.GetRect(1f, FrostUi.Height(text, centred, FrostUi.ContentWidth), GUILayout.ExpandWidth(true));
        FrostUi.Shadowed(rect, text, centred, ink);
        GUILayout.Space(after);
    }

    private static void RoomHeading(string text) => RoomText(text, FrostUi.QuietTitle, FrostUi.Enamel, FrostUi.Gap);

    /// <summary>A message in the place and order it always had. Its weight and colour say what kind it is; the words say the rest.</summary>
    private static void RoomNote(string text, FrostUi.Tone tone) =>
        RoomText(text, tone == FrostUi.Tone.Info ? FrostUi.Body : FrostUi.BodyStrong, tone == FrostUi.Tone.Action ? FrostUi.Amber : tone == FrostUi.Tone.Warning ? RoomWarning : FrostUi.Enamel, FrostUi.Gap);

    private static void RoomDetail(string text) => RoomText(text, FrostUi.Secondary, RoomFrost, FrostUi.Gap);

    private bool RoomBusy => room != null && room.State == OnlineSession.Link.Admitting;
    /// <summary>The press that opened a page never also lands on a button of it.</summary>
    private bool RoomSettled => Time.unscaledTime - roomPageAt > .25f;

    private bool RoomButton(string label, FrostUi.Kind kind, bool enabled, Action act)
    {
        bool solid = kind == FrostUi.Kind.Primary;
        float height = solid ? RoomSolidHeight : RoomPlainHeight;
        Rect line = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
        float w = Mathf.Min(line.width, solid ? RoomSolidWidth(label) : RoomPlainWidth(label));
        var rect = new Rect(Mathf.Round(line.center.x - w * .5f), line.y, Mathf.Round(w), line.height);
        bool pressed = solid ? FrostUi.SolidButton(rect, label, button, enabled) : RoomPlain(rect, label, enabled);
        GUILayout.Space(FrostUi.Gap * (solid ? 1f : .25f));
        if (pressed && RoomSettled) roomAction = act;
        return pressed;
    }

    private static float RoomSolidHeight => Mathf.Round(Mathf.Max(46f, 38f * FrostUi.S));
    private static float RoomPlainHeight => Mathf.Round(Mathf.Max(44f, 32f * FrostUi.S));
    /// <summary>The width of the start page's own button, and more for a longer label.</summary>
    private float RoomSolidWidth(string label) => Mathf.Max(ButtonRect.width, FrostUi.Measure(label, button).x + 48f * Mathf.Max(.8f, stylesFor));
    private static float RoomPlainWidth(string label) => FrostUi.Measure(label, RoomPlainStyle).x + 32f * FrostUi.S;
    private static GUIStyle RoomPlainStyle => new GUIStyle(FrostUi.BodyStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false, clipping = TextClipping.Overflow };

    /// <summary>The quiet actions of these pages (Copy, Back, Leave Room): words alone, a line under them while pointed at, the ring for the keyboard.</summary>
    private static bool RoomPlain(Rect rect, string label, bool enabled)
    {
        bool clicked = FrostUi.Target(rect, enabled, out bool hover, out bool down, out bool focused);
        if (Event.current.type != EventType.Repaint) return clicked;
        GUIStyle style = RoomPlainStyle;
        Color ink = !enabled ? FrostUi.Disabled : down ? FrostUi.Amber : hover ? Color.white : RoomFrost;
        FrostUi.Shadowed(rect, label, style, ink);
        float line = Mathf.Max(1f, Mathf.Round(1.2f * FrostUi.S)), w = FrostUi.Measure(label, style).x;
        if (hover) FrostUi.Fill(new Rect(rect.center.x - w * .5f, rect.center.y + style.fontSize * .72f, w, line), ink);
        if (focused) FrostUi.FocusRing(new Rect(rect.x + 3f * FrostUi.S, rect.y + 5f * FrostUi.S, rect.width - 6f * FrostUi.S, rect.height - 10f * FrostUi.S));
        return clicked;
    }

    private void RoomNotice()
    {
        if (room.Info == null) return;
        RoomNote(room.Info.notice == "recorded" ? Loc.T("room.recorded", "The research team will save your game actions, proposals and survey answers in private cloud storage. Your teammates cannot see your survey answers.") :
            Loc.T("room.unrecorded", "Demo. Use made-up answers. No research record will be saved."), FrostUi.Tone.Action);
        RoomDetail(room.Info.ai ? Loc.T("room.data", "The server processes game actions and answers. In AI rounds, public game history, the survivor counts players enter, and anonymous proposals with reason choices go to OpenAI.") :
            Loc.T("room.dataNoAi", "The server processes game actions and answers. Nothing is sent to OpenAI."));
        if (RoomSettings.Fixture) RoomNote(Loc.T("room.fixture", "TEST BUILD. The room server runs on this computer."), FrostUi.Tone.Warning);
    }

    private static string RoomProblem(OnlineSession room) => room.Problem switch
    {
        "" => null,
        RoomError.Denied => Loc.T("room.denied", "Unable to join. Check the code or ask the owner for a new room."),
        RoomError.RateLimited => room.RetrySeconds > 0 ? Loc.T("room.rate", "Too many attempts. Try again in {seconds} seconds.", room.RetrySeconds) : null,
        RoomError.Version => Loc.T("room.version", "Your game version is different. Reload the game."),
        RoomError.Recording => Loc.T("room.recordUnavailable", "Recording is unavailable. Ask the researcher for help."),
        RoomError.Enrollment => Loc.T("room.enrollment", "New rooms are not open now. Ask the researcher for help."),
        RoomError.Notice => Loc.T("room.noticeChanged", "The notice about saved data has changed. Read it, then try again."),
        RoomError.Credential or RoomError.Closed => Loc.T("room.expired", "This room has expired."),
        _ => Loc.T("room.unavailable", "Can’t connect to the room server."),
    };

    private void DrawRoomEntry()
    {
        RoomHeading(Loc.T("room.title", "Play online"));
        string problem = RoomProblem(room);
        if (OnlineSession.HasSeat && room.State != OnlineSession.Link.Over)
        {
            // only a press takes the seat back: another tab may still be playing on it
            RoomDetail(Loc.T("room.reloaded", "Your unsent answers may have been cleared."));
            if (RoomBusy) RoomNote(Loc.T("room.reconnecting", "Reconnecting…"), FrostUi.Tone.Info);
            else if (problem != null) RoomNote(problem, FrostUi.Tone.Warning);
            RoomButton(Loc.T("room.resume", "Rejoin game"), FrostUi.Kind.Primary, !RoomBusy, room.Resume);
            RoomButton(Loc.T("room.leave", "Leave Room"), FrostUi.Kind.Quiet, !RoomBusy, () => { RoomBrowser.Store(""); RestartRooms(); });
            return;
        }
        if (room.Info == null)
        {
            bool asking = room.Asking || problem == null;
            RoomNote(asking ? Loc.T("room.waking", "Connecting to the room server…") : problem, asking ? FrostUi.Tone.Info : FrostUi.Tone.Warning);
            if (!asking) RoomButton(Loc.T("room.retry", "Try again"), FrostUi.Kind.Primary, true, room.Ask);
        }
        else
        {
            RoomNotice();
            string closed = room.Info.problem switch
            {
                "" or null => null,
                RoomError.Recording => Loc.T("room.recordUnavailable", "Recording is unavailable. Ask the researcher for help."),
                RoomError.Enrollment => Loc.T("room.enrollment", "New rooms are not open now. Ask the researcher for help."),
                _ => Loc.T("room.noNew", "New rooms are not available right now."),
            };
            if (RoomBusy) RoomNote(Loc.T("room.creating", "Creating room…"), FrostUi.Tone.Info);
            else if ((problem ?? closed) != null) RoomNote(problem ?? closed, FrostUi.Tone.Warning);
            bool ready = !RoomBusy && room.RetrySeconds == 0;
            RoomButton(Loc.T("room.create", "Create Room"), FrostUi.Kind.Primary, ready && closed == null, room.Create);
            RoomButton(Loc.T("room.join", "Join Room"), FrostUi.Kind.Primary, ready, () => ShowRoomPage(RoomPage.Join));
        }
        RoomButton(Loc.T("guide.141", "Back"), FrostUi.Kind.Quiet, !RoomBusy, CloseRooms);
    }

    // ------------------------------------------------------------------ the six digits
    private void DrawRoomJoin()
    {
        RoomHeading(Loc.T("room.enter", "Enter the 6-digit room code"));
        float s = FrostUi.S;
        var digits = RoomDigitLine(out float cell, out GUIStyle big);
        if (Event.current.type == EventType.Repaint)
        {
            roomCodeRect = FrostUi.ToScreen(digits);
            float gap = Mathf.Round(cell * .16f), thin = Mathf.Max(2f, Mathf.Round(1.6f * s));
            for (int i = 0; i < RoomProtocol.CodeDigits; i++)
            {
                // six places to fill, each over its own line: what tells this field from the code that is only read
                Rect place = new(digits.x + i * cell, digits.y, cell, digits.height);
                bool next = i == roomCode.Length && !RoomBusy;
                Rect under = new(place.x + gap, place.yMax - thin * 2f, cell - 2f * gap, next ? thin * 1.6f : thin);
                FrostUi.Fill(new Rect(under.x, under.y + 1f, under.width, under.height), new Color(.03f, .05f, .07f, .55f));
                FrostUi.Fill(under, next ? FrostUi.Amber : i < roomCode.Length ? FrostUi.Enamel : new Color(RoomFrost.r, RoomFrost.g, RoomFrost.b, .6f));
                if (i < roomCode.Length) FrostUi.Shadowed(place, roomCode[i].ToString(), big);
                else if (next) FrostUi.Fill(new Rect(Mathf.Round(place.center.x - thin * .5f), place.center.y - big.fontSize * .42f, thin, big.fontSize * .84f), new Color(FrostUi.Amber.r, FrostUi.Amber.g, FrostUi.Amber.b, .85f));
            }
        }
        else if (Event.current.type == EventType.MouseDown && digits.Contains(Event.current.mousePosition)) roomFieldLeft = false;
        GUILayout.Space(FrostUi.Gap * 2f);
        bool whole = RoomCode.Clean(roomCode) != null;
        string problem = RoomProblem(room);
        if (RoomBusy) RoomNote(Loc.T("room.joining", "Joining room…"), FrostUi.Tone.Info);
        else if (roomCodeRefused) RoomNote(Loc.T("room.invalid", "Enter all six digits."), FrostUi.Tone.Warning);
        else if (problem != null) RoomNote(problem, FrostUi.Tone.Warning);
        RoomButton(Loc.T("room.join", "Join Room"), FrostUi.Kind.Primary, whole && !RoomBusy && room.RetrySeconds == 0, SubmitRoomCode);
        RoomButton(Loc.T("guide.141", "Back"), FrostUi.Kind.Quiet, !RoomBusy, () => ShowRoomPage(RoomPage.Entry));
    }

    /// <summary>The six places of a room code, in the middle of the page: the same for the code that is typed and the one that is read.</summary>
    private static Rect RoomDigitLine(out float cell, out GUIStyle big)
    {
        float s = FrostUi.S;
        big = new GUIStyle(FrostUi.HudNumber) { fontSize = Mathf.RoundToInt(Mathf.Max(36f, 40f * s)), alignment = TextAnchor.MiddleCenter, wordWrap = false };
        Rect line = GUILayoutUtility.GetRect(1f, Mathf.Round(Mathf.Max(52f, 54f * s)), GUILayout.ExpandWidth(true));
        cell = Mathf.Floor(Mathf.Min(big.fontSize * 1.12f, FrostUi.ContentWidth / RoomProtocol.CodeDigits));
        float w = cell * RoomProtocol.CodeDigits;
        return new Rect(Mathf.Round(line.center.x - w * .5f), line.y, w, line.height);
    }

    private void SubmitRoomCode()
    {
        string code = RoomCode.Clean(roomCode);
        if (code == null) { roomCodeRefused = true; return; }
        if (RoomBusy || room.RetrySeconds > 0) return;
        if (room.Info == null) { ShowRoomPage(RoomPage.Entry); room.Ask(); return; } // the notice has to be read again
        RoomBrowser.CloseField();
        roomFieldLeft = true;
        room.Join(code);
    }

    /// <summary>Typed or pasted text: outer white space is ignored, and anything but up to six digits is refused as a whole.</summary>
    private void OfferRoomCode(string text)
    {
        string code = (text ?? "").Trim();
        roomCodeRefused = code.Length > RoomProtocol.CodeDigits || !RoomCode.OnlyDigits(code);
        if (!roomCodeRefused) roomCode = code;
    }

    /// <summary>Before anything else reads the event: digits, deleting and pasting on the join page.</summary>
    private void GuardRoomInput()
    {
        if (LanguageOpen) { PutRoomFieldAside(); return; }
        if (roomPage != RoomPage.Join || RoomBusy) return;
        if (Event.current.type == EventType.Repaint) FollowRoomField();
        Event input = Event.current;
        if (input.type != EventType.KeyDown) return;
        if ((input.control || input.command) && input.keyCode == KeyCode.V) OfferRoomCode(GUIUtility.systemCopyBuffer);
        else if (input.control || input.command || input.alt) return;
        else if (input.keyCode == KeyCode.Backspace || input.keyCode == KeyCode.Delete) OfferRoomCode(roomCode.Length > 0 ? roomCode.Substring(0, roomCode.Length - 1) : "");
        else if (input.keyCode == KeyCode.Escape) ShowRoomPage(RoomPage.Entry);
        else if (input.character >= '0' && input.character <= '9' && roomCode.Length < RoomProtocol.CodeDigits) OfferRoomCode(roomCode + input.character);
        else return;
        input.Use();
    }

    /// <summary>The browser's input would lie over the open language picker. The digits stay in the game, and it comes back afterwards.</summary>
    private void PutRoomFieldAside()
    {
        if (!RoomBrowser.FieldOpen) return;
        if (roomPage == RoomPage.Join && RoomBrowser.FieldText is string typed && typed != roomCode) OfferRoomCode(typed);
        RoomBrowser.CloseField();
    }

    /// <summary>In a browser: the real input that lies over the digits. It holds what the game shows, and nothing else.</summary>
    private void FollowRoomField()
    {
        if (!RoomBrowser.HasField || roomFieldLeft || roomCodeRect.width < 1f) return;
        if (!RoomBrowser.FieldOpen) RoomBrowser.OpenField(roomCode, Loc.T("room.enter", "Enter the 6-digit room code"), false);
        RoomBrowser.PlaceField(roomCodeRect, roomCodeRect.height * .5f);
        string text = RoomBrowser.FieldText;
        if (text != roomCode)
        {
            OfferRoomCode(text);
            if (text != roomCode) RoomBrowser.FieldText = roomCode;
        }
        switch (RoomBrowser.FieldLeft())
        {
            case 1: roomAction = SubmitRoomCode; break;
            case 2: roomAction = () => ShowRoomPage(RoomPage.Entry); break;
            case 3:
            case 4:
                roomFieldLeft = true; // the keyboard goes on to the buttons; a press on the digits opens the input again
                RoomBrowser.CloseField();
                FrostUi.SetFocus(0, true);
                break;
        }
    }

    // ------------------------------------------------------------------ the waiting room
    private void DrawRoomLobby()
    {
        RoomSnapshot view = room.View;
        if (room.State == OnlineSession.Link.OtherTab || room.State == OnlineSession.Link.Admitting)
        {
            RoomNote(RoomBusy ? Loc.T("room.reconnecting", "Reconnecting…") : Loc.T("room.otherTab", "This seat is active in another tab."), FrostUi.Tone.Warning);
            RoomButton(Loc.T("room.resume", "Rejoin game"), FrostUi.Kind.Primary, !RoomBusy, room.Resume);
            RoomButton(Loc.T("guide.141", "Back"), FrostUi.Kind.Quiet, !RoomBusy, CloseRooms);
            return;
        }
        if (view == null || room.State == OnlineSession.Link.Over || view.phase == RoomPhase.Closed)
        {
            RoomNote(view != null && view.closeReason == CloseReason.Owner ? Loc.T("room.closed", "The owner closed the room.") : Loc.T("room.expired", "This room has expired."), FrostUi.Tone.Warning);
            RoomButton(Loc.T("guide.141", "Back"), FrostUi.Kind.Primary, true, RestartRooms);
            return;
        }
        RoomHeading(Loc.T("room.lobby", "Waiting for players"));
        if (!string.IsNullOrEmpty(view.code)) roomShown = view.code;
        DrawRoomCode(roomShown);
        RoomText(Loc.T("room.count", "{count}/3 players", view.seats.Count(seat => seat.state != SeatState.Open)), FrostUi.BodyStrong, FrostUi.Enamel, FrostUi.Gap);
        DrawRoomSeats(view.seats);
        GUILayout.Space(FrostUi.Gap * 1.5f);
        RoomText(Loc.T("room.starts", "The tutorial round starts automatically when all 3 players are connected."), FrostUi.Body, FrostUi.Enamel, FrostUi.Gap * .5f);
        RoomDetail(Loc.T("room.talk", "Talk in person or use your own call."));
        if (!room.SurvivesReload) RoomNote(Loc.T("room.noStorage", "Refreshing this page may disconnect you permanently."), FrostUi.Tone.Warning);
        if (room.Reconnecting) RoomNote(Loc.T("room.reconnecting", "Reconnecting…"), FrostUi.Tone.Warning);
        if (!room.Owner) { RoomButton(Loc.T("room.leave", "Leave Room"), FrostUi.Kind.Secondary, !roomLeaving, LeaveRoom); return; }
        if (!roomConfirming) { RoomButton(Loc.T("room.leave", "Leave Room"), FrostUi.Kind.Secondary, !roomLeaving, () => { roomConfirming = true; roomPageAt = Time.unscaledTime; FrostUi.ResetFocus(); }); return; }
        RoomText(Loc.T("room.closeConfirm", "Close this room for everyone?"), FrostUi.BodyStrong, FrostUi.Enamel, FrostUi.Gap * .5f);
        string back = Loc.T("guide.141", "Back"), close = Loc.T("room.close", "Close Room");
        Rect row = GUILayoutUtility.GetRect(1f, RoomSolidHeight, GUILayout.ExpandWidth(true));
        float gap = FrostUi.Gap * 1.5f, plain = RoomPlainWidth(back), solid = Mathf.Min(row.width - plain - gap, FrostUi.Measure(close, button).x + 48f * Mathf.Max(.8f, stylesFor)), left = Mathf.Round(row.center.x - (plain + gap + solid) * .5f);
        if (RoomPlain(new Rect(left, row.y, plain, row.height), back, !roomLeaving)) roomAction = () => roomConfirming = false;
        if (FrostUi.SolidButton(new Rect(left + plain + gap, row.y, solid, row.height), close, button, !roomLeaving) && RoomSettled) roomAction = LeaveRoom;
        GUILayout.Space(FrostUi.Gap);
    }

    private void LeaveRoom()
    {
        roomLeaving = true;
        roomLeavingAt = Time.unscaledTime;
        room.End(false, _ => RestartRooms());
    }

    private void DrawRoomCode(string code)
    {
        float s = FrostUi.S, gap = Mathf.Round(16f * s);
        RoomText(Loc.T("room.code", "Room code"), FrostUi.Secondary, RoomFrost, 0f);
        Rect digits = RoomDigitLine(out float cell, out GUIStyle big);
        int copy = roomCopiedAt < 0f ? 0 : RoomBrowser.CopyState;
        // the selectable text of the browser stands in for the drawn digits, never on top of them
        if (!(copy == 2 && RoomBrowser.FieldOpen))
            for (int i = 0; i < code.Length; i++) FrostUi.Shadowed(new Rect(digits.x + i * cell, digits.y, cell, digits.height), code[i].ToString(), big);
        // The code is in the middle whatever stands beside it, and the button has the width of both its words.
        string offer = Loc.T("room.copy", "Copy"), done = Loc.T("room.copied", "Copied");
        float w = Mathf.Max(RoomPlainWidth(offer), RoomPlainWidth(done)), height = RoomPlainHeight;
        bool beside = digits.xMax + gap + w <= digits.center.x + FrostUi.ContentWidth * .5f;
        Rect at = beside ? new Rect(digits.xMax + gap, digits.center.y - height * .5f, w, height) : GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
        if (!beside) at = new Rect(Mathf.Round(at.center.x - w * .5f), at.y, w, at.height);
        bool copied = copy == 1 && Time.unscaledTime - roomCopiedAt < 2.5f;
        if (RoomPlain(at, copied ? done : offer, true))
            roomAction = () => { RoomBrowser.CloseField(); RoomBrowser.Copy(code); roomCopiedAt = Time.unscaledTime; };
        if (copy == 2)
        {
            // this page may not use the clipboard: the code itself becomes text that can be selected
            RoomDetail(Loc.T("room.copyManual", "Select the code to copy it."));
            if (Event.current.type == EventType.Repaint && RoomBrowser.HasField && !LanguageOpen)
            {
                if (!RoomBrowser.FieldOpen) RoomBrowser.OpenField(code, Loc.T("room.code", "Room code"), true);
                RoomBrowser.PlaceField(FrostUi.ToScreen(digits), big.fontSize);
            }
        }
        GUILayout.Space(FrostUi.Gap);
    }

    /// <summary>Three lines in a fixed order. The state is a word and a colour, never only a colour.</summary>
    private void DrawRoomSeats(WireSeat[] seats)
    {
        float s = FrostUi.S, dot = Mathf.Round(Mathf.Max(8f, 8f * s)), inset = dot + Mathf.Round(12f * s), between = Mathf.Round(24f * s);
        var name = new GUIStyle(FrostUi.BodyStrong) { alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow };
        var status = new GUIStyle(FrostUi.Body) { alignment = TextAnchor.MiddleRight, wordWrap = false, clipping = TextClipping.Overflow };
        string open = Loc.T("room.open", "Open seat"), there = Loc.T("room.connected", "Connected");
        string Back(int seconds) => Loc.T("room.back", "Reconnecting · {seconds}s", seconds);
        string Who(WireSeat seat)
        {
            string who = Loc.T("room.player", "Player {number}", seat.number);
            if (seat.number == room.Seat) who += " · " + Loc.T("room.you", "You");
            if (seat.number == 1) who += " · " + Loc.T("room.owner", "Owner");
            return who;
        }
        // room for the longest state from the start, so that nothing moves when a player loses the connection
        float widest = Mathf.Max(FrostUi.Measure(open, status).x, FrostUi.Measure(there, status).x, FrostUi.Measure(Back(888), status).x), longest = 0f;
        foreach (WireSeat seat in seats) longest = Mathf.Max(longest, FrostUi.Measure(Who(seat), name).x);
        float full = FrostUi.ContentWidth, line = Mathf.Round(Mathf.Max(28f, 28f * s));
        bool stacked = inset + longest + between + widest > full;
        float w = Mathf.Min(full, Mathf.Max(400f * s, inset + (stacked ? Mathf.Max(longest, widest) : longest + between + widest)));
        foreach (WireSeat seat in seats)
        {
            Rect slot = GUILayoutUtility.GetRect(1f, stacked ? 1.8f * line : line, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) continue;
            bool free = seat.state == SeatState.Open, lost = seat.state == SeatState.Reconnecting;
            Color ink = free ? RoomFrost : lost ? FrostUi.Amber : FrostUi.Rescued;
            string state = free ? open : lost ? Back(OnlineSession.SecondsUntil(seat.graceEndsAt)) : there;
            var row = new Rect(Mathf.Round(slot.center.x - w * .5f), slot.y, w, line);
            var mark = new Rect(row.x, Mathf.Round(row.center.y - dot * .5f), dot, dot);
            if (free) FrostUi.Ring(mark, ink, true);
            else FrostUi.Ring(mark, ink, false);
            FrostUi.Shadowed(new Rect(row.x + inset, row.y, row.width - inset, row.height), Who(seat), name, free ? RoomFrost : FrostUi.Enamel);
            if (stacked) FrostUi.Shadowed(new Rect(row.x + inset, row.y + line * .8f, row.width - inset, row.height), state, new GUIStyle(status) { alignment = TextAnchor.MiddleLeft }, ink);
            else FrostUi.Shadowed(row, state, status, ink);
        }
    }
}
