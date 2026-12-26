using MixItUp.Base.Model;
using MixItUp.Base.Model.Settings;
using MixItUp.Base.Model.Twitch.ChannelPoints;
using MixItUp.Base.Model.Web;
using MixItUp.Base.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.Twitch.New
{
    public static class TwitchAuthenticationMigrationService
    {
        internal sealed class AuthorizationUnavailable : Result
        {
            internal AuthorizationUnavailable(string message) : base(message) { }
        }

        public static Task<Result> Migrate(SettingsV3Model settings, bool authorizeOnly = false, CancellationToken cancellationToken = default)
        {
            if (!settings.StreamingPlatformAuthentications.TryGetValue(StreamingPlatformTypeEnum.Twitch, out var authentication) ||
                authentication.UserOAuthToken == null)
            {
                return Task.FromResult(new Result());
            }
            return SettingsUpdateService.WithStrictDatabaseErrors(() => MigrateInternal(settings, authentication,
                new TwitchService(TwitchSession.StreamerScopes, useLegacyApplication: true), new TwitchService(TwitchSession.StreamerScopes),
                new TwitchService(TwitchSession.BotScopes, isBotService: true), authorizeOnly, cancellationToken));
        }

        // Keep this one-shot request outside restorable backups.
        internal static async Task RequestRewardRetry(SettingsV3Model settings)
        {
            if (!TwitchRewardMigration.CanRetry(settings.TwitchAuthenticationMigration)) { return; }
            string path = TwitchRewardMigrationRecovery.GetPath(settings) + ".retry";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            await File.WriteAllTextAsync(path, settings.TwitchAuthenticationMigration.UserID);
        }

        private static async Task RetrySkippedRewards(SettingsV3Model settings, StreamingPlatformAuthenticationSettingsModel auth,
            TwitchService legacy, TwitchService current)
        {
            var state = settings.TwitchAuthenticationMigration;
            string path = TwitchRewardMigrationRecovery.GetPath(settings) + ".retry";
            if (!File.Exists(path)) { return; }
            string requestedOwner = await File.ReadAllTextAsync(path);
            File.Delete(path);
            if (!TwitchRewardMigration.CanRetry(state) || requestedOwner != state.UserID || auth.UserID != state.UserID) { return; }

            foreach (string json in (await ReadCommands(settings)).Values) { JObject.Parse(json); }
            try
            {
                await Authorize(current, auth.UserOAuthToken, TwitchSession.StreamerScopes, state.UserID);
                auth.UserOAuthToken = current.GetOAuthTokenCopy();
                await SaveProgress(settings);
                await Authorize(legacy, null, TwitchSession.StreamerScopes, state.UserID);
                await TwitchRewardMigration.Run(state, legacy, current, () => SaveProgress(settings), retrySkipped: true,
                    confirmChanged: (saved, live) => DialogHelper.ShowConfirmation(RewardChanges(saved, live)));
            }
            catch (Exception ex) when (ex is HttpRestRequestException or System.Net.Http.HttpRequestException or
                TimeoutException or OperationCanceledException || ex.Message == Resources.TwitchMigrationFailed ||
                ex.Message == Resources.TwitchMigrationAccountMismatch)
            {
                Logger.Log(LogLevel.Warning, $"Twitch reward recovery paused ({ex.GetType().Name}).");
                if (ex.Message == Resources.TwitchMigrationAccountMismatch) { await DialogHelper.ShowMessage(ex.Message); }
            }
        }

        internal static async Task<Result> MigrateInternal(SettingsV3Model settings, StreamingPlatformAuthenticationSettingsModel authentication,
            TwitchService oldService, TwitchService newService, TwitchService botService, bool authorizeOnly = false, CancellationToken cancellationToken = default)
        {
            string phase = "authorization";
            try
            {
                if (string.IsNullOrWhiteSpace(newService.ClientID) || string.IsNullOrWhiteSpace(newService.ClientSecret))
                {
                    throw new InvalidOperationException("Updated Twitch application credentials are missing");
                }
                bool recoveredOwner = false;
                if (string.IsNullOrEmpty(authentication.UserID) || string.IsNullOrEmpty(authentication.ChannelID))
                {
                    string recordOwner = await TwitchRewardMigrationRecovery.GetRecordOwner(settings);
                    var owners = new[] { authentication.UserID, authentication.ChannelID, settings.TwitchAuthenticationMigration?.UserID, recordOwner }
                        .Where(owner => !string.IsNullOrEmpty(owner)).Distinct().ToList();
                    if (owners.Count > 1) { throw TwitchRewardMigrationRecovery.InvalidRecord("owner mismatch"); }
                    var service = IsLegacy(authentication.UserOAuthToken) ? oldService : newService;
                    // Reauthorize the original client first. The new client must match the verified streamer.
                    string owner = owners.Count == 0
                        ? await VerifySavedOwner(service, authentication, cancellationToken)
                        : (string)(await Authorize(service, authentication.UserOAuthToken, TwitchSession.StreamerScopes, owners[0], cancellationToken, allowAccountSelection: true))["user_id"];
                    await TwitchRewardMigrationRecovery.Restore(settings, owner);
                    var previousToken = authentication.UserOAuthToken;
                    string previousUser = authentication.UserID;
                    string previousChannel = authentication.ChannelID;
                    try
                    {
                        authentication.UserOAuthToken = service.GetOAuthTokenCopy();
                        authentication.UserID = authentication.ChannelID = owner;
                        await SettingsService.WithFileSnapshot(async () =>
                        {
                            await FileSerializerHelper.SerializeSettingsToFile(settings.SettingsFilePath, settings);
                            File.Copy(settings.SettingsFilePath, settings.SettingsLocalBackupFilePath, overwrite: true);
                        });
                    }
                    catch
                    {
                        authentication.UserOAuthToken = previousToken;
                        authentication.UserID = previousUser;
                        authentication.ChannelID = previousChannel;
                        throw;
                    }
                }
                else
                {
                    if (authentication.UserID != authentication.ChannelID) { throw TwitchRewardMigrationRecovery.InvalidRecord("owner mismatch"); }
                    recoveredOwner = await TwitchRewardMigrationRecovery.Restore(settings, authentication.UserID, async () =>
                    {
                        var service = IsLegacy(authentication.UserOAuthToken) ? oldService : newService;
                        var validation = await Authorize(service, authentication.UserOAuthToken, TwitchSession.StreamerScopes,
                            authentication.UserID, cancellationToken, allowAccountSelection: true);
                        authentication.UserOAuthToken = service.GetOAuthTokenCopy();
                        return (string)validation["user_id"];
                    });
                }
                var state = settings.TwitchAuthenticationMigration;
                if (state != null)
                {
                    TwitchRewardMigrationRecovery.ValidateInventory(state.Rewards, state.ExistingNewRewardIDs, state.Completed);
                }
                if (!authorizeOnly && (state != null || IsLegacy(authentication.UserOAuthToken)) &&
                    (state?.CredentialsCleared != true || state.CredentialCleanupVersion < 1) && File.Exists(settings.DatabaseFilePath) &&
                    ServiceManager.Get<IDatabaseService>() is ISettingsHistoryRecovery recovery)
                {
                    phase = "database verification";
                    await recovery.EnsureReadableHistory(settings.DatabaseFilePath);
                    phase = "authorization";
                }
                bool migrateStreamer = IsLegacy(authentication.UserOAuthToken);
                bool migrateBot = authentication.BotOAuthToken != null && IsLegacy(authentication.BotOAuthToken);
                bool rewardsAlreadyMigrated = state?.Completed == true;
                if (rewardsAlreadyMigrated && !migrateStreamer && !migrateBot)
                {
                    if (authentication.UserOAuthToken.clientID != newService.ClientID)
                    {
                        throw new InvalidOperationException(Resources.TwitchMigrationAccountMismatch);
                    }
                    if ((authorizeOnly || state.VerifyRewardLinks) && !recoveredOwner)
                    {
                        await Authorize(newService, authentication.UserOAuthToken, TwitchSession.StreamerScopes, state.UserID, cancellationToken, allowAccountSelection: true);
                        authentication.UserOAuthToken = newService.GetOAuthTokenCopy();
                    }
                    if (authorizeOnly)
                    {
                        await SaveProgress(settings);
                        return new Result();
                    }
                    phase = "reward recovery";
                    await RetrySkippedRewards(settings, authentication, oldService, newService);
                    phase = "command mapping";
                    await RemapCommands(settings, TwitchRewardMigration.Mappings(state));
                    if (state.VerifyRewardLinks)
                    {
                        phase = "reward verification";
                        await VerifyLinkedRewards(settings, state.UserID, newService);
                        state.VerifyRewardLinks = false;
                        await SaveProgress(settings);
                    }
                    phase = "credential cleanup";
                    await ClearStoredCredentials(settings);
                    return new Result();
                }
                if (state == null && !migrateStreamer && !migrateBot)
                {
                    if (authentication.UserOAuthToken.clientID != newService.ClientID)
                    {
                        throw new InvalidOperationException(Resources.TwitchMigrationAccountMismatch);
                    }
                    return new Result();
                }
                if (state == null)
                {
                    state = new TwitchAuthenticationMigrationModel { UserID = authentication.UserID };
                    settings.TwitchAuthenticationMigration = state;
                    await SaveProgress(settings);
                }
                if (string.IsNullOrEmpty(state.UserID) || state.UserID != authentication.UserID)
                {
                    throw new InvalidOperationException(Resources.TwitchMigrationAccountMismatch);
                }
                if (rewardsAlreadyMigrated && migrateBot) { state.AuthenticationConfirmed = false; }

                string streamerName = null;
                if (migrateStreamer && !rewardsAlreadyMigrated)
                {
                    JObject validation = await Authorize(oldService, authentication.UserOAuthToken, TwitchSession.StreamerScopes, state.UserID, cancellationToken, allowAccountSelection: true);
                    streamerName = (string)validation["login"];
                    authentication.UserOAuthToken = oldService.GetOAuthTokenCopy();
                    await SaveProgress(settings);
                }
                JObject userValidation = await newService.ValidateOrRefreshMigrationToken(state.NewUserToken ?? (migrateStreamer ? null : authentication.UserOAuthToken),
                    TwitchSession.StreamerScopes, state.UserID);
                JObject botValidation = null;
                bool hasBot = authentication.BotOAuthToken != null;
                if (hasBot)
                {
                    if (string.IsNullOrEmpty(authentication.BotID)) { throw new InvalidOperationException(Resources.TwitchMigrationAccountMismatch); }
                    botValidation = await botService.ValidateOrRefreshMigrationToken(state.NewBotToken ?? (migrateBot ? null : authentication.BotOAuthToken),
                        TwitchSession.BotScopes, authentication.BotID);
                }

                string botName = (string)botValidation?["login"];
                if (hasBot && botName == null && ((migrateStreamer && !rewardsAlreadyMigrated) || userValidation != null))
                {
                    botName = (await (migrateStreamer && !rewardsAlreadyMigrated ? oldService : newService)
                        .GetNewAPIUserByID(authentication.BotID))?.login;
                }
                var prompt = new TwitchAuthenticationMigrationDialogModel
                {
                    StreamerName = streamerName ?? (string)userValidation?["login"] ?? Resources.StreamerAccount,
                    HasBot = hasBot,
                    BotName = hasBot ? botName ?? Resources.BotAccount : null,
                    StreamerAuthenticated = userValidation != null,
                    BotAuthenticated = botValidation != null,
                };
                if (userValidation != null) { state.NewUserToken = newService.GetOAuthTokenCopy(); }
                if (botValidation != null) { state.NewBotToken = botService.GetOAuthTokenCopy(); }
                prompt.LoginStreamer = token => LoginFromDialog(newService, state.UserID, TwitchSession.StreamerScopes, token, prompt.SetSignInLink, async () =>
                {
                    state.NewUserToken = newService.GetOAuthTokenCopy();
                    await SaveProgress(settings);
                });
                prompt.LoginBot = token => LoginFromDialog(botService, authentication.BotID, TwitchSession.BotScopes, token, prompt.SetSignInLink, async () =>
                {
                    state.NewBotToken = botService.GetOAuthTokenCopy();
                    await SaveProgress(settings);
                });
                if (!state.AuthenticationConfirmed || !prompt.StreamerAuthenticated || (hasBot && !prompt.BotAuthenticated))
                {
                    if (!await DialogHelper.ShowTwitchAuthenticationMigration(prompt) || !prompt.CanContinue)
                    {
                        return new AuthorizationUnavailable(Resources.TwitchMigrationOffline);
                    }
                }
                if (!prompt.BotAuthenticated) { state.NewBotToken = null; }
                state.AuthenticationConfirmed = true;
                state.CredentialsCleared = false;
                await SaveProgress(settings);

                // Accounts can complete both authorizations while commands are loaded. Only profile open may remap them.
                if (authorizeOnly) { return new Result(); }
                if (!rewardsAlreadyMigrated)
                {
                    // Read all command JSON before any remote deletion. Unknown command fields are preserved.
                    phase = "inventory";
                    await ReadCommands(settings);
                    if (!state.InventorySaved)
                    {
                        List<CustomChannelPointRewardModel> originals = migrateStreamer
                            ? await oldService.GetMigrationRewards(state.UserID) : new List<CustomChannelPointRewardModel>();
                        List<CustomChannelPointRewardModel> replacements = await newService.GetMigrationRewards(state.UserID);
                        state.ExistingNewRewardIDs = replacements.Select(r => r.id).ToList();
                        state.Rewards = originals.Select(r => new TwitchRewardMigrationModel { Original = r }).ToList();
                        state.InventorySaved = true;
                        await SaveProgress(settings);
                    }

                    phase = "reward recreation";
                    await TwitchRewardMigration.Run(state, migrateStreamer ? oldService : null, newService, () => SaveProgress(settings));
                    phase = "command mapping";
                    await RemapCommands(settings, TwitchRewardMigration.Mappings(state));
                }

                // Completed remote migration can outlive a restored command database or legacy credentials.
                if (rewardsAlreadyMigrated)
                {
                    phase = "command mapping";
                    await RemapCommands(settings, TwitchRewardMigration.Mappings(state));
                }
                if (state.VerifyRewardLinks)
                {
                    phase = "reward verification";
                    await VerifyLinkedRewards(settings, state.UserID, newService);
                    state.VerifyRewardLinks = false;
                }

                authentication.UserOAuthToken = state.NewUserToken;
                authentication.BotOAuthToken = state.NewBotToken;
                if (authentication.BotOAuthToken == null) { authentication.BotID = null; }
                state.NewUserToken = null;
                state.NewBotToken = null;
                state.Completed = true;
                phase = "credential cleanup";
                await SaveProgress(settings);
                await ClearStoredCredentials(settings);
                Logger.Log(LogLevel.Information, $"Twitch application migration completed. {TwitchRewardMigration.Mappings(state).Count} mapped, {state.Rewards.Count(r => r.SkipReason != TwitchRewardSkipReason.None)} skipped.");
                return new Result();
            }
            catch (Exception ex)
            {
                // Keep credentials, request bodies and token responses out of migration diagnostics.
                Logger.Log(LogLevel.Error, "Twitch application migration stopped during " + phase + ": " + ex.GetType().Name +
                    (ex.Data["RecoveryReason"] is string reason ? " (" + reason + ")" : ex.Message == Resources.TwitchMigrationAccountMismatch ? " (owner mismatch)" : string.Empty));
                if (phase == "database verification" || phase == "credential cleanup" && ex is System.Data.Common.DbException)
                {
                    return new Result(Resources.TwitchMigrationDatabaseError);
                }
                if (phase == "authorization" && ex is TimeoutException)
                {
                    return new AuthorizationUnavailable(Resources.AuthenticationTimedOut);
                }
                if (ex.Message == Resources.TwitchMigrationAccountMismatch)
                {
                    return new AuthorizationUnavailable(Resources.TwitchMigrationAccountMismatch);
                }
                if (ex.Data["RecoveryReason"] is "missing saved identity" or "owner mismatch")
                {
                    return new AuthorizationUnavailable(Resources.TwitchMigrationAccountMismatch);
                }
                if ((phase == "authorization" && (ex is System.Net.Http.HttpRequestException or OperationCanceledException ||
                        ex.Message == Resources.TwitchMigrationFailed)) ||
                    ex is HttpRestRequestException { Response.StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden })
                {
                    return new AuthorizationUnavailable(Resources.TwitchMigrationOffline);
                }
                return new Result(Resources.TwitchMigrationFailed);
            }
            finally
            {
                await oldService.Disable();
                await newService.Disable();
                await botService.Disable();
            }
        }

        internal static async Task<string> VerifySavedOwner(TwitchService service, StreamingPlatformAuthenticationSettingsModel authentication, CancellationToken cancellationToken = default)
        {
            var token = authentication.UserOAuthToken;
            if (token == null || (!string.IsNullOrEmpty(token.clientID) && token.clientID != service.ClientID))
            {
                throw TwitchRewardMigrationRecovery.InvalidRecord("missing saved identity");
            }
            var validation = await Authorize(service, token, TwitchSession.StreamerScopes, userID: null, cancellationToken: cancellationToken);
            string owner = (string)validation?["user_id"];
            if (string.IsNullOrEmpty(owner) || owner.Any(c => c < '0' || c > '9') || owner == authentication.BotID ||
                service.GetOAuthTokenCopy().accessToken == authentication.BotOAuthToken?.accessToken)
            {
                throw TwitchRewardMigrationRecovery.InvalidRecord("missing saved identity");
            }
            return owner;
        }

        private static bool IsLegacy(OAuthTokenModel token)
        {
            return string.IsNullOrEmpty(token.clientID) || token.clientID == TwitchService.LegacyClientID;
        }

        private static async Task<JObject> Authorize(TwitchService service, OAuthTokenModel token, IEnumerable<string> scopes, string userID,
            CancellationToken cancellationToken = default, bool allowAccountSelection = false)
        {
            JObject validation = null;
            try { validation = await service.ValidateOrRefreshMigrationToken(token, scopes, userID); }
            catch (InvalidOperationException ex) when (allowAccountSelection && ex.Message == Resources.TwitchMigrationAccountMismatch)
            {
                // A restored profile may still hold the other streamer's grant. Prompt once for the expected account.
            }
            if (validation == null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Result result = await service.ManualConnect(cancellationToken);
                if (!result.Success)
                {
                    string reason = cancellationToken.IsCancellationRequested ? "cancelled" :
                        result.Message == Resources.AuthenticationTimedOut ? "timed out" : "failed";
                    Logger.Log(LogLevel.Warning, $"Twitch migration browser authorization {reason}.");
                    if (reason == "timed out") { throw new TimeoutException(); }
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new InvalidOperationException(Resources.TwitchMigrationFailed);
                }
                validation = await service.ValidateMigrationToken(service.GetOAuthTokenCopy(), scopes, userID);
                if (validation == null) { throw new InvalidOperationException(Resources.TwitchMigrationAccountMismatch); }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return validation;
        }

        private static async Task<Result> LoginFromDialog(TwitchService service, string userID, IEnumerable<string> scopes,
            CancellationToken cancellationToken, Action<string> setSignInLink, Func<Task> save)
        {
            service.PendingAuthorizationLinkChanged += setSignInLink;
            try
            {
                await Authorize(service, null, scopes, userID, cancellationToken);
                await save();
                return new Result();
            }
            catch (Exception ex)
            {
                if (ex is TimeoutException) { return new Result(Resources.AuthenticationTimedOut); }
                return new Result(ex.Message == Resources.TwitchMigrationAccountMismatch ? ex.Message : Resources.TwitchMigrationFailed);
            }
            finally
            {
                service.PendingAuthorizationLinkChanged -= setSignInLink;
            }
        }

        internal static JObject RewardFields(CustomChannelPointRewardModel reward)
        {
            JObject result = new JObject
            {
                ["title"] = reward.title,
                ["cost"] = reward.cost,
                ["prompt"] = reward.prompt ?? string.Empty,
                ["background_color"] = reward.background_color,
                ["is_user_input_required"] = reward.is_user_input_required,
                ["should_redemptions_skip_request_queue"] = reward.should_redemptions_skip_request_queue,
                ["is_max_per_stream_enabled"] = reward.max_per_stream_setting?.is_enabled ?? false,
                ["is_max_per_user_per_stream_enabled"] = reward.max_per_user_per_stream_setting?.is_enabled ?? false,
                ["is_global_cooldown_enabled"] = reward.global_cooldown_setting?.is_enabled ?? false,
            };
            if (reward.max_per_stream_setting?.max_per_stream > 0) { result["max_per_stream"] = reward.max_per_stream_setting.max_per_stream; }
            if (reward.max_per_user_per_stream_setting?.max_per_user_per_stream > 0) { result["max_per_user_per_stream"] = reward.max_per_user_per_stream_setting.max_per_user_per_stream; }
            if (reward.global_cooldown_setting?.global_cooldown_seconds > 0) { result["global_cooldown_seconds"] = reward.global_cooldown_setting.global_cooldown_seconds; }
            return result;
        }

        internal static string RewardChanges(CustomChannelPointRewardModel saved, CustomChannelPointRewardModel live)
        {
            var changes = new List<string>();
            string Display(object value) => value is bool enabled ? (enabled ? Resources.Yes : Resources.No) :
                string.IsNullOrEmpty(value?.ToString()) ? "—" : value.ToString();
            void Compare(string label, object previous, object current)
            {
                if (!Equals(previous, current)) { changes.Add($"{label}   {Display(previous)} → {Display(current)}"); }
            }
            Compare(Resources.Title, saved.title, live.title);
            Compare(Resources.Cost, saved.cost, live.cost);
            Compare(Resources.Description, saved.prompt ?? "", live.prompt ?? "");
            Compare(Resources.BackgroundColor, saved.background_color?.ToUpperInvariant(), live.background_color?.ToUpperInvariant());
            Compare(Resources.Enable, saved.is_enabled, live.is_enabled);
            Compare(Resources.Pause, saved.is_paused, live.is_paused);
            Compare(Resources.RewardInputRequired, saved.is_user_input_required, live.is_user_input_required);
            Compare(Resources.RewardSkipQueue, saved.should_redemptions_skip_request_queue, live.should_redemptions_skip_request_queue);
            Compare(Resources.ChannelPointsRewardMaxPerStream, saved.max_per_stream_setting?.is_enabled == true ? saved.max_per_stream_setting.max_per_stream : null,
                live.max_per_stream_setting?.is_enabled == true ? live.max_per_stream_setting.max_per_stream : null);
            Compare(Resources.ChannelPointsRewardMaxPerUser, saved.max_per_user_per_stream_setting?.is_enabled == true ? saved.max_per_user_per_stream_setting.max_per_user_per_stream : null,
                live.max_per_user_per_stream_setting?.is_enabled == true ? live.max_per_user_per_stream_setting.max_per_user_per_stream : null);
            Compare($"{Resources.Cooldown} ({Resources.Seconds})", saved.global_cooldown_setting?.is_enabled == true ? saved.global_cooldown_setting.global_cooldown_seconds : null,
                live.global_cooldown_setting?.is_enabled == true ? live.global_cooldown_setting.global_cooldown_seconds : null);
            return string.Format(Resources.RewardChangedConfirmation, live.title, string.Join(Environment.NewLine, changes));
        }

        internal static bool SameDefinition(CustomChannelPointRewardModel first, CustomChannelPointRewardModel second)
        {
            JObject Normalize(CustomChannelPointRewardModel reward)
            {
                JObject fields = RewardFields(reward);
                if (!(bool)fields["is_max_per_stream_enabled"]) { fields.Remove("max_per_stream"); }
                if (!(bool)fields["is_max_per_user_per_stream_enabled"]) { fields.Remove("max_per_user_per_stream"); }
                if (!(bool)fields["is_global_cooldown_enabled"]) { fields.Remove("global_cooldown_seconds"); }
                fields["background_color"] = reward.background_color?.ToUpperInvariant();
                return fields;
            }
            return JToken.DeepEquals(Normalize(first), Normalize(second));
        }

        private static Task SaveProgress(SettingsV3Model settings)
        {
            return SettingsService.WithFileSnapshot(async () =>
            {
                // Sessions are not initialized yet, so CopyLatestValues would erase their saved tokens.
                await TwitchRewardMigrationRecovery.Save(settings);
                await FileSerializerHelper.SerializeSettingsToFile(settings.SettingsFilePath, settings);
                File.Copy(settings.SettingsFilePath, settings.SettingsLocalBackupFilePath, overwrite: true);
            });
        }

        private static async Task<Dictionary<string, string>> ReadCommands(SettingsV3Model settings)
        {
            var commands = new Dictionary<string, string>();
            await ServiceManager.Get<IDatabaseService>().Read(settings.DatabaseFilePath, "SELECT ID, Data FROM Commands", row =>
            {
                string json = (string)row["Data"];
                JObject.Parse(json);
                commands.Add(row["ID"].ToString(), json);
            });
            return commands;
        }

        private static async Task VerifyLinkedRewards(SettingsV3Model settings, string owner, TwitchService service)
        {
            var commands = await ReadCommands(settings);
            var links = commands.Values.SelectMany(json => RewardLinks(JObject.Parse(json))).Select(link => link.ID).Distinct().ToList();
            if (links.Count == 0) { return; }
            var channelRewards = await service.GetMigrationRewards(owner, manageableOnly: false);
            var missing = links.Except(channelRewards.Select(reward => reward.id)).ToList();
            Logger.Log(LogLevel.Information, $"Twitch account recovery verified {links.Count - missing.Count} of {links.Count} linked channel rewards.");
            if (missing.Count > 0)
            {
                Logger.Log(LogLevel.Warning, "Twitch did not return these linked rewards. The command links were retained: " + string.Join(", ", missing));
            }
        }

        internal static IEnumerable<(JProperty Property, Guid ID)> RewardLinks(JObject command)
        {
            foreach (JProperty property in command.Descendants().OfType<JProperty>().Where(p => p.Name == "ChannelPointRewardID"))
            {
                string type = (string)property.Parent["$type"];
                if (type != null && (type.StartsWith("MixItUp.Base.Model.Commands.TwitchChannelPointsCommandModel,", StringComparison.Ordinal) ||
                    type.StartsWith("MixItUp.Base.Model.Actions.TwitchActionModel,", StringComparison.Ordinal)) &&
                    Guid.TryParse((string)property.Value, out Guid id) && id != Guid.Empty)
                {
                    yield return (property, id);
                }
            }
        }

        internal static string RemapCommand(string json, IReadOnlyDictionary<Guid, Guid> mapping)
        {
            JObject command = JObject.Parse(json);
            bool changed = false;
            foreach (var link in RewardLinks(command))
            {
                if (mapping.TryGetValue(link.ID, out Guid newID) && newID != Guid.Empty)
                {
                    link.Property.Value = newID.ToString();
                    changed = true;
                }
            }
            return changed ? command.ToString(Formatting.None) : json;
        }

        private static async Task RemapCommands(SettingsV3Model settings, IReadOnlyDictionary<Guid, Guid> mapping)
        {
            if (mapping.Count == 0) { return; }
            Dictionary<string, string> commands = await ReadCommands(settings);
            var updates = commands.Select(c => new { c.Key, Before = c.Value, After = RemapCommand(c.Value, mapping) })
                .Where(c => c.Before != c.After).ToList();
            await ServiceManager.Get<IDatabaseService>().BulkWrite(settings.DatabaseFilePath, "UPDATE Commands SET Data = $Data WHERE ID = $ID",
                updates.Select(c => new Dictionary<string, object> { ["$ID"] = c.Key, ["$Data"] = c.After }));
            Dictionary<string, string> verified = await ReadCommands(settings);
            if (updates.Any(c => !verified.TryGetValue(c.Key, out string value) || value != c.After) ||
                verified.Values.Any(c => RemapCommand(c, mapping) != c))
            {
                throw new IOException("Twitch command mapping was not saved");
            }
        }

        private static async Task ClearStoredCredentials(SettingsV3Model settings)
        {
            var state = settings.TwitchAuthenticationMigration;
            if (state.CredentialsCleared && state.CredentialCleanupVersion >= 1) { return; }
            await ClearHistoryCredentials(settings.DatabaseFilePath);

            // Pre-upgrade snapshots are owned by this profile. Exported backups remain user-owned.
            string backupRoot = Path.Combine(Path.GetDirectoryName(settings.SettingsFilePath), "MigrationBackups");
            if (Directory.Exists(backupRoot) && (File.GetAttributes(backupRoot) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Linked migration backup directory");
            }
            string root = Path.Combine(backupRoot, settings.ID.ToString());
            if (Directory.Exists(root))
            {
                var directories = new Stack<DirectoryInfo>();
                directories.Push(new DirectoryInfo(root));
                while (directories.Count > 0)
                {
                    DirectoryInfo directory = directories.Pop();
                    if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) { throw new IOException("Linked migration backup directory"); }
                    foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
                    {
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) { throw new IOException("Linked migration backup entry"); }
                        if (entry is DirectoryInfo child) { directories.Push(child); }
                        else if (entry.Name.EndsWith(".db3", StringComparison.OrdinalIgnoreCase))
                        {
                            await ClearHistoryCredentials(entry.FullName);
                        }
                        else if (entry.Name.EndsWith(".miu3", StringComparison.OrdinalIgnoreCase) ||
                            entry.Name.EndsWith(".miu3.backup", StringComparison.OrdinalIgnoreCase))
                        {
                            JObject snapshot = JObject.Parse(await File.ReadAllTextAsync(entry.FullName));
                            if (!Guid.TryParse((string)snapshot["ID"], out Guid id) || id != settings.ID)
                            {
                                throw new InvalidDataException("Migration backup belongs to another profile");
                            }
                            if (snapshot["StreamingPlatformAuthentications"]?["Twitch"] is JObject twitch)
                            {
                                twitch.Remove("UserOAuthToken");
                                twitch.Remove("BotOAuthToken");
                            }
                            snapshot.Remove("TwitchAuthenticationMigration");
                            string temporary = entry.FullName + ".cleanup";
                            await File.WriteAllTextAsync(temporary, snapshot.ToString(Formatting.None));
                            File.Move(temporary, entry.FullName, overwrite: true);
                        }
                    }
                }
            }
            int previousVersion = state.CredentialCleanupVersion;
            bool previouslyCleared = state.CredentialsCleared;
            try
            {
                state.CredentialCleanupVersion = 1;
                state.CredentialsCleared = true;
                await SaveProgress(settings);
            }
            catch
            {
                state.CredentialCleanupVersion = previousVersion;
                state.CredentialsCleared = previouslyCleared;
                throw;
            }
        }

        private static async Task ClearHistoryCredentials(string databasePath)
        {
            bool historyExists = false;
            await ServiceManager.Get<IDatabaseService>().Read(databasePath,
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'SettingsBackupHistory'", row => historyExists = true);
            if (historyExists)
            {
                bool invalidHistory = false;
                await ServiceManager.Get<IDatabaseService>().Read(databasePath,
                    "SELECT ID FROM SettingsBackupHistory WHERE NOT json_valid(SettingsJSON) LIMIT 1", row => invalidHistory = true);
                if (invalidHistory) { throw new InvalidDataException("Unreadable settings backup history"); }
                // Historical snapshots cannot restore obsolete Twitch credentials or migration progress.
                await ServiceManager.Get<IDatabaseService>().Write(databasePath,
                    "UPDATE SettingsBackupHistory SET SettingsJSON = json_remove(SettingsJSON, '$.StreamingPlatformAuthentications.Twitch.UserOAuthToken', '$.StreamingPlatformAuthentications.Twitch.BotOAuthToken', '$.TwitchAuthenticationMigration') WHERE json_valid(SettingsJSON)");
            }
        }
    }
}
