using Verse;
using System.Linq;
using RimWorld.Planet;
using System.Collections.Generic;
using RimWorld;
using System.Reflection;
using System;

namespace RimStats {
    /// <summary>
    /// Mirrors the Stats table into RimWorld's history graphs.
    ///
    /// The group itself is created by vanilla from <c>RimStats_WealthPerColonistGroup</c>
    /// and its <c>historyAutoRecorderDefs</c> list; this component only owns the contents
    /// of each recorder's <c>records</c> list. Vanilla's per-tick sampling of those
    /// recorders is suppressed by <see cref="Patch_HistoryAutoRecorder_Tick"/>.
    /// </summary>
    public class UIWorldComponent : WorldComponent {
        private const string GroupDefName = "RimStats_WealthPerColonistGroup";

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

            var groupDef = DefDatabase<HistoryAutoRecorderGroupDef>.GetNamed(GroupDefName, false);
            if (groupDef != null && !groupDef.label.NullOrEmpty()) {
                groupDef.label = groupDef.label.Translate();
                // Def.LabelCap memoizes the first value it sees, and the graph legend reads
                // LabelCap - without this the raw key could stay cached for the session.
                groupDef.ClearCachedData();
            }

            foreach (var recDef in RecorderDefs()) {
                if (recDef.label.NullOrEmpty()) continue;

                recDef.label = recDef.label.Translate();
                recDef.ClearCachedData();
            }

            labelsTranslated = true;
        }

        private static IEnumerable<RimStats_HistoryAutoRecorderDef> RecorderDefs()
        {
            return DefDatabase<HistoryAutoRecorderDef>.AllDefsListForReading
                    .OfType<RimStats_HistoryAutoRecorderDef>();
        }

        public void UpdateGraphs()
        {
            if (!RimStatsUtility.WorldReady) return;

            var group = Current.Game?.history?.Groups()?.FirstOrDefault(x => x.def?.defName == GroupDefName);
            if (group == null) return;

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

            foreach (var recorder in group.recorders) {
                if (!(recorder.def is RimStats_HistoryAutoRecorderDef def)) continue;

                if (def.dataFieldName.NullOrEmpty()) {
                    Log.Error($"{RimStatsMod.Prefix} {def.defName} has no dataFieldName set!");
                    continue;
                }

                FieldInfo fieldInfo = typeof(StatsData).GetField(def.dataFieldName);

                if (fieldInfo == null) {
                    Log.Error($"{RimStatsMod.Prefix} The field {def.dataFieldName} not found in StatsData!");
                    continue;
                }

                // Keep the def in sync with the grid the records were built on; this is
                // what DrawGraph and GetMaxDay use to place points on the day axis.
                def.recordTicksFrequency = gridTicks;

                recorder.records.Clear();
                recorder.records.AddRange(HistorySampling.Resample(data, fieldInfo, gridTicks, lastIndex));
            }
        }

        public override void WorldComponentTick()
        {
            base.WorldComponentTick();
            if (Find.TickManager.TicksGame % RefreshIntervalTicks == 0) UpdateGraphs();
        }
    }
}
