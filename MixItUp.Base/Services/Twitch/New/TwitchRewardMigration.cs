using MixItUp.Base.Model.Settings;
using MixItUp.Base.Model.Twitch.ChannelPoints;
using MixItUp.Base.Model.Web;
using MixItUp.Base.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Reason = MixItUp.Base.Model.Settings.TwitchRewardSkipReason;
using Reward = MixItUp.Base.Model.Twitch.ChannelPoints.CustomChannelPointRewardModel;

namespace MixItUp.Base.Services.Twitch.New
{
    internal static class TwitchRewardMigration
    {
        private const int ChannelLimit = 50;

        internal static Dictionary<Guid, Guid> Mappings(TwitchAuthenticationMigrationModel state) =>
            state.Rewards.Where(r => r.SkipReason == Reason.None && r.NewRewardID != Guid.Empty)
                .ToDictionary(r => r.Original.id, r => r.NewRewardID);

        private static bool IsRetryable(TwitchRewardMigrationModel reward) =>
            reward.SkipReason is Reason.Capacity or Reason.PendingRedemptions or Reason.ChangedOriginal;

        internal static bool CanRetry(TwitchAuthenticationMigrationModel state) =>
            state is { Completed: true, InventorySaved: true } && state.Rewards.Any(IsRetryable);

        internal static bool IsAwaitingRecovery(TwitchAuthenticationMigrationModel state, Guid id) =>
            state?.Completed == true && state.Rewards.Any(r => r.Original.id == id && IsRetryable(r));

        internal static string OldTitle(string title)
        {
            const string suffix = "-old";
            if (string.IsNullOrWhiteSpace(title)) { return null; }
            int length = Math.Min(title.Length, 45 - suffix.Length);
            if (char.IsHighSurrogate(title[length - 1])) { length--; }
            return title.Substring(0, length) + suffix;
        }

        private static bool SameTitle(string first, string second) =>
            string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

        private static bool Matches(Reward candidate, Reward definition, string owner) =>
            candidate != null && candidate.id != Guid.Empty &&
            (string.IsNullOrEmpty(candidate.broadcaster_id) || candidate.broadcaster_id == owner) &&
            TwitchAuthenticationMigrationService.SameDefinition(candidate, definition);

        private static bool OriginalMatches(Reward live, TwitchRewardMigrationModel entry, string owner, bool renamed = false)
        {
            if (live == null || live.id != entry.Original.id) { return false; }
            var expected = entry.Original;
            if (renamed)
            {
                expected = JObject.FromObject(entry.Original).ToObject<Reward>();
                expected.title = entry.TemporaryTitle;
            }
            return Matches(live, expected, owner) && live.is_enabled == expected.is_enabled && live.is_paused == expected.is_paused;
        }

        private static bool SameReward(Reward first, Reward second) =>
            first.id == second.id && first.is_enabled == second.is_enabled && first.is_paused == second.is_paused &&
            TwitchAuthenticationMigrationService.SameDefinition(first, second);

        private static Reward AgreedOriginal(Reward saved, string owner, List<Reward> managed, List<Reward> channel)
        {
            if (string.IsNullOrEmpty(owner) || (!string.IsNullOrEmpty(saved.broadcaster_id) && saved.broadcaster_id != owner)) { return null; }
            var legacy = managed.Where(r => r.id == saved.id).ToList();
            var visible = channel.Where(r => r.id == saved.id).ToList();
            if (legacy.Count != 1 || visible.Count != 1 || legacy[0].broadcaster_id != owner || visible[0].broadcaster_id != owner ||
                string.IsNullOrWhiteSpace(legacy[0].title) || legacy[0].cost < 1 || !SameReward(legacy[0], visible[0])) { return null; }
            return legacy[0];
        }

        private static async Task ReviewOriginals(List<TwitchRewardMigrationModel> batch, string owner, TwitchService legacy,
            TwitchService current, Func<Task> save, Func<Reward, Reward, Task<bool>> confirmChanged)
        {
            var managed = await legacy.GetMigrationRewards(owner);
            var channel = await current.GetMigrationRewards(owner, manageableOnly: false);
            foreach (var entry in batch.ToList())
            {
                Guid id = entry.Original.id;
                var live = AgreedOriginal(entry.Original, owner, managed, channel);
                // Never refresh an interrupted operation's definition or authorization to create.
                if (entry.DeleteStarted && !managed.Any(r => r.id == id) && !channel.Any(r => r.id == id) &&
                    (string.IsNullOrEmpty(entry.Original.broadcaster_id) || entry.Original.broadcaster_id == owner)) { continue; }
                if (live != null && entry.DeferredForCapacity && !entry.CreateStarted && entry.NewRewardID == Guid.Empty)
                {
                    // Intent was saved but the original is still present. Re-evaluate capacity.
                    entry.DeferredForCapacity = entry.DeleteStarted = false;
                    await save();
                }
                if (live != null && (OriginalMatches(live, entry, owner) ||
                    (entry.TemporaryTitle != null && OriginalMatches(live, entry, owner, renamed: true)))) { continue; }
                if (entry.SkipReason != Reason.ChangedOriginal) { await Skip(entry, Reason.ChangedOriginal, save); }
                if (live == null || !Untouched(entry))
                {
                    Logger.Log(LogLevel.Warning, $"Reward {id} deferred. Could not verify original ownership, inventory agreement or checkpoint.");
                }
                else if (await legacy.HasPendingMigrationRedemptions(owner, id))
                {
                    Logger.Log(LogLevel.Warning, $"Reward {id} deferred for pending redemptions.");
                }
                else
                {
                    var proposed = JObject.FromObject(live).ToObject<Reward>();
                    if (confirmChanged != null && await confirmChanged(entry.Original, proposed))
                    {
                        managed = await legacy.GetMigrationRewards(owner);
                        channel = await current.GetMigrationRewards(owner, manageableOnly: false);
                        var latest = AgreedOriginal(entry.Original, owner, managed, channel);
                        if (latest != null && SameReward(latest, proposed) && !await legacy.HasPendingMigrationRedemptions(owner, id))
                        {
                            entry.Original = proposed;
                            entry.ReplacementPrompt = null;
                            await save();
                            continue;
                        }
                        Logger.Log(LogLevel.Warning, $"Reward {id} or its pending redemptions changed during confirmation.");
                    }
                    else { Logger.Log(LogLevel.Information, $"Reward {id} changes were not approved."); }
                }
                batch.Remove(entry);
            }
        }

        internal static async Task Run(TwitchAuthenticationMigrationModel state, TwitchService legacy,
            TwitchService current, Func<Task> save, bool retrySkipped = false, Func<Reward, Reward, Task<bool>> confirmChanged = null)
        {
            TwitchRewardMigrationRecovery.ValidateInventory(state.Rewards, state.ExistingNewRewardIDs, state.Completed);
            if (retrySkipped && (!CanRetry(state) || legacy == null)) { return; }
            // Keep the skip reason until the replacement is verified and the original is settled.
            bool InBatch(TwitchRewardMigrationModel reward) => retrySkipped ? IsRetryable(reward) : reward.SkipReason == Reason.None;
            var batch = state.Rewards.Where(InBatch).ToList();
            if (retrySkipped) { await ReviewOriginals(batch, state.UserID, legacy, current, save, confirmChanged); }
            foreach (var entry in batch.Where(r => r.NewRewardID == Guid.Empty))
            {
                if (entry.Original.cost < 1) { await Skip(entry, Reason.Cost, save); }
                else if (entry.Original.cost > Reward.MaximumCost)
                {
                    Logger.Log(LogLevel.Information, $"Twitch replacement {entry.Original.id} capped at {Reward.MaximumCost} points.");
                }
            }

            // Never sacrifice a second original to recover an interrupted create or a capacity error.
            batch.RemoveAll(r => !InBatch(r));
            bool full = !retrySkipped && state.Rewards.Any(r => r.SkipReason == Reason.Capacity);
            if (legacy != null && !full && batch.Any(Untouched) &&
                !state.Rewards.Any(r => r.DeferredForCapacity || (r.NewRewardID == Guid.Empty && (r.TemporaryTitle != null || r.CreateStarted))))
            {
                try { await OpenSlotIfFull(state, batch, legacy, current, save, retrySkipped); }
                catch (Exception ex) when (RewardRequestFailed(ex))
                {
                    Logger.Log(LogLevel.Warning, "Could not confirm a free Twitch reward slot. No other original will be selected.");
                    full = true;
                }
            }

            // A POST may already occupy the last slot after an interruption. Finish that
            // replacement before an untouched reward can flag the rest of the batch as full.
            foreach (var entry in batch.OrderBy(r => r.DeferredForCapacity).ThenBy(r => !r.CreateStarted))
            {
                Reason reason;
                try
                {
                    reason = await MigrateOne(state, entry, legacy, current, full, save);
                }
                catch (Exception ex) when (RewardRequestFailed(ex))
                {
                    reason = await Rejection(ex);
                }
                if (reason == Reason.None)
                {
                    if (retrySkipped)
                    {
                        entry.SkipReason = Reason.None;
                        await save();
                    }
                    continue;
                }
                if (reason != Reason.PendingRedemptions && entry.TemporaryTitle != null && legacy != null)
                {
                    await RestoreOriginalTitle(entry, state.UserID, legacy, current);
                }
                full |= reason == Reason.Capacity;
                if (retrySkipped && (entry.SkipReason == Reason.ChangedOriginal ||
                    reason is Reason.PendingRedemptions or Reason.RequestFailed or Reason.UnconfirmedCreate))
                {
                    Logger.Log(LogLevel.Warning, $"Twitch recovery deferred for {entry.Original.id}: {reason}.");
                    continue;
                }
                await Skip(entry, reason, save);
            }
        }

        private static bool Untouched(TwitchRewardMigrationModel entry) =>
            !entry.CreateStarted && !entry.DeleteStarted &&
            entry.TemporaryTitle == null && entry.NewRewardID == Guid.Empty;

        private static async Task OpenSlotIfFull(TwitchAuthenticationMigrationModel state, List<TwitchRewardMigrationModel> batch,
            TwitchService legacy, TwitchService current, Func<Task> save, bool retrySkipped)
        {
            string owner = state.UserID;
            var channel = await current.GetMigrationRewards(owner, manageableOnly: false);
            if (channel.Count != ChannelLimit || channel.Any(r => r.id == Guid.Empty) ||
                channel.Select(r => r.id).Distinct().Count() != ChannelLimit) { return; }

            bool allEnabled = channel.All(r => r.is_enabled);
            if (!retrySkipped && !allEnabled && batch.Count(Untouched) < 2) { return; }
            var managed = await legacy.GetMigrationRewards(owner);
            // An explicit recovery can fall back to an eligible enabled reward on a mixed channel.
            var eligible = batch.Where(r => Untouched(r) && (retrySkipped || r.Original.is_enabled == allEnabled) &&
                OriginalMatches(managed.FirstOrDefault(m => m.id == r.Original.id), r, owner) &&
                OriginalMatches(channel.FirstOrDefault(m => m.id == r.Original.id), r, owner))
                .OrderBy(r => r.Original.is_enabled).ThenBy(r => r.Original.cost);
            // OrderBy is stable, so equal costs keep the saved inventory order.
            foreach (var selected in eligible)
            {
                if (await legacy.HasPendingMigrationRedemptions(owner, selected.Original.id))
                {
                    Logger.Log(LogLevel.Warning, $"Twitch slot candidate {selected.Original.id} has pending redemptions.");
                    continue;
                }

                // Recheck the entire channel immediately before the one exceptional delete.
                var latest = await current.GetMigrationRewards(owner, manageableOnly: false);
                if (latest.Count != ChannelLimit || latest.Any(r => r.id == Guid.Empty) ||
                    latest.Select(r => r.id).Distinct().Count() != ChannelLimit ||
                    (allEnabled && latest.Any(r => !r.is_enabled)) ||
                    !OriginalMatches(latest.FirstOrDefault(r => r.id == selected.Original.id), selected, owner))
                {
                    Logger.Log(LogLevel.Warning, "Twitch inventory changed while selecting a reward slot.");
                    return;
                }
                selected.DeferredForCapacity = selected.DeleteStarted = true;
                await save();
                // Viewers can still redeem an enabled reward while we save the checkpoint.
                if ((retrySkipped && !await StillMatches(selected, owner, legacy, current)) ||
                    ((selected.Original.is_enabled || retrySkipped) && await legacy.HasPendingMigrationRedemptions(owner, selected.Original.id)))
                {
                    selected.DeferredForCapacity = selected.DeleteStarted = false;
                    await save();
                    continue;
                }
                await legacy.DeleteMigrationReward(owner, selected.Original.id);
                return;
            }
            Logger.Log(LogLevel.Warning, "No unchanged, eligible legacy reward without pending redemptions could free a Twitch slot.");
        }

        private static bool RewardRequestFailed(Exception error) => error switch
        {
            HttpRestRequestException rest => rest.Response?.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden),
            HttpRequestException http => http.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden),
            TaskCanceledException canceled => canceled.InnerException is TimeoutException,
            _ => false,
        };

        private static async Task Skip(TwitchRewardMigrationModel reward, Reason reason, Func<Task> save)
        {
            reward.SkipReason = reason;
            await save();
            Logger.Log(LogLevel.Warning, $"Twitch migration skipped reward {reward.Original.id}: {reason}. Command links retained.");
        }

        private static async Task<Reason> Rejection(Exception error)
        {
            if (error is not HttpRestRequestException { Response: { } response }) { return Reason.RequestFailed; }
            try
            {
                var body = JObject.Parse(await response.Content.ReadAsStringAsync());
                return (string)body["message"] switch
                {
                    "CREATE_CUSTOM_REWARD_TOO_MANY_REWARDS" => Reason.Capacity,
                    "CREATE_CUSTOM_REWARD_TITLE_AUTOMOD_FAILED" => Reason.RejectedTitle,
                    "CREATE_CUSTOM_REWARD_PROMPT_AUTOMOD_FAILED" => Reason.RejectedPrompt,
                    "CREATE_CUSTOM_REWARD_COST_INVALID" => Reason.Cost,
                    "CREATE_CUSTOM_REWARD_DUPLICATE_REWARD" => Reason.Conflict,
                    _ => Reason.Rejected,
                };
            }
            catch (JsonException) { return Reason.Rejected; }
        }

        private static async Task<bool> StillMatches(TwitchRewardMigrationModel entry, string owner, TwitchService legacy,
            TwitchService current, bool renamed = false)
        {
            var live = AgreedOriginal(entry.Original, owner, await legacy.GetMigrationRewards(owner),
                await current.GetMigrationRewards(owner, manageableOnly: false));
            return OriginalMatches(live, entry, owner, renamed);
        }

        private static async Task<Reason> PrepareOriginal(TwitchRewardMigrationModel entry, string owner, TwitchService legacy,
            TwitchService current, List<Reward> channel, Func<Task> save)
        {
            var original = entry.Original;
            if (legacy == null || string.IsNullOrWhiteSpace(original.title)) { return Reason.MissingOriginal; }
            if (channel.Any(r => r.id != original.id && SameTitle(r.title, original.title))) { return Reason.Conflict; }
            var live = (await legacy.GetMigrationRewards(owner)).FirstOrDefault(r => r.id == original.id);
            var visible = channel.FirstOrDefault(r => r.id == original.id);
            if (live == null)
            {
                // A 1.9.0 delete-only checkpoint or the one reward held for last.
                return entry.DeleteStarted && visible == null && entry.TemporaryTitle == null ? Reason.None : Reason.MissingOriginal;
            }
            if (entry.DeferredForCapacity) { return Reason.Capacity; }
            if (entry.TemporaryTitle != null && OriginalMatches(live, entry, owner, renamed: true) &&
                OriginalMatches(visible, entry, owner, renamed: true))
            {
                return await legacy.HasPendingMigrationRedemptions(owner, original.id) ? Reason.PendingRedemptions : Reason.None;
            }
            if (!OriginalMatches(live, entry, owner) || !OriginalMatches(visible, entry, owner)) { return Reason.ChangedOriginal; }
            string temporary = OldTitle(original.title);
            if (SameTitle(temporary, original.title) || channel.Any(r => SameTitle(r.title, temporary))) { return Reason.Conflict; }
            if (await legacy.HasPendingMigrationRedemptions(owner, original.id)) { return Reason.PendingRedemptions; }

            entry.TemporaryTitle = temporary;
            await save();
            if (IsRetryable(entry) && (!await StillMatches(entry, owner, legacy, current) ||
                await legacy.HasPendingMigrationRedemptions(owner, original.id)))
            {
                entry.TemporaryTitle = null;
                await save();
                return Reason.ChangedOriginal;
            }
            await legacy.RenameMigrationReward(owner, original.id, temporary);
            live = (await legacy.GetMigrationRewards(owner)).FirstOrDefault(r => r.id == original.id);
            return OriginalMatches(live, entry, owner, renamed: true) ? Reason.None : Reason.ChangedOriginal;
        }

        private static async Task RestoreOriginalTitle(TwitchRewardMigrationModel entry, string owner,
            TwitchService legacy, TwitchService current)
        {
            try
            {
                var live = (await legacy.GetMigrationRewards(owner)).FirstOrDefault(r => r.id == entry.Original.id);
                if (!OriginalMatches(live, entry, owner, renamed: true)) { return; }
                var channel = await current.GetMigrationRewards(owner, manageableOnly: false);
                if (channel.Any(r => SameTitle(r.title, entry.Original.title))) { return; }
                if (IsRetryable(entry) && (!await StillMatches(entry, owner, legacy, current, renamed: true) ||
                    await legacy.HasPendingMigrationRedemptions(owner, live.id))) { return; }
                await legacy.RenameMigrationReward(owner, live.id, entry.Original.title);
                var restored = (await legacy.GetMigrationRewards(owner)).FirstOrDefault(r => r.id == entry.Original.id);
                if (OriginalMatches(restored, entry, owner)) { return; }
            }
            catch (Exception ex) when (RewardRequestFailed(ex)) { }
            Logger.Log(LogLevel.Warning, $"Could not confirm title rollback for Twitch reward {entry.Original.id}. Original ID retained.");
        }

        private static async Task<Reason> CreateOrRecover(TwitchAuthenticationMigrationModel state, TwitchRewardMigrationModel entry,
            TwitchService legacy, TwitchService current, Reward definition, bool full, Func<Task> save)
        {
            string owner = state.UserID;
            Reason failure = Reason.UnconfirmedCreate;
            Reward response = null;
            if (!entry.CreateStarted)
            {
                if (full && !entry.DeferredForCapacity) { return Reason.Capacity; }
                var channel = await current.GetMigrationRewards(owner, manageableOnly: false);
                if (channel.Count >= ChannelLimit) { return Reason.Capacity; }
                var prepared = await PrepareOriginal(entry, owner, legacy, current, channel, save);
                if (prepared != Reason.None) { return prepared; }
                var fields = TwitchAuthenticationMigrationService.RewardFields(definition);
                fields["is_enabled"] = false;
                entry.CreateStarted = true;
                await save();
                try { response = await current.CreateMigrationReward(owner, fields); }
                catch (Exception ex) when (RewardRequestFailed(ex) || ex is JsonException)
                {
                    // Twitch can commit the POST even when its HTTP response is a 400.
                    failure = await Rejection(ex);
                }
            }

            // A lost response, an error and a restart all require the same proof. Never repeat a POST.
            var managed = await current.GetMigrationRewards(owner);
            var all = await current.GetMigrationRewards(owner, manageableOnly: false);
            var sameName = all.Where(r => SameTitle(r.title, definition.title)).ToList();
            var candidates = managed.Where(r => SameTitle(r.title, definition.title)).ToList();
            if (candidates.Count == 0 && sameName.Count == 0)
            {
                if (full || all.Count >= ChannelLimit) { return Reason.Capacity; }
                return failure;
            }
            if (candidates.Count != 1 || sameName.Count != 1) { return Reason.Conflict; }
            var replacement = candidates[0];
            if (replacement.id != sameName[0].id || !Matches(replacement, definition, owner) || !Matches(sameName[0], definition, owner) ||
                (response?.id is Guid id && id != Guid.Empty && id != replacement.id) ||
                state.ExistingNewRewardIDs.Contains(replacement.id) ||
                state.Rewards.Any(r => r.Original.id == replacement.id || r.NewRewardID == replacement.id))
            {
                return Reason.UnverifiedReplacement;
            }
            var original = all.FirstOrDefault(r => r.id == entry.Original.id);
            if (entry.TemporaryTitle == null)
            {
                if (!entry.DeleteStarted || original != null) { return Reason.Conflict; }
            }
            else if (!OriginalMatches(original, entry, owner, renamed: true)) { return Reason.ChangedOriginal; }

            entry.NewRewardID = replacement.id;
            await save();
            return Reason.None;
        }

        private static async Task<Reason> MigrateOne(TwitchAuthenticationMigrationModel state, TwitchRewardMigrationModel entry,
            TwitchService legacy, TwitchService current, bool full, Func<Task> save)
        {
            string owner = state.UserID;
            var original = entry.Original;
            var definition = TwitchRewardMigrationRecovery.ReplacementDefinition(entry);
            if (entry.NewRewardID == Guid.Empty)
            {
                var result = await CreateOrRecover(state, entry, legacy, current, definition, full, save);
                if (result != Reason.None) { return result; }
            }

            async Task<Reward> FindReplacement() =>
                (await current.GetMigrationRewards(owner)).FirstOrDefault(r => r.id == entry.NewRewardID && Matches(r, definition, owner));
            var verified = await FindReplacement();
            if (verified == null) { return Reason.UnverifiedReplacement; }
            if (verified.is_enabled != original.is_enabled || verified.is_paused != original.is_paused)
            {
                await current.RestoreMigrationReward(owner, entry.NewRewardID, original.is_enabled, original.is_paused);
                verified = await FindReplacement();
                if (verified == null || verified.is_enabled != original.is_enabled || verified.is_paused != original.is_paused)
                {
                    return Reason.UnverifiedReplacement;
                }
            }

            // Only this version's rename checkpoint authorizes deleting a live original here.
            if (entry.TemporaryTitle == null) { return Reason.None; }
            if (legacy == null) { return Reason.ChangedOriginal; }
            var old = (await legacy.GetMigrationRewards(owner)).FirstOrDefault(r => r.id == original.id);
            if (old == null && entry.DeleteStarted)
            {
                return IsRetryable(entry) && (await current.GetMigrationRewards(owner, manageableOnly: false)).Any(r => r.id == original.id)
                    ? Reason.ChangedOriginal : Reason.None;
            }
            if (!OriginalMatches(old, entry, owner, renamed: true)) { return Reason.ChangedOriginal; }
            if (await legacy.HasPendingMigrationRedemptions(owner, original.id)) { return Reason.PendingRedemptions; }
            entry.DeleteStarted = true;
            await save();
            if (IsRetryable(entry))
            {
                if (!await StillMatches(entry, owner, legacy, current, renamed: true)) { return Reason.ChangedOriginal; }
                if (await legacy.HasPendingMigrationRedemptions(owner, original.id)) { return Reason.PendingRedemptions; }
            }
            await legacy.DeleteMigrationReward(owner, original.id);
            return Reason.None;
        }
    }
}
