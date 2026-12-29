using System.Linq;
using CLSR.Online;
using CLSR.Simulation;
using UnityEngine;

// What only the online game shows: waiting for teammates, who edits the plan, a lost connection, and the closing pages.
public sealed partial class ReviewStudyFlow
{
    // ------------------------------------------------------------------ whole pages
    /// <summary>True when one of the pages below took the whole screen.</summary>
    private bool DrawOnlinePage()
    {
        if (!OnlinePlay) return false;
        RoomSnapshot view = RoomView;
        if (leavingScene)
        {
            FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), FrostUiTheme.Coal);
            PageText(Loc.T("online.loading", "Loading Round {round}…", 1));
            return true;
        }
        if (view == null || Room.State == OnlineSession.Link.Over && view.phase != RoomPhase.Complete && view.phase != RoomPhase.Closed) { DrawEndPage(Loc.T("room.ended", "This game has ended."), null); return true; }
        if (view.phase == RoomPhase.Closed)
        {
            DrawEndPage(view.closeReason switch
            {
                CloseReason.Interrupted => Loc.T("room.interrupted", "A player could not reconnect. This game has ended."),
                CloseReason.Owner => Loc.T("room.closed", "The owner closed the room."),
                CloseReason.Expired => Loc.T("room.expired", "This room has expired."),
                _ => Loc.T("room.ended", "This game has ended."),
            }, view.save == SaveState.StatusOnly ? Loc.T("online.stoppedRecord", "The team’s answers and plans were discarded. Only the session status was kept.") : null);
            return true;
        }
        if (wrongMap) { DrawEndPage(Loc.T("room.version", "Your game version is different. Reload the game."), null); return true; }
        if (Room.State != OnlineSession.Link.Joined && view.phase != RoomPhase.Complete) { DrawOtherTabPage(); return true; }
        if (phase == Phase.Complete) { DrawCompletePage(view); return true; }
        return false;
    }

    private static Rect BeginPage(float height)
    {
        FrostUi.EnsureHud();
        FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), FrostUiTheme.Coal);
        float s = FrostUi.S, w = Mathf.Min(520f * s, Screen.width - 32f);
        var area = new Rect((Screen.width - w) * .5f, Mathf.Max(8f, Screen.height * .46f - height * .5f * s), w, Screen.height - 16f);
        FrostUi.Column(w);
        GUILayout.BeginArea(area);
        return area;
    }

    private static void PageText(string text)
    {
        BeginPage(60f);
        FrostUi.Label(text, FrostUi.QuietTitle);
        GUILayout.EndArea();
    }

    private bool PageSettled => Time.unscaledTime - phaseEnteredAt > StepSettle;

    private void DrawEndPage(string title, string note)
    {
        BeginPage(200f);
        FrostUi.Label(title, FrostUi.QuietTitle);
        GUILayout.Space(FrostUi.Gap);
        if (note != null) FrostUi.BodyText(note);
        GUILayout.Space(FrostUi.Gap);
        if (FrostUi.Button(Loc.T("panel.286", "Return to main menu"), FrostUi.Kind.Primary) && PageSettled) GameModes.ReturnToMenu();
        GUILayout.EndArea();
    }

    private void DrawOtherTabPage()
    {
        bool busy = Room.State == OnlineSession.Link.Admitting;
        BeginPage(220f);
        FrostUi.Label(busy ? Loc.T("room.reconnecting", "Reconnecting…") : Loc.T("room.otherTab", "This seat is active in another tab."), FrostUi.QuietTitle);
        GUILayout.Space(FrostUi.Gap * 2f);
        if (FrostUi.Button(Loc.T("room.resume", "Rejoin game"), FrostUi.Kind.Primary, !busy)) Room.Resume();
        if (FrostUi.Button(Loc.T("panel.286", "Return to main menu"), FrostUi.Kind.Quiet, !busy, minHeight: FrostUi.SmallControlHeight)) GameModes.ReturnToMenu();
        GUILayout.EndArea();
    }

    /// <summary>The common score at once, and separately what is known about the record. "Saved" only after the server confirmed it.</summary>
    private void DrawCompletePage(RoomSnapshot view)
    {
        BeginPage(230f);
        FrostUi.Label(Loc.T("panel.263", "Game complete"), FrostUi.QuietTitle);
        GUILayout.Space(FrostUi.Gap * .5f);
        FrostUi.Label(ScoreText(view.board.rescued + "/" + view.board.population), ScoreStyle);
        GUILayout.Space(FrostUi.Gap);
        switch (view.save)
        {
            case SaveState.None: FrostUi.SecondaryText(Loc.T("record.332", "Answers were not saved.")); break;
            case SaveState.Saved: FrostUi.Status(Loc.T("online.saved", "Session saved."), FrostUi.Tone.Success); break;
            case SaveState.Delayed: FrostUi.Status(Loc.T("online.delayed", "Upload delayed. The server will retry."), FrostUi.Tone.Info); break;
            case SaveState.Failed: FrostUi.Status(Loc.T("online.saveFailed", "The session could not be saved. Please tell the researcher."), FrostUi.Tone.Warning); break;
            default: FrostUi.Status(Loc.T("online.save", "Saving the session…"), FrostUi.Tone.Info); break;
        }
        if (FrostUi.Button(Loc.T("panel.286", "Return to main menu"), FrostUi.Kind.Primary) && PageSettled) GameModes.ReturnToMenu();
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ the connection, over any screen
    /// <summary>This device has lost the room: nothing may be pressed until it is back. A running look is never covered.</summary>
    private bool OnlineBlocks => OnlinePlay && !leavingScene && phase != Phase.TelescopeView && phase != Phase.Complete && Room.Reconnecting;

    /// <summary>Call before the screen reads the event. True when the event must not reach it.</summary>
    private bool ShieldOnline()
    {
        if (!OnlineBlocks) return false;
        Event input = Event.current;
        if (input.type == EventType.Layout || input.type == EventType.Repaint) return false;
        if (input.isMouse || input.isKey || input.type == EventType.ScrollWheel) input.Use();
        return true;
    }

    private void DrawOnlineOver()
    {
        if (!OnlinePlay || leavingScene || RoomView == null || Event.current.type != EventType.Repaint) return;
        FrostUi.EnsureHud();
        float s = FrostUi.S;
        if (OnlineBlocks)
        {
            FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(.035f, .055f, .08f, .72f));
            string text = Loc.T("room.reconnecting", "Reconnecting…");
            Vector2 size = FrostUi.Measure(text, FrostUi.QuietTitle) + new Vector2(56f, 36f) * s;
            Rect box = new((Screen.width - size.x) * .5f, (Screen.height - size.y) * .5f, size.x, size.y);
            FrostUi.Panel(box);
            FrostUi.Text(box, text, new GUIStyle(FrostUi.QuietTitle) { alignment = TextAnchor.MiddleCenter });
            return;
        }
        if (phase == Phase.TelescopeView || phase == Phase.Complete || !(Room.Missing is WireSeat missing)) return;
        string wait = Loc.T("room.pause", "Waiting for Player {number} to reconnect · {seconds}s", missing.number, OnlineSession.SecondsUntil(missing.graceEndsAt));
        Vector2 at = FrostUi.Measure(wait, FrostUi.HudStrong) + new Vector2(28f, 14f) * s;
        Rect pill = new((Screen.width - at.x) * .5f, UsesHud ? HudTop + 2f * s : 8f * s, at.x, at.y);
        FrostUi.Fill(pill, FrostUi.Surface);
        FrostUi.Border(pill, FrostUi.Amber);
        FrostUi.Text(pill, wait, new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false }, FrostUi.Amber);
    }

    // ------------------------------------------------------------------ the column beside the map
    private static void HudRich(string text)
    {
        Rect rect = GUILayoutUtility.GetRect(1f, FrostUi.GuideHeight(text, FrostUi.HudText, FrostUi.ContentWidth), GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.Repaint) FrostUi.GuideText(rect, text, FrostUi.HudText);
        GUILayout.Space(FrostUi.Gap);
    }

    private static string SubmittedText => Loc.T("online.sent", "Submitted · waiting for teammates");

    private void DrawWaiting()
    {
        RoomSnapshot view = RoomView;
        int done = Mathf.Max(1, view.me.finished); // before the service's count arrives, this player has finished
        void Count() => HudFact(Loc.T("online.submissions", "{count}/3 submitted", done));
        switch (view.phase)
        {
            case RoomPhase.Practice: HudHeading(Loc.T("online.practiceWait", "Waiting for teammates · {count}/3 finished", done)); break;
            case RoomPhase.Observe when view.me.look.state == LookState.Started || view.me.look.state == LookState.Viewing:
                HudHeading(Loc.T("look.344", "This site cannot be observed now.")); // another page began this look; the service ends it
                break;
            case RoomPhase.Observe: HudHeading(Loc.T("online.observed", "Observation finished · waiting for teammates")); break; // never how many are done
            case RoomPhase.Propose: HudHeading(SubmittedText); Count(); break;
            case RoomPhase.Message: HudHeading(Loc.T("online.messageWait", "Waiting for teammates to finish reading")); break;
            case RoomPhase.PreOutcome: HudHeading(SubmittedText); Count(); break;
            case RoomPhase.Result: HudHeading(Loc.T("online.resultsWait", "Waiting for teammates to finish the survey")); Count(); break;
            default: HudHeading(Loc.T("online.loading", "Loading Round {round}…", Mathf.Max(1, view.round))); break;
        }
    }

    /// <summary>Above the shared plan: who edits it, in the same words on every device of that role.</summary>
    private void DrawTeamPlanRole()
    {
        if (!OnlineScored || !TeamPlanStep) return;
        HudHeading(Loc.T("online.teamPlan", "Team plan"));
        if (Room.Owner)
        {
            if (phase == Phase.Discuss) HudRich(Loc.T("online.ownerPlan", "Discuss the plan together. **You** edit and lock it for the team."));
            if (Room.DraftPending) HudFact(Loc.T("online.sync", "Updating plan…"), FrostUi.Amber);
            return;
        }
        HudRich(phase == Phase.Discuss ? Loc.T("online.viewPlan", "Discuss the plan together. **Player 1** edits and locks it for the team.") : Loc.T("online.editing", "Player 1 is editing the team plan."));
        if (draft.Count == 0) HudFact(Loc.T("panel.265", "No dispatch"));
    }

    /// <summary>In place of the owner's button on the other two devices.</summary>
    private void DrawOwnerStatus(Rect rect)
    {
        FrostUi.Fill(rect, FrostUi.QuietSurface);
        FrostUi.Border(rect, FrostUi.Line);
        FrostUi.Text(rect, Loc.T("online.waitOwner", "Waiting for Player 1"), new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false }, FrostUi.Frost);
        Anchor("action", rect);
    }

    // ------------------------------------------------------------------ ending the game
    private bool CanStopOnline => OnlinePlay && !leavingScene && Room.State == OnlineSession.Link.Joined && phase != Phase.TelescopeView && phase != Phase.Complete &&
        RoomView != null && RoomView.phase != RoomPhase.Closed && RoomView.phase != RoomPhase.Complete;

    /// <summary>Screens without the help button: the guided practice and the two survey pages.</summary>
    private bool ShowsStopCorner => CanStopOnline && (InPractice && phase != Phase.Waiting && phase != Phase.PracticeResult || phase == Phase.PreOutcome || phase == Phase.PostOutcome);

    private Rect StopCorner
    {
        get
        {
            float s = FrostUi.S, w = Mathf.Max(110f, 122f * s), h = Mathf.Max(28f, 30f * s);
            return new Rect(Screen.width - w - 12f * s, Screen.height - h - 10f * s - (UsesHud ? HudActionHeight + 14f * s : 0f), w, h);
        }
    }

    /// <summary>Before the guide shields the screen: this button works at every moment of practice.</summary>
    private void PressStopCorner()
    {
        Event input = Event.current;
        if (!ShowsStopCorner || input.type != EventType.MouseDown || input.button != 0 || !StopCorner.Contains(input.mousePosition) || guideBox.Contains(input.mousePosition)) return;
        input.Use();
        if (PageSettled) OpenStop();
    }

    private void DrawStopCorner()
    {
        if (!ShowsStopCorner) return;
        Rect rect = StopCorner;
        if (guideBox.Overlaps(rect)) return;
        if (!InPractice)
        {
            if (FrostUi.FlatButton(rect, Loc.T("help.129", "Stop session"), true, out _) && PageSettled) OpenStop();
            return;
        }
        if (Event.current.type != EventType.Repaint) return;
        FrostUi.Fill(rect, rect.Contains(Event.current.mousePosition) ? FrostUi.SurfaceHover : FrostUi.SurfaceRaised);
        FrostUi.Text(rect, Loc.T("help.129", "Stop session"), new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false });
    }

    private void DrawOnlineStopScreen()
    {
        if (!CanStopOnline) { stopOpen = false; return; }
        bool recorded = RoomView.recorded, ready = SessionClock - stopOpenedAt > .4 && !Room.Busy;
        BeginPage(330f);
        FrostUi.Label(Loc.T("room.stop", "End this game for all three players?"), FrostUi.QuietTitle);
        GUILayout.Space(FrostUi.Gap);
        if (recorded) FrostUi.BodyText(Loc.T("record.339", "Ending early removes this session's answers, plans and timings for all three players. Only the fact that it ended is kept."));
        GUILayout.Space(FrostUi.Gap);
        if (FrostUi.Button(Loc.T("record.340", "Keep playing"), FrostUi.Kind.Primary) && SessionClock - stopOpenedAt > .4) stopOpen = false;
        if (recorded)
        {
            if (FrostUi.Button(Loc.T("record.341", "A player withdraws")) && ready) Room.End(true);
            if (FrostUi.Button(Loc.T("record.342", "Stop for another reason")) && ready) Room.End(false);
        }
        else if (FrostUi.Button(Loc.T("help.129", "Stop session")) && ready) Room.End(false);
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ words that differ from the shared device
    private string OnlinePrivateHelp => Loc.T("online.individual", "All three players observe and propose plans **at the same time** on their own screens.") + " " +
        Loc.T("online.privacy", "Your teammates cannot see your private view or your proposal. When all three observations end, everyone sees which sites were observed and the answers given, without names.") + "\n\n" +
        Loc.T("online.forms", "Answer **every question** on your own screen. Wait for your teammates after submitting.") + "\n\n" + ReportsText + "\n\n" +
        (RoomView != null && RoomView.recorded ? Loc.T("record.330", "Your answers are recorded for the research team.") : Loc.T("record.329", "Answers are not saved. Use made-up answers.")) + "\n\n" +
        Loc.T("help.119", "The first written question is about the last round. The remaining questions are about the whole game. ") + Loc.T("form.475", CedarSurvey.PrivacyReminder);

    private static string OnlineRoleText => Room.Owner ? Loc.T("online.ownerPlan", "Discuss the plan together. **You** edit and lock it for the team.") :
        Loc.T("online.viewPlan", "Discuss the plan together. **Player 1** edits and locks it for the team.");
}
