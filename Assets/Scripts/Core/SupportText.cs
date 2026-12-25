using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace CLSR.Simulation
{
    /// <summary>What the support service says it selected: approved IDs, the destinations by their labels, and the price.</summary>
    public sealed class SupportSelection
    {
        public string Condition, QuestionId, PhrasingId, ReasonId, LimitId;
        /// <summary>A recommendation's destinations. For a question, the team's own provisional plan.</summary>
        public IReadOnlyList<string> Targets;
        public int Cost;
    }

    /// <summary>
    /// Checks a support message in the language on screen against that language's own approved wording. The opening and
    /// every question must be exactly the template with the selection's values; a reason and a limitation must be the
    /// selected sentences, with values only in their slots. English is checked in its canonical form elsewhere.
    /// </summary>
    public static class SupportText
    {
        /// <summary>Which reviewed wording a ruleset uses, and how it calls points.</summary>
        private static (string set, string unit) For(string ruleset) => ruleset == CedarBalance.Ruleset ? ("v3", "EP") : ("v2", "LP");

        public static bool Fits(string shown, string ruleset, SupportSelection selection)
        {
            if (string.IsNullOrWhiteSpace(shown)) return false;
            var (set, unit) = For(ruleset);
            string places = Loc.List(selection.Targets);
            if (selection.Condition == StudyProtocol.ConstructiveDissent)
            {
                string question = Loc.Template(set + ".questions." + selection.QuestionId + "." + selection.PhrasingId);
                return question != null && shown == question.Replace("{plan_sites}", places) && OneQuestion(shown);
            }
            string opening;
            if (selection.Targets.Count == 0 ? !Loc.TryT("direct.none", "I recommend sending no one this round.", out opening) :
                !Loc.TryT("direct.open", "I recommend {targets} for {cost} {unit}.", out opening, places, selection.Cost, unit)) return false;
            string reason = Loc.Template(set + ".reasons." + selection.ReasonId), limit = Loc.Template(set + ".limits." + selection.LimitId);
            return reason != null && limit != null && !HasQuestion(shown) &&
                Regex.IsMatch(shown, "^" + Regex.Escape(opening) + Pattern(reason) + Pattern(limit) + "$", RegexOptions.CultureInvariant);
        }

        private static bool HasQuestion(string text) => text.IndexOf('？') >= 0 || text.IndexOf('?') >= 0;
        private static bool OneQuestion(string text) => text.EndsWith("？", StringComparison.Ordinal) && text.IndexOf('？') == text.Length - 1 && text.IndexOf('?') < 0;

        /// <summary>The template with every slot open to one short value that cannot end its sentence.</summary>
        private static string Pattern(string template)
        {
            var pattern = new StringBuilder();
            int at = 0;
            foreach (Match slot in Regex.Matches(template, @"\{[a-z_]+\}"))
            {
                pattern.Append(Regex.Escape(template.Substring(at, slot.Index - at))).Append(@"[^。？！?!<>{}\n]{1,60}");
                at = slot.Index + slot.Length;
            }
            return pattern.Append(Regex.Escape(template.Substring(at))).ToString();
        }
    }
}
