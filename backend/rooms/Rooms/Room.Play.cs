using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using CLSR.Online;
using CLSR.Presentation;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    // The typed actions of one seat. Each one is checked against the shared phase, the seat's own progress and, for
    // team actions, the owner's seat before anything changes. The owner's private actions follow the same checks.
    public sealed partial class Room
    {
        private static readonly Regex CommandId = new(@"\A[0-9a-f]{8}-?([0-9a-f]{4}-?){3}[0-9a-f]{12}\z");
        private const long MaxAnswerMs = 24L * 3600 * 1000;

        public RoomReply Command(int number, CommandRequest q)
        {
            if (!CommandId.IsMatch(q.commandId ?? "")) throw new RoomRefusal(RoomError.BadRequest);
            string lease = q.lease;
            q.lease = "";
            // without a language it is the same request, and the same fingerprint, as from a game that does not name one
            string locale = (q as DisplayRequest)?.locale ?? "";
            string fingerprint = Secrets.Sha256(JsonSerializer.SerializeToUtf8Bytes(q, locale.Length > 0 ? typeof(DisplayRequest) : typeof(CommandRequest), Json));
            string refused = null;
            Act(now =>
            {
                Seat seat = Contact(number, lease, now);
                int wait = lines[number - 1].Commands.Take(now);
                if (wait > 0) throw new RoomRefusal(RoomError.RateLimited, wait);
                string receipt = seat.Receipts.Find(r => r.StartsWith(q.commandId + " ", StringComparison.Ordinal));
                if (receipt != null)
                {
                    if (receipt != q.commandId + " " + fingerprint) throw new RoomRefusal(RoomError.CommandReused);
                    return true; // the same action again: the same answer, and nothing happens twice
                }
                if (state.Phase == RoomPhase.Closed) throw new RoomRefusal(RoomError.Closed);
                CheckUnused(q);
                if (locale.Length > 0 && (q.kind != RoomCommand.MessageDisplayed || !services.Board.Words.ContainsKey(locale))) throw new RoomRefusal(RoomError.BadRequest);
                refused = Perform(seat, q, now);
                if (refused != null) return true;
                dirty = true;
                if (state.Phase == RoomPhase.Closed || SeatOf(number) != seat) return true; // the seat or its room is gone
                seat.Receipts.Add(q.commandId + " " + fingerprint);
                if (seat.Receipts.Count > KeptReceipts) seat.Receipts.RemoveAt(0);
                change.Receipt = (number, q.commandId, fingerprint);
                return true;
            });
            RoomReply reply = Reply(number, true);
            reply.commandId = q.commandId;
            reply.ok = refused == null;
            reply.error = refused ?? "";
            return reply;
        }

        /// <summary>A kind may carry only its own fields.</summary>
        private static void CheckUnused(CommandRequest q)
        {
            bool team = q.kind is RoomCommand.SetTeamDraft or RoomCommand.LockProvisional or RoomCommand.FinishReconsider or RoomCommand.LockFinal;
            bool form = q.kind is RoomCommand.SubmitProposal or RoomCommand.SubmitPreOutcome or RoomCommand.SubmitPostOutcome;
            bool look = q.kind is RoomCommand.ViewSettled or RoomCommand.FinishLook or RoomCommand.SubmitReport;
            bool message = q.kind is RoomCommand.MessageDisplayed or RoomCommand.MessageContinue;
            q.targets ??= Array.Empty<string>();
            q.answers ??= Array.Empty<WireAnswer>();
            bool clean = (team ? q.draftRevision >= 0 : q.draftRevision == -1) &&
                (!q.confirmEmpty || q.kind is RoomCommand.LockProvisional or RoomCommand.LockFinal) &&
                (form || q.answers.Length == 0) &&
                (q.targets.Length == 0 || q.kind is RoomCommand.SetTeamDraft or RoomCommand.SubmitProposal) &&
                (string.IsNullOrEmpty(q.site) || q.kind == RoomCommand.BeginLook) &&
                (q.report == -1 && string.IsNullOrEmpty(q.answer) || q.kind == RoomCommand.SubmitReport) &&
                (look || string.IsNullOrEmpty(q.lookId)) && (message || string.IsNullOrEmpty(q.messageId));
            if (!clean) throw new RoomRefusal(RoomError.BadRequest);
        }

        private void During(CommandRequest q, params string[] phases)
        {
            if (!phases.Contains(state.Phase) || q.phaseId != state.PhaseId || q.round != state.Round) throw new RoomRefusal(RoomError.StalePhase);
        }

        private void Once(Seat seat, bool alreadyDone, string action)
        {
            if (alreadyDone) throw new RoomRefusal(RoomError.AlreadyDone);
            change.Once.Add(state.Round + "|" + seat.Number + "|" + action);
        }

        /// <summary>Null when the action took effect, else the reason of a refusal that itself belongs in the record.</summary>
        private string Perform(Seat seat, CommandRequest q, long now)
        {
            SeatRound own = seat.Now;
            switch (q.kind)
            {
                case RoomCommand.PracticeDone:
                    During(q, RoomPhase.Practice);
                    Once(seat, seat.PracticeDone, q.kind);
                    seat.PracticeDone = true;
                    own.WaitingSince = now;
                    RecordPractice(seat, now);
                    break;
                case RoomCommand.SceneReady:
                    During(q, RoomPhase.Opening);
                    Once(seat, own.SceneReady, q.kind);
                    own.SceneReady = true;
                    RecordSeat("seat_ready", seat, now);
                    break;
                case RoomCommand.BeginRound:
                    During(q, RoomPhase.Observe);
                    Once(seat, own.Begun, q.kind);
                    own.Begun = true;
                    RecordSeat("seat_begin", seat, now);
                    SettleWithoutTarget(seat, now);
                    break;
                case RoomCommand.BeginLook: BeginLook(seat, q, now); return null;
                case RoomCommand.ViewSettled:
                    During(q, RoomPhase.Observe);
                    if (own.Look.Id != q.lookId || own.Look.State != LookState.Started) throw new RoomRefusal(RoomError.AlreadyDone);
                    change.Once.Add(state.Round + "|" + seat.Number + "|" + q.kind);
                    own.Look.State = LookState.Viewing;
                    own.Look.ViewEndsAt = now + (long)(TelescopeOptics.ViewSeconds * 1000);
                    RecordLook("look_settled", seat, now)?.Set("duration_ms", now - own.Look.StartedAt);
                    break;
                case RoomCommand.FinishLook: FinishLook(seat, q, now); break;
                case RoomCommand.SkipLook: throw new RoomRefusal(RoomError.NotAllowed); // never, whatever a game asks: nothing changes and the look stays open
                case RoomCommand.SubmitReport: SubmitReport(seat, q, now); break;
                case RoomCommand.SubmitProposal: SubmitProposal(seat, q, now); break;
                case RoomCommand.SetTeamDraft: SetDraft(seat, q, now); return null;
                case RoomCommand.LockProvisional: return LockPlan(seat, q, now, false);
                case RoomCommand.FinishReconsider:
                    During(q, RoomPhase.Reconsider);
                    CheckOwner(seat, q);
                    Once(seat, false, q.kind);
                    RecordTeamPlan("reconsider_done", "reconsidered", state.Draft.Targets, now);
                    Enter(RoomPhase.Final, now);
                    return null;
                case RoomCommand.LockFinal: return LockPlan(seat, q, now, true);
                case RoomCommand.MessageDisplayed:
                    During(q, RoomPhase.Message);
                    if (q.messageId != state.Pause.Id) throw new RoomRefusal(RoomError.StalePhase);
                    Once(seat, own.Displayed, q.kind);
                    own.Displayed = true;
                    own.DisplayedAt = now;
                    own.AiShown = state.Pause.Status == MessageStatus.Shown;
                    RecordDisplayed(seat, q is DisplayRequest { locale.Length: > 0 } said ? said.locale : seat.Locale, now);
                    return null;
                case RoomCommand.MessageContinue:
                    During(q, RoomPhase.Message);
                    if (q.messageId != state.Pause.Id) throw new RoomRefusal(RoomError.StalePhase);
                    if (!own.Displayed) throw new RoomRefusal(RoomError.NotDisplayed);
                    Once(seat, own.Continued, q.kind);
                    own.Continued = true;
                    own.WaitingSince = now;
                    RecordContinued(seat, now);
                    break;
                case RoomCommand.SubmitPreOutcome:
                    During(q, RoomPhase.PreOutcome);
                    SubmitForm(seat, q, SurveyForm.PreOutcome, own.PreSent, now);
                    own.PreSent = true;
                    own.WaitingSince = now;
                    break;
                case RoomCommand.ResultContinue:
                    During(q, RoomPhase.Result);
                    Once(seat, own.ResultContinued, q.kind);
                    own.ResultContinued = true;
                    own.FormSince = now;
                    RecordFormOpen(seat, SurveyForm.PostOutcome, now);
                    return null;
                case RoomCommand.SubmitPostOutcome:
                    During(q, RoomPhase.Result);
                    if (!own.ResultContinued) throw new RoomRefusal(RoomError.NotAllowed);
                    SubmitForm(seat, q, SurveyForm.PostOutcome, own.PostSent, now);
                    own.PostSent = true;
                    own.WaitingSince = now;
                    break;
                case RoomCommand.Leave: Leave(seat, now); return null;
                case RoomCommand.Withdraw: Withdraw(seat, now); return null;
                default: throw new RoomRefusal(RoomError.BadRequest);
            }
            Advance(now);
            return null;
        }

        // ------------------------------------------------------------------ the look
        /// <summary>
        /// Nothing is in range in this round: the service settles the look itself, once, when the player begins. While there
        /// is a legal site this does nothing, and only a look can settle it.
        /// </summary>
        private void SettleWithoutTarget(Seat seat, long now)
        {
            if (seat.Now.Look.State != LookState.Open || core.Simulation.ObservableSites().Count > 0) return;
            Step(new CoreStep { Kind = CoreStep.NoTarget, Slot = seat.Number - 1, Round = state.Round });
            seat.Now.Look.State = LookState.NoTarget;
            seat.Now.WaitingSince = now;
            RecordNoTarget(seat, now);
        }

        private void BeginLook(Seat seat, CommandRequest q, long now)
        {
            During(q, RoomPhase.Observe);
            Look look = seat.Now.Look;
            if (!seat.Now.Begun || look.State != LookState.Open) throw new RoomRefusal(RoomError.AlreadyDone);
            // the ordinary rule against the round's committed trail, whatever the game showed
            if (string.IsNullOrEmpty(q.site) || core.Simulation.CheckObservable(q.site) != ObservationError.None) throw new RoomRefusal(RoomError.LookRefused);
            Once(seat, false, "look");
            int here = core.Simulation.RemainingHere(q.site);
            Step(new CoreStep { Kind = CoreStep.Look, Slot = seat.Number - 1, Site = q.site, Round = state.Round });
            look.State = LookState.Started;
            look.Id = Secrets.Token(16);
            look.Site = q.site;
            look.Figures = Math.Clamp(here, 0, StandardRun.MaxSurvivorsPerSite);
            look.StartedAt = now;
            RecordLook("look_start", seat, now);
        }

        private void FinishLook(Seat seat, CommandRequest q, long now)
        {
            During(q, RoomPhase.Observe);
            Look look = seat.Now.Look;
            if (look.Id != q.lookId || look.State != LookState.Viewing) throw new RoomRefusal(RoomError.AlreadyDone);
            // The two messages travel separately, so the server's ten seconds can look a little shorter than the player's.
            if (now < look.ViewEndsAt - 500) throw new RoomRefusal(RoomError.LookEarly, (int)Math.Min(2000, look.ViewEndsAt - now));
            Step(new CoreStep { Kind = CoreStep.LookDone, Slot = seat.Number - 1, Round = state.Round });
            change.Once.Add(state.Round + "|" + seat.Number + "|" + q.kind);
            look.State = LookState.Reporting; // it counts already; what the player saw is still theirs to enter
            look.ReportSince = now;
            RecordLook("look_finish", seat, now)?.Set("status", "completed").Set("duration_ms", now - (look.ViewEndsAt - (long)(TelescopeOptics.ViewSeconds * 1000)));
        }

        /// <summary>
        /// The player's one answer to the count prompt of their own finished look: a number, or an explicit Unsure. The site is
        /// the look's own. A missing field is neither, so it is refused; the answer is stored as it came and never compared.
        /// </summary>
        private void SubmitReport(Seat seat, CommandRequest q, long now)
        {
            During(q, RoomPhase.Observe);
            Look look = seat.Now.Look;
            var step = new CoreStep { Kind = CoreStep.Report, Slot = seat.Number - 1, Round = state.Round, Answer = q.answer, Count = q.report == -1 ? null : q.report };
            if (GameCore.Said(step) is not { IsValid: true } said) throw new RoomRefusal(RoomError.BadRequest);
            if (look.Id.Length == 0 || look.Id != q.lookId) throw new RoomRefusal(RoomError.LookRefused);
            if (look.State != LookState.Reporting) throw new RoomRefusal(RoomError.AlreadyDone);
            Once(seat, false, q.kind);
            Step(step);
            look.State = LookState.Completed;
            seat.Now.WaitingSince = now;
            RecordLookReport(seat, said, now);
        }

        // ------------------------------------------------------------------ plans
        /// <summary>Distinct, known, unreached sites in the order given. The price is checked only at a lock, as on one device.</summary>
        private List<string> ReadTargets(string[] sent)
        {
            var targets = new List<string>();
            foreach (string site in sent)
            {
                if (string.IsNullOrEmpty(site) || site == ScenarioSpec.CampId || !services.Board.Spec.Contains(site) || core.Simulation.IsReached(site) || targets.Contains(site))
                    throw new RoomRefusal(RoomError.Plan);
                targets.Add(site);
            }
            return targets;
        }

        private void SubmitProposal(Seat seat, CommandRequest q, long now)
        {
            During(q, RoomPhase.Propose); // opened by the release, so everyone proposes on the same map
            SeatRound own = seat.Now;
            List<string> targets = ReadTargets(q.targets);
            List<SurveyRecord> answers = ReadAnswers(seat, SurveyForm.Proposal, q.answers);
            Once(seat, own.ProposalSent, q.kind);
            own.ProposalSent = true;
            own.Proposal = targets;
            string reason = answers.First(a => a.Item.Id == "proposal_reason").Code;
            own.Reason = CedarSurvey.Item("proposal_reason").Option(reason).SupportCode;
            own.WaitingSince = now;
            RecordProposal(seat, targets, now);
            RecordAnswers(seat, SurveyForm.Proposal, answers, now);
        }

        private void CheckOwner(Seat seat, CommandRequest q)
        {
            if (seat.Number != 1) throw new RoomRefusal(RoomError.NotOwner);
            if (Paused) throw new RoomRefusal(RoomError.Paused);
            if (q.draftRevision != state.Draft.Revision) throw new RoomRefusal(RoomError.StaleDraft);
        }

        /// <summary>The whole proposed set at once, on top of the revision the owner saw.</summary>
        private void SetDraft(Seat seat, CommandRequest q, long now)
        {
            During(q, RoomPhase.Discuss, RoomPhase.Reconsider, RoomPhase.Final);
            CheckOwner(seat, q);
            List<string> targets = ReadTargets(q.targets), before = state.Draft.Targets;
            state.Draft.Targets = targets;
            state.Draft.Revision++;
            state.Draft.Edits++;
            RecordDraft(before, targets, now);
        }

        private string LockPlan(Seat seat, CommandRequest q, long now, bool final)
        {
            During(q, final ? RoomPhase.Final : RoomPhase.Discuss);
            CheckOwner(seat, q);
            List<string> targets = state.Draft.Targets.ToList();
            if (!core.Legal(targets))
            {
                RecordRefusedLock("over_budget", now);
                return RoomError.OverBudget;
            }
            if (targets.Count == 0 && !q.confirmEmpty) return RoomError.EmptyPlan;
            if (targets.Count > 0 && q.confirmEmpty) throw new RoomRefusal(RoomError.StaleDraft); // the owner agreed to an empty plan, and this is not one
            Once(seat, false, q.kind);
            if (final)
            {
                Step(new CoreStep { Kind = CoreStep.Final, Round = state.Round, Targets = targets });
                state.Final = targets;
                RecordTeamPlan("final_lock", "final", targets, now)?.Set("provisional_changed", !new HashSet<string>(targets).SetEquals(state.Provisional));
                foreach (Seat each in state.Seats) each.Now.FormSince = now;
                Enter(RoomPhase.PreOutcome, now);
                foreach (Seat each in state.Seats) RecordFormOpen(each, SurveyForm.PreOutcome, now);
                return null;
            }
            string lockId = GameHistory.NewToken();
            Step(new CoreStep
            {
                Kind = CoreStep.Provisional, Round = state.Round, Targets = targets, LockId = lockId,
                Proposals = state.Seats.Select(s => new CoreProposal { Targets = s.Now.Proposal, Reason = s.Now.Reason }).ToList(),
            });
            state.Provisional = targets;
            RecordTeamPlan("provisional_lock", "provisional", targets, now);
            OpenPause(lockId, now);
            return null;
        }

        // ------------------------------------------------------------------ forms
        private void SubmitForm(Seat seat, CommandRequest q, SurveyForm form, bool alreadyDone, long now)
        {
            List<SurveyRecord> answers = ReadAnswers(seat, form, q.answers);
            Once(seat, alreadyDone, q.kind);
            RecordAnswers(seat, form, answers, now);
        }

        /// <summary>
        /// Exactly the questions this player was offered, each answered once with an approved code or a written text.
        /// A hidden, retired or unscheduled answer refuses the whole form.
        /// </summary>
        private List<SurveyRecord> ReadAnswers(Seat seat, SurveyForm form, WireAnswer[] sent)
        {
            RoomRefusal Bad() => new(RoomError.Answers);
            var survey = new SurveyAnswers();
            survey.Open(form, state.Round >= StudyProtocol.ScoredRounds, state.Extended, seat.Now.AiShown, required: true);
            var offered = survey.OnScreen().ToDictionary(item => item.Id);
            if (sent.Length != offered.Count) throw Bad();
            var seen = new HashSet<string>();
            foreach (WireAnswer answer in sent)
            {
                if (answer == null || !offered.TryGetValue(answer.id ?? "", out SurveyItem item) || !seen.Add(answer.id) || answer.changes is < 0 or > 9999 || answer.firstMs is < -1 or > MaxAnswerMs) throw Bad();
                string text = answer.text ?? "", code = answer.code ?? "";
                if (item.Kind == SurveyKind.Text)
                {
                    if (code.Length > 0 || text.Length > item.MaxLength || text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) || SurveyAnswers.Clip(text, item.MaxLength) != text) throw Bad();
                    survey.Write(item.Id, text, 0);
                }
                else
                {
                    if (text.Length > 0) throw Bad();
                    survey.Choose(item.Id, code, 0);
                }
            }
            if (survey.FirstMissing() != null) throw Bad();
            List<SurveyRecord> records = survey.Submit(state.Condition == StudyProtocol.NoAi ? "neutral_condition" : "message_unavailable");
            foreach (SurveyRecord record in records)
            {
                WireAnswer answer = Array.Find(sent, a => a.id == record.Item.Id);
                if (answer == null) continue;
                record.ChangeCount = answer.changes;
                record.FirstResponseMs = answer.firstMs < 0 ? null : answer.firstMs;
            }
            return records;
        }

        // ------------------------------------------------------------------ leaving
        private void Leave(Seat seat, long now)
        {
            if (state.Phase == RoomPhase.Lobby)
            {
                if (seat.Number == 1) Close(CloseReason.Owner, now);
                else Free(seat);
                return;
            }
            if (InGame) Close(CloseReason.Stopped, now); // after the start there is no replacement: leaving ends the team's game
        }

        /// <summary>Any seat, without the owner's agreement, also while someone is missing or the last events arrive.</summary>
        private void Withdraw(Seat seat, long now)
        {
            if (state.Phase == RoomPhase.Lobby) { Leave(seat, now); return; }
            if (InGame || state.Phase == RoomPhase.Complete && recorder != null) { Close(CloseReason.Withdrawn, now); return; }
            throw new RoomRefusal(RoomError.NotAllowed); // the record is final: the study's own procedure applies
        }
    }
}
