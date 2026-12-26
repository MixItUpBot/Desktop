using Microsoft.Data.Sqlite;
using MixItUp.Base.Util;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MixItUp.WPF.Services
{
    public partial class WindowsDatabaseService
    {
        private const string History = "SettingsBackupHistory";
        private const string InvalidHistory = "SELECT ID FROM SettingsBackupHistory WHERE NOT json_valid(SettingsJSON) LIMIT 1";

        public Task EnsureReadableHistory(string databaseFilePath) =>
            WithFileSnapshot(() => Task.Run(() => VerifyProfile(Path.GetFullPath(databaseFilePath))));

        public Task EnsureReadableBackup(string databaseFilePath) =>
            WithFileSnapshot(() => Task.Run(() =>
            {
                string path = Path.GetFullPath(databaseFilePath);
                VerifyProfile(path);
                ValidateProfileData(path);
            }));

        // A database about to replace a profile needs stronger checks than a normal login.
        private static void ValidateProfileData(string path)
        {
            using var db = OpenDatabase(path, SqliteOpenMode.ReadOnly);
            bool HasTable(string name) => Execute(db, "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$p0", name) != null;
            if (!Equals(Execute(db, "PRAGMA integrity_check"), "ok") ||
                Execute(db, "PRAGMA foreign_key_check") != null ||
                !HasTable("Commands") ||
                Execute(db, "SELECT 1 FROM Commands WHERE ID IS NULL OR Data IS NULL OR NOT json_valid(Data) LIMIT 1") != null ||
                (HasTable("Users") && Execute(db, "SELECT 1 FROM Users WHERE Data IS NULL OR NOT json_valid(Data) LIMIT 1") != null) ||
                (HasTable(History) && Execute(db, InvalidHistory) != null))
            {
                throw new InvalidDataException("Recovered database verification failed.");
            }
        }

        private static SqliteConnection OpenDatabase(string path, SqliteOpenMode mode)
        {
            // Microsoft.Data.Sqlite enables SQLite URI parsing for ATTACH only when the main path is also a URI.
            var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = new Uri(path).AbsoluteUri, Mode = mode, Pooling = false }.ToString());
            try
            {
                db.Open();
                Execute(db, "PRAGMA trusted_schema=OFF");
                return db;
            }
            catch { db.Dispose(); throw; }
        }

        private static object Execute(SqliteConnection db, string sql, params object[] values)
        {
            using var command = db.CreateCommand();
            command.CommandText = sql;
            for (int i = 0; i < values.Length; i++) { command.Parameters.AddWithValue("$p" + i, values[i]); }
            return command.ExecuteScalar();
        }

        private static void CheckHistory(string path)
        {
            using (var source = OpenDatabase(path, SqliteOpenMode.ReadOnly))
            {
                bool damagedHistory = false;
                if (Execute(source, "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$p0", History) != null)
                {
                    try { damagedHistory = Execute(source, InvalidHistory) != null; }
                    catch (SqliteException ex) when (ex.SqliteErrorCode == 11) { damagedHistory = true; }
                }
                if (!damagedHistory)
                {
                    if (!Equals(Execute(source, "PRAGMA quick_check(1)"), "ok"))
                    {
                        throw new InvalidDataException("Database integrity check failed.");
                    }
                    return;
                }
            }

            // Never write into the damaged file or replace a database with outstanding journal state.
            void CheckFiles()
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                    new[] { "-journal", "-wal", "-shm" }.Any(suffix => File.Exists(path + suffix)))
                {
                    throw new InvalidDataException("Cannot safely snapshot this settings database.");
                }
            }

            CheckFiles();
            string suffix = Guid.NewGuid().ToString("N");
            string copy = path + "." + suffix + ".repair";
            string original = path + "." + suffix + ".quarantine";
            using (File.Open(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            try
            {
                using (var guard = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    using (var db = OpenDatabase(copy, SqliteOpenMode.ReadWrite))
                    {
                        Execute(db, "ATTACH DATABASE $p0 AS source", new Uri(path).AbsoluteUri + "?mode=ro");
                        RebuildDatabase(db);
                    }
                    using (var check = OpenDatabase(copy, SqliteOpenMode.ReadOnly))
                    {
                        if (!Equals(Execute(check, "PRAGMA integrity_check"), "ok") || Execute(check, InvalidHistory) != null ||
                            Execute(check, "PRAGMA foreign_key_check") != null)
                        {
                            throw new InvalidDataException("Settings database verification failed.");
                        }
                    }
                    CheckFiles();
                    File.Replace(copy, path, original);
                }
                Logger.Log(LogLevel.Warning, "Rebuilt settings history. The original database was retained with a .quarantine extension.");
            }
            finally { if (File.Exists(copy)) { File.Delete(copy); } }
        }

        private static void RebuildDatabase(SqliteConnection db)
        {
            // Only accept Desktop's ordinary tables and implicit primary/unique indexes.
            // A new or customized schema must never be silently dropped.
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "Commands", "Quotes", "Users", "ImportedUsers", "Statistics", History };
            var tables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var query = db.CreateCommand())
            {
                query.CommandText = "SELECT type,name,sql FROM source.sqlite_master WHERE sql IS NOT NULL";
                using var reader = query.ExecuteReader();
                while (reader.Read())
                {
                    string name = reader.GetString(1), sql = reader.GetString(2);
                    if (reader.GetString(0) != "table" || !allowed.Contains(name) ||
                        !sql.StartsWith("CREATE TABLE ", StringComparison.OrdinalIgnoreCase) || sql.Contains(';'))
                    {
                        throw new InvalidDataException("Unsupported database schema during settings recovery.");
                    }
                    tables.Add(name, sql);
                }
            }
            if (!tables.ContainsKey("Commands") || !tables.ContainsKey(History)) { throw new InvalidDataException("Missing profile tables."); }
            foreach (var table in tables.Keys.Where(t => t != History))
            {
                if (!Equals(Execute(db, $"PRAGMA source.integrity_check('{table}')"), "ok"))
                {
                    throw new InvalidDataException("Damage outside settings history.");
                }
            }
            if (Execute(db, "SELECT 1 FROM source.Commands WHERE Data IS NULL OR NOT json_valid(Data) LIMIT 1") != null)
            {
                throw new InvalidDataException("Invalid command data.");
            }
            // Read each history row before starting a write transaction. A corrupt overflow page
            // can cause SQLite to roll back the current transaction.
            var ids = new List<long>();
            using (var query = db.CreateCommand())
            {
                query.CommandText = "SELECT ID FROM source.SettingsBackupHistory";
                using var reader = query.ExecuteReader();
                while (reader.Read()) { ids.Add(reader.GetInt64(0)); }
            }
            var readable = new List<long>();
            foreach (long id in ids)
            {
                try
                {
                    if (Equals(Execute(db, "SELECT json_valid(SettingsJSON) FROM source.SettingsBackupHistory WHERE ID=$p0", id), 1L)) { readable.Add(id); }
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 11) { }
            }
            Execute(db, "BEGIN");
            foreach (var pair in tables)
            {
                Execute(db, pair.Value);
                if (pair.Key == History) { continue; }
                string table = pair.Key;
                string columns = (string)Execute(db, "SELECT group_concat('[' || name || ']') FROM pragma_table_info($p0,'source')", table);
                if (columns == null || !System.Text.RegularExpressions.Regex.IsMatch(columns, @"^\[\w+\](,\[\w+\])*$"))
                {
                    throw new InvalidDataException("Unsupported columns in profile database.");
                }
                Execute(db, $"INSERT INTO main.[{table}] (rowid,{columns}) SELECT rowid,{columns} FROM source.[{table}]");
                if (Execute(db, $"SELECT rowid,* FROM source.[{table}] EXCEPT SELECT rowid,* FROM main.[{table}] LIMIT 1") != null ||
                    !Equals(Execute(db, $"SELECT count(*) FROM source.[{table}]"), Execute(db, $"SELECT count(*) FROM main.[{table}]")))
                {
                    throw new InvalidDataException("Profile data did not round trip.");
                }
            }

            int retained = 0;
            foreach (long id in readable)
            {
                Execute(db, "INSERT INTO main.SettingsBackupHistory (ID,BackupDateTime,SettingsJSON) " +
                    "SELECT ID,BackupDateTime,json_remove(SettingsJSON,'$.StreamingPlatformAuthentications.Twitch.UserOAuthToken'," +
                    "'$.StreamingPlatformAuthentications.Twitch.BotOAuthToken','$.TwitchAuthenticationMigration') " +
                    "FROM source.SettingsBackupHistory WHERE ID=$p0", id);
                retained++;
            }
            if (!Equals(Execute(db, "SELECT count(*) FROM main.SettingsBackupHistory"), (long)retained))
            {
                throw new InvalidDataException("Settings history did not round trip.");
            }
            Execute(db, "COMMIT");
            Logger.Log(LogLevel.Warning, $"Recovered {retained} of {ids.Count} settings history rows into a separate database.");
        }
    }
}
