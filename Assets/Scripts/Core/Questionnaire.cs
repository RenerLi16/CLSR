using System;
using System.Collections.Generic;

namespace CLSR.Simulation
{
    /// <summary>The three private forms of a round.</summary>
    public enum SurveyForm { Proposal, PreOutcome, PostOutcome }

    public enum SurveyKind { Rating, Category, Text }

    /// <summary>One choice of a question. Only a 1–5 rating carries a number.</summary>
    public sealed class SurveyOption
    {
        public SurveyOption(string code, string label, int? value = null, string status = SurveyStatus.Answered, string supportCode = null, bool retired = false, string screen = null)
        {
            Screen = screen ?? label;
            Retired = retired;
            Code = code;
            Label = label;
            Value = value;
            Status = status;
            SupportCode = supportCode;
        }

        public string Code { get; }
        /// <summary>The recorded label. It belongs to the version of the questionnaire.</summary>
        public string Label { get; }
        /// <summary>What a player reads: the label, in the words that the other screens use for the same thing.</summary>
        public string Screen { get; }
        public int? Value { get; }
        /// <summary>Response status recorded when this option is chosen.</summary>
        public string Status { get; }
        /// <summary>The code the existing support request uses for this reason, or null for a refusal.</summary>
        public string SupportCode { get; }
        /// <summary>Offered only up to cedar_short_v3. Kept so that earlier records keep their code and label.</summary>
        public bool Retired { get; }
    }

    public static class SurveyStatus
    {
        public const string Answered = "answered", Skipped = "skipped", Unanswered = "unanswered", Declined = "declined",
            NoConcerns = "no_concerns", UnableToJudge = "unable_to_judge", NotShown = "not_shown";
        public static readonly string[] All = { Answered, Skipped, Unanswered, Declined, NoConcerns, UnableToJudge, NotShown };
    }

    public sealed class SurveyItem
    {
        public string Id, Text, Source;
        public SurveyForm Form;
        public SurveyKind Kind;
        /// <summary>"round" or "scenario": what the question is about.</summary>
        public string Scope = "round";
        /// <summary>Short heading above a written question.</summary>
        public string Heading;
        /// <summary>Asked only after a message labelled as AI was shown in the resolved round.</summary>
        public bool NeedsMessage;
        /// <summary>Asked once, after the last round's result.</summary>
        public bool FinalRoundOnly;
        public bool ExtendedOnly;
        public int MaxLength;
        /// <summary>Every option that any recorded version offered. Screens draw <see cref="Choices"/>.</summary>
        public IReadOnlyList<SurveyOption> Options = Array.Empty<SurveyOption>();

        /// <summary>The options of the current questionnaire, in order.</summary>
        public IEnumerable<SurveyOption> Choices
        {
            get { foreach (SurveyOption option in Options) if (!option.Retired) yield return option; }
        }

        public SurveyOption Option(string code)
        {
            foreach (SurveyOption option in Options) if (option.Code == code) return option;
            return null;
        }
    }

    /// <summary>
    /// The approved questionnaire for the four-round Cedar Valley run (CEDAR_SURVEY_REVIEW.md). The screens,
    /// keyboard order, research CSV and tests all read this one definition. Wording, codes, order and
    /// direction are part of the version: change them only together with the version string.
    /// </summary>
    public static class CedarSurvey
    {
        // v4 has the questions, wording, order and codes of v3. It requires an answer to every question it offers,
        // and no longer offers a skip or "Prefer not to answer". Forms recorded up to v3 were optional.
        public const string StandardVersion = "cedar_short_v4";
        public const string ExtendedVersion = "cedar_short_v4_extended";
        /// <summary>Label of a skipped question in records up to cedar_short_v3. No current screen shows it.</summary>
        public const string SkipLabel = "Skip / no response";
        public const string PrivacyReminder = "Please leave out names and identifying details.";

        private static SurveyOption[] Scale(params (string code, string label)[] labels)
        {
            var options = new SurveyOption[labels.Length];
            for (int i = 0; i < labels.Length; i++) options[i] = new SurveyOption(labels[i].code, labels[i].label, i + 1);
            return options;
        }

        private static SurveyOption[] With(SurveyOption[] scale, SurveyOption extra)
        {
            var options = new SurveyOption[scale.Length + 1];
            scale.CopyTo(options, 0);
            options[scale.Length] = extra;
            return options;
        }

        public static readonly IReadOnlyList<SurveyItem> Items = new[]
        {
            new SurveyItem
            {
                Id = "proposal_confidence", Form = SurveyForm.Proposal, Kind = SurveyKind.Rating, Source = "§3.2 Q3",
                Text = "How confident are you that your proposed deployment plan is a good choice?",
                Options = Scale(("very_low_confidence", "Very low confidence"), ("low_confidence", "Low confidence"),
                    ("moderate_confidence", "Moderate confidence"), ("high_confidence", "High confidence"), ("very_high_confidence", "Very high confidence")),
            },
            new SurveyItem
            {
                Id = "proposal_reason", Form = SurveyForm.Proposal, Kind = SurveyKind.Category, Source = "§3.2 Q4",
                Text = "Which consideration most influenced your proposal?",
                Options = new[]
                {
                    new SurveyOption("survivor_estimate", "Number of survivors in a branch", supportCode: "branch_count"),
                    new SurveyOption("telescope_observation", "What I saw through the telescope", supportCode: "other"),
                    new SurveyOption("route_costs", "Route costs", supportCode: "difficulty", screen: "Route LP"),
                    new SurveyOption("trail_access", "Trail connections and accessibility", supportCode: "access"),
                    new SurveyOption("prior_information", "Information from previous expeditions", supportCode: "previous_search"),
                    new SurveyOption("rounds_left", "Remaining rounds", supportCode: "days_left"),
                    new SurveyOption("points_available", "Available points", supportCode: "logistics", screen: "Available LP"),
                    new SurveyOption("other_uncertain", "Other / Uncertain", supportCode: "other"),
                    new SurveyOption("prefer_not_to_answer", "Prefer not to answer", status: SurveyStatus.Declined, retired: true),
                },
            },
            new SurveyItem
            {
                Id = "concerns_addressed", Form = SurveyForm.PreOutcome, Kind = SurveyKind.Rating, Source = "§3.3 Q2",
                Text = "To what extent did the team discuss and respond to concerns you raised this round?",
                Options = With(Scale(("not_addressed", "Not addressed at all"), ("addressed_a_little", "Addressed a little"),
                    ("addressed_moderately", "Addressed to a moderate extent"), ("addressed_greatly", "Addressed to a great extent"),
                    ("completely_addressed", "Completely addressed")),
                    new SurveyOption("no_concerns", "I did not raise any concerns", status: SurveyStatus.NoConcerns)),
            },
            new SurveyItem
            {
                Id = "team_confidence", Form = SurveyForm.PreOutcome, Kind = SurveyKind.Rating, Source = "§3.3 Q3",
                Text = "How confident are you in the team's final decisions this round?",
                Options = Scale(("not_at_all_confident", "Not at all confident"), ("slightly_confident", "Slightly confident"),
                    ("moderately_confident", "Moderately confident"), ("very_confident", "Very confident"), ("extremely_confident", "Extremely confident")),
            },
            new SurveyItem
            {
                Id = "preference_change", Form = SurveyForm.PostOutcome, Kind = SurveyKind.Rating, Source = "§3.4 Q1",
                Text = "Compared with your initial judgment, how much did your preferred plan change?",
                Options = Scale(("no_change", "No change"), ("changed_a_little", "Changed a little"), ("changed_moderately", "Changed moderately"),
                    ("changed_a_lot", "Changed a lot"), ("changed_completely", "Changed completely")),
            },
            new SurveyItem
            {
                Id = "ai_usefulness", Form = SurveyForm.PostOutcome, Kind = SurveyKind.Rating, Source = "§3.4 Q4", NeedsMessage = true,
                Text = "How useful was the AI message for your decision-making?",
                Options = With(Scale(("not_at_all_useful", "Not at all useful"), ("slightly_useful", "Slightly useful"),
                    ("moderately_useful", "Moderately useful"), ("very_useful", "Very useful"), ("extremely_useful", "Extremely useful")),
                    new SurveyOption("unable_to_judge", "Unable to judge", status: SurveyStatus.UnableToJudge)),
            },
            new SurveyItem
            {
                Id = "ai_reliance", Form = SurveyForm.PostOutcome, Kind = SurveyKind.Rating, Source = "§3.4 Q5", NeedsMessage = true,
                Text = "How much did you rely on the AI message when forming your final judgment?",
                Options = Scale(("did_not_rely", "Did not rely on it"), ("relied_a_little", "Relied on it a little"),
                    ("relied_moderately", "Relied on it moderately"), ("relied_very_much", "Relied on it very much"), ("relied_completely", "Relied on it completely")),
            },
            new SurveyItem
            {
                Id = "last_round_reflection", Form = SurveyForm.PostOutcome, Kind = SurveyKind.Text, Source = "§3.4 Q3",
                FinalRoundOnly = true, MaxLength = 600, Heading = "This round",
                Text = "Briefly explain what changed your mind, or why your view stayed the same.",
            },
            new SurveyItem
            {
                Id = "decisive_choice", Form = SurveyForm.PostOutcome, Kind = SurveyKind.Text, Source = "§3.5 Q2", Scope = "scenario",
                FinalRoundOnly = true, MaxLength = 1000, Heading = "Whole game",
                Text = "Which decision mattered most, and why?",
            },
            new SurveyItem
            {
                Id = "overall_strategy", Form = SurveyForm.PostOutcome, Kind = SurveyKind.Text, Source = "§3.5 Q1", Scope = "scenario",
                FinalRoundOnly = true, ExtendedOnly = true, MaxLength = 1000,
                Text = "What was your overall strategy in this scenario?",
            },
            new SurveyItem
            {
                Id = "replay_change", Form = SurveyForm.PostOutcome, Kind = SurveyKind.Text, Source = "§3.5 Q4", Scope = "scenario",
                FinalRoundOnly = true, ExtendedOnly = true, MaxLength = 1000,
                Text = "What would you do differently if you played this scenario again, and why?",
            },
        };

        public static SurveyItem Item(string id)
        {
            foreach (SurveyItem item in Items) if (item.Id == id) return item;
            return null;
        }

        public static string Version(bool extended) => extended ? ExtendedVersion : StandardVersion;

        /// <summary>Every item the record needs for one form, shown or suppressed, in screen order.</summary>
        public static List<SurveyItem> Scheduled(SurveyForm form, bool finalRound, bool extended)
        {
            var items = new List<SurveyItem>();
            foreach (SurveyItem item in Items)
                if (item.Form == form && (finalRound || !item.FinalRoundOnly) && (extended || !item.ExtendedOnly)) items.Add(item);
            return items;
        }

        /// <summary>The items a player sees: the AI pair only after a message labelled as AI was shown.</summary>
        public static bool Offered(SurveyItem item, bool messageShown) => messageShown || !item.NeedsMessage;

        public static string FormCode(SurveyForm form) => form switch
        {
            SurveyForm.Proposal => "proposal",
            SurveyForm.PreOutcome => "pre_outcome",
            _ => "post_outcome",
        };

        /// <summary>
        /// Version history: the items of the preview before cedar_short_v2 (screen keys), and what became of
        /// each. Never shown and never recorded; removed questions are not reconstructed from behaviour.
        /// </summary>
        public static readonly IReadOnlyList<(string OldKey, string OldQuestion, string NewId)> PreviousPreview = new[]
        {
            ("branch", "Which branch should your team prioritize right now?", (string)null),
            ("confidence (proposal)", "How confident are you in your proposal?", "proposal_confidence"),
            ("reason", "What most influenced your proposal?", "proposal_reason"),
            ("explanation", "Briefly explain why you chose this plan.", null),
            ("agreement", "How much did you agree with the team's final decisions this round?", null),
            ("addressed", "To what extent did the team discuss and respond to concerns you raised this round?", "concerns_addressed"),
            ("confidence (team)", "How confident are you in the team's final decisions this round?", "team_confidence"),
            ("change", "Compared with your initial judgment, how much did your preferred plan change?", "preference_change"),
            ("influence", "What most influenced your final judgment?", null),
            ("reflection", "Briefly explain what changed your mind, or why your view stayed the same.", "last_round_reflection"),
            ("usefulness", "How useful was the AI message for your decision-making?", "ai_usefulness"),
            ("reliance", "How much did you rely on the AI message when forming your final judgment?", "ai_reliance"),
            ("reasoning0", "What was your overall strategy in this scenario?", "overall_strategy"),
            ("reasoning1", "Which decision mattered most, and why?", "decisive_choice"),
            ("reasoning2", "How did the trail connections, route costs, or uncertainty affect your decisions?", null),
            ("reasoning3", "What would you do differently if you played this scenario again, and why?", "replay_change"),
        };
    }

    /// <summary>One submitted answer, ready for the research record.</summary>
    public sealed class SurveyRecord
    {
        public SurveyItem Item;
        public int Order;
        public bool Shown;
        public string Status, Code, Label, Text, SkipReason;
        public int? Value;
        public int? TextLength;
        public int ChangeCount;
        public long? FirstResponseMs;
    }

    /// <summary>
    /// One player's answers while a private form is open. Holds nothing after <see cref="Close"/>.
    /// Written drafts stay here until submission; only the final text is ever handed on.
    /// </summary>
    public sealed class SurveyAnswers
    {
        private sealed class Entry
        {
            public string Code;
            public string Text = "";
            public bool Skipped;
            public int Changes;
            public long? First;
            public bool Touched;
        }

        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private List<SurveyItem> scheduled = new List<SurveyItem>();
        private bool messageShown;

        public bool IsOpen { get; private set; }
        /// <summary>Every offered question needs an answer (cedar_short_v4). False for the optional forms up to v3.</summary>
        public bool Required { get; private set; }
        public IReadOnlyList<SurveyItem> Scheduled => scheduled;

        /// <param name="required">The scored game always passes true. Without it the form follows the optional rules of cedar_short_v2 and v3.</param>
        public void Open(SurveyForm form, bool finalRound, bool extended, bool aiMessageShown, bool required = false)
        {
            Required = required;
            entries.Clear();
            scheduled = CedarSurvey.Scheduled(form, finalRound, extended);
            messageShown = aiMessageShown;
            IsOpen = true;
        }

        public void Close()
        {
            entries.Clear();
            scheduled = new List<SurveyItem>();
            messageShown = false;
            IsOpen = Required = false;
        }

        public bool Offered(SurveyItem item) => CedarSurvey.Offered(item, messageShown);

        /// <summary>The questions on screen, in order.</summary>
        public IEnumerable<SurveyItem> OnScreen()
        {
            foreach (SurveyItem item in scheduled) if (Offered(item)) yield return item;
        }

        /// <summary>
        /// One explicit choice, or some text that is more than spaces. A skip, a refusal and an untouched question are
        /// not answers; "no concerns", "unable to judge" and "other / uncertain" are.
        /// </summary>
        public bool IsAnswered(SurveyItem item)
        {
            if (item.Kind == SurveyKind.Text) return !string.IsNullOrWhiteSpace(TextOf(item.Id));
            SurveyOption option = item.Option(Selected(item.Id));
            return option != null && !option.Retired && option.Status != SurveyStatus.Declined;
        }

        /// <summary>The first offered question without an answer, in screen order, or null. Suppressed questions never count.</summary>
        public SurveyItem FirstMissing(Func<SurveyItem, bool> among = null)
        {
            foreach (SurveyItem item in OnScreen())
                if ((among == null || among(item)) && !IsAnswered(item)) return item;
            return null;
        }

        private Entry At(string id)
        {
            if (!entries.TryGetValue(id, out Entry entry)) entries[id] = entry = new Entry();
            return entry;
        }

        public string Selected(string id) => entries.TryGetValue(id, out Entry entry) ? entry.Code : null;
        public bool IsSkipped(string id) => entries.TryGetValue(id, out Entry entry) && entry.Skipped;
        public string TextOf(string id) => entries.TryGetValue(id, out Entry entry) ? entry.Text : "";

        /// <summary>Label of the chosen option, or an empty string.</summary>
        public string LabelOf(string id) => CedarSurvey.Item(id)?.Option(Selected(id))?.Label ?? "";

        /// <summary>Selects one option. <paramref name="sinceShownMs"/> counts from the first display of the item.</summary>
        public void Choose(string id, string code, long sinceShownMs)
        {
            SurveyOption option = CedarSurvey.Item(id)?.Option(code);
            if (!IsOpen || option == null || Required && option.Retired) return;
            Entry entry = At(id);
            if (entry.Code == code && !entry.Skipped) return;
            Note(entry, sinceShownMs);
            entry.Code = code;
            entry.Skipped = false;
        }

        /// <summary>Optional forms only (up to cedar_short_v3).</summary>
        public void Skip(string id, long sinceShownMs)
        {
            if (!IsOpen || Required || CedarSurvey.Item(id) == null) return;
            Entry entry = At(id);
            if (entry.Skipped) return;
            Note(entry, sinceShownMs);
            entry.Code = null;
            entry.Text = "";
            entry.Skipped = true;
        }

        public void Write(string id, string text, long sinceShownMs)
        {
            SurveyItem item = CedarSurvey.Item(id);
            if (!IsOpen || item == null || item.Kind != SurveyKind.Text) return;
            text = Clip(text, item.MaxLength);
            Entry entry = At(id);
            if (entry.Text == text) return;
            entry.First ??= sinceShownMs; // the first interaction only: typing is never counted or stored
            entry.Touched = true;
            entry.Text = text;
            entry.Skipped = false;
        }

        private static void Note(Entry entry, long ms)
        {
            if (entry.Touched) entry.Changes++;
            entry.Touched = true;
            entry.First ??= ms;
        }

        /// <summary>Keeps the character limit without cutting an emoji in half.</summary>
        public static string Clip(string text, int limit)
        {
            text ??= "";
            if (limit > 0 && text.Length > limit) text = text.Substring(0, limit);
            if (text.Length > 0 && char.IsHighSurrogate(text[text.Length - 1])) text = text.Substring(0, text.Length - 1);
            return text;
        }

        /// <summary>Questions with a real answer (choices, special choices or text).</summary>
        public int AnsweredCount
        {
            get
            {
                int count = 0;
                foreach (Entry entry in entries.Values) if (entry.Code != null || entry.Text.Length > 0) count++;
                return count;
            }
        }

        /// <summary>
        /// The final state of every scheduled item, exactly once each, including skipped, untouched and
        /// suppressed ones. <paramref name="suppressedReason"/> says why the AI pair was not shown.
        /// </summary>
        public List<SurveyRecord> Submit(string suppressedReason)
        {
            var records = new List<SurveyRecord>();
            int order = 0;
            foreach (SurveyItem item in scheduled)
            {
                var record = new SurveyRecord { Item = item, Order = ++order, Shown = Offered(item) };
                records.Add(record);
                if (!record.Shown)
                {
                    record.Status = SurveyStatus.NotShown;
                    record.SkipReason = suppressedReason;
                    continue;
                }
                entries.TryGetValue(item.Id, out Entry entry);
                record.ChangeCount = entry?.Changes ?? 0;
                record.FirstResponseMs = entry?.First;
                if (item.Kind == SurveyKind.Text)
                {
                    string text = entry?.Text ?? "";
                    if (entry != null && entry.Skipped) record.Status = SurveyStatus.Skipped;
                    else if (string.IsNullOrWhiteSpace(text)) record.Status = SurveyStatus.Unanswered;
                    else
                    {
                        record.Status = SurveyStatus.Answered;
                        record.Text = text;
                        record.TextLength = text.Length;
                    }
                }
                else
                {
                    SurveyOption option = entry?.Code != null ? item.Option(entry.Code) : null;
                    record.Status = option != null ? option.Status : entry != null && entry.Skipped ? SurveyStatus.Skipped : SurveyStatus.Unanswered;
                    record.Code = option?.Code;
                    record.Label = option?.Label;
                    record.Value = option?.Value;
                }
                if (record.Status == SurveyStatus.Skipped)
                {
                    record.Label = CedarSurvey.SkipLabel;
                    record.SkipReason = "participant_skip";
                }
            }
            return records;
        }
    }
}
