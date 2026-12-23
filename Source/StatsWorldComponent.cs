using RimWorld.Planet;
using Verse;
using System;
using System.Collections.Generic;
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

            StatsData statsData = new StatsData {
                randSeed = RimStatsUtility.WorldSeed,
                tick = RimStatsUtility.CurrentTick,
                factionName = Faction.OfPlayer.Name,
                timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };

            CollectWealth(map, statsData);
            CollectPopulation(map, statsData);
            CollectResources(map, statsData);
            CollectThreat(map, statsData);

            if (DatabaseManager.InsertData(statsData) && RimStatsMod.settings.logEnabled) {
                Log.Message($"{RimStatsMod.Prefix} Stats data successfully registered");
            }
        }

        private static void CollectWealth(Map map, StatsData data) {
            WealthWatcher wealth = map.wealthWatcher;
            if (wealth == null) return;

            data.wealth = wealth.WealthTotal;
            data.wealthItems = wealth.WealthItems;
            data.wealthBuildings = wealth.WealthBuildings;
            data.wealthPawns = wealth.WealthPawns;
            data.wealthFloors = wealth.WealthFloorsOnly;
        }

        /// <summary>
        /// Headcounts plus the averages that need a pass over the colonists anyway.
        /// Mood and health are stored as percentages so they read sensibly on a graph.
        /// </summary>
        private static void CollectPopulation(Map map, StatsData data) {
            MapPawns pawns = map.mapPawns;
            if (pawns == null) return;

            data.colonists = pawns.ColonistCount;
            data.prisoners = pawns.PrisonersOfColonyCount;
            data.animals = pawns.ColonyAnimals?.Count ?? 0;

            List<Pawn> freeColonists = pawns.FreeColonists;
            if (freeColonists == null) return;

            float moodSum = 0f, healthSum = 0f;
            int moodCount = 0, healthCount = 0;

            foreach (Pawn pawn in freeColonists) {
                if (pawn == null) continue;

                if (pawn.health?.Downed ?? false) data.downedColonists++;

                Need_Mood mood = pawn.needs?.mood;
                if (mood != null) {
                    moodSum += mood.CurLevelPercentage;
                    moodCount++;
                }

                var summaryHealth = pawn.health?.summaryHealth;
                if (summaryHealth != null) {
                    healthSum += summaryHealth.SummaryHealthPercent;
                    healthCount++;
                }
            }

            data.averageMood = moodCount > 0 ? moodSum / moodCount * 100f : 0f;
            data.averageHealth = healthCount > 0 ? healthSum / healthCount * 100f : 0f;
        }

        private static void CollectResources(Map map, StatsData data) {
            ResourceCounter resources = map.resourceCounter;
            if (resources == null) return;

            data.silver = resources.Silver;
            data.steel = resources.GetCount(ThingDefOf.Steel);
            data.components = resources.GetCount(ThingDefOf.ComponentIndustrial);
            data.medicine = resources.GetCount(ThingDefOf.MedicineHerbal)
                          + resources.GetCount(ThingDefOf.MedicineIndustrial);
            data.foodNutrition = resources.TotalHumanEdibleNutrition;
        }

        /// <summary>
        /// What the storyteller currently rates the colony at. It climbs with wealth and
        /// population, so it is the number that actually predicts the next raid.
        /// </summary>
        private static void CollectThreat(Map map, StatsData data) {
            try {
                data.threatPoints = StorytellerUtility.DefaultThreatPointsNow(map);
            }
            catch (Exception exception) {
                // A single stat lookup must not take down the whole recording pass.
                if (RimStatsMod.settings.logEnabled)
                    Log.Warning($"{RimStatsMod.Prefix} Could not read threat points: {exception.Message}");
            }
        }
    }
}
