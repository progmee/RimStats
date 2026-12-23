using System;
using System.Collections.Generic;
using System.Reflection;

namespace RimStats {
    /// <summary>
    /// Projection of recorded rows onto RimWorld's history-graph grid, kept free of any
    /// RimWorld or Unity dependency so it can be exercised outside the game.
    ///
    /// <c>HistoryAutoRecorderGroup.DrawGraph</c> plots record <c>i</c> at day
    /// <c>i * def.recordTicksFrequency / 60000</c>. The index therefore *is* the time
    /// axis: records have to sit on that exact grid, so rows are resampled onto it
    /// instead of being appended in the order they were written.
    /// </summary>
    public static class HistorySampling {
        public const int TicksPerDay = 60000;

        /// <summary>
        /// Spacing of the record grid in ticks, derived from the recording interval and
        /// coarsened if a long game would otherwise exceed <paramref name="maxRecords"/>.
        /// </summary>
        public static int ResolveGridTicks(int currentTick, float intervalDays, int maxRecords, out int lastIndex) {
            if (currentTick < 0) currentTick = 0;

            int gridTicks = Math.Max(1, (int) (intervalDays * TicksPerDay));
            lastIndex = currentTick / gridTicks;

            if (maxRecords > 0 && lastIndex > maxRecords) {
                gridTicks = Math.Max(1, currentTick / maxRecords);
                lastIndex = currentTick / gridTicks;
            }

            return gridTicks;
        }

        /// <summary>
        /// Value of <paramref name="fieldInfo"/> on <paramref name="row"/>, normalised by
        /// the colonist count recorded alongside it.
        /// </summary>
        public static float PerColonist(StatsData row, FieldInfo fieldInfo) {
            float rawValue = Convert.ToSingle(fieldInfo.GetValue(row));
            return row.colonists > 0 ? rawValue / row.colonists : 0f;
        }

        /// <summary>
        /// Projects <paramref name="rows"/> (ascending by tick) onto
        /// <c>lastIndex + 1</c> evenly spaced samples, each holding the most recent value
        /// recorded at or before that point in time.
        ///
        /// Samples before the first row stay at 0 - padding them is what keeps index 0
        /// anchored at day 0, and therefore what makes the day axis correct. Rows beyond
        /// the last sample are ignored, so reloading an earlier save does not plot data
        /// from an abandoned future.
        /// </summary>
        public static List<float> Resample(IList<StatsData> rows, FieldInfo fieldInfo, int gridTicks, int lastIndex) {
            var records = new List<float>(Math.Max(1, lastIndex + 1));
            int cursor = 0;
            float currentValue = 0f;

            for (int i = 0; i <= lastIndex; i++) {
                int gridTick = i * gridTicks;

                // Rows arrive ordered by tick, so a single forward pass is enough.
                while (cursor < rows.Count && rows[cursor].tick <= gridTick) {
                    currentValue = PerColonist(rows[cursor], fieldInfo);
                    cursor++;
                }

                records.Add(currentValue);
            }

            return records;
        }
    }
}
