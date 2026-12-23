using RimWorld.Planet;
using Verse;
using System;
using RimWorld;

namespace RimStats {
    public class StatsWorldComponent : WorldComponent {
        public StatsWorldComponent(World world) : base(world) {}

        public override void WorldComponentTick()
        {
            base.WorldComponentTick();

            // Max(1, ...) because a config file holding 0 days would make the modulo
            // below throw DivideByZeroException on every single tick.
            int intervalTicks = Math.Max(1, (int) (RimStatsMod.settings.statsRegisterIntervalDays * 60_000f));
            if (Find.TickManager.TicksGame % intervalTicks == 0) RegisterData();
        }

        private void RegisterData() {
            if (!RimStatsMod.settings.registerStatsEnabled) return;

            Map map = Find.AnyPlayerHomeMap;

            if (map == null) return;
            if (!RimStatsUtility.WorldReady) return;

            int randSeed = RimStatsUtility.WorldSeed;
            string factionName = Faction.OfPlayer.Name;
            float wealth = map.wealthWatcher.WealthTotal;
            float wealthBuildings = map.wealthWatcher.WealthBuildings;
            float wealthItems = map.wealthWatcher.WealthItems;
            int colonists = map.mapPawns.ColonistCount;
            int tick = RimStatsUtility.CurrentTick;
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            StatsData statsData = new StatsData(randSeed, tick, factionName, wealth, wealthItems, wealthBuildings, colonists, timestamp);

            if (DatabaseManager.InsertData(statsData) && RimStatsMod.settings.logEnabled) {
                Log.Message($"{RimStatsMod.Prefix} Stats data successfully registered");
            }
        }
    }
}