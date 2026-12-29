using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using CLSR.Offline;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    /// <summary>The one scored map and the words the service says to players. Loaded and checked before the first request.</summary>
    public sealed class GameBoard
    {
        public ScenarioSpec Spec { get; }
        /// <summary>Map name and version for logs and readiness, never sent to a player.</summary>
        public string Version => Spec.RulesetId;
        public IReadOnlyDictionary<string, Wording> Words { get; }

        /// <param name="board">The one board of this process. Every room it opens keeps it for the whole game.</param>
        public GameBoard(string board = CedarBalance.Release)
        {
            var errors = new List<string>();
            Spec = ScenarioAssetLoader.ParseScored(Text("scenario.asset"), errors, board);
            if (Spec == null) throw new BadSettingException("The scored map did not load: " + string.Join(" ", errors));
            if (Spec.RulesetId != board || Spec.TotalDays != StudyProtocol.ScoredRounds || !Spec.TelescopeVerification)
                throw new BadSettingException("The scored map is not " + board + ".");
            CheckPublicBoard();
            Words = new Dictionary<string, Wording>
            {
                [Languages.English.Code] = new Wording(Languages.English, null),
                [Languages.SimplifiedChinese.Code] = new Wording(Languages.SimplifiedChinese, Text("zh-Hans.txt")),
            };
            foreach (Wording words in Words.Values) foreach (string status in new[] { "neutral", "unavailable" }) PauseText.Of(words, status, null, null); // a missing text stops the start
        }

        public Wording WordsFor(string locale) => Words.TryGetValue(locale ?? "", out Wording words) ? words : Words[Languages.English.Code];

        private static string Text(string name)
        {
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new BadSettingException("The build lacks " + name + ".");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        /// <summary>The support service accepts known public boards only, price by price. A map that differs from its public copy must not start.</summary>
        private void CheckPublicBoard()
        {
            using JsonDocument file = JsonDocument.Parse(Text("board_" + Spec.RulesetId + ".json"));
            JsonElement board = file.RootElement;
            SiteNames names = SiteNames.For(Spec.RulesetId);
            var sites = Spec.Nodes.Where(n => n.Id != ScenarioSpec.CampId).Select(n => (names.Site(n.Id), n.ParentId == ScenarioSpec.CampId ? n.ParentId : names.Site(n.ParentId), n.Difficulty));
            var listed = board.GetProperty("sites").EnumerateArray().Select(s => (s.GetProperty("id").GetString(), s.GetProperty("parent").GetString(), s.GetProperty("cost").GetInt32()));
            bool same = board.GetProperty("ruleset").GetString() == Spec.RulesetId && board.GetProperty("rounds").GetInt32() == Spec.TotalDays && board.GetProperty("population").GetInt32() == Spec.TotalSurvivors &&
                board.GetProperty("carry_limit").GetInt32() == Spec.CarryLimit && board.GetProperty("grants").EnumerateArray().Select(g => g.GetInt32()).SequenceEqual(Spec.RoundGrants) &&
                sites.SequenceEqual(listed) && board.GetProperty("branches").EnumerateArray().Select(b => (b.GetProperty("root").GetString(), b.GetProperty("name").GetString()))
                    .SequenceEqual(Spec.Branches.Select(b => (names.Site(b.RootId), b.Name)));
            if (!same) throw new BadSettingException("The scored map and the public board of the support service differ.");
        }
    }

    /// <summary>The heading and text of a pause in one language, with the same keys as the single-device game.</summary>
    public static class PauseText
    {
        public static (string label, string text) Of(Wording words, string status, string provider, string shown) => status switch
        {
            "neutral" => (words.T("ai.400", "Neutral message"), words.T("neutral.538", StudyProtocol.NeutralMessage)),
            "shown" => (provider == SupportRoute.OpenAi ? words.T("ai.408", "AI message") : words.T("ai.409", "Simulated AI message (no model)"), shown),
            _ => (words.T("ai.405", "Support unavailable"), words.T("ai.406", "No support message was shown. Continue with the team plan.")),
        };
    }
}
