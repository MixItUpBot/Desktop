using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;
using MixItUp.Base.Util;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace MixItUp.WPF.Services
{
    public partial class WindowsDatabaseService
    {
        private static void VerifyProfile(string path)
        {
            // Never interpret a partially installed database without its original journal.
            if (Path.Exists(path + ".rollback")) { ResumeRollback(path); }
            try { CheckHistory(path); }
            catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 776) // SQLITE_READONLY_ROLLBACK
            {
                RecoverRollback(path);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInformation
        {
            public uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation info);

        private static FileInformation Identity(FileStream file)
        {
            if (!GetFileInformationByHandle(file.SafeFileHandle, out var info) || info.Links != 1 ||
                (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Unsafe database file.");
            }
            // Opening the read-only verification connection can itself update last-access time.
            info.AccessLow = info.AccessHigh = 0;
            return info;
        }

        private static void CheckLocation(string path)
        {
            for (var dir = new DirectoryInfo(Path.GetDirectoryName(path)); dir != null; dir = dir.Parent)
            {
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) { throw new IOException("Linked database directory."); }
            }
            foreach (string suffix in new[] { "-wal", "-shm" })
            {
                if (Path.Exists(path + suffix)) { throw new IOException("Conflicting SQLite companion."); }
            }
        }

        private static FileStream Guard(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) { throw new IOException("Linked database file."); }
            return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }

        private static void VerifyGuard(FileStream file, FileInformation before)
        {
            using var current = Guard(file.Name);
            if (!Identity(current).Equals(before) || !Identity(file).Equals(before))
            {
                throw new IOException("The database changed during recovery.");
            }
        }

        private static string Digest(FileStream file)
        {
            file.Position = 0;
            return Convert.ToHexString(SHA256.HashData(file));
        }

        private static void Snapshot(FileStream source, string destination)
        {
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(output);
            output.Flush(true);
            if (source.Length != output.Length) { throw new EndOfStreamException(); }
        }

        // SQLite can stop playback at a short or invalid record. A structurally valid
        // result alone cannot prove all synced segments were present. See fileformat2 §3.
        private static void CheckJournal(FileStream log)
        {
            byte[] header = new byte[28];
            uint Field(int offset) => BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(offset));
            static bool PowerOfTwo(int value) => value >= 512 && value <= 65536 && (value & (value - 1)) == 0;
            int sector = 0, size = 0;
            byte[] record = null;
            while (log.Position < log.Length)
            {
                long start = log.Position;
                log.ReadExactly(header);
                // An unsynced final segment has no magic or record count. Its pages
                // have not been allowed to spill to the database.
                if (start > 0 && header.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0) { break; }
                if (BinaryPrimitives.ReadUInt64BigEndian(header) != 0xd9d505f920a163d7UL ||
                    !PowerOfTwo((int)Field(20)) || !PowerOfTwo((int)Field(24)) ||
                    (start > 0 && (Field(20) != sector || Field(24) != size)))
                {
                    throw new InvalidDataException("Invalid rollback header.");
                }
                sector = (int)Field(20);
                size = (int)Field(24);
                record ??= new byte[size + 8];
                log.Position = start + sector;
                uint count = Field(8);
                if (count == 0 || count > (log.Length - log.Position) / record.Length)
                {
                    throw new InvalidDataException("Incomplete rollback segment.");
                }
                for (uint i = 0; i < count; i++)
                {
                    log.ReadExactly(record);
                    uint checksum = Field(12);
                    for (int j = size - 200; j > 0; j -= 200) { checksum = unchecked(checksum + record[j + 4]); }
                    if (BinaryPrimitives.ReadUInt32BigEndian(record) == 0 ||
                        checksum != BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(size + 4)))
                    {
                        throw new InvalidDataException("Invalid rollback page.");
                    }
                }
                log.Position = (log.Position + sector - 1) / sector * sector;
            }
            log.Position = 0;
        }

        private static void RecoverRollback(string path)
        {
            CheckLocation(path);
            string journal = path + "-journal";
            using var database = Guard(path);
            using var log = Guard(journal);
            var dbInfo = Identity(database);
            var logInfo = Identity(log);
            if (log.Length <= 512) { throw new InvalidDataException("Incomplete rollback journal."); }
            CheckJournal(log);

            string folder = path + "." + Guid.NewGuid().ToString("N") + ".quarantine";
            Directory.CreateDirectory(folder);
            string original = Path.Combine(folder, Path.GetFileName(path));
            Snapshot(database, original);
            Snapshot(log, original + "-journal");
            string copy = Path.Combine(folder, "candidate.db3");
            using var archived = Guard(original);
            using var archivedLog = Guard(original + "-journal");
            string sourceHash = Digest(database), logHash = Digest(log);
            if (sourceHash != Digest(archived) || logHash != Digest(archivedLog)) { throw new IOException("Incomplete snapshot."); }
            File.Copy(original, copy);
            File.Copy(original + "-journal", copy + "-journal");

            // Confirm the copied pair itself needs rollback. A stale sidecar is not authorization.
            try
            {
                using var probe = OpenDatabase(copy, SqliteOpenMode.ReadOnly);
                Execute(probe, "SELECT count(*) FROM sqlite_master");
                throw new InvalidDataException("Expected an interrupted SQLite transaction.");
            }
            catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 776) { }

            using (var rollback = OpenDatabase(copy, SqliteOpenMode.ReadWrite))
            {
                Execute(rollback, "SELECT count(*) FROM sqlite_master");
            }
            CheckLocation(copy);
            if (Path.Exists(copy + "-journal")) { throw new InvalidDataException("Incomplete rollback."); }
            using var verified = Guard(copy);
            var candidateInfo = Identity(verified);
            ValidateProfileData(copy);
            string state = string.Join(Environment.NewLine, sourceHash, Digest(verified), logHash, Path.GetFileName(folder));
            using (var manifest = new FileStream(Path.Combine(folder, "verified"), FileMode.CreateNew, FileAccess.Write))
            {
                manifest.Write(System.Text.Encoding.ASCII.GetBytes(state));
                manifest.Flush(true);
            }

            CheckLocation(path);
            VerifyGuard(database, dbInfo);
            VerifyGuard(log, logInfo);
            VerifyGuard(verified, candidateInfo);
            // Publish the recovery record before separating the live pair. The name is fixed
            // only during the two renames, so a cold start can reconcile either boundary.
            string pending = path + ".rollback";
            File.Move(Path.Combine(folder, "verified"), pending);
            string parked = Path.Combine(folder, "pending-journal");
            File.Move(journal, parked);
            try
            {
                // ReplaceFile needs write access to the candidate. Keep the live database
                // guarded throughout the atomic swap, just as in history-only recovery.
                verified.Dispose();
                File.Replace(copy, path, Path.Combine(folder, "previous.db3"));
            }
            catch
            {
                File.Move(parked, journal);
                throw;
            }
            File.Delete(pending);
            Logger.Log(LogLevel.Warning, "Recovered interrupted SQLite transaction. Original database and journal retained in quarantine.");
        }

        private static void ResumeRollback(string path)
        {
            CheckLocation(path);
            string pending = path + ".rollback";
            using var marker = Guard(pending);
            var markerInfo = Identity(marker);
            if (marker.Length > 1024) { throw new InvalidDataException("Oversized rollback record."); }
            var expected = File.ReadAllLines(pending);
            if (expected.Length != 4 || !expected[3].StartsWith(Path.GetFileName(path) + ".", StringComparison.Ordinal) ||
                expected[3] != Path.GetFileName(expected[3]) || expected[3].Length != Path.GetFileName(path).Length + 44 ||
                !expected[3].EndsWith(".quarantine", StringComparison.Ordinal) ||
                !Guid.TryParseExact(Path.GetFileNameWithoutExtension(expected[3]).Substring(Path.GetFileName(path).Length + 1), "N", out _))
            {
                throw new InvalidDataException("Invalid rollback record.");
            }
            string parked = Path.Combine(Path.GetDirectoryName(path), expected[3], "pending-journal");
            CheckLocation(parked);
            using var database = Guard(path);
            var dbInfo = Identity(database);
            string actual = Digest(database);
            string journal = path + "-journal";
            if ((actual != expected[0] && actual != expected[1]) ||
                (Path.Exists(parked) && Path.Exists(journal)))
            {
                throw new InvalidDataException("Conflicting interrupted rollback.");
            }
            using var log = Guard(Path.Exists(parked) ? parked : journal);
            var logInfo = Identity(log);
            if (Digest(log) != expected[2]) { throw new InvalidDataException("Changed rollback journal."); }
            CheckLocation(path);
            VerifyGuard(database, dbInfo);
            VerifyGuard(log, logInfo);
            VerifyGuard(marker, markerInfo);
            if (actual != expected[1] && Path.Exists(parked)) { File.Move(parked, journal); }
            else if (actual != expected[0] && Path.Exists(journal)) { throw new InvalidDataException("Unexpected live journal."); }
            File.Delete(pending);
        }
    }
}
