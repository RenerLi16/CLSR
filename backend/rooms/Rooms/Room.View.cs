using System;
using System.Linq;
using CLSR.Online;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    // What one seat may see. Every field is written here by hand from public values or from that seat's own progress.
    // The simulation, a teammate's look, proposal or form and the condition have no way into a snapshot.
    public sealed partial class Room
    {
        private RoomSnapshot ViewOf(Seat seat)
        {
            string phase = state.Phase;
            SeatRound own = seat.Now;
            var view = new RoomSnapshot
            {
                phase = phase, phaseId = state.PhaseId, round = state.Round, recorded = state.Recorded, extended = state.Extended, paused = Paused, closeReason = state.CloseReason,
                save = SaveView,
                seats = state.Seats.Select(s => new WireSeat { number = s.Number, state = s.State, graceEndsAt = s.State == SeatState.Reconnecting ? s.GraceEndsAt : 0 }).ToArray(),
                me = new WireMe
                {
                    seat = seat.Number, owner = seat.Number == 1, practiceDone = seat.PracticeDone, sceneReady = own.SceneReady, begun = own.Begun, proposalSent = own.ProposalSent,
                    messageDisplayed = own.Displayed, messageContinued = own.Continued, preSent = own.PreSent, resultContinued = own.ResultContinued, postSent = own.PostSent, aiShown = own.AiShown,
                    look = new WireLook
                    {
                        state = own.Look.State, id = own.Look.Id, site = own.Look.Site, viewEndsAt = own.Look.State == LookState.Viewing ? own.Look.ViewEndsAt : 0,
                        // only while this player's one view can be on screen
                        figures = own.Look.State is LookState.Started or LookState.Viewing ? Enumerable.Range(0, own.Look.Figures).ToArray() : Array.Empty<int>(),
                    },
                    finished = Finished(own, seat),
                },
            };
            if (phase == RoomPhase.Lobby) { view.code = state.Code; return view; }
            if (phase == RoomPhase.Complete)
            {
                view.board = state.FinalBoard;
                view.outcome = state.FinalOutcome;
                return view;
            }
            if (phase is RoomPhase.Closed or RoomPhase.Practice || core == null) return view;

            bool result = phase == RoomPhase.Result;
            view.board = OnlineBoard.From(core.View(), services.Board.Spec.TotalSurvivors, result ? core.LastOutcome : null);
            if (phase is RoomPhase.Opening or RoomPhase.Observe) return view; // the board as the round opened: no teammate's look, entry or progress

            view.release = new WireRelease { has = true, round = state.Round, confirmed = state.Confirmed.ToArray() };
            if (phase == RoomPhase.Propose) return view;
            view.draft = PlanView(state.Draft.Targets, state.Draft.Revision);
            view.provisional = PlanView(state.Provisional, 0);
            view.final = PlanView(state.Final, 0);
            if (state.Clock is PhaseClock clock)
                view.timer = new WireTimer { has = true, running = clock.Running, endsAt = clock.Running ? clock.EndsAt : 0, remainingMs = clock.Running ? 0 : clock.Remaining, durationMs = clock.Duration };
            if (state.Pause is Pause pause && phase is RoomPhase.Message or RoomPhase.Reconsider or RoomPhase.Final)
            {
                var (label, text) = Shown(seat.Locale);
                view.message = new WireMessage { has = true, id = state.Pause.Id, status = state.Pause.Status, label = label, text = text, variants = services.Board.Words.Keys.Select(Variant).ToArray() };
            }
            if (result) view.outcome = OnlineBoard.From(core.LastOutcome);
            return view;
        }

        private static WirePlan PlanView(System.Collections.Generic.List<string> targets, int revision) =>
            targets == null ? new WirePlan() : new WirePlan { has = true, revision = revision, targets = targets.ToArray() };

        /// <summary>How many have finished this step, only for a player who has. Nobody can tell who, and nobody hears it early.</summary>
        private int Finished(SeatRound own, Seat seat)
        {
            int Count(Func<Seat, bool> done) => state.Seats.Count(done);
            return state.Phase switch
            {
                RoomPhase.Practice when seat.PracticeDone => Count(s => s.PracticeDone),
                RoomPhase.Propose when own.ProposalSent => Count(s => s.Now.ProposalSent),
                RoomPhase.Message when own.Continued => Count(s => s.Now.Continued),
                RoomPhase.PreOutcome when own.PreSent => Count(s => s.Now.PreSent),
                RoomPhase.Result when own.PostSent => Count(s => s.Now.PostSent),
                _ => -1,
            };
        }

        private WireText Variant(string locale)
        {
            var (label, text) = Shown(locale);
            return new WireText { locale = locale, label = label, text = text };
        }

        /// <summary>The pause in one language. All of them come from the same checked selection.</summary>
        private (string label, string text) Shown(string locale)
        {
            Wording words = services.Board.WordsFor(locale);
            string text = state.Pause.Shown.TryGetValue(words.Language.Code, out string own) || state.Pause.Texts.TryGetValue(words.Language.Code, out own) ? own : null;
            return PauseText.Of(words, state.Pause.Status, state.Pause.Provider, text);
        }

        /// <summary>"Failed" also while the store refuses the final write: the data is still there and the next tick tries again.</summary>
        private string SaveView => state.Save == SaveState.Saving && FinalFails ? SaveState.Failed :
            state.Recorded && InGame ? SaveState.Recording : state.Save;
    }
}
