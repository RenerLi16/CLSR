using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    /// <summary>One accepted step of the scored game. The list of steps is the whole game: replaying it rebuilds the same state.</summary>
    public sealed class CoreStep
    {
        public const string Look = "look", LookDone = "look_done", NoTarget = "look_no_target", LookLost = "look_lost", Report = "report", Release = "release", Provisional = "provisional",
            Note = "note", Final = "final", Resolve = "resolve";

        public string Kind { get; set; }
        /// <summary>Zero-based slot of the simulation. Seats on the wire count from one.</summary>
        public int Slot { get; set; } = -1;
        public string Site { get; set; }
        public int Round { get; set; }
        /// <summary>report: what the player said, one of <see cref="CLSR.Online.LookAnswer"/>. A step without it is refused: nothing else can stand for an Unsure.</summary>
        public string Answer { get; set; }
        /// <summary>report: the entered number, only with the answer "count".</summary>
        public int? Count { get; set; }
        public List<string> Targets { get; set; }
        public string LockId { get; set; }
        /// <summary>Private first drafts in seat order. Emptied once the round is resolved.</summary>
        public List<CoreProposal> Proposals { get; set; }
        public CoreNote Message { get; set; }
    }

    public sealed class CoreProposal
    {
        public List<string> Targets { get; set; }
        /// <summary>The permitted support reason code only.</summary>
        public string Reason { get; set; }
    }

    public sealed class CoreNote
    {
        public string Source { get; set; }
        public string Status { get; set; }
        public string Failure { get; set; }
        public string Insight { get; set; }
        public string PromptVersion { get; set; }
        public string Model { get; set; }
    }

    /// <summary>
    /// The one shared game of a room: the ordinary simulation and the support history, changed only through steps.
    /// Live play and the rebuild after a restart use the same method, so they cannot differ.
    /// </summary>
    public sealed class GameCore
    {
        private readonly string token;

        public GameCore(ScenarioSpec spec, string gameToken)
        {
            Simulation = new RescueSimulation(spec);
            token = gameToken;
            History = new GameHistory(spec.RulesetId, Simulation.View(), token);
        }

        public RescueSimulation Simulation { get; }
        public GameHistory History { get; }
        public DayOutcome LastOutcome { get; private set; }
        public ObservationRelease LastRelease { get; private set; }
        /// <summary>The public board when each round opened. Costs do not change inside a round.</summary>
        public Dictionary<int, PublicView> Openings { get; } = new();

        public PublicView View() => Simulation.View();
        public PublicView ViewOf(int round) => Openings.TryGetValue(round, out PublicView view) ? view : View();

        public static GameCore Rebuild(ScenarioSpec spec, string gameToken, IEnumerable<CoreStep> steps)
        {
            var core = new GameCore(spec, gameToken);
            foreach (CoreStep step in steps) core.Apply(step);
            return core;
        }

        public void Apply(CoreStep step)
        {
            RescueSimulation sim = Simulation;
            Openings.TryAdd(sim.Day, View());
            bool done;
            switch (step.Kind)
            {
                case CoreStep.Look: done = sim.BeginObservation(step.Slot, step.Site) == ObservationError.None; break;
                case CoreStep.LookDone: done = sim.CompleteObservation(step.Slot); break;
                case CoreStep.NoTarget: done = sim.SettleWithoutTarget(step.Slot); break;
                case CoreStep.LookLost: done = sim.InterruptObservation(step.Slot); break;
                case CoreStep.Report: done = Said(step) is SightAnswer said && sim.SubmitReport(step.Slot, said); break;
                case CoreStep.Release:
                    if (!sim.AllObservationsSettled) throw new InvalidOperationException("An observation is still open.");
                    done = !sim.ObservationsReleased;
                    LastRelease = sim.ReleaseObservations();
                    History.Release(View());
                    break;
                case CoreStep.Provisional:
                    done = Legal(step.Targets);
                    // The proposals of a finished round are gone; three empty ones keep the rebuilt timeline well formed.
                    IEnumerable<CoreProposal> drafts = step.Proposals ?? Enumerable.Repeat(new CoreProposal { Targets = new List<string>() }, StudyProtocol.Players);
                    History.LockProvisional(View(), step.Targets, drafts.Select(p => new SupportProposal(p.Targets, p.Reason, null)), step.LockId);
                    break;
                case CoreStep.Note:
                    CoreNote note = step.Message;
                    History.NoteIntervention(step.Round, note.Source, note.Status, note.Failure);
                    if (note.Status == "shown")
                    {
                        History.NoteSelection(note.Insight);
                        History.Pin(note.PromptVersion, note.Model);
                    }
                    done = true;
                    break;
                case CoreStep.Final:
                    done = Legal(step.Targets);
                    History.LockFinal(View(), step.Targets);
                    break;
                case CoreStep.Resolve:
                    DayOutcome outcome = sim.Submit(step.Targets.Select(t => new Leg(t, 0)).ToList(), step.Round);
                    done = outcome != null;
                    if (!done) break;
                    LastOutcome = outcome;
                    History.Resolve(outcome, View());
                    if (!sim.GameOver) Openings.TryAdd(sim.Day, View());
                    break;
                default: done = false; break;
            }
            if (!done) throw new InvalidOperationException("The game refused the step " + step.Kind + ".");
        }

        /// <summary>The typed answer of a report step, or null when its two fields do not fit together.</summary>
        public static SightAnswer? Said(CoreStep step) => step.Answer switch
        {
            CLSR.Online.LookAnswer.Count when step.Count.HasValue => SightAnswer.Count(step.Count.Value),
            CLSR.Online.LookAnswer.Unsure when !step.Count.HasValue => SightAnswer.Unsure,
            _ => null,
        };

        public bool Legal(List<string> targets) => Simulation.Validate(targets.Select(t => new Leg(t, 0)).ToList()) == PlanError.None;
    }
}
