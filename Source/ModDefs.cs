using RimWorld;

namespace RimStats {
    /// <summary>
    /// Vanilla samples recorders through this worker; RimStats fills its records from the
    /// database instead, and <see cref="Patch_HistoryAutoRecorder_Tick"/> stops the sampling
    /// altogether. The 0 is never actually recorded.
    /// </summary>
    public class HistoryAutoRecorderWorker_Manual : HistoryAutoRecorderWorker {
        public override float PullRecord() => 0f;
    }

    public class RimStats_HistoryAutoRecorderDef : HistoryAutoRecorderDef {
        /// <summary>Name of the <see cref="StatsData"/> field this curve plots.</summary>
        public string dataFieldName;

        /// <summary>
        /// Divide the value by the colonist count recorded alongside it. Suits wealth,
        /// which is only meaningful relative to how many people it supports; headcounts,
        /// percentages and stockpiles are plotted as-is.
        /// </summary>
        public bool perColonist = false;
    }
}
