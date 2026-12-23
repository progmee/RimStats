using System.Collections.Generic;
using System.Reflection;

namespace RimStats {
    /// <summary>
    /// Base for anything persisted. Public instance fields are the columns: the schema,
    /// the INSERT and the read-back are all generated from them by <see cref="SqlMapping"/>,
    /// so adding a field here is all that is needed to record one more value.
    ///
    /// Fields are deliberately writable and every type keeps a parameterless constructor -
    /// that is what lets the mapper fill a row without a constructor whose parameter list
    /// has to be kept in step with the column list.
    /// </summary>
    public abstract class BaseData {
        public int randSeed;
        public int tick;

        protected BaseData() {}

        protected BaseData(int randSeed, int tick) {
            this.randSeed = randSeed;
            this.tick = tick;
        }

        public Dictionary<string, object> ToDictionary() {
            var dict = new Dictionary<string, object>();
            FieldInfo[] fields = GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);

            foreach (FieldInfo field in fields) {
                dict.Add(field.Name, field.GetValue(this));
            }

            return dict;
        }
    }

    public class EventData : BaseData {
        public string eventType;
        public string eventLabel;
        public string importance;
        public string details;

        public EventData() {}

        public EventData(int randSeed, int tick, string eventType, string importance, string eventLabel, string details) : base(randSeed, tick) {
            this.eventLabel = eventLabel;
            this.eventType = eventType;
            this.importance = importance;
            this.details = details;
        }
    }

    /// <summary>
    /// One snapshot of the colony. Every field here can be graphed: point a
    /// <c>RimStats_HistoryAutoRecorderDef</c> at it through <c>dataFieldName</c>.
    /// </summary>
    public class StatsData : BaseData {
        public string factionName;
        public string timestamp;

        // Wealth, as reported by the map's WealthWatcher.
        public float wealth;
        public float wealthItems;
        public float wealthBuildings;
        public float wealthPawns;
        public float wealthFloors;

        // Population.
        public int colonists;
        public int prisoners;
        public int animals;
        public int downedColonists;

        // Colony condition, averaged over free colonists, in percent.
        public float averageMood;
        public float averageHealth;

        // Stockpiles.
        public int silver;
        public int steel;
        public int components;
        public int medicine;
        public float foodNutrition;

        // What the storyteller currently considers the colony worth throwing at.
        public float threatPoints;

        public StatsData() {}
    }
}
