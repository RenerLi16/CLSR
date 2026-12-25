using System.Collections.Generic;

namespace CLSR.Simulation
{
    /// <summary>
    /// Each player's own handwritten numbers, by stable site ID. They live in memory for one map scene only.
    /// Nothing here compares a note with the map, and no log, research row or support request reads this class.
    /// </summary>
    public sealed class PlayerNotes
    {
        public const int MaxValue = 99;
        private readonly Dictionary<string, int>[] byPlayer;

        public PlayerNotes(int players = StudyProtocol.Players)
        {
            byPlayer = new Dictionary<string, int>[players];
            for (int i = 0; i < players; i++) byPlayer[i] = new Dictionary<string, int>();
        }

        private Dictionary<string, int> Of(int player) => player >= 0 && player < byPlayer.Length ? byPlayer[player] : null;

        /// <summary>The player's own number for a site, or null when there is none. Zero is a real note.</summary>
        public int? Get(int player, string site) =>
            site != null && Of(player) is Dictionary<string, int> own && own.TryGetValue(site, out int value) ? value : (int?)null;

        /// <summary>Writes, changes or (with null) clears one note. A number outside 0–99 changes nothing.</summary>
        public void Set(int player, string site, int? value)
        {
            Dictionary<string, int> own = Of(player);
            if (own == null || string.IsNullOrEmpty(site) || value < 0 || value > MaxValue) return;
            if (value.HasValue) own[site] = value.Value;
            else own.Remove(site);
        }

        /// <summary>Practice restart, new game, stop or exit.</summary>
        public void Reset()
        {
            foreach (Dictionary<string, int> own in byPlayer) own.Clear();
        }
    }
}
