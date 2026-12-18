using MixItUp.Base.Model;
using MixItUp.Base.Model.Settings;
using MixItUp.Base.Model.Twitch.ChannelPoints;
using MixItUp.Base.Model.Web;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.Twitch.New
{
    // Kept outside settings backups: restoring local commands cannot undo Twitch changes.
    internal static class TwitchRewardMigrationRecovery
    {
        private sealed class RecoveryRecord
        {
            public int Version { get; set; } = 1;
            public Guid ProfileID { get; set; }
            public string UserID { get; set; }
            public bool InventorySaved { get; set; }
            public List<Guid> ExistingNewRewardIDs { get; set; }
            public List<TwitchRewardMigrationModel> Rewards { get; set; }
            public bool Completed { get; set; }
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
            public bool VerifyRewardLinks { get; set; }
        }

        internal static string GetPath(SettingsV3Model settings) => Path.Combine(
            Path.GetDirectoryName(settings.SettingsFilePath), "TwitchMigrationRecovery", settings.ID + ".json");

        internal static async Task Save(SettingsV3Model settings, bool onlyIfMissing = false)
        {
            var state = settings.TwitchAuthenticationMigration;
            if (state?.InventorySaved != true) { return; }
            string path = GetPath(settings);
            if (onlyIfMissing && File.Exists(path)) { return; }
            ValidateInventory(state.Rewards, state.ExistingNewRewardIDs, state.Completed);
            var record = new RecoveryRecord
            {
                ProfileID = settings.ID,
                UserID = state.UserID,
                InventorySaved = state.InventorySaved,
                ExistingNewRewardIDs = state.ExistingNewRewardIDs,
                Rewards = state.Rewards,
                Completed = state.Completed,
                VerifyRewardLinks = state.VerifyRewardLinks,
            };
            // The recovery record deliberately contains no OAuth tokens or authentication flags.
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temporary, JsonConvert.SerializeObject(record));
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) { File.Delete(temporary); }
            }
        }

        internal static async Task<bool> Restore(SettingsV3Model settings, string userID, Func<Task<string>> verifyOwner = null)
        {
            string path = GetPath(settings);
            var record = File.Exists(path) ? await ReadRecord(settings) : null;
            var state = settings.TwitchAuthenticationMigration;
            if (record == null && state == null) { return false; }
            if (string.IsNullOrEmpty(userID)) { throw InvalidRecord("missing saved identity"); }
            bool foreignRecord = record != null && record.UserID != userID;
            bool foreignState = state != null && state.UserID != userID;
            if (foreignRecord || foreignState)
            {
                // An empty, completed migration can belong to a different login in a restored profile.
                // A pending reward or an existing mapping must always stay with its original owner.
                if (verifyOwner == null ||
                    (foreignRecord && !IsCompletedEmptyRecord(record)) ||
                    (foreignState && state is not { Completed: true, InventorySaved: true, Rewards.Count: 0,
                        ExistingNewRewardIDs.Count: 0, NewUserToken: null, NewBotToken: null }) ||
                    (foreignRecord && foreignState && record.UserID != state.UserID))
                {
                    throw InvalidRecord("owner mismatch");
                }
                string otherOwner = foreignRecord ? record.UserID : state.UserID;
                if (string.IsNullOrEmpty(otherOwner) || otherOwner.Any(c => c < '0' || c > '9')) { throw InvalidRecord("invalid record owner"); }
                string archive = Path.ChangeExtension(path, otherOwner + ".completed.json");
                if (!foreignRecord)
                {
                    if (!File.Exists(archive)) { throw InvalidRecord("missing recovery record"); }
                    var archived = await ReadRecord(settings, archive);
                    if (archived.UserID != otherOwner || !IsCompletedEmptyRecord(archived)) { throw InvalidRecord("conflicting recovery archive"); }
                }
                if (await verifyOwner() != userID) { throw new InvalidOperationException(Resources.TwitchMigrationAccountMismatch); }
                if (foreignRecord)
                {
                    // Leave the original in place until Save writes the verified account's inventory.
                    // A restart on either side of that write can safely repeat the recovery.
                    await ArchiveCompletedRecord(settings, path, archive, otherOwner);
                    record = null;
                }
                if (foreignState || state == null) { state = new TwitchAuthenticationMigrationModel { UserID = userID }; }
                state.VerifyRewardLinks = true;
                settings.TwitchAuthenticationMigration = state;
            }
            if (record == null) { return foreignRecord || foreignState; }
            state ??= new TwitchAuthenticationMigrationModel { UserID = userID };
            // 1.9.0 wrote settings first. A crash between writes can leave a newer intent or
            // replacement ID in the profile. Never replay that operation from a stale record.
            if (!record.Completed && state.InventorySaved)
            {
                ValidateInventory(state.Rewards, state.ExistingNewRewardIDs, state.Completed);
                var local = state.Rewards.ToDictionary(r => r.Original.id);
                foreach (var saved in record.Rewards)
                {
                    if (!local.TryGetValue(saved.Original.id, out var entry)) { continue; }
                    if (entry.NewRewardID != Guid.Empty && saved.NewRewardID != Guid.Empty && entry.NewRewardID != saved.NewRewardID)
                    {
                        throw InvalidRecord("conflicting replacement ID");
                    }
                    if (saved.TemporaryTitle != null && entry.TemporaryTitle != null && saved.TemporaryTitle != entry.TemporaryTitle)
                    {
                        throw InvalidRecord("conflicting temporary title");
                    }
                    saved.TemporaryTitle ??= entry.TemporaryTitle;
                    saved.DeferredForCapacity |= entry.DeferredForCapacity;
                    saved.DeleteStarted |= entry.DeleteStarted;
                    saved.CreateStarted |= entry.CreateStarted;
                    if (saved.NewRewardID == Guid.Empty) { saved.NewRewardID = entry.NewRewardID; }
                    if (saved.SkipReason == TwitchRewardSkipReason.None) { saved.SkipReason = entry.SkipReason; }
                    saved.ReplacementPrompt ??= entry.ReplacementPrompt;
                }
                ValidateInventory(record.Rewards, record.ExistingNewRewardIDs, false);
            }
            state.VerifyRewardLinks |= record.VerifyRewardLinks;
            state.InventorySaved = record.InventorySaved;
            state.ExistingNewRewardIDs = record.ExistingNewRewardIDs;
            state.Rewards = record.Rewards;
            state.Completed = record.Completed;
            settings.TwitchAuthenticationMigration = state;
            return foreignRecord || foreignState;
        }

        private static bool IsCompletedEmptyRecord(RecoveryRecord record) =>
            record.Completed && record.Rewards.Count == 0 && record.ExistingNewRewardIDs.Count == 0;

        private static async Task ArchiveCompletedRecord(SettingsV3Model settings, string path, string archive, string owner)
        {
            string temporary = archive + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(path, temporary);
                var snapshot = await ReadRecord(settings, temporary);
                if (snapshot.UserID != owner || !IsCompletedEmptyRecord(snapshot)) { throw InvalidRecord("recovery record changed"); }
                if (!File.Exists(archive)) { File.Move(temporary, archive); }
                if (!(await File.ReadAllBytesAsync(archive)).SequenceEqual(await File.ReadAllBytesAsync(path)))
                {
                    throw InvalidRecord("conflicting recovery archive");
                }
            }
            finally { if (File.Exists(temporary)) { File.Delete(temporary); } }
        }

        internal static InvalidDataException InvalidRecord(string reason)
        {
            var error = new InvalidDataException("Invalid Twitch reward recovery record");
            error.Data["RecoveryReason"] = reason;
            return error;
        }

        internal static async Task<string> GetRecordOwner(SettingsV3Model settings)
        {
            return File.Exists(GetPath(settings)) ? (await ReadRecord(settings)).UserID : null;
        }

        private static async Task<RecoveryRecord> ReadRecord(SettingsV3Model settings, string path = null)
        {
            string json = await File.ReadAllTextAsync(path ?? GetPath(settings));
            RecoveryRecord record;
            try { record = JsonConvert.DeserializeObject<RecoveryRecord>(json); }
            catch (JsonException) { throw InvalidRecord("invalid reward inventory"); }
            if (record == null || record.Version != 1 || record.ProfileID != settings.ID) { throw InvalidRecord("profile or version mismatch"); }
            if (string.IsNullOrEmpty(record.UserID)) { throw InvalidRecord("missing record owner"); }
            if (!record.InventorySaved) { throw InvalidRecord("invalid reward inventory"); }
            ValidateInventory(record.Rewards, record.ExistingNewRewardIDs, record.Completed);
            return record;
        }

        internal static void ValidateInventory(List<TwitchRewardMigrationModel> rewards, List<Guid> existing, bool completed)
        {
            if (rewards == null || existing == null ||
                rewards.Any(r => r?.Original == null || r.Original.id == Guid.Empty || !Enum.IsDefined(r.SkipReason)) ||
                rewards.Select(r => r.Original.id).Distinct().Count() != rewards.Count)
            {
                throw InvalidRecord("invalid reward inventory");
            }
            if (rewards.Count(r => r.DeferredForCapacity) > 1 ||
                rewards.Any(r => r.DeferredForCapacity && (!r.DeleteStarted || r.TemporaryTitle != null)) ||
                rewards.Any(r => r.TemporaryTitle != null && r.TemporaryTitle != TwitchRewardMigration.OldTitle(r.Original.title)))
            {
                throw InvalidRecord("invalid reward checkpoint");
            }
            var used = new HashSet<Guid>(existing.Concat(rewards.Select(r => r.Original.id)));
            foreach (var reward in rewards)
            {
                if (reward.NewRewardID != Guid.Empty)
                {
                    if (!used.Add(reward.NewRewardID)) { throw InvalidRecord("conflicting replacement ID"); }
                }
                else if (completed && reward.SkipReason == TwitchRewardSkipReason.None)
                {
                    throw InvalidRecord("missing replacement ID");
                }
            }
        }

        internal static CustomChannelPointRewardModel ReplacementDefinition(TwitchRewardMigrationModel reward)
        {
            var definition = JObject.FromObject(reward.Original).ToObject<CustomChannelPointRewardModel>();
            definition.cost = Math.Min(definition.cost, CustomChannelPointRewardModelBase.MaximumCost);
            if (reward.ReplacementPrompt != null) { definition.prompt = reward.ReplacementPrompt; }
            return definition;
        }
    }
}
