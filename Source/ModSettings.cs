using System;
using Verse;

namespace RimStats {
    public class RimStatsSettings : ModSettings {
        public const float MinIntervalDays = 0.1f;
        public const float MaxIntervalDays = 5.0f;

        public float statsRegisterIntervalDays = 1f;
        public bool logEnabled = true;
        public bool registerEventsEnabled = true;
        public bool registerStatsEnabled = true;

        /// <summary>
        /// Key this setting was saved under before the typo was fixed. Still read on load
        /// so existing configs keep their value; new saves use the corrected key only.
        /// </summary>
        private const string LegacyRegisterStatsKey = "regiterStatsEnabled";

        public override void ExposeData()
        {
            base.ExposeData();

            Scribe_Values.Look(ref statsRegisterIntervalDays, "statsRegisterIntervalDays", 1f);
            Scribe_Values.Look(ref logEnabled, "logEnabled", true);
            Scribe_Values.Look(ref registerEventsEnabled, "registerEventsEnabled", true);
            Scribe_Values.Look(ref registerStatsEnabled, "registerStatsEnabled", true);

            if (Scribe.mode == LoadSaveMode.LoadingVars) {
                // Fall back to the misspelled key for configs written by older versions.
                // Defaults to whatever the correct key produced, so a config that already
                // has the new key is left untouched.
                bool legacyValue = registerStatsEnabled;
                Scribe_Values.Look(ref legacyValue, LegacyRegisterStatsKey, registerStatsEnabled);
                registerStatsEnabled = legacyValue;

                // A hand-edited or pre-slider config could hold 0, which used to make
                // StatsWorldComponent divide by zero every tick.
                statsRegisterIntervalDays = Math.Max(MinIntervalDays, statsRegisterIntervalDays);
            }
        }
    }
}
