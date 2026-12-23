using System;
using System.Collections.Generic;
using System.Data;
using System.Reflection;

namespace RimStats {
    /// <summary>
    /// Translation between <see cref="BaseData"/> types and SQL, kept free of any
    /// RimWorld or Unity dependency so it can be exercised outside the game.
    /// <see cref="DatabaseManager"/> owns the connections; this class owns the shapes.
    /// </summary>
    public static class SqlMapping {
        public const string IdColumnDefinition = "id INTEGER PRIMARY KEY AUTOINCREMENT";

        /// <summary>Fields of <paramref name="dataType"/> that become table columns.</summary>
        public static FieldInfo[] ColumnFields(Type dataType) {
            return dataType.GetFields(BindingFlags.Public | BindingFlags.Instance);
        }

        public static string GetSqlType(Type t) {
            if (t == typeof(int) || t == typeof(long)) return "INTEGER";
            if (t == typeof(float) || t == typeof(double)) return "REAL";
            return "TEXT";
        }

        /// <summary>Column list for a CREATE TABLE statement, autoincrement id first.</summary>
        public static List<string> BuildColumnDefinitions(Type dataType) {
            List<string> columns = new List<string> { IdColumnDefinition };

            foreach (FieldInfo field in ColumnFields(dataType)) {
                columns.Add($"{field.Name} {GetSqlType(field.FieldType)}");
            }

            return columns;
        }

        public static string BuildCreateTableStatement(string tableName, Type dataType) {
            return $"CREATE TABLE IF NOT EXISTS {tableName} ({string.Join(", ", BuildColumnDefinitions(dataType))})";
        }

        /// <summary>
        /// ALTER TABLE statements for every field missing from <paramref name="existingColumns"/>.
        /// A table created by an earlier version keeps its old schema, because
        /// CREATE TABLE IF NOT EXISTS does not touch a table that already exists.
        /// </summary>
        public static List<string> BuildAddColumnStatements(string tableName, Type dataType, ICollection<string> existingColumns) {
            var statements = new List<string>();
            var present = new HashSet<string>(existingColumns, StringComparer.OrdinalIgnoreCase);

            foreach (FieldInfo field in ColumnFields(dataType)) {
                if (present.Contains(field.Name)) continue;

                statements.Add($"ALTER TABLE {tableName} ADD COLUMN {field.Name} {GetSqlType(field.FieldType)}");
            }

            return statements;
        }

        /// <summary>Parameter placeholder for a column, matching what INSERT binds.</summary>
        public static string ParameterName(string columnName) => "$" + columnName;

        public static string BuildInsertStatement(string tableName, ICollection<string> columnNames) {
            var placeholders = new List<string>(columnNames.Count);
            foreach (string column in columnNames) placeholders.Add(ParameterName(column));

            return $"INSERT INTO {tableName} ({string.Join(", ", columnNames)}) VALUES ({string.Join(", ", placeholders)})";
        }

        /// <summary>
        /// Column index for <paramref name="columnName"/>, or -1 when the row has no such
        /// column. <c>IDataReader.GetOrdinal</c> throws on an unknown name rather than
        /// returning -1, which would break reading a table written by an older version.
        /// </summary>
        public static int FindOrdinal(IDataReader reader, string columnName) {
            for (int i = 0; i < reader.FieldCount; i++) {
                if (string.Equals(reader.GetName(i), columnName, StringComparison.OrdinalIgnoreCase)) return i;
            }

            return -1;
        }

        /// <summary>
        /// Rebuilds a row by matching constructor parameter names to column names.
        /// Columns that are absent or NULL fall back to the parameter type's default,
        /// so rows written before a field existed still load.
        /// </summary>
        public static T MapRowToType<T>(IDataReader reader) where T : BaseData {
            var constructor = typeof(T).GetConstructors(BindingFlags.Public | BindingFlags.Instance)[0];

            var parametersInfo = constructor.GetParameters();
            object[] constructorArgs = new object[parametersInfo.Length];

            for (int i = 0; i < parametersInfo.Length; i++) {
                Type parameterType = parametersInfo[i].ParameterType;
                int ordinal = FindOrdinal(reader, parametersInfo[i].Name);

                if (ordinal >= 0 && !reader.IsDBNull(ordinal)) {
                    object rawValue = reader.GetValue(ordinal);
                    constructorArgs[i] = Convert.ChangeType(rawValue, parameterType);
                } else {
                    constructorArgs[i] = parameterType.IsValueType
                                        ? Activator.CreateInstance(parameterType)
                                        : null;
                }
            }

            return (T)constructor.Invoke(constructorArgs);
        }
    }
}
