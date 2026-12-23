using Verse;
using System.Linq;
using RimWorld.Planet;
using System.Collections.Generic;
using RimWorld;
using System.Reflection;

namespace RimStats {
    /// <summary>
    /// Mirrors the Stats table into RimWorld's history graphs.
    ///
    /// The groups themselves are created by vanilla from the
    /// <c>HistoryAutoRecorderGroupDef</c>s and their <c>historyAutoRecorderDefs</c> lists;
    /// this component only owns the contents of each recorder's <c>records</c> list.
    /// Vanilla's per-tick sampling of those recorders is suppressed by
    /// <see cref="Patch_HistoryAutoRecorder_Tick"/>.
    /// </summary>
    public class UIWorldComponent : WorldComponent {
        /// <summary>Every def RimStats owns is named with this prefix.</summary>
        private const string DefNamePrefix = "RimStats_";

        /// <summary>How often the graphs are rebuilt from the database.</summary>
        private const int RefreshIntervalTicks = 30000;

        /// <summary>
        /// Upper bound on points per curve. Only reached with a small recording interval
        /// in a very long game, where the grid is coarsened to stay inside it.
        /// </summary>
        private const int MaxRecords = 10000;

        /// <summary>
        /// Defs are global and outlive a loaded game, but their labels hold a translation
        /// key that has to be resolved in place. Without this guard, loading a second save
        /// in the same session would call Translate() on already translated text.
        /// </summary>
        private static bool labelsTranslated;

        /// <summary>Cache of StatsData fields, keyed by the def's dataFieldName.</summary>
        private static readonly Dictionary<string, FieldInfo> fieldCache = new Dictionary<string, FieldInfo>();

        public UIWorldComponent(World world) : base(world) {}

        public override void FinalizeInit(bool fromLoad)
        {
            base.FinalizeInit(fromLoad);

            TranslateLabels();
            UpdateGraphs();
        }

        private static void TranslateLabels()
        {
            if (labelsTranslated) return;

            foreach (var groupDef in DefDatabase<HistoryAutoRecorderGroupDef>.AllDefsListForReading) {
                if (groupDef.defName.StartsWith(DefNamePrefix)) Translate(groupDef);
            }

            foreach (var recDef in DefDatabase<HistoryAutoRecorderDef>.AllDefsListForReading.OfType<RimStats_HistoryAutoRecorderDef>()) {
                Translate(recDef);
            }

            labelsTranslated = true;
        }

        private static void Translate(Def def)
        {
            if (def.label.NullOrEmpty()) return;

            def.label = def.label.Translate();
            // Def.LabelCap memoizes the first value it sees, and the graph legend reads
            // LabelCap - without this the raw key could stay cached for the session.
            def.ClearCachedData();
        }

        public void UpdateGraphs()
        {
            if (!RimStatsUtility.WorldReady) return;

            List<HistoryAutoRecorderGroup> groups = Current.Game?.history?.Groups();
            if (groups == null) return;

            // Every recorder built from one of our defs, whichever group it ended up in.
            List<HistoryAutoRecorder> recorders = groups
                .SelectMany(g => g.recorders ?? new List<HistoryAutoRecorder>())
                .Where(r => r?.def is RimStats_HistoryAutoRecorderDef)
                .ToList();

            if (recorders.Count == 0) return;

            int worldSeed = RimStatsUtility.WorldSeed;
            List<StatsData> data = DatabaseManager.ExtractData<StatsData>(worldSeed);

            if (data == null || data.Count == 0) {
                if (RimStatsMod.settings.logEnabled) {
                    Log.Warning($"{RimStatsMod.Prefix} Data inside of data base were not found for this seed: {worldSeed}");
                }
                return;
            }

            // HistoryAutoRecorderGroup.DrawGraph plots record i at day
            // i * recordTicksFrequency / 60000, so records must sit on that exact grid or
            // the time axis lies. Rows are written on the configured interval, which the
            // player can change mid-game, so resample onto the grid rather than appending.
            int gridTicks = HistorySampling.ResolveGridTicks(
                RimStatsUtility.CurrentTick, RimStatsMod.settings.statsRegisterIntervalDays, MaxRecords, out int lastIndex);

            foreach (var recorder in recorders) {
                var def = (RimStats_HistoryAutoRecorderDef) recorder.def;

                FieldInfo fieldInfo = ResolveField(def);
                if (fieldInfo == null) continue;

                // Keep the def in sync with the grid the records were built on; this is
                // what DrawGraph and GetMaxDay use to place points on the day axis.
                def.recordTicksFrequency = gridTicks;

                recorder.records.Clear();
                recorder.records.AddRange(
                    HistorySampling.Resample(data, fieldInfo, def.perColonist, gridTicks, lastIndex));
            }
        }

        private static FieldInfo ResolveField(RimStats_HistoryAutoRecorderDef def)
        {
            if (def.dataFieldName.NullOrEmpty()) {
                Log.Error($"{RimStatsMod.Prefix} {def.defName} has no dataFieldName set!");
                return null;
            }

            if (fieldCache.TryGetValue(def.dataFieldName, out FieldInfo cached)) return cached;

            FieldInfo fieldInfo = typeof(StatsData).GetField(def.dataFieldName);
            if (fieldInfo == null) {
                Log.Error($"{RimStatsMod.Prefix} The field {def.dataFieldName} not found in StatsData!");
                return null;
            }

            fieldCache[def.dataFieldName] = fieldInfo;
            return fieldInfo;
        }

        public override void WorldComponentTick()
        {
            base.WorldComponentTick();
            if (Find.TickManager.TicksGame % RefreshIntervalTicks == 0) UpdateGraphs();
        }
    }
}
