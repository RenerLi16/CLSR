using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The count prompt after a completed look, and how released answers read on the map. A player answers once how many
// people they saw at the site they really viewed: a number, or Unsure. There is no way around the question, and the look
// counts the same with either. The answer stays private until all three observation turns are over. The game never fills
// it in, checks it or comments on it.
public sealed partial class ReviewStudyFlow
{
    private Rect reportRect;
    /// <summary>The answer already given to the open prompt, so that a second tap finds nothing to press.</summary>
    private bool reportGiven;
    private SightAnswer reportGivenAnswer;
    /// <summary>Everything that was held down when the prompt opened has been let go. Until then no press can answer it.</summary>
    private bool reportReleased;
    private int reportConnection;

    /// <summary>The site this player's completed look was at.</summary>
    private string ReportSite => OnlineScored ? RoomView?.me.look.site : scenario.Simulation.SlotSite(player);
    private bool ReportOpen => phase == Phase.TelescopeReport && !helpOpen && !stopOpen;
    private bool OverReport(Vector2 pointer) => phase == Phase.TelescopeReport && reportRect.Contains(pointer);
    /// <summary>A new prompt ignores presses for a moment, like every step, and any key or button still held from the look.</summary>
    private bool ReportReady => ReportOpen && !OnlineBlocks && !reportGiven && reportReleased && Time.unscaledTime - phaseEnteredAt > StepSettle;

    private void OpenReport()
    {
        reportGiven = reportReleased = false;
        reportGivenAnswer = default;
        reportRect = default;
        dialHeld = false;
        GetMapCamera()?.ResetView();
        Go(Phase.TelescopeReport);
    }

    /// <summary>One answer per look: a number exactly as entered, or Unsure. It ends this player's observation.</summary>
    private void AnswerReport(SightAnswer answer, string source)
    {
        if (phase != Phase.TelescopeReport || reportGiven || !answer.IsValid) return;
        if (OnlineScored)
        {
            string lookId = RoomView.me.look.id;
            reportGiven = true;
            reportGivenAnswer = answer;
            reportConnection = Room.Connection;
            Tell(null);
            Room.Do(CLSR.Online.RoomCommand.SubmitReport, q =>
            {
                q.lookId = lookId;
                q.answer = answer.IsUnsure ? CLSR.Online.LookAnswer.Unsure : CLSR.Online.LookAnswer.Count;
                q.report = answer.Number ?? -1;
            }, reply =>
            {
                if (!reply.ok) reportGiven = false;
                Answered(reply);
            });
            return;
        }
        if (!scenario.Simulation.SubmitReport(player, answer)) return;
        reportGiven = true;
        reportGivenAnswer = answer;
        RecordReport(source);
        LogEvent("telescope_report", "day", game.CurrentDay, "round", game.CurrentDay, "player_slot", player + 1, "status", ResearchFacts.ReportStatus(answer.Report));
        FinishObservation();
    }

    /// <summary>
    /// One player's observation is over: a finished look with its answer, or nothing in range. The device goes to the next
    /// observer. After the third the round's release happens, once, and only then does the first private proposal open.
    /// </summary>
    private void FinishObservation()
    {
        if (InPractice) { FinishPracticeObservation(); return; }
        ResetForm();
        if (++player < RescueSimulation.ObservationPlayers)
        {
            GetMapCamera()?.ResetView();
            Go(Phase.Handoff);
            return;
        }
        ReleaseSightings();
        BeginForms(Phase.Initial);
    }

    /// <summary>Before any other keyboard handling: 0 to 4 answer the open prompt. Tab and Enter work on its buttons as everywhere.</summary>
    private void GuardReportKeys()
    {
        Event input = Event.current;
        if (input.type != EventType.KeyDown || !ReportOpen) return;
        int digit = input.keyCode >= KeyCode.Alpha0 && input.keyCode <= KeyCode.Alpha9 ? input.keyCode - KeyCode.Alpha0 :
            input.keyCode >= KeyCode.Keypad0 && input.keyCode <= KeyCode.Keypad9 ? input.keyCode - KeyCode.Keypad0 : -1;
        if (digit < 0) return;
        input.Use();
        if (digit <= StandardRun.MaxSurvivorsPerSite && ReportReady) pendingBoardAction = () => AnswerReport(digit, "keyboard");
    }

    private void DrawReportPicker()
    {
        if (!ReportOpen) return;
        // an answer that was lost together with its connection has to be given again; one the service took is on the next snapshot
        if (OnlineScored && reportGiven && reportConnection != Room.Connection) reportGiven = false;
        string site = ReportSite;
        if (string.IsNullOrEmpty(site)) return;
        float s = FrostUi.S, pad = Mathf.Round(12f * s), gap = Mathf.Round(5f * s), key = Mathf.Max(40f, Mathf.Round(40f * s)), head = Mathf.Round(FrostUi.HudStrong.fontSize * 1.6f);
        if (Event.current.type == EventType.Repaint && !Input.anyKey) reportReleased = true;
        string heading = Loc.T("report.title", "{site} · Survivors seen", Shown(site)), unsure = UnsureWord;
        int counts = StandardRun.MaxSurvivorsPerSite + 1;
        float unsureWidth = Mathf.Max(key, FrostUi.Measure(unsure, FrostUi.HudStrong).x + 24f * s);
        float inner = Mathf.Max(counts * (key + gap) + unsureWidth, FrostUi.Measure(heading, FrostUi.HudStrong).x + 4f);
        inner = Mathf.Min(inner, Screen.width - 16f - 2f * pad);
        key = Mathf.Min(key, (inner - unsureWidth) / counts - gap);
        PlaceReport(site, inner + 2f * pad, 2f * pad + head + gap + key);

        FrostUi.Fill(new Rect(reportRect.x + 3f * s, reportRect.y + 4f * s, reportRect.width, reportRect.height), new Color(0, 0, 0, .3f));
        FrostUi.Fill(reportRect, FrostUi.Surface);
        FrostUi.Border(reportRect, FrostUi.NextBlue, Mathf.Max(1.5f, 1.5f * s));
        float x = reportRect.x + pad, y = reportRect.y + pad;
        FrostUi.Text(new Rect(x, y, inner, head), heading, new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleLeft, wordWrap = false });
        y += head + gap;
        for (int i = 0; i <= counts; i++)
        {
            SightAnswer answer = i < counts ? SightAnswer.Count(i) : SightAnswer.Unsure;
            Rect rect = new(x, y, answer.IsUnsure ? reportRect.xMax - pad - x : key, key);
            bool chosen = reportGiven && reportGivenAnswer.Equals(answer);
            if (FrostUi.FlatButton(rect, answer.IsUnsure ? unsure : i.ToString(), !reportGiven || chosen, out _, null, chosen) && ReportReady)
            {
                string by = Pressed;
                pendingBoardAction = () => AnswerReport(answer, by);
            }
            Anchor("report:" + answer, rect);
            x += key + gap;
        }
        Anchor("report", reportRect);
    }

    private static string UnsureWord => Loc.T("report.unsure", "Unsure");
    /// <summary>For the tutorial and Help only. The prompt itself says nothing but its question.</summary>
    private static string ReportMeaning => Loc.T("report.meaning", "Choose **0** if you saw no one. Choose **Unsure** if you couldn’t tell how many. Either answer counts as an observation.");
    private static string ReportSharing => Loc.T("report.sharing", "Everyone sees the reports after all three players finish observing.");

    /// <summary>Beside the viewed site, inside the map, off its label and marker. In the middle when the site is out of view.</summary>
    private void PlaceReport(string site, float w, float h)
    {
        if (Event.current.type != EventType.Repaint && reportRect.width > 0f) return; // between repaints the prompt stays where it is seen
        float s = FrostUi.S;
        Rect area = Rect.MinMaxRect(HudMapRect.x, HudTop, HudMapRect.xMax, Screen.height - 8f * s);
        if (area.width < w || area.height < h) area = new Rect(8f, 8f, Screen.width - 16f, Screen.height - 16f);
        if (!siteBadges.TryGetValue(site, out Rect badge)) badge = new Rect(area.center - new Vector2(w * .5f + 8f * s, 0f), Vector2.zero);
        Rect mark = sitePoints.TryGetValue(site, out Vector2 point) ? Joined(badge, Disc(point)) : badge;
        var spots = new[]
        {
            new Rect(badge.xMax + 8f * s, badge.center.y - h * .5f, w, h), new Rect(badge.x - SiteMark * 3f - w, badge.center.y - h * .5f, w, h),
            new Rect(badge.center.x - w * .5f, badge.yMax + 14f * s, w, h), new Rect(badge.center.x - w * .5f, badge.y - 14f * s - h, w, h),
        };
        float least = float.MaxValue;
        foreach (Rect spot in spots)
        {
            Rect at = Within(spot, area);
            float cost = Overlap(at, mark) * 10f + (at.position - spot.position).magnitude;
            if (cost >= least) continue;
            least = cost;
            reportRect = at;
        }
    }

    // ------------------------------------------------------------------ released answers on the map
    /// <summary>
    /// Under a site's name: every different number players entered for it, so a disagreement stays in view, and a "?" when
    /// somebody was unsure. "Seen 0" is a number. Null for a site that nobody has observed, and once the site is reached
    /// and its real result is public.
    /// </summary>
    private static string SeenText(PublicNode node)
    {
        List<int> counts = node.OpenCounts();
        bool unsure = node.OpenUnsure() > 0;
        if (counts.Count == 0) return unsure ? Loc.T("report.seenUnsure", "Seen ?") : null;
        string last = counts[counts.Count - 1].ToString();
        string seen = Loc.T("report.seen", "Seen {0}", counts.Count == 1 ? last :
            Loc.T("report.or", "{0} or {1}", Loc.Joined(counts.Take(counts.Count - 1).Select(count => count.ToString())), last));
        return unsure ? seen + " · ?" : seen;
    }

    /// <summary>Every report of a site, round by round with repeats, for the tag beside a pointed or focused site.</summary>
    private static string ReportDetail(PublicNode node)
    {
        if (node.IsReached || node.Reports.Count == 0) return null;
        return string.Join("\n", node.Reports.Select(report => Loc.T("report.round", "Round {0} · {1}", report.Round,
            string.Join(Loc.T("report.comma", ", "), report.Values.Select(count => count.ToString()).Concat(Enumerable.Repeat(UnsureWord, report.Unsure))))));
    }
}
