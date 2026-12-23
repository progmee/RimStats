using Verse;

namespace RimStats {
    /// <summary>
    /// Shared accessors for the values every recorded row is keyed on.
    /// Both the write path (patches, StatsWorldComponent) and the read path
    /// (UIWorldComponent) must agree on the seed, otherwise rows are written
    /// under an id that is never queried back.
    /// </summary>
    public static class RimStatsUtility {
        /// <summary>
        /// Identifier of the current playthrough. Always derived from the world's
        /// own seed - never from <c>World.ConstantRandSeed</c>, which is a different
        /// number and would split a single playthrough across two sets of rows.
        /// </summary>
        public static int WorldSeed => Find.World?.info?.Seed ?? 0;

        public static int CurrentTick => Find.TickManager?.TicksGame ?? 0;

        /// <summary>True when there is a world to record against.</summary>
        public static bool WorldReady => Find.World?.info != null;
    }
}
