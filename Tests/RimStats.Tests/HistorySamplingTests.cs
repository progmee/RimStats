using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace RimStats.Tests {
    /// <summary>
    /// HistoryAutoRecorderGroup.DrawGraph plots record i at day
    /// <c>i * def.recordTicksFrequency / 60000</c>, so the record index *is* the time axis.
    /// These tests pin that contract: whatever the recording interval, a row must end up
    /// on the day it was actually recorded.
    /// </summary>
    public class HistorySamplingTests {
        private const int MaxRecords = 10000;

        private static readonly FieldInfo Wealth = typeof(StatsData).GetField(nameof(StatsData.wealth));

        private static StatsData Row(int tick, float wealth, int colonists = 1) {
            return new StatsData(
                randSeed: 42,
                tick: tick,
                factionName: "Test",
                wealth: wealth,
                wealthItems: 0f,
                wealthBuildings: 0f,
                colonists: colonists,
                timestamp: "2026-01-01 00:00:00");
        }

        /// <summary>Day the graph will draw sample <paramref name="index"/> at.</summary>
        private static float GraphDay(int index, int gridTicks) {
            return (float) index * gridTicks / HistorySampling.TicksPerDay;
        }

        [Theory]
        [InlineData(0.1f)]
        [InlineData(0.25f)]
        [InlineData(0.5f)]
        [InlineData(1.0f)]
        [InlineData(2.5f)]
        [InlineData(5.0f)]
        public void EveryRowIsPlottedOnTheDayItWasRecorded(float intervalDays) {
            int step = (int) (intervalDays * HistorySampling.TicksPerDay);
            var rows = Enumerable.Range(1, 40).Select(k => Row(step * k, 100f + k)).ToList();
            int currentTick = rows[rows.Count - 1].tick;

            int gridTicks = HistorySampling.ResolveGridTicks(currentTick, intervalDays, MaxRecords, out int lastIndex);
            List<float> records = HistorySampling.Resample(rows, Wealth, gridTicks, lastIndex);

            foreach (StatsData row in rows) {
                int index = records.IndexOf(row.wealth);
                Assert.True(index >= 0, $"value {row.wealth} from tick {row.tick} never made it into the records");
                Assert.Equal((float) row.tick / HistorySampling.TicksPerDay, GraphDay(index, gridTicks), 4);
            }
        }

        [Fact]
        public void SamplesBeforeTheFirstRowStayAtZeroSoDayZeroStaysAnchored() {
            var rows = new List<StatsData> { Row(3 * HistorySampling.TicksPerDay, 500f) };

            int gridTicks = HistorySampling.ResolveGridTicks(3 * HistorySampling.TicksPerDay, 1f, MaxRecords, out int lastIndex);
            List<float> records = HistorySampling.Resample(rows, Wealth, gridTicks, lastIndex);

            Assert.Equal(new[] { 0f, 0f, 0f, 500f }, records);
        }

        [Fact]
        public void GapsBetweenRowsHoldTheLastKnownValue() {
            var rows = new List<StatsData> {
                Row(HistorySampling.TicksPerDay, 100f),
                Row(4 * HistorySampling.TicksPerDay, 400f)
            };

            int gridTicks = HistorySampling.ResolveGridTicks(5 * HistorySampling.TicksPerDay, 1f, MaxRecords, out int lastIndex);
            List<float> records = HistorySampling.Resample(rows, Wealth, gridTicks, lastIndex);

            Assert.Equal(new[] { 0f, 100f, 100f, 100f, 400f, 400f }, records);
        }

        [Fact]
        public void RowsAfterTheCurrentTickAreIgnored() {
            // Reloading an earlier save leaves rows from the abandoned future in the table;
            // plotting them would draw a colony that does not exist yet.
            var rows = new List<StatsData> {
                Row(HistorySampling.TicksPerDay, 100f),
                Row(2 * HistorySampling.TicksPerDay, 200f),
                Row(9 * HistorySampling.TicksPerDay, 999f)
            };

            int gridTicks = HistorySampling.ResolveGridTicks(2 * HistorySampling.TicksPerDay, 1f, MaxRecords, out int lastIndex);
            List<float> records = HistorySampling.Resample(rows, Wealth, gridTicks, lastIndex);

            Assert.Equal(new[] { 0f, 100f, 200f }, records);
            Assert.DoesNotContain(999f, records);
        }

        [Fact]
        public void LongGameCoarsensTheGridInsteadOfExceedingTheRecordCap() {
            int currentTick = 2000 * HistorySampling.TicksPerDay;

            int gridTicks = HistorySampling.ResolveGridTicks(currentTick, 0.1f, MaxRecords, out int lastIndex);

            Assert.True(lastIndex <= MaxRecords + 1, $"{lastIndex} samples blows past the cap");
            // Coarsening must not distort the axis: the last sample still lands on today.
            Assert.Equal((float) currentTick / HistorySampling.TicksPerDay, GraphDay(lastIndex, gridTicks), 1);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(0.000001f)]
        public void NonPositiveIntervalStillYieldsAUsableGrid(float intervalDays) {
            // StatsWorldComponent takes TicksGame % gridTicks; a 0 here used to throw
            // DivideByZeroException on every single tick.
            int gridTicks = HistorySampling.ResolveGridTicks(HistorySampling.TicksPerDay, intervalDays, MaxRecords, out _);

            Assert.True(gridTicks >= 1);
        }

        [Fact]
        public void FreshGameProducesASingleSample() {
            var rows = new List<StatsData> { Row(0, 50f) };

            int gridTicks = HistorySampling.ResolveGridTicks(0, 1f, MaxRecords, out int lastIndex);
            List<float> records = HistorySampling.Resample(rows, Wealth, gridTicks, lastIndex);

            Assert.Equal(new[] { 50f }, records);
        }

        [Fact]
        public void ValuesAreNormalisedByColonistCount() {
            Assert.Equal(250f, HistorySampling.PerColonist(Row(0, 1000f, colonists: 4), Wealth));
        }

        [Fact]
        public void WipedColonyDoesNotDivideByZero() {
            Assert.Equal(0f, HistorySampling.PerColonist(Row(0, 1000f, colonists: 0), Wealth));
        }
    }
}
