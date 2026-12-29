using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CLSR.Offline.Tests;
using CLSR.Online;
using CLSR.Simulation;
using Microsoft.Extensions.Logging.Abstractions;

namespace CLSR.Rooms.Tests
{
    /// <summary>The observation stage of an online room: private looks and counts, one release, then the proposals.</summary>
    public static class SharedReportTests
    {
        private static WireSite Site(RoomSnapshot view, string label) => view.board.sites.Single(s => s.id == Team.Id(label));
        private static string Text(object value) => JsonSerializer.Serialize(value, Room.Json);
        private static string TemporaryStore() => Path.Combine(Directory.CreateTempSubdirectory("clsr-room-test-").FullName, "rooms.sqlite3");

        [Test]
        public static void NothingIsPublicUntilTheLastPlayerIsDone()
        {
            using var service = new Service();
            var team = new Team(service);
            team.StartRound();
            string[] before = team.Players.Select(p => Text(p.See().board)).ToArray();
            team.Report(0, team.LookAt(0, "D1"), 4);
            string look = team.LookAt(2, "D2");
            team.Report(2, look, 0);
            string third = team.LookAt(1, "B2"); // the last player has looked and not answered
            foreach (Client p in team.Players)
            {
                RoomSnapshot view = p.See();
                Assert.True(view.phase == RoomPhase.Observe && !view.release.has && view.me.finished == -1, "still observing, and no count of who is done");
                Assert.Equal(before[p.Seat - 1], Text(view.board), "the board as the round opened");
                string all = Text(view), own = Text(view.me.look);
                foreach (string label in new[] { "D1", "D2", "B2" }.Where(l => Team.Id(l) != view.me.look.site))
                    Assert.True(!all.Replace(Text(view.board), "").Contains("\"" + Team.Id(label) + "\""), "player " + p.Seat + " learns nothing of a look at " + label);
                Assert.Equal(RoomError.StalePhase, p.Refusal(RoomCommand.SubmitProposal, q => q.answers = p.Answers(SurveyForm.Proposal)), "no proposal yet");
            }
            team.Report(1, third, 3);
            RoomSnapshot[] after = team.Players.Select(p => p.See()).ToArray();
            Assert.True(after.All(v => v.phase == RoomPhase.Propose && v.release.has && v.release.round == 1), "one answer opens the proposals for everyone");
            Assert.True(after.All(v => Text(v.board) == Text(after[0].board) && Text(v.release) == Text(after[0].release)), "three times the same public map");
            Assert.Equal("4|0|3", string.Join("|", new[] { "D1", "D2", "B2" }.Select(l => string.Join(",", Site(after[1], l).reports.Single().values))), "every count as it was entered, right or wrong");
            Assert.Equal(Team.Id("D1"), after[0].release.confirmed.Single(), "Drift Pass confirmed by two looks, not by the counts");
            Assert.True(!Regex.IsMatch(Text(after[0].board), "seat|slot|player", RegexOptions.IgnoreCase), "without a player");
        }

        [Test]
        public static void ALanguageBelongsToOneSeatAndDecidesNothing()
        {
            using var service = new Service();
            var team = new Team(service, "en", "en", "en");
            team.StartRound();
            Client p = team.Players[1];
            string others = Text(team.Players[0].See()) + Text(team.Players[2].See()), own = Text(p.See());
            Assert.Equal("zh-Hans", p.Speak("zh-Hans", 2).locale, "the newest choice");
            Assert.Equal("zh-Hans", p.Speak("en", 1).locale, "an older one that arrives late");
            Assert.Equal("zh-Hans", p.Speak("zh-Hans", 2).locale, "a repeat");
            Assert.Equal(own, Text(p.See()), "no step, readiness or clock");
            Assert.Equal(others, Text(team.Players[0].See()) + Text(team.Players[2].See()), "nobody else");
            foreach (var bad in new[] { new LocaleRequest { lease = p.Lease, locale = "fr", seq = 9 }, new LocaleRequest { lease = p.Lease, locale = "en" } })
                try { p.Room.SetLocale(p.Seat, bad); Assert.True(false, "refused"); }
                catch (RoomRefusal refusal) { Assert.Equal(RoomError.BadRequest, refusal.Error, "only a known language with its number"); }
            try { p.Room.SetLocale(p.Seat, new LocaleRequest { lease = team.Players[0].Lease, locale = "en", seq = 9 }); Assert.True(false, "refused"); }
            catch (RoomRefusal refusal) { Assert.Equal(RoomError.Lease, refusal.Error, "only its own connection"); }
            Assert.Equal(RoomError.BadRequest, p.Refusal(new DisplayRequest { lease = p.Lease, commandId = Guid.NewGuid().ToString(), phaseId = p.See().phaseId, round = 1, kind = RoomCommand.SkipLook, locale = "en" }), "no other action names a language");
            p.Reload();
            Assert.Equal("en", p.Speak("en", 1).locale, "a new connection counts from the start");
        }

        [Test]
        public static void ACountIsOneExplicitAnswer()
        {
            using var service = new Service();
            var team = new Team(service);
            team.StartRound();
            Client p = team.Players[1];
            Assert.Equal(RoomError.LookRefused, p.Refusal(RoomCommand.SubmitReport, q => { q.lookId = GameHistory.NewToken(); q.answer = LookAnswer.Count; q.report = 1; }), "no look, no report");
            string look = team.LookAt(1, "C1");
            foreach (Action<CommandRequest> wrong in new Action<CommandRequest>[] { q => { }, q => q.report = 0, q => q.answer = LookAnswer.Count, q => { q.answer = LookAnswer.Count; q.report = 5; }, q => { q.answer = LookAnswer.Count; q.report = -2; },
                q => { q.answer = LookAnswer.Unsure; q.report = 0; }, q => q.answer = "skipped", q => q.answer = "Unsure" })
                Assert.Equal(RoomError.BadRequest, p.Refusal(RoomCommand.SubmitReport, q => { q.lookId = look; wrong(q); }), "neither a number nor Unsure");
            Assert.Equal(RoomError.LookRefused, team.Players[0].Refusal(RoomCommand.SubmitReport, q => { q.lookId = look; q.answer = LookAnswer.Count; q.report = 1; }), "another player's look");
            CommandRequest zero = p.Ask(RoomCommand.SubmitReport, q => { q.lookId = look; q.answer = LookAnswer.Count; q.report = 0; });
            Assert.True(p.Send(zero).ok && p.Send(zero).ok, "a lost answer is asked for again");
            zero.report = 1;
            Assert.Equal(RoomError.CommandReused, p.Refusal(zero), "the same id cannot say something else");
            Assert.Equal(RoomError.AlreadyDone, p.Refusal(RoomCommand.SubmitReport, q => { q.lookId = look; q.answer = LookAnswer.Unsure; }), "and a second answer is refused");
            Assert.Equal(RoomError.AlreadyDone, p.Refusal(RoomCommand.BeginLook, q => q.site = Team.Id("C1")), "no second look either");
            team.Lose(0); team.Lose(2);
            RoomSnapshot view = p.See();
            Assert.True(Site(view, "C1").reports.Single().values.SequenceEqual(new[] { 0 }) && view.board.sites.Count(s => s.observed) == 1, "zero is a number; lost looks leave nothing");
        }

        /// <summary>An altered or older game may ask for it. The look stays open, and the other two still wait for it.</summary>
        [Test]
        public static void ALookCannotBeSkipped()
        {
            using var service = new Service(recorded: true, file: TemporaryStore());
            var team = new Team(service);
            Client p = team.Players[1];
            team.StartRound();
            team.Report(0, team.LookAt(0, "D1"), 1);
            team.Report(2, team.LookAt(2, "D2"), null);
            int steps = Steps(service).Count();
            string before = Text(p.See().me);
            CommandRequest skip = p.Ask(RoomCommand.SkipLook);
            for (int i = 0; i < 2; i++) Assert.Equal(RoomError.NotAllowed, p.Refusal(skip), "refused, and refused again");
            Assert.True(Text(p.See().me) == before && Steps(service).Count() == steps && team.Phase == RoomPhase.Observe, "nothing was used and nobody goes on");
            p.Locale = "en"; p.Reload(); // another language and a reload are no way around it
            Assert.True(p.See().me.look.state == LookState.Open && team.Phase == RoomPhase.Observe, "still this player's turn to look");
            string look = team.LookAt(1, "B2");
            service.Wait(60);
            foreach (Client c in team.Players) c.See();
            team.Room.Tick();
            p.Reload();
            Assert.True(team.Phase == RoomPhase.Observe && p.See().me.look.state == LookState.Reporting, "time answers nothing: the last question holds the release");
            team.Report(1, look, null);
            Assert.Equal(RoomPhase.Propose, team.Phase, "one explicit answer opens the proposals");
        }

        /// <summary>No site in range: the service settles the look itself when the player begins, and no player can say so.</summary>
        [Test]
        public static void NothingInRangeIsSettledOnce()
        {
            string file = TemporaryStore();
            var service = new Service(file, CedarBalance.Release);
            var team = new Team(service);
            team.StartRound();
            foreach (Client p in team.Players) team.Report(p.Seat - 1, team.LookAt(p.Seat - 1, "A1"), 2);
            team.Propose("C1"); team.Draft("C1"); team.Lock(RoomCommand.LockProvisional); team.FinishRound();
            Simulation(team.Room).TelescopeSites = new HashSet<string>(); // the board always has a site in range, so the test closes them all
            team.StartRound();
            Assert.Equal(RoomPhase.Propose, team.Phase, "nobody has anything to do, and the round goes on");
            Assert.True(team.Players.All(p => p.See().me.look.state == LookState.NoTarget && p.Refusal(RoomCommand.SkipLook) == RoomError.NotAllowed), "each settled as no target");
            Assert.Equal(3, Steps(service).Count(kind => kind == CoreStep.NoTarget), "once for each player");
            Assert.Equal(1, Site(team.Players[0].See(), "A1").reports.Length, "and no answer is made up");
            service.Dispose();
        }

        private static RescueSimulation Simulation(Room room)
        {
            const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            return ((GameCore)typeof(Room).GetField("core", inside).GetValue(room)).Simulation;
        }

        [Test]
        public static void ThreeLostLooksStillOpenTheProposalsOnce()
        {
            using var service = new Service();
            var team = new Team(service);
            team.StartRound();
            team.Observe(null, null, null);
            RoomSnapshot view = team.Players[2].See();
            Assert.True(view.phase == RoomPhase.Propose && view.board.sites.All(s => !s.observed && s.reports.Length == 0), "an empty release");
            string released = Text(view.board);
            team.Propose("D2");
            Assert.True(team.Phase == RoomPhase.Discuss && Text(team.Players[2].See().board) == released, "the third proposal starts the discussion and publishes nothing");
        }

        [Test]
        public static void AReloadLosesAViewButNotAnOpenCount()
        {
            using var service = new Service();
            var team = new Team(service);
            team.StartRound();
            Client lost = team.Players[0], open = team.Players[1];
            Assert.True(lost.Do(RoomCommand.BeginLook, q => q.site = Team.Id("D1")).ok, "started");
            lost.Reload();
            Assert.True(lost.See().me.look.state == LookState.Interrupted && lost.Refusal(RoomCommand.BeginLook, q => q.site = Team.Id("D1")) == RoomError.AlreadyDone, "interrupted, and not looked at twice");
            string look = team.LookAt(1, "D2");
            open.Reload();
            WireLook now = open.See().me.look;
            Assert.True(now.state == LookState.Reporting && now.id == look && now.site == Team.Id("D2") && now.figures.Length == 0, "the same prompt again, without the view");
            team.Report(1, look, null);
            team.Lose(2);
            RoomSnapshot view = open.See();
            Assert.True(view.phase == RoomPhase.Propose && !Site(view, "D1").observed && Site(view, "D2").observed && Site(view, "D2").reports.Single() is { unsure: 1, values.Length: 0 }, "an interrupted look gives no mark; Unsure gives a mark and is told as Unsure");
        }

        [Test]
        public static void AMissingPlayerHoldsTheRelease()
        {
            using var service = new Service();
            var team = new Team(service);
            team.StartRound();
            team.Report(0, team.LookAt(0, "D1"), 1);
            string look = team.LookAt(1, "D2");
            team.Lose(2);
            service.Wait(30);
            team.Players[0].See(); team.Players[1].See();
            team.Room.Tick();
            Assert.True(team.Players[0].See().paused, "player 3 is missing");
            team.Report(1, look, 4); // a private answer is still accepted
            Assert.Equal(RoomPhase.Observe, team.Phase, "but nothing is released to an incomplete team");
            team.Players[2].Reload();
            Assert.True(team.Players.All(p => p.See().phase == RoomPhase.Propose), "one release for all three when the team is whole");
        }

        [Test]
        public static void ARestartReleasesNothingTwice()
        {
            string file = TemporaryStore();
            var service = new Service(file);
            var team = new Team(service);
            team.StartRound();
            team.Report(0, team.LookAt(0, "D1"), 1);
            string look = team.LookAt(1, "D2");
            team.Lose(2);
            service = Again(service, team);
            Assert.True(team.Phase == RoomPhase.Observe && team.Players[1].See().me.look.state == LookState.Reporting, "the open count survives");
            team.Report(1, look, 4);
            string released = Text(team.Players[0].See().board);
            service = Again(service, team);
            Assert.True(team.Phase == RoomPhase.Propose && Text(team.Players[0].See().board) == released, "the same release after a restart");
            Assert.Equal(1, Steps(service).Count(kind => kind == CoreStep.Release), "written once");
            team.Propose("D2");
            Assert.Equal(1, Steps(service).Count(kind => kind == CoreStep.Release), "and never again");
            service.Dispose();
        }

        private static Service Again(Service service, Team team)
        {
            Service next = service.Restart();
            Room room = next.RestoreOnly();
            foreach (Client p in team.Players) p.Room = room;
            return next;
        }

        private static IEnumerable<string> Steps(Service service) =>
            JsonDocument.Parse(service.Services.Store.LoadAll().Single().State).RootElement.GetProperty("Steps").EnumerateArray().Select(s => s.GetProperty("Kind").GetString()).ToList();

        [Test]
        public static void OnlyTheOwnerLocksAndAnyoneCanWithdraw()
        {
            using var service = new Service();
            var team = new Team(service);
            team.StartRound();
            team.Observe(("D1", 1), null, ("D2", 4));
            team.Propose("D2");
            team.Draft("D2");
            Assert.Equal(RoomError.NotOwner, team.Players[1].Refusal(RoomCommand.LockProvisional, q => q.draftRevision = 1), "owner only");
            var leaving = new Team(service);
            leaving.StartRound();
            leaving.Report(0, leaving.LookAt(0, "D1"), 2);
            Assert.True(leaving.Players[2].Do(RoomCommand.Withdraw).ok, "while the others observe");
            foreach (Client p in leaving.Players)
            {
                RoomSnapshot view = p.See();
                Assert.True(view.phase == RoomPhase.Closed && view.closeReason == CloseReason.Withdrawn && !view.board.has && view.me.look.site == "", "closed for everyone, and no count is shown to anyone");
            }
        }

        [Test]
        public static void OneMessageInTwoLanguagesAndLateAnswersAreDropped()
        {
            foreach (string condition in new[] { StudyProtocol.DirectRecommendation, StudyProtocol.ConstructiveDissent })
            {
                using var service = new Service(condition: condition, ai: true);
                var team = new Team(service, "en", "zh-Hans", "en");
                team.StartRound();
                team.Observe(("D1", null), ("D2", null), ("B1", null));
                team.Propose("D2");
                team.Draft("D2");
                team.Lock(RoomCommand.LockProvisional);
                SupportCall call = service.Jobs.Single().ClaimSupport();
                Assert.True(call != null && service.Jobs[0].ClaimSupport() == null, "claimed once");
                Assert.True(!Regex.IsMatch(call.Payload, "seat|player|locale\":\"zh|\"(N[1-4]|W[1-4]|R[1-5])\""), "public facts and anonymous proposals, in one stable language");
                SupportAnswer answer = Team.AskStandIn(call.Payload);
                call.Room.SettleSupport(GameHistory.NewToken(), answer); // another request's answer
                Assert.Equal(RoomPhase.SupportWait, team.Phase, "not this one");
                call.Room.SettleSupport(call.RequestId, answer);
                WireMessage[] shown = team.Players.Select(p => p.See().message).ToArray();
                Assert.True(shown.All(m => m.has && m.status == MessageStatus.Shown && m.id == shown[0].id), "one message");
                Assert.True(shown[0].text.StartsWith("I recommend") == answer.Reply.message.StartsWith("I recommend") && !Regex.IsMatch(shown[0].text + shown[1].text, @"\bEP\b") && shown[2].text == shown[0].text && Regex.IsMatch(shown[1].text, "[\u4e00-\u9fff]"), "each in its own language");
                Assert.True(shown.All(m => m.variants.Length == 2 && m.variants.Any(v => v.locale == "en" && v.text == shown[0].text) && m.variants.Any(v => v.locale == "zh-Hans" && v.text == shown[1].text)), "and the same selection in both");
                call.Room.SettleSupport(call.RequestId, SupportAnswer.Failed("provider_timeout"));
                Assert.Equal(shown[0].text, team.Players[0].See().message.text, "a late failure changes nothing");
                team.FinishRound();
                Assert.Equal(2, team.Players[0].See().round, "round 2");
            }
        }

        [Test]
        public static void AWrongNumberInAnAnswerIsNotShown()
        {
            using var service = new Service(condition: StudyProtocol.DirectRecommendation, ai: true);
            var team = new Team(service);
            team.StartRound();
            team.Observe(("D1", null), ("D2", null), ("B1", null));
            team.Propose("D2");
            team.Draft("D2");
            team.Lock(RoomCommand.LockProvisional);
            SupportCall call = service.Jobs.Single().ClaimSupport();
            SupportAnswer answer = Team.AskStandIn(call.Payload);
            SupportValue number = answer.Reply.values.First(v => v.number >= 0);
            number.number++;
            call.Room.SettleSupport(call.RequestId, answer);
            Assert.Equal(MessageStatus.Unavailable, team.Players[0].See().message.status, "the game's own calculation decides");
        }

        [Test]
        public static void ACopyOfAnotherVersionIsEndedNotMixed()
        {
            using var service = new Service();
            var team = new Team(service);
            team.StartRound();
            StoredRoom stored = service.Services.Store.Load(team.Room.Id);
            foreach (var (from, to) in new[] { (RoomProtocol.Version, "clsr-rooms-1"), (RoomProtocol.Version, "clsr-rooms-2"), (CedarBalance.Ruleset, "cedar_four_round_v9") })
            {
                Room old = Room.Restore(service.Services, new StoredRoom { Id = stored.Id, State = stored.State.Replace("\"" + from + "\"", "\"" + to + "\"") }, service.Services.Clock.Now);
                Assert.True(!old.Active, "ended as interrupted");
            }
        }

        [Test]
        public static void AnotherBoardOrProtocolIsRefusedAtTheDoor()
        {
            foreach (string development in new[] { CedarBalance.Candidate, CedarBalance.FinalRound }) RefusedAtTheDoor(development);
            RefusedAtTheDoor(CedarBalance.Release);
            string port = null;
            try { RoomOptions.From(name => name switch { "CLSR_ROOM_BOARD" => CedarBalance.FinalRound, "PORT" => "10000", "CLSR_ROOMS_ALLOWED_ORIGINS" => "https://game.example.org", _ => null }); }
            catch (BadSettingException bad) { port = bad.Message; }
            Assert.True(port != null && port.Contains("this computer only"), "a deployed service never opens the final-round candidate");
        }

        /// <summary>The release board without any setting, on this computer and behind a PORT: a demo needs no AI, disk or bucket.</summary>
        [Test]
        public static void TheReleaseBoardIsTheDefaultOfEveryRoom()
        {
            var hosted = new Dictionary<string, string> { ["PORT"] = "10000", ["CLSR_ROOMS_ALLOWED_ORIGINS"] = "https://game.example.org" };
            foreach (var env in new[] { new Dictionary<string, string>(), hosted })
            {
                RoomOptions options = RoomOptions.From(name => env.TryGetValue(name, out string value) ? value : null);
                Assert.True(options.Board == CedarBalance.Release && options.Profile == RoomOptions.Demo && options.Volatile && !options.Recording && !options.AiEnabled && !options.NeedsEnrollment, "a disposable demo on the release board");
                Assert.Equal(env.Count == 0, options.AllowNoOrigin, "only a service on this computer accepts a client without an origin");
            }
            Assert.Equal(CedarBalance.Release, new GameBoard().Version, "and the map itself");
            Assert.Equal(CedarBalance.Release, RoomOptions.From(name => name == "CLSR_ROOM_BOARD" ? CedarBalance.Release : hosted.TryGetValue(name, out string value) ? value : null).Board, "named explicitly behind a PORT");
            Assert.True(Refusal("PORT", "10000").Contains("CLSR_ROOMS_ALLOWED_ORIGINS"), "a deployed service still needs its exact origin");
            foreach (string profile in new[] { "pilot", "study" })
            {
                Assert.True(Refusal("CLSR_ROOM_PROFILE", profile, "CLSR_ROOM_BOARD", CedarBalance.Ruleset, "CLSR_ROOM_RECORDING", "on").Contains("an earlier board"), profile + " rooms never go back to V3");
                Assert.True(Refusal("CLSR_ROOM_PROFILE", profile).Contains("CLSR_ROOM_RECORDING"), profile + " rooms pass the board check and still need everything else");
            }
        }

        private static string Refusal(params string[] pairs)
        {
            try { RoomOptions.From(name => Array.IndexOf(pairs, name) is int at && at >= 0 && at % 2 == 0 ? pairs[at + 1] : null); }
            catch (BadSettingException bad) { return bad.Message; }
            return "";
        }

        /// <summary>A room that began on V3 is ended by a service of the release board. It never goes on with other prices.</summary>
        [Test]
        public static void ASavedRoomOfAnotherBoardIsEndedNotSwitched()
        {
            using var earlier = new Service(board: CedarBalance.Ruleset);
            var team = new Team(earlier);
            team.StartRound();
            StoredRoom stored = earlier.Services.Store.Load(team.Room.Id);
            using var service = new Service(board: CedarBalance.Release);
            Assert.True(!Room.Restore(service.Services, stored, service.Services.Clock.Now).Active, "ended as interrupted");
        }

        private static void RefusedAtTheDoor(string development)
        {
            using var service = new Service(board: development);
            var registry = new RoomRegistry(service.Services, new SupportClient(service.Services.Options), NullLogger<RoomRegistry>.Instance);
            Assert.Equal(development, registry.Info().board, "the service names its board");
            AdmissionRequest Ask(string board, string protocol) => new() { protocol = protocol, build = Team.Build, locale = "en", admissionId = GameHistory.NewToken() + GameHistory.NewToken(), notice = "demo", board = board };
            foreach (var (board, protocol) in new[] { (CedarBalance.Ruleset, RoomProtocol.Version), (development == CedarBalance.Release ? CedarBalance.FinalRound : CedarBalance.Release, RoomProtocol.Version), ("", RoomProtocol.Version), (development == CedarBalance.Candidate ? CedarBalance.FinalRound : CedarBalance.Candidate, RoomProtocol.Version), (development, "clsr-rooms-1"), (development, "clsr-rooms-2") })
            {
                string refused = "";
                try { registry.Create(Ask(board, protocol)); }
                catch (RoomRefusal refusal) { refused = refusal.Error; }
                Assert.Equal(RoomError.Version, refused, board + " " + protocol);
            }
            Assert.True(registry.Create(Ask(development, RoomProtocol.Version)).ok, "the same board is welcome");
            if (development == CedarBalance.Release) return;
            foreach (string profile in new[] { "pilot", "study" })
            {
                string problem = null;
                try { RoomOptions.From(name => name switch { "CLSR_ROOM_PROFILE" => profile, "CLSR_ROOM_BOARD" => development, "CLSR_ROOM_RECORDING" => "on", _ => null }); }
                catch (BadSettingException bad) { problem = bad.Message; }
                Assert.True(problem != null && problem.Contains("development board"), profile + " rooms never use " + development);
            }
        }

        /// <summary>Each V5 board in one room: the worked third round, a message in both languages, a reload and a restart.</summary>
        [Test]
        public static void AV5BoardStaysPinnedInARoom()
        {
            foreach (var (ruleset, condition) in new[] { CedarBalance.Release, CedarBalance.FinalRound }.SelectMany(b => new[] { StudyProtocol.DirectRecommendation, StudyProtocol.ConstructiveDissent }.Select(c => (b, c))))
            {
                var service = new Service(TemporaryStore(), ruleset, condition, ai: true);
                var team = new Team(service, "en", "zh-Hans", "en");
                void Settle()
                {
                    SupportCall call = service.Jobs.Last().ClaimSupport();
                    Assert.True(!Regex.IsMatch(call.Payload, "surviv|placement|optim", RegexOptions.IgnoreCase), "public facts only");
                    call.Room.SettleSupport(call.RequestId, Team.AskStandIn(call.Payload));
                    Assert.Equal(MessageStatus.Shown, team.Players[0].See().message.status, "the game's own calculation agrees");
                }
                foreach (var (looks, plan) in new[]
                {
                    (new (string, int?)?[] { ("A1", 2), ("A2", 3), ("C1", 1) }, "C1"), (new (string, int?)?[] { ("C2", 4), ("C3", 0), ("C4", 2) }, "A1"),
                })
                {
                    team.StartRound();
                    team.Observe(looks);
                    team.Propose(plan);
                    team.Draft(plan);
                    team.Lock(RoomCommand.LockProvisional);
                    Settle();
                    team.FinishRound();
                }
                team.StartRound();
                team.Observe(("A3", 2), ("A4", 2), ("D1", 0));
                string board = Text(team.Players[1].See().board);
                team.Players[1].Reload();
                service = Again(service, team);
                RoomSnapshot back = team.Players[1].See();
                Assert.True(back.board.ruleset == ruleset && Text(back.board) == board, "the same board after a reload and a restart");
                Assert.True(back.board.sites.Single(s => s.id == Team.Id("C2")).cost == 5 && OnlineBoard.SameMap(back.board, service.Services.Board.Spec), "with its own prices");
                team.Propose("A3", "A4");
                team.Draft("A3", "A4");
                team.Lock(RoomCommand.LockProvisional);
                Settle();
                string shown = team.Players[0].See().message.text;
                Assert.True(shown.Contains("C5") && shown.StartsWith("I recommend") == (condition == StudyProtocol.DirectRecommendation), "both roles speak about C5: " + shown);
                service.Dispose();
            }
        }

        /// <summary>
        /// Four whole rounds with invented answers, recorded. The CSV goes to the folder of --out, where
        /// Tools/ResearchData/check_online_csv.py reads it. The candidate's prices give another cost for A4's trail only.
        /// </summary>
        [Test]
        public static void AWholeRecordedGame()
        {
            foreach (string board in CedarBalance.Boards)
            {
                using var service = new Service(TemporaryStore(), board, recorded: true);
                var team = new Team(service, "en", "zh-Hans", "en");
                var looks = new (string, int?)?[][]
                {
                    new (string, int?)?[] { ("D1", null), ("D2", 4), ("B1", 0) }, new (string, int?)?[] { ("A1", 0), ("A2", 2), ("B2", null) },
                    new (string, int?)?[] { ("B3", 0), ("B4", 4), ("B4", 3) }, new (string, int?)?[] { ("C2", 1), null, null },
                };
                string[][] plans = { new[] { "D2" }, new[] { "B1" }, new[] { "B4", "C1" }, new[] { "A4" } };
                int[] prices = { 2, 2, 3, 7 };
                string counts = "4,0,0,2,0,4,3,1", unsure = ",";
                if (CedarBalance.IsV5(board)) // its worked example, with one wrong count
                {
                    looks = new[]
                    {
                        new (string, int?)?[] { ("A1", 2), ("A2", null), ("C1", 1) }, new (string, int?)?[] { ("C2", 4), ("C3", 0), ("C4", 1) },
                        new (string, int?)?[] { ("A3", 2), ("A4", 2), ("D1", null) }, new (string, int?)?[] { ("B1", 0), null, null },
                    };
                    plans = new[] { new[] { "C1" }, new[] { "A1" }, new[] { "A3" }, new[] { "C5" } };
                    prices = new[] { 1, 3, 2, 8 };
                    counts = "2,1,4,0,1,2,2,0";
                }
                for (int r = 0; r < 4; r++)
                {
                    team.StartRound();
                    team.Observe(looks[r]);
                    team.Propose(plans[r]);
                    team.Draft(plans[r]);
                    team.Lock(RoomCommand.LockProvisional);
                    team.FinishRound();
                }
                RoomSnapshot end = team.Players[1].See();
                Assert.True(end.phase == RoomPhase.Complete && end.board.ruleset == board && end.board.rescued == 18, board + ": " + end.board.rescued + " rescued");
                service.Wait(20);
                foreach (Client p in team.Players) p.See();
                team.Room.Tick();
                Upload upload = service.Services.Store.Claim(service.Services.Clock.Now);
                Assert.True(upload != null && upload.Complete, "staged");
                string csv = Encoding.UTF8.GetString(upload.Bytes);
                if (RoomTestProgram.Output != null) File.WriteAllBytes(Path.Combine(RoomTestProgram.Output, "online-" + board + ".csv"), upload.Bytes);
                List<ResearchRow> rows = ResearchCsv.Read(csv, OnlineResearch.Table);
                OnlineResearch.Validate(rows);
                for (int r = 1; r <= 4; r++)
                {
                    List<string> events = rows.Where(row => row["round"] == r.ToString()).Select(row => row.EventType).ToList();
                    int release = events.IndexOf("observations_released");
                    Assert.True(release > events.LastIndexOf("look_report") && release < events.IndexOf("proposal_submit") && events.Count(e => e == "observations_released") == 1, board + " round " + r + ": counts, one release, then proposals");
                    Assert.True(events.LastIndexOf("proposal_submit") < events.IndexOf("provisional_lock"), "and then the lock");
                }
                string Reports(string wanted) => string.Join(",", rows.Where(row => row.EventType == "look_report" && row["report_status"] == wanted).Select(row => row["reported_count"]));
                Assert.Equal(counts, Reports("submitted"), "every number, zero included");
                Assert.Equal(unsure, Reports("unsure"), "two players were unsure, both without a number");
                Assert.True(rows.All(row => row["report_status"] != "report_skipped" && row.EventType != "look_skip" && row["observation_protocol"] == StudyProtocol.ObservationProtocol), "and nothing was skipped");
                Assert.Equal(string.Join(",", prices), string.Join(",", rows.Where(row => row.EventType == "round_result").Select(row => row["points_spent"])), "the same prices as on the map");
                Assert.True(rows.All(row => row["ruleset"] == board), "the board is named in every row");
            }
        }
    }
}
