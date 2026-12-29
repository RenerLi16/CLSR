using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using CLSR.Offline.Tests;
using CLSR.Online;
using CLSR.Simulation;

namespace CLSR.Rooms.Tests
{
    /// <summary>A room service without its web server, on invented data. Time moves only when a test says so, plus the real milliseconds between.</summary>
    public sealed class Service : IDisposable
    {
        public readonly RoomServices Services;
        public readonly List<Room> Jobs = new();
        private static readonly byte[] KeyBytes = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        private readonly string file;

        /// <param name="file">A SQLite file for a durable service; null keeps the rooms in memory.</param>
        /// <param name="board">The tests of the observation order were written with the numbers of V3 and name it here. The service's own default is the release board.</param>
        public Service(string file = null, string board = CedarBalance.Ruleset, string condition = StudyProtocol.NoAi, bool ai = false, bool recorded = false)
        {
            this.file = file;
            var env = new Dictionary<string, string> { ["CLSR_ROOM_CONDITION"] = condition, ["CLSR_ROOM_BOARD"] = board, ["CLSR_ROOM_PROFILE"] = recorded ? "synthetic" : "demo" };
            if (ai)
            {
                env["CLSR_ROOM_AI_ORIGIN"] = "http://127.0.0.1:9"; // nothing listens there, and nothing is ever sent: these tests settle the jobs themselves
                env["CLSR_ROOM_AI_PROVIDER"] = "simulation";
                env["CLSR_ROOM_AI_CREDENTIAL"] = new string('t', 40);
            }
            RoomOptions options = RoomOptions.From(name => env.TryGetValue(name, out string value) ? value : null);
            options.Volatile = file == null;
            options.Recording = recorded; // the folder rules for real stores do not matter to a test's temporary file
            var secrets = new Secrets(KeyBytes);
            IRoomStore store = file == null ? new VolatileStore() : new SqliteStore(file, secrets, 64, serve: true);
            Services = new RoomServices { Options = options, Board = new GameBoard(options.Board), Store = store, Secrets = secrets, Clock = new Clock(store.LastSeen), SupportReady = Jobs.Add };
        }

        /// <summary>The next process on the same store.</summary>
        public Service Restart()
        {
            string board = Services.Board.Version, condition = Services.Options.Condition;
            bool ai = Services.Options.AiEnabled, recorded = Services.Options.Recording;
            Services.Store.Heartbeat(Services.Clock.Now);
            Dispose();
            return new Service(file, board, condition, ai, recorded);
        }

        public Room RestoreOnly() => Room.Restore(Services, Services.Store.LoadAll().Single(), Services.Clock.Now);

        /// <summary>Moves the service's clock, which is the only clock that decides anything.</summary>
        public void Wait(double seconds)
        {
            FieldInfo started = typeof(Clock).GetField("started", BindingFlags.Instance | BindingFlags.NonPublic);
            started.SetValue(Services.Clock, (long)started.GetValue(Services.Clock) + (long)(seconds * 1000));
        }

        public void Dispose() => Services.Store.Dispose();
    }

    /// <summary>One device: its own connection, language and last answer. It knows only what the service sent to it.</summary>
    public sealed class Client
    {
        public Room Room;
        public readonly int Seat;
        public string Lease, Locale;
        public Client(Room room, int seat, string lease, string locale) { Room = room; Seat = seat; Lease = lease; Locale = locale; }

        public RoomSnapshot See() => Room.Sync(Seat, new SyncRequest { lease = Lease, full = true }, out _).snapshot;

        public CommandRequest Ask(string kind, Action<CommandRequest> fill = null)
        {
            RoomSnapshot now = See();
            var q = new CommandRequest { lease = Lease, commandId = Guid.NewGuid().ToString(), phaseId = now.phaseId, round = now.round, kind = kind };
            fill?.Invoke(q);
            return q;
        }

        /// <summary>A copy, because the service clears the connection of the one it was given.</summary>
        public RoomReply Send(CommandRequest q) => Room.Command(Seat, (CommandRequest)JsonSerializer.Deserialize(JsonSerializer.Serialize(q, q.GetType(), Room.Json), q.GetType(), Room.Json));
        /// <summary>文/A on this device.</summary>
        public RoomReply Speak(string locale, long seq) => Room.SetLocale(Seat, new LocaleRequest { lease = Lease, locale = locale, seq = seq });

        public RoomReply Do(string kind, Action<CommandRequest> fill = null) => Send(Ask(kind, fill));

        /// <summary>The code of the refusal, or "" when the action was accepted.</summary>
        public string Refusal(CommandRequest q)
        {
            try { return Send(q).error; }
            catch (RoomRefusal refusal) { return refusal.Error; }
        }
        public string Refusal(string kind, Action<CommandRequest> fill = null) => Refusal(Ask(kind, fill));

        public void Reload()
        {
            Lease = Room.Resume(Seat, new ResumeRequest { protocol = RoomProtocol.Version, build = Team.Build, locale = Locale, resumeId = GameHistory.NewToken() + GameHistory.NewToken(), fresh = true }).lease;
        }

        /// <summary>An ordinary answer to every question on this player's form.</summary>
        public WireAnswer[] Answers(SurveyForm form)
        {
            RoomSnapshot now = See();
            var survey = new SurveyAnswers();
            survey.Open(form, now.round >= StudyProtocol.ScoredRounds, now.extended, now.me.aiShown, required: true);
            return survey.OnScreen().Select(item => item.Kind == SurveyKind.Text ? new WireAnswer { id = item.Id, text = "Invented." } : new WireAnswer { id = item.Id, code = item.Choices.First().Code }).ToArray();
        }
    }

    /// <summary>Three devices in one room, and the ordinary steps of a round.</summary>
    public sealed class Team
    {
        public const string Build = "test-1";
        public readonly Service Service;
        public readonly Client[] Players;
        public Room Room => Players[0].Room;

        public Team(Service service, params string[] locales)
        {
            Service = service;
            if (locales.Length == 0) locales = new[] { "en", "zh-Hans", "en" };
            AdmissionRequest Ask(string locale) => new() { protocol = RoomProtocol.Version, build = Build, locale = locale, admissionId = GameHistory.NewToken() + GameHistory.NewToken(), board = service.Services.Board.Version, notice = service.Services.Options.Notice };
            AdmissionRequest[] asked = locales.Select(Ask).ToArray();
            Room room = Room.Create(service.Services, Secrets.Code(), asked[0]);
            Players = new Client[3];
            for (int i = 0; i < 3; i++)
            {
                int seat = i == 0 ? 1 : room.Join(asked[i]);
                Players[i] = new Client(room, seat, room.Admitted(seat, asked[i].admissionId).lease, locales[i]);
            }
            foreach (Client player in Players) player.See(); // the first contact counts as connected
        }

        public void All(string kind, Action<Client, CommandRequest> fill = null) { foreach (Client player in Players) Assert.True(player.Do(kind, q => fill?.Invoke(player, q)).ok, kind); }
        public string Phase => Players[0].See().phase;

        public void StartRound()
        {
            if (Phase == RoomPhase.Practice) All(RoomCommand.PracticeDone);
            Assert.Equal(RoomPhase.Opening, Phase, "round opens");
            All(RoomCommand.SceneReady);
            All(RoomCommand.BeginRound);
        }

        public static string Id(string label) => SiteNames.Cedar.Id(label);

        /// <summary>A whole look up to its count prompt.</summary>
        public string LookAt(int player, string label)
        {
            Client c = Players[player];
            Assert.True(c.Do(RoomCommand.BeginLook, q => q.site = Id(label)).ok, "look at " + label);
            string look = c.See().me.look.id;
            Assert.True(c.Do(RoomCommand.ViewSettled, q => q.lookId = look).ok, "view settled");
            Service.Wait(10);
            Assert.True(c.Do(RoomCommand.FinishLook, q => q.lookId = look).ok, "ten seconds later");
            Assert.Equal(LookState.Reporting, c.See().me.look.state, "the count prompt is open");
            return look;
        }

        /// <summary>One answer: a number, or null for Unsure.</summary>
        public void Report(int player, string look, int? count) =>
            Assert.True(Players[player].Do(RoomCommand.SubmitReport, q => { q.lookId = look; q.answer = count.HasValue ? LookAnswer.Count : LookAnswer.Unsure; q.report = count ?? -1; }).ok, "report");

        /// <summary>A look that begins and is cut short by a reload: the turn is used and nothing is seen.</summary>
        public void Lose(int player)
        {
            Client c = Players[player];
            Assert.True(c.Do(RoomCommand.BeginLook, q => q.site = c.See().board.sites.First(s => !s.reached && s.parent == ScenarioSpec.CampId).id).ok, "look started");
            c.Reload();
        }

        /// <summary>One observation per player: a label with its answer, or null for a look that was cut short.</summary>
        public void Observe(params (string site, int? count)?[] looks)
        {
            for (int p = 0; p < 3; p++)
                if (looks[p] is { } look) Report(p, LookAt(p, look.site), look.count);
                else Lose(p);
        }

        public void Propose(params string[] plan) =>
            All(RoomCommand.SubmitProposal, (c, q) => { q.targets = plan.Select(Id).ToArray(); q.answers = c.Answers(SurveyForm.Proposal); });

        public void Draft(params string[] plan)
        {
            Client owner = Players[0];
            Assert.True(owner.Do(RoomCommand.SetTeamDraft, q => { q.draftRevision = owner.See().draft.revision; q.targets = plan.Select(Id).ToArray(); }).ok, "draft");
        }

        public void Lock(string kind)
        {
            RoomSnapshot now = Players[0].See();
            Assert.True(Players[0].Do(kind, q => { q.draftRevision = now.draft.revision; q.confirmEmpty = now.draft.targets.Length == 0 && kind != RoomCommand.FinishReconsider; }).ok, kind);
        }

        /// <summary>From the message to the opening of the next round.</summary>
        public void FinishRound()
        {
            Assert.Equal(RoomPhase.Message, Phase, "message");
            All(RoomCommand.MessageDisplayed, (c, q) => q.messageId = c.See().message.id);
            All(RoomCommand.MessageContinue, (c, q) => q.messageId = c.See().message.id);
            Lock(RoomCommand.FinishReconsider);
            Lock(RoomCommand.LockFinal);
            All(RoomCommand.SubmitPreOutcome, (c, q) => q.answers = c.Answers(SurveyForm.PreOutcome));
            All(RoomCommand.ResultContinue);
            All(RoomCommand.SubmitPostOutcome, (c, q) => q.answers = c.Answers(SurveyForm.PostOutcome));
        }

        /// <summary>The service of backend/stage5 with its offline stand-in, as the room service would ask it. No server and no network.</summary>
        public static SupportAnswer AskStandIn(string payload)
        {
            const string script = "import json, sys\nfrom backend.stage5.rooms import RoomRoutes\nfrom backend.stage5.server import SupportService\nfrom backend.stage5.providers import SimulationProvider\n" +
                "status, body = RoomRoutes(SupportService(SimulationProvider()), ['t' * 40]).answer(json.load(sys.stdin))\nprint(json.dumps([status, body]))\n";
            var start = new ProcessStartInfo("python3") { WorkingDirectory = TestRunner.RepoRoot, RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
            foreach (string arg in new[] { "-B", "-c", script }) start.ArgumentList.Add(arg);
            using Process process = Process.Start(start);
            process.StandardInput.Write(payload);
            process.StandardInput.Close();
            JsonElement answer = JsonDocument.Parse(process.StandardOutput.ReadToEnd()).RootElement;
            process.WaitForExit(20000);
            Assert.True(answer[0].GetInt32() == 200 && answer[1].GetProperty("version").GetString() == SupportClient.Envelope, answer.GetRawText());
            var result = new SupportAnswer { Reply = answer[1].GetProperty("reply").Deserialize<Stage5Reply>(Room.Json) };
            foreach (JsonProperty display in answer[1].GetProperty("displays").EnumerateObject()) result.Displays[display.Name] = display.Value.GetString();
            return result;
        }
    }

    public static class RoomTestProgram
    {
        /// <summary>Where the recorded test game leaves its invented CSV files, or null.</summary>
        public static string Output;

        public static int Main(string[] args)
        {
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            string root = Directory.GetCurrentDirectory();
            while (root != null && !Directory.Exists(Path.Combine(root, "Assets", "Scenario Data"))) root = Path.GetDirectoryName(root);
            if (root == null) { Console.WriteLine("Run from inside the CLSR project."); return 2; }
            int at = Array.IndexOf(args, "--out");
            if (at >= 0) Directory.CreateDirectory(Output = Path.GetFullPath(args[at + 1]));
            return TestRunner.Run(root);
        }
    }
}
