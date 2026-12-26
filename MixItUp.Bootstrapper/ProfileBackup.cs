using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace MixItUp.Updates
{
    internal static class ProfileBackup
    {
        // Run after Desktop exits, while apply.lock is held. Keep profile recovery independent
        // of the temporary application rollback directory.
        internal static void Create(string root)
        {
            string settings = Path.Combine(root, "Settings");
            if (!Exists(settings)) { return; }
            string backups = Path.Combine(root, "Backups");
            string destination = Path.Combine(backups, "BeforeUpdate-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
            string stage = destination + ".partial";
            var sources = new Dictionary<string, FileStream>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var files = Files(root, settings);
                var ids = files.Where(f => f.EndsWith(".miu3", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".db3", StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (ids.Count == 0 && files.All(f => Path.GetDirectoryName(f) == root)) { return; }
                foreach (string file in files)
                {
                    RequireOrdinary(file);
                    sources.Add(file, File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read));
                }
                Directory.CreateDirectory(backups);
                RequireOrdinary(backups);
                Directory.CreateDirectory(stage);
                var packed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string id in ids)
                {
                    string profile = Path.Combine(settings, id + ".miu3");
                    string database = Path.ChangeExtension(profile, ".db3");
                    if (!Guid.TryParseExact(id, "D", out _) || !sources.ContainsKey(profile) || !sources.ContainsKey(database) ||
                        sources[profile].Length == 0 || sources[database].Length == 0)
                    {
                        throw new IOException("Incomplete profile pair.");
                    }
                    string archive = Path.Combine(stage, id + ".miubackup");
                    var hashes = new Dictionary<string, byte[]>();
                    using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                    {
                        foreach (string file in new[] { profile, database, database + "-journal", database + "-wal", database + "-shm" })
                        {
                            FileStream source;
                            if (!sources.TryGetValue(file, out source)) { continue; }
                            string name = Path.GetFileName(file);
                            using (Stream output = zip.CreateEntry(name, CompressionLevel.Fastest).Open()) { source.CopyTo(output); }
                            source.Position = 0;
                            using (var sha = SHA256.Create()) { hashes.Add(name, sha.ComputeHash(source)); }
                            packed.Add(file);
                        }
                    }
                    using (var zip = ZipFile.OpenRead(archive))
                    {
                        foreach (var pair in hashes)
                        using (Stream input = zip.GetEntry(pair.Key).Open())
                        using (var sha = SHA256.Create())
                        {
                            if (!sha.ComputeHash(input).SequenceEqual(pair.Value)) { throw new IOException("Profile backup verification failed."); }
                        }
                    }
                }
                // Migration records are kept separately. Importing a local backup must
                // never rewind the channel's reward migration or request another retry.
                foreach (string file in files.Where(f => !packed.Contains(f)))
                {
                    string copy = Path.Combine(stage, file.Substring(root.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(copy));
                    using (var output = File.Open(copy, FileMode.CreateNew, FileAccess.Write)) { sources[file].CopyTo(output); output.Flush(true); }
                }
                if (!files.SetEquals(Files(root, settings))) { throw new IOException("Profiles changed during backup."); }
                Directory.Move(stage, destination);
            }
            finally
            {
                foreach (var source in sources.Values) { source.Dispose(); }
                if (Directory.Exists(stage)) { Directory.Delete(stage, true); }
            }
        }

        private static bool Exists(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        private static void RequireOrdinary(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) { throw new IOException("Linked profile path."); }
        }

        private static HashSet<string> Files(string root, string settings)
        {
            RequireOrdinary(settings);
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string app = Path.Combine(root, "ApplicationSettings.json");
            if (Exists(app)) { result.Add(app); }
            foreach (string file in Directory.GetFiles(settings))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".db3.rollback", StringComparison.OrdinalIgnoreCase)) { throw new IOException("Unfinished database recovery."); }
                if (new[] { ".miu3", ".miu3.backup", ".db3", ".db3-journal", ".db3-wal", ".db3-shm" }
                    .Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))) { result.Add(file); }
            }
            string migration = Path.Combine(settings, "TwitchMigrationRecovery");
            if (Exists(migration))
            {
                RequireOrdinary(migration);
                result.UnionWith(Directory.GetFiles(migration));
            }
            return result;
        }
    }
}
