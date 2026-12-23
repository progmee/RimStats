using HarmonyLib;
using RimWorld;

namespace RimStats {
    /// <summary>
    /// Vanilla samples every recorder once per <c>def.recordTicksFrequency</c> ticks and
    /// appends <c>Worker.PullRecord()</c> to its records. RimStats' recorders are filled
    /// from the database by <see cref="UIWorldComponent.UpdateGraphs"/> instead, so letting
    /// vanilla tick them would interleave the worker's placeholder 0 values between our
    /// rebuilds and shift every later point onto the wrong day.
    ///
    /// Skipping the tick also avoids vanilla's <c>records.Add(records.Last())</c> branch,
    /// which throws on an empty record list when there is no player home map.
    /// </summary>
    [HarmonyPatch(typeof(HistoryAutoRecorder), nameof(HistoryAutoRecorder.Tick))]
    public static class Patch_HistoryAutoRecorder_Tick {
        public static bool Prefix(HistoryAutoRecorder __instance) {
            return !(__instance?.def is RimStats_HistoryAutoRecorderDef);
        }
    }
}
