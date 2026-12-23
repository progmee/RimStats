using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using Xunit;

namespace RimStats.Tests {
    /// <summary>
    /// Exercises the generated SQL against a real in-memory SQLite database, so the
    /// reflection-built CREATE/INSERT/ALTER statements are checked by the same engine the
    /// mod ships rather than by string comparison alone.
    /// </summary>
    public class SqliteRoundTripTests : IDisposable {
        private readonly SqliteConnection connection;

        public SqliteRoundTripTests() {
            connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
        }

        public void Dispose() => connection.Dispose();

        private void Execute(string sql) {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private void Insert(string tableName, BaseData data) {
            Dictionary<string, object> dict = data.ToDictionary();

            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = SqlMapping.BuildInsertStatement(tableName, dict.Keys);
            foreach (var entry in dict) {
                command.Parameters.AddWithValue(SqlMapping.ParameterName(entry.Key), entry.Value ?? DBNull.Value);
            }

            command.ExecuteNonQuery();
        }

        private List<T> SelectBySeed<T>(string tableName, int randSeed) where T : BaseData, new() {
            var rows = new List<T>();

            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {tableName} WHERE randSeed = @seed ORDER BY tick ASC";
            command.Parameters.AddWithValue("@seed", randSeed);

            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read()) rows.Add(SqlMapping.MapRowToType<T>(reader));

            return rows;
        }

        private List<string> ColumnsOf(string tableName) {
            var columns = new List<string>();

            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info({tableName})";

            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(reader.GetOrdinal("name")));

            return columns;
        }

        private static StatsData Stats(int tick, int randSeed = 7) {
            return new StatsData {
                randSeed = randSeed,
                tick = tick,
                factionName = "Colony",
                wealth = 1234.5f,
                wealthItems = 200.25f,
                wealthBuildings = 1034.25f,
                colonists = 5,
                timestamp = "2026-12-23 10:00:00",
                prisoners = 2,
                animals = 4,
                averageMood = 78.5f,
                silver = 900,
                threatPoints = 412.5f
            };
        }

        [Fact]
        public void StatsRowSurvivesAFullWriteReadCycle() {
            Execute(SqlMapping.BuildCreateTableStatement("Stats", typeof(StatsData)));
            StatsData expected = Stats(60000);

            Insert("Stats", expected);
            List<StatsData> rows = SelectBySeed<StatsData>("Stats", expected.randSeed);

            StatsData actual = Assert.Single(rows);
            Assert.Equal(expected.randSeed, actual.randSeed);
            Assert.Equal(expected.tick, actual.tick);
            Assert.Equal(expected.factionName, actual.factionName);
            Assert.Equal(expected.wealth, actual.wealth, 3);
            Assert.Equal(expected.wealthItems, actual.wealthItems, 3);
            Assert.Equal(expected.wealthBuildings, actual.wealthBuildings, 3);
            Assert.Equal(expected.colonists, actual.colonists);
            Assert.Equal(expected.timestamp, actual.timestamp);
            Assert.Equal(expected.prisoners, actual.prisoners);
            Assert.Equal(expected.animals, actual.animals);
            Assert.Equal(expected.averageMood, actual.averageMood, 3);
            Assert.Equal(expected.silver, actual.silver);
            Assert.Equal(expected.threatPoints, actual.threatPoints, 3);
        }

        [Fact]
        public void EventRowSurvivesAFullWriteReadCycle() {
            Execute(SqlMapping.BuildCreateTableStatement("Events", typeof(EventData)));
            var expected = new EventData(7, 60000, "Raid", "Critical", "Raid: Pirates", "Power: 500 points.");

            Insert("Events", expected);
            List<EventData> rows = SelectBySeed<EventData>("Events", expected.randSeed);

            EventData actual = Assert.Single(rows);
            Assert.Equal(expected.eventType, actual.eventType);
            Assert.Equal(expected.importance, actual.importance);
            Assert.Equal(expected.eventLabel, actual.eventLabel);
            Assert.Equal(expected.details, actual.details);
        }

        [Fact]
        public void RowsAreScopedToTheirWorldSeed() {
            Execute(SqlMapping.BuildCreateTableStatement("Stats", typeof(StatsData)));

            Insert("Stats", Stats(60000, randSeed: 111));
            Insert("Stats", Stats(60000, randSeed: 222));

            Assert.Single(SelectBySeed<StatsData>("Stats", 111));
            Assert.Single(SelectBySeed<StatsData>("Stats", 222));
            Assert.Empty(SelectBySeed<StatsData>("Stats", 333));
        }

        [Fact]
        public void RowsComeBackOrderedByTick() {
            Execute(SqlMapping.BuildCreateTableStatement("Stats", typeof(StatsData)));

            Insert("Stats", Stats(180000));
            Insert("Stats", Stats(60000));
            Insert("Stats", Stats(120000));

            List<StatsData> rows = SelectBySeed<StatsData>("Stats", 7);

            Assert.Equal(new[] { 60000, 120000, 180000 }, rows.ConvertAll(r => r.tick));
        }

        [Fact]
        public void CreateTableIsIdempotent() {
            string sql = SqlMapping.BuildCreateTableStatement("Stats", typeof(StatsData));

            Execute(sql);
            Insert("Stats", Stats(60000));
            Execute(sql);

            Assert.Single(SelectBySeed<StatsData>("Stats", 7));
        }

        [Fact]
        public void TableFromAnOlderVersionIsMigratedAndItsRowsStillLoad() {
            // A table created before wealthItems/wealthBuildings existed. CREATE TABLE IF NOT
            // EXISTS will not touch it, so without migration every later INSERT fails with
            // "no such column" - this is the regression this test exists for.
            Execute(@"CREATE TABLE Stats (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        randSeed INTEGER, tick INTEGER, factionName TEXT,
                        wealth REAL, colonists INTEGER, timestamp TEXT)");
            Execute("INSERT INTO Stats (randSeed, tick, factionName, wealth, colonists, timestamp) " +
                    "VALUES (7, 60000, 'Colony', 900.0, 3, '2026-01-01 00:00:00')");

            List<string> before = ColumnsOf("Stats");
            Assert.DoesNotContain("wealthItems", before);

            List<string> statements = SqlMapping.BuildAddColumnStatements("Stats", typeof(StatsData), before);
            Assert.NotEmpty(statements);
            foreach (string statement in statements) Execute(statement);

            // New rows now insert cleanly...
            Insert("Stats", Stats(120000));

            // ...and the pre-migration row still loads, with defaults for what it lacks.
            List<StatsData> rows = SelectBySeed<StatsData>("Stats", 7);
            Assert.Equal(2, rows.Count);

            StatsData legacy = rows[0];
            Assert.Equal(60000, legacy.tick);
            Assert.Equal(900f, legacy.wealth, 3);
            Assert.Equal(0f, legacy.wealthItems);
            Assert.Equal(0f, legacy.wealthBuildings);

            Assert.Equal(200.25f, rows[1].wealthItems, 3);
        }

        [Fact]
        public void MigrationIsSafeToRunTwice() {
            Execute(SqlMapping.BuildCreateTableStatement("Stats", typeof(StatsData)));

            Assert.Empty(SqlMapping.BuildAddColumnStatements("Stats", typeof(StatsData), ColumnsOf("Stats")));
        }

        [Fact]
        public void TextValuesWithQuotesAreParameterisedNotInterpolated() {
            Execute(SqlMapping.BuildCreateTableStatement("Events", typeof(EventData)));
            var hostile = new EventData(7, 60000, "Trade", "Medium",
                "Deal: Bob's trader", "'); DROP TABLE Events; --");

            Insert("Events", hostile);
            List<EventData> rows = SelectBySeed<EventData>("Events", 7);

            EventData actual = Assert.Single(rows);
            Assert.Equal("Deal: Bob's trader", actual.eventLabel);
            Assert.Equal("'); DROP TABLE Events; --", actual.details);
        }
    }
}
