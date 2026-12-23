using Microsoft.Data.Sqlite;
using Verse;
using System;
using System.IO;
using System.Runtime.InteropServices;
using SQLitePCL;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Data;

namespace RimStats {
    [StaticConstructorOnStartup]
    public static class DatabaseManager {
        public static readonly string directory = Path.Combine(GenFilePaths.ConfigFolderPath, "RimStats");
        public static readonly string path = Path.Combine(directory, "Data.db");
        public static readonly string connectionString;
        
        /// <summary>Guards against loading the same native binary more than once.</summary>
        private static bool binariesBound;

        private static readonly Dictionary<Type, string> tableRegistry = new Dictionary<Type, string> {
            {typeof(EventData), "Events"},
            {typeof(StatsData), "Stats"}
        };

        static DatabaseManager() {
            // Ensure the configuration directory exists
            if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);

            // Configure SQLite connection string with shared cache for performance
            SqliteConnectionStringBuilder builder = new SqliteConnectionStringBuilder {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared
            };

            connectionString = builder.ConnectionString;

            try {
                // Initialize() binds the native library itself - calling BindBinaries()
                // here as well would dlopen/LoadLibrary the same binary twice.
                Initialize();
            }
            catch (Exception exception) {
                Log.Error($"{RimStatsMod.Prefix} Database init failed: {exception.Message}");
            }
        }

        public static void Initialize() {
            try {
                BindBinaries();

                InitializeTable<EventData>();
                InitializeTable<StatsData>();

                if (RimStatsMod.settings.logEnabled) 
                    Log.Message($"{RimStatsMod.Prefix} Database successfully initialized");
            }
            catch (Exception exception) {
                Log.Error($"{RimStatsMod.Prefix} Error while initializing the database: {exception.Message}");
            }
        }

        public static void InitializeTable<T>() where T : BaseData {
            using (SqliteConnection connection = new SqliteConnection(connectionString)) {
                connection.Open();

                string tableName = tableRegistry[typeof(T)];

                using (SqliteCommand command = connection.CreateCommand()) {
                    command.CommandText = SqlMapping.BuildCreateTableStatement(tableName, typeof(T));
                    command.ExecuteNonQuery();
                }

                // CREATE TABLE IF NOT EXISTS keeps an older schema as-is, so a table created
                // by a previous version is missing any column added since. Add them in place,
                // otherwise every INSERT fails with "no such column".
                MigrateTable<T>(connection, tableName);
            }
        }

        /// <summary>
        /// Adds columns that exist on <typeparamref name="T"/> but not yet in the table.
        /// Existing rows get NULL for them, which
        /// <see cref="SqlMapping.MapRowToType{T}"/> handles.
        /// </summary>
        private static void MigrateTable<T>(SqliteConnection connection, string tableName) where T : BaseData {
            var existing = new List<string>();

            using (SqliteCommand command = connection.CreateCommand()) {
                command.CommandText = $"PRAGMA table_info({tableName})";
                using (var reader = command.ExecuteReader()) {
                    while (reader.Read()) existing.Add(reader.GetString(reader.GetOrdinal("name")));
                }
            }

            foreach (string statement in SqlMapping.BuildAddColumnStatements(tableName, typeof(T), existing)) {
                using (SqliteCommand command = connection.CreateCommand()) {
                    command.CommandText = statement;
                    command.ExecuteNonQuery();
                }

                if (RimStatsMod.settings.logEnabled)
                    Log.Message($"{RimStatsMod.Prefix} Schema migration on {tableName}: {statement}");
            }
        }

        public static List<T> ExtractData<T>(int randSeed) where T : BaseData, new() {
            List<T> dataList = new List<T>();
            
            if (!tableRegistry.TryGetValue(typeof(T), out string tableName)) {
                Log.Error($"{RimStatsMod.Prefix} Type {typeof(T).Name} is not registered in tableRegistry.");
                return dataList;
            }

            // Reads happen during world load (UIWorldComponent.FinalizeInit); an escaping
            // exception there would abort loading the save, so failures are logged instead.
            try {
                using (SqliteConnection connection = new SqliteConnection(connectionString)) {
                    connection.Open();

                    using (SqliteCommand command = connection.CreateCommand()) {
                        command.CommandText = $"SELECT * FROM {tableName} WHERE randSeed = @seed ORDER BY tick ASC";
                        command.Parameters.AddWithValue("@seed", randSeed);

                        using (var reader = command.ExecuteReader()) {
                            while (reader.Read()) {
                                T item = SqlMapping.MapRowToType<T>(reader);
                                dataList.Add(item);
                            }
                        }
                    }
                }
            }
            catch (Exception exception) {
                Log.Error($"{RimStatsMod.Prefix} Error reading from {tableName}. {exception.Message}");
            }

            return dataList;
        }



        public static bool InsertData<T>(T data) where T : BaseData {
            if (data == null) return false;

            // Resolve against the runtime type so a value passed as its base type still
            // lands in the right table instead of throwing a KeyNotFoundException.
            if (!tableRegistry.TryGetValue(data.GetType(), out string tableName)) {
                Log.Error($"{RimStatsMod.Prefix} Type {data.GetType().Name} is not registered in tableRegistry.");
                return false;
            }

            bool success = false;
            try {
                // Create directory if it doesn't exist
                if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);

                using (SqliteConnection connection = new SqliteConnection(connectionString)) {
                    connection.Open();

                    using (SqliteCommand command = connection.CreateCommand()) {
                        Dictionary<string, object> dataDict = data.ToDictionary();

                        command.CommandText = SqlMapping.BuildInsertStatement(tableName, dataDict.Keys);

                        // Anti-SQL injection
                        foreach (var entry in dataDict) {
                            command.Parameters.AddWithValue(SqlMapping.ParameterName(entry.Key), entry.Value ?? DBNull.Value);
                        }

                        command.ExecuteNonQuery();
                        success = true;
                    }
                }
            }
            catch (Exception exception) {
                Log.Error($"{RimStatsMod.Prefix} Error inserting into {tableName}. {exception.Message}");
            }

            return success;
        }


        /// <summary>
        /// Binds the appropriate native SQLite library based on the detected operating system.
        /// </summary>
        private static void BindBinaries() {
            if (binariesBound) return;

            // Derived from the mod id instead of a hardcoded literal, so renaming the
            // packageId cannot silently disable the whole database layer.
            ModMetaData mod = ModLister.GetModWithIdentifier(RimStatsMod.Id.ToLower());
            if (mod == null) {
                Log.Error($"{RimStatsMod.Prefix} Mod '{RimStatsMod.Id}' not found by ModLister; SQLite cannot be initialized");
                return;
            }

            string binPath = Path.Combine(mod.RootDir.ToString(), "Bin");

            // 1. Determine the library name based on the platform
            string fileName = "";
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) 
                fileName = "e_sqlite3.dll";
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) 
                fileName = "libe_sqlite3.so";
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) 
                fileName = "libe_sqlite3.dylib";

            string fullPath = Path.Combine(binPath, fileName);

            // 2. Load the native library manually BEFORE any SQLitePCL interaction
            if (File.Exists(fullPath)) {
                NativeLibraryLoader.Load(fullPath);
            } else {
                Log.Error($"{RimStatsMod.Prefix} SQLite binary NOT FOUND at: {fullPath}");
                return; // Stop here, database will not work without the binary
            }

            // 3. Set the provider explicitly to use the library we just loaded
            // This tells SQLitePCL: "Don't search for it, I already loaded it into memory"
            raw.SetProvider(new SQLite3Provider_e_sqlite3());


            // 4. Batteries_V2.Init() is often not needed if you set the provider manually,
            // but if you must call it, do it AFTER setting the provider.
            // If you still get errors, try COMMENTING OUT the line below.
            try {
                Batteries_V2.Init();
            } catch {
                // Sometimes Init() fails because it tries to re-load what we already loaded
            }

            binariesBound = true;

            if (RimStatsMod.settings.logEnabled)
                Log.Message($"{RimStatsMod.Prefix} SQLite library successfully bound from: {binPath}");
        }
    }

    /// <summary>
    /// Helper class to load platform-specific native libraries dynamically.
    /// </summary>
    internal static class NativeLibraryLoader {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string libname);

        [DllImport("libdl.so.2", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr dlopen(string filename, int flags);

        // RTLD_NOW = 2, RTLD_GLOBAL = 256
        private const int RTLD_NOW = 2;
        private const int RTLD_GLOBAL = 256;

        public static void Load(string path) {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                LoadLibrary(path);
            } else {
                // Use dlopen for Linux and macOS
                dlopen(path, RTLD_NOW | RTLD_GLOBAL);
            }
        }
    }
}