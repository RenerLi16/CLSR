using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Online;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    // The shared steps. Only this file moves the room from one phase to the next, always inside a transaction, and never
    // while a player is missing.
    public sealed partial class Room
    {
        /// <summary>The third connected seat closes the invitation and opens practice for everyone, once.</summary>
        private void Start(long now)
        {
            dirty = true;
            change.ReleaseCode = CodeDigest(state.Code);
            change.QuarantineUntil = now + 600_000;
            state.Code = null;
            state.StartedAt = now;
            state.GameToken = GameHistory.NewToken();
            string[] conditions = { StudyProtocol.NoAi, StudyProtocol.DirectRecommendation, StudyProtocol.ConstructiveDissent };
            state.Condition = Options.Condition ?? conditions[Secrets.Pick(conditions.Length)];
            state.ConditionSource = Options.Condition == null ? "random" : "researcher_selected";
            core = new GameCore(services.Board.Spec, state.GameToken);
            foreach (Seat seat in state.Seats) seat.PracticeSince = now;
            RecordStart(now);
            Enter(RoomPhase.Practice, now);
        }

        private void Enter(string phase, long now, int suggestedSeconds = 0)
        {
            dirty = true;
            RecordWaits(now);
            RecordPhaseExit(now);
            state.Phase = phase;
            state.PhaseCount++;
            state.PhaseId = (state.Round > 0 ? "r" + state.Round + "-" : "") + phase + "-" + state.PhaseCount;
            state.PhaseSince = now;
            state.PhasePausedMs = 0;
            state.Clock = null;
            if (suggestedSeconds > 0)
            {
                long time = state.SkipTimers ? 0 : suggestedSeconds * 1000L;
                state.Clock = new PhaseClock { Running = true, EndsAt = now + time, Remaining = time, Duration = suggestedSeconds * 1000L };
            }
            RecordPhaseEnter(now);
        }

        private void Step(CoreStep step)
        {
            dirty = true;
            core.Apply(step);
            state.Steps.Add(step);
        }

        /// <summary>Moves on when everyone's part of the current step is in. Does nothing while a seat is missing.</summary>
        private void Advance(long now)
        {
            if (Paused || !InGame) return;
            bool All(Func<Seat, bool> done) => state.Seats.All(done);
            switch (state.Phase)
            {
                case RoomPhase.Practice when All(s => s.PracticeDone): OpenRound(1, now); break;
                case RoomPhase.Opening when All(s => s.Now.SceneReady):
                    Enter(RoomPhase.Observe, now);
                    RecordPublicState("round_open", now);
                    break;
                case RoomPhase.Observe when All(s => s.Now.Look.Settled): ReleaseObservations(now); break;
                case RoomPhase.Propose when All(s => s.Now.ProposalSent): Enter(RoomPhase.Discuss, now, StudyProtocol.InitialDiscussionSeconds); break; // nothing new is published here
                case RoomPhase.SupportWait when state.Job is { Status: SupportJob.Done }: Enter(RoomPhase.Message, now, StudyProtocol.InterventionReadingSeconds); break;
                case RoomPhase.Message when All(s => s.Now.Continued): Enter(RoomPhase.Reconsider, now, StudyProtocol.FurtherDiscussionSeconds); break;
                case RoomPhase.PreOutcome when All(s => s.Now.PreSent): Resolve(now); break;
                case RoomPhase.Result when All(s => s.Now.PostSent):
                    if (core.Simulation.GameOver) Complete(now);
                    else OpenRound(state.Round + 1, now);
                    break;
            }
        }

        private void OpenRound(int round, long now)
        {
            bool first = round == 1;
            RecordWaits(now);
            state.Round = round;
            foreach (Seat seat in state.Seats) seat.Now = new SeatRound();
            state.Draft = new TeamDraft { Revision = state.Draft.Revision + 1 }; // never a number that an old plan had
            state.Provisional = state.Final = null;
            state.Confirmed = new List<string>();
            state.Job = null;
            state.Pause = null;
            if (first) RecordScenarioStart(now);
            Enter(RoomPhase.Opening, now);
        }

        /// <summary>
        /// The third observation is over: every completed sighting and every answer becomes public in one step, and
        /// nothing says whose it was. The release and the proposal phase are written together, so no proposal can come first
        /// and no restart can publish twice.
        /// </summary>
        private void ReleaseObservations(long now)
        {
            RecordWaits(now); // before the release: waiting belongs to the observation
            Step(new CoreStep { Kind = CoreStep.Release, Round = state.Round });
            state.Confirmed = core.LastRelease.NewlyVerified.ToList();
            RecordRelease(core.LastRelease, now);
            Enter(RoomPhase.Propose, now);
            foreach (Seat seat in state.Seats)
            {
                seat.Now.FormSince = now;
                RecordFormOpen(seat, SurveyForm.Proposal, now);
            }
        }

        // ------------------------------------------------------------------ the pause
        /// <summary>After the one provisional lock: the neutral text, one request, or one unavailable notice.</summary>
        private void OpenPause(string lockId, long now)
        {
            if (state.Condition == StudyProtocol.NoAi)
            {
                SetPause(new Pause { Status = MessageStatus.Neutral }, new CoreNote { Source = "none", Status = "neutral" }, now);
                Enter(RoomPhase.Message, now, StudyProtocol.InterventionReadingSeconds);
                return;
            }
            string problem = Options.AiEnabled ? core.History.Problem : "support_disabled";
            if (problem != null)
            {
                SetPause(new Pause { Status = MessageStatus.Unavailable, Failure = problem, LatencyMs = 0 }, new CoreNote { Source = Options.AiProvider, Status = "unavailable", Failure = problem }, now);
                Enter(RoomPhase.Message, now, StudyProtocol.InterventionReadingSeconds);
                return;
            }
            string requestId = GameHistory.NewToken();
            // One stable language upstream. The service returns the same checked selection in every language of the room.
            string payload = SupportEnvelope.Build(core.History, state.Condition, Options.AiProvider, requestId, Languages.English.Code);
            state.Job = new SupportJob
            {
                RequestId = requestId, LockId = lockId, Round = state.Round, Payload = payload, PayloadDigest = Secrets.Sha256(System.Text.Encoding.UTF8.GetBytes(payload)), CreatedAt = now,
            };
            signalSupport = true;
            RecordRequested(now);
            Enter(RoomPhase.SupportWait, now);
        }

        /// <summary>
        /// The worker takes the job. The claim is written before anything is sent, so after a crash the request counts as
        /// sent and is never repeated. Null when there is nothing to send any more.
        /// </summary>
        public SupportCall ClaimSupport()
        {
            try
            {
                return Act(now =>
                {
                    if (!InGame || state.Job is not { Status: SupportJob.Pending } job) return null;
                    dirty = true;
                    job.Status = SupportJob.Claimed;
                    job.ClaimedAt = now;
                    state.SupportOpened = true;
                    return new SupportCall(this, job.RequestId, job.Payload);
                });
            }
            catch (RoomRefusal) { return null; }
            catch (StoreException) { return null; } // the deadline ends the wait
        }

        /// <summary>The answer or its failure. Late, repeated and abandoned answers find no open job and are dropped unseen.</summary>
        public void SettleSupport(string requestId, SupportAnswer answer)
        {
            try { Act(now => { SettleSupport(requestId, answer, now); return true; }); }
            catch (RoomRefusal) { }
            catch (StoreException) { }
        }

        private void SettleSupport(string requestId, SupportAnswer answer, long now)
        {
            if (!InGame || state.Phase != RoomPhase.SupportWait || state.Job == null || state.Job.RequestId != requestId || state.Job.Status == SupportJob.Done) return;
            SupportJob job = state.Job;
            var shown = new Dictionary<string, string>();
            string failure = answer.Failure ?? SupportCheck.Problem(answer, core.History, core.View(), Options.AiProvider, state.Condition, job, services.Board.Words, shown);
            long latency = now - (job.ClaimedAt > 0 ? job.ClaimedAt : job.CreatedAt);
            job.Status = SupportJob.Done;
            job.Payload = null;
            Stage5Reply reply = answer.Reply;
            if (failure != null)
            {
                Flag("ai_unavailable");
                SetPause(new Pause { Status = MessageStatus.Unavailable, Failure = failure, LatencyMs = latency }, new CoreNote { Source = Options.AiProvider, Status = "unavailable", Failure = failure }, now);
            }
            else
            {
                string model = string.IsNullOrEmpty(reply.model) ? null : reply.model;
                SetPause(new Pause { Status = MessageStatus.Shown, Provider = reply.provider, Model = model, PromptVersion = reply.prompt_version, Insight = reply.insight_id, LatencyMs = latency, Texts = new Dictionary<string, string>(answer.Displays), Shown = shown },
                    new CoreNote
                    {
                        Source = reply.provider, Status = "shown", Insight = reply.insight_id,
                        PromptVersion = reply.prompt_version, Model = model,
                    }, now);
            }
            Advance(now);
        }

        private void SetPause(Pause pause, CoreNote note, long now)
        {
            dirty = true;
            pause.Id = "r" + state.Round + "_message";
            state.Pause = pause;
            Step(new CoreStep { Kind = CoreStep.Note, Round = state.Round, Message = note });
            RecordPause(now);
        }

        // ------------------------------------------------------------------ the one resolution of a round
        private void Resolve(long now)
        {
            RecordWaits(now);
            Step(new CoreStep { Kind = CoreStep.Resolve, Round = state.Round, Targets = state.Final });
            foreach (CoreStep step in state.Steps) if (step.Kind == CoreStep.Provisional) step.Proposals = null; // private drafts end with their round
            foreach (Seat seat in state.Seats) { seat.Now.Proposal = null; seat.Now.Reason = null; }
            RecordOutcome(core.LastOutcome, now);
            Enter(RoomPhase.Result, now);
        }

        private void Complete(long now)
        {
            RecordWaits(now);
            state.FinalBoard = OnlineBoard.From(core.View(), services.Board.Spec.TotalSurvivors, core.LastOutcome);
            state.FinalOutcome = OnlineBoard.From(core.LastOutcome);
            RecordScenarioComplete(now);
            Enter(RoomPhase.Complete, now);
            state.EndedAt = now;
            state.Save = state.Recorded ? SaveState.Saving : SaveState.None;
            Scrub();
        }

        /// <summary>One terminal transition for leaving, withdrawing and every deadline. Whatever was pending finds a closed room.</summary>
        private void Close(string reason, long now)
        {
            dirty = true;
            bool played = state.StartedAt > 0;
            if (state.Phase == RoomPhase.Lobby)
            {
                change.ReleaseCode = CodeDigest(state.Code);
                change.QuarantineUntil = now + 600_000;
                change.ReturnEnrollment = state.Enrolled;
            }
            if (played) RecordAbandoned(reason, now);
            state.Code = null;
            state.Phase = RoomPhase.Closed;
            state.PhaseCount++;
            state.PhaseId = "closed-" + state.PhaseCount;
            state.CloseReason = reason;
            state.EndedAt = now;
            state.PausedAt = 0;
            state.FinalBoard = null;
            state.FinalOutcome = null;
            Scrub();
        }

        /// <summary>Working data that nothing needs any more: looks, plans, drafts, requests and messages.</summary>
        private void Scrub()
        {
            state.SupportEndDue = state.SupportOpened;
            state.Steps.Clear();
            state.Draft = new TeamDraft();
            state.Provisional = state.Final = null;
            state.Confirmed.Clear();
            state.Job = null;
            state.Pause = null;
            state.Clock = null;
            foreach (Seat seat in state.Seats) { seat.Now = new SeatRound(); seat.Receipts.Clear(); }
            core = null;
        }

        /// <summary>The support service may forget this game. The token to name, or null when that is done or not needed.</summary>
        public string EndedGame { get { lock (gate) return state.SupportEndDue ? state.GameToken : null; } }

        public void SupportEnded()
        {
            try { Act(_ => { dirty = true; state.SupportEndDue = false; state.GameToken = null; return true; }); }
            catch (Exception problem) when (problem is RoomRefusal or StoreException) { }
        }

        // ------------------------------------------------------------------ deadlines inside a game
        private void TickGame(long now)
        {
            bool lost = false;
            foreach (Seat seat in state.Seats)
            {
                Look look = seat.Now.Look;
                if (look.State == LookState.Started && now > look.StartedAt + (Options.SettleSeconds + Options.LookAllowanceSeconds) * 1000L ||
                    look.State == LookState.Viewing && now > look.ViewEndsAt + Options.LookAllowanceSeconds * 1000L)
                {
                    Interrupt(seat, seat.State == SeatState.Connected ? "look" : "connection", now);
                    lost = true;
                }
            }
            if (lost) Advance(now); // it may have been the last open observation. An open count prompt has no deadline here.
            if (state.Job is { } job && job.Status != SupportJob.Done && now > (job.ClaimedAt > 0 ? job.ClaimedAt : job.CreatedAt) + Options.SupportSeconds * 1000L + 500)
                SettleSupport(job.RequestId, SupportAnswer.Failed(SupportFailure.Timeout), now);
        }

        /// <summary>A look that was used but not seen to its end. It stays used, adds no sighting and is marked for review.</summary>
        private void Interrupt(Seat seat, string why, long now)
        {
            Step(new CoreStep { Kind = CoreStep.LookLost, Slot = seat.Number - 1, Round = state.Round });
            seat.Now.Look.State = LookState.Interrupted;
            seat.Now.Look.Reason = why;
            seat.Now.WaitingSince = now;
            Flag("look_interrupted");
            RecordLookInterrupted(seat, why, now);
        }
    }
}
