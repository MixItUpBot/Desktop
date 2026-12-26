using MixItUp.Base.Model.Actions;
using MixItUp.Base.Model.Commands;
using MixItUp.Base.Model.Commands.Games;
using MixItUp.Base.Model.Currency;
using MixItUp.Base.Model.Overlay;
using MixItUp.Base.Model.Overlay.Widgets;
using MixItUp.Base.Model.Settings;
using MixItUp.Base.Model.Twitch.Bits;
using MixItUp.Base.Model.Web;
using MixItUp.Base.Util;
using MixItUp.Base.ViewModel.Overlay;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services
{
    public enum SettingsBackupRateEnum
    {
        None = 0,
        Daily,
        Weekly,
        Monthly,
    }

    public static class OAuthTokenModelStaticMethods
    {
        public static void Reset(this OAuthTokenModel token)
        {
            if (token != null)
            {
                token.accessToken = String.Empty;
                token.refreshToken = String.Empty;
            }
        }
    }

    public class SettingsService
    {
        private static SemaphoreSlim semaphore = new SemaphoreSlim(1);

        public void Initialize() { Directory.CreateDirectory(SettingsV3Model.SettingsDirectoryName); }

        public static async Task WithFileSnapshot(Func<Task> snapshot)
        {
            await semaphore.WaitAsync();
            try { await snapshot(); }
            finally { semaphore.Release(); }
        }

        public async Task<IEnumerable<SettingsV3Model>> GetAllSettings()
        {
            bool backupSettingsLoaded = false;
            bool settingsLoadFailure = false;

            List<SettingsV3Model> allSettings = new List<SettingsV3Model>();
            foreach (string filePath in Directory.GetFiles(SettingsV3Model.SettingsDirectoryName))
            {
                if (filePath.EndsWith(SettingsV3Model.SettingsFileExtension))
                {
                    SettingsV3Model setting = null;
                    bool allowBackup = true;
                    try
                    {
                        setting = await this.LoadSettings(filePath);
                        if (setting != null)
                        {
                            allSettings.Add(setting);
                        }
                    }
                    catch (UnsupportedSettingsVersionException ex)
                    {
                        allowBackup = false;
                        Logger.Log(ex);
                    }
                    catch (Exception ex)
                    {
                        Logger.Log(ex);
                    }

                    if (setting == null && allowBackup)
                    {
                        string localBackupFilePath = string.Format($"{filePath}.{SettingsV3Model.SettingsLocalBackupFileExtension}");
                        if (File.Exists(localBackupFilePath))
                        {
                            try
                            {
                                setting = await this.LoadSettings(localBackupFilePath);
                                if (setting != null)
                                {
                                    allSettings.Add(setting);
                                    backupSettingsLoaded = true;
                                    Logger.Log(LogLevel.Error, $"Used settings backup file for settings ID {setting.ID}.");
                                }
                            }
                            catch (Exception ex)
                            {
                                Logger.Log(ex);
                            }
                        }
                    }

                    if (setting == null)
                    {
                        settingsLoadFailure = true;
                    }
                }
            }

            if (!string.IsNullOrEmpty(ChannelSession.AppSettings.SettingsRestoreFilePath))
            {
                try
                {
                    var app = ChannelSession.AppSettings;
                    string archive = app.SettingsRestoreFilePath;
                    Guid replace = app.SettingsToReplaceDuringRestore;
                    Guid request = app.SettingsRestoreRequestID;
                    // Commit consumption before touching a live profile, even on a failed restore.
                    ClearRestoreRequest(app);
                    string digest = null;
                    try
                    {
                        string receipt = RestoreReceipt(request);
                        if (request != Guid.Empty && File.Exists(receipt))
                        {
                            digest = await File.ReadAllTextAsync(receipt);
                            File.Delete(receipt);
                        }
                    }
                    finally { await app.SaveRestoreRequest(); }
                    if (string.IsNullOrEmpty(digest))
                    {
                        // Older builds also left completed requests on disk. Require a fresh selection.
                        await DialogHelper.ShowMessage(Resources.RestoreSelectAgain);
                    }
                    else
                    {
                        await ApplyRestore(archive, digest, replace, allSettings);
                        return await this.GetAllSettings();
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log(ex);
                    await DialogHelper.ShowMessage(Resources.FailedToRestoreSettings);
                }
            }
            else if (ChannelSession.AppSettings.SettingsToDelete != Guid.Empty)
            {
                try
                {
                    Logger.Log(LogLevel.Debug, "Settings deletion detected, starting deletion process");

                    SettingsV3Model settings = allSettings.FirstOrDefault(s => s.ID.Equals(ChannelSession.AppSettings.SettingsToDelete));
                    ChannelSession.AppSettings.SettingsToDelete = Guid.Empty;

                    if (settings != null)
                    {
                        File.Delete(settings.SettingsFilePath);
                        File.Delete(settings.DatabaseFilePath);

                        return await this.GetAllSettings();
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log(ex);
                    await DialogHelper.ShowMessage(Resources.FailedToDeleteSettings);
                }
            }

            if (backupSettingsLoaded)
            {
                await DialogHelper.ShowMessage(Resources.BackupSettingsLoadedError);
            }
            if (settingsLoadFailure)
            {
                await DialogHelper.ShowMessage(Resources.SettingsLoadFailure);
            }

            // Empty out all restore and deleting values to ensure they are clear
            ChannelSession.AppSettings.SettingsRestoreFilePath = null;
            ChannelSession.AppSettings.SettingsToReplaceDuringRestore = Guid.Empty;
            ChannelSession.AppSettings.SettingsToDelete = Guid.Empty;

            return allSettings;
        }

        public async Task Initialize(SettingsV3Model settings)
        {
            await settings.Initialize();
            await settings.BackupSettingsToDatabase();
        }

        public async Task Save(SettingsV3Model settings, bool throwOnError = false)
        {
            if (settings != null)
            {
                Logger.Log(LogLevel.Debug, "Settings save operation started");

                try
                {
                    await semaphore.WaitAsync();

                    settings.CopyLatestValues();

                    try
                    {
                        await FileSerializerHelper.SerializeSettingsToFile(settings.SettingsFilePath, settings);
                    }
                    catch (Exception ex)
                    {
                        Logger.Log(LogLevel.Error, $"Failed to save settings file for settings ID {settings.ID}.");
                        Logger.Log(ex);
                        if (throwOnError) { throw; }
                    }

                    try
                    {
                        await settings.SaveDatabaseData();
                    }
                    catch (Exception ex)
                    {
                        Logger.Log(LogLevel.Error, $"Failed to save settings database for settings ID {settings.ID}.");
                        Logger.Log(ex);
                        if (throwOnError) { throw; }
                    }
                }
                finally
                {
                    semaphore.Release();
                }

                Logger.Log(LogLevel.Debug, "Settings save operation finished");
            }
        }    

        public async Task SavePackagedBackup(SettingsV3Model settings, string filePath)
        {
            await this.Save(ChannelSession.Settings);

            try
            {
                if (Directory.Exists(Path.GetDirectoryName(filePath)))
                {
                    if (File.Exists(filePath))
                    {
                        File.Delete(filePath);
                    }

                    ServiceManager.Get<IDatabaseService>().ClearAllPools();

                    using (ZipArchive zipFile = ZipFile.Open(filePath, ZipArchiveMode.Create))
                    {
                        zipFile.CreateEntryFromFile(settings.SettingsFilePath, Path.GetFileName(settings.SettingsFilePath));
                        zipFile.CreateEntryFromFile(settings.DatabaseFilePath, Path.GetFileName(settings.DatabaseFilePath));
                    }
                    return;
                }
                else
                {
                    Logger.Log(LogLevel.Error, $"Directory does not exist for saving packaged backup: {filePath}");
                }
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }

            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
            await DialogHelper.ShowMessage(MixItUp.Base.Resources.BackupGenerationFailed);
        }

        private static void ClearRestoreRequest(ApplicationSettingsV2Model app)
        {
            app.SettingsRestoreFilePath = null;
            app.SettingsToReplaceDuringRestore = Guid.Empty;
            app.SettingsRestoreRequestID = Guid.Empty;
        }

        private static string RestoreReceipt(Guid request) => Path.Combine(SettingsV3Model.SettingsDirectoryName, request + ".restore-request");

        private static void RemoveRestoreStage(string directory)
        {
            try { if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
            catch (Exception ex) { Logger.Log(ex); }
        }

        private static async Task<SettingsV3Model> ReadBackup(FileStream input, string directory)
        {
            input.Position = 0;
            using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
            var file = zip.Entries.Single(e => e.Name.EndsWith(".miu3", StringComparison.OrdinalIgnoreCase));
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "D", out Guid id) || id == Guid.Empty)
            {
                throw new InvalidDataException(Resources.SettingsBackupNotValid);
            }
            var expected = new SettingsV3Model { ID = id };
            var names = new List<string> { expected.SettingsFileName, expected.DatabaseFileName };
            foreach (string suffix in new[] { "-journal", "-wal", "-shm" })
            {
                string companion = expected.DatabaseFileName + suffix;
                if (zip.Entries.Any(e => companion.Equals(e.FullName, StringComparison.OrdinalIgnoreCase))) { names.Add(companion); }
            }
            if (zip.Entries.Count != names.Count) { throw new InvalidDataException(Resources.SettingsBackupNotValid); }
            foreach (string name in names)
            {
                var entry = zip.Entries.Single(e => name.Equals(e.FullName, StringComparison.OrdinalIgnoreCase));
                string path = Path.Combine(directory, name);
                entry.ExtractToFile(path);
                if ((entry.Length == 0 && name == expected.DatabaseFileName) || new FileInfo(path).Length != entry.Length) { throw new InvalidDataException(); }
            }
            string settingsPath = Path.Combine(directory, expected.SettingsFileName);
            int version = await SettingsV3Upgrader.GetSettingsVersion(settingsPath);
            if (version > SettingsV3Model.LatestVersion) { throw new UnsupportedSettingsVersionException(); }
            var profile = await FileSerializerHelper.DeserializeFromFile<SettingsV3Model>(settingsPath);
            if (version < 0 || profile?.ID != id) { throw new InvalidDataException(Resources.SettingsBackupNotValid); }
            return profile;
        }

        internal async Task<Result<SettingsV3Model>> QueueRestore(string filePath, Guid replace)
        {
            var app = ChannelSession.AppSettings;
            Guid request = Guid.NewGuid();
            string stage = Path.Combine(SettingsV3Model.SettingsDirectoryName, Guid.NewGuid().ToString("N") + ".restore");
            try
            {
                Directory.CreateDirectory(stage);
                using var input = File.OpenRead(filePath);
                var profile = await ReadBackup(input, stage);
                input.Position = 0;
                app.SettingsRestoreRequestID = request;
                // A failed ApplicationSettings write must not silently retry a consumed request.
                await File.WriteAllTextAsync(RestoreReceipt(request), Convert.ToHexString(await SHA256.HashDataAsync(input)));
                app.SettingsRestoreFilePath = filePath;
                app.SettingsToReplaceDuringRestore = replace;
                await app.SaveRestoreRequest();
                return new Result<SettingsV3Model>(profile);
            }
            catch (Exception ex)
            {
                ClearRestoreRequest(app);
                try { File.Delete(RestoreReceipt(request)); }
                catch (IOException cleanupError) { Logger.Log(cleanupError); }
                catch (UnauthorizedAccessException cleanupError) { Logger.Log(cleanupError); }
                Logger.Log(ex);
                return new Result<SettingsV3Model>(ex is UnsupportedSettingsVersionException ? Resources.SettingsBackupTooNew : Resources.SettingsBackupNotValid);
            }
            finally { RemoveRestoreStage(stage); }
        }

        private static async Task ApplyRestore(string filePath, string digest, Guid replace, List<SettingsV3Model> profiles)
        {
            string root = SettingsV3Model.SettingsDirectoryName;
            string stage = Path.Combine(root, Guid.NewGuid().ToString("N") + ".restore");
            Directory.CreateDirectory(stage);
            try
            {
                using var input = File.OpenRead(filePath);
                if (Convert.ToHexString(await SHA256.HashDataAsync(input)) != digest) { throw new InvalidDataException(); }
                var profile = await ReadBackup(input, stage);
                var database = ServiceManager.Get<IDatabaseService>();
                database.ClearAllPools();
                if (database is not ISettingsHistoryRecovery recovery) { throw new InvalidDataException("Cannot verify backup."); }
                await recovery.EnsureReadableBackup(Path.Combine(stage, profile.DatabaseFileName));

                var selected = profiles.FirstOrDefault(p => p.ID == replace);
                if (File.Exists(profile.SettingsFilePath) && !profiles.Any(p => p.ID == profile.ID))
                {
                    throw new InvalidDataException("Unable to preserve migration state for the existing profile.");
                }
                if (selected != null && selected.ID != profile.ID &&
                    (File.Exists(profile.SettingsFilePath) || File.Exists(profile.DatabaseFilePath)))
                {
                    throw new InvalidDataException("Backup belongs to a different existing profile.");
                }

                // A local restore cannot undo changes already made on Twitch.
                foreach (var existing in profiles.Where(p => p.ID == profile.ID || p == selected))
                {
                    await Twitch.New.TwitchRewardMigrationRecovery.Save(existing, onlyIfMissing: true);
                }
                string previous = Path.Combine(root, "RestoreBackups", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(previous);
                var moves = new Stack<(string Source, string Destination)>();
                void Move(string source, string destination)
                {
                    File.Move(source, destination);
                    moves.Push((source, destination));
                }
                try
                {
                    foreach (var old in new[] { profile, selected }.Where(p => p != null).DistinctBy(p => p.ID))
                    {
                        string db = old.DatabaseFilePath;
                        if (Path.Exists(db + ".rollback")) { throw new IOException("Unfinished database recovery."); }
                        // Hide the profile first and publish the new settings last. Keep the old pair together.
                        foreach (string path in new[] { old.SettingsFilePath, old.SettingsFilePath + ".backup", db, db + "-journal", db + "-wal", db + "-shm" })
                        {
                            if (File.Exists(path)) { Move(path, Path.Combine(previous, Path.GetFileName(path))); }
                        }
                    }
                    Move(Path.Combine(stage, profile.DatabaseFileName), profile.DatabaseFilePath);
                    foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
                    {
                        string companion = Path.Combine(stage, profile.DatabaseFileName + suffix);
                        if (File.Exists(companion)) { Move(companion, profile.DatabaseFilePath + suffix); }
                    }
                    Move(Path.Combine(stage, profile.SettingsFileName), profile.SettingsFilePath);
                }
                catch
                {
                    foreach (var move in moves) { File.Move(move.Destination, move.Source); }
                    throw;
                }
            }
            finally { RemoveRestoreStage(stage); }
        }

        public async Task<bool> PerformAutomaticBackupIfApplicable(SettingsV3Model settings)
        {
            if (settings.SettingsBackupRate != SettingsBackupRateEnum.None)
            {
                Logger.Log(LogLevel.Debug, "Checking whether to perform automatic backup");

                DateTimeOffset newResetDate = settings.SettingsLastBackup;

                if (settings.SettingsBackupRate == SettingsBackupRateEnum.Daily) { newResetDate = newResetDate.AddDays(1); }
                else if (settings.SettingsBackupRate == SettingsBackupRateEnum.Weekly) { newResetDate = newResetDate.AddDays(7); }
                else if (settings.SettingsBackupRate == SettingsBackupRateEnum.Monthly) { newResetDate = newResetDate.AddMonths(1); }

                if (newResetDate < DateTimeOffset.Now)
                {
                    string backupPath = Path.Combine(SettingsV3Model.SettingsDirectoryName, SettingsV3Model.DefaultAutomaticBackupSettingsDirectoryName);
                    if (!string.IsNullOrEmpty(settings.SettingsBackupLocation))
                    {
                        backupPath = settings.SettingsBackupLocation;
                    }

                    try
                    {
                        if (!Directory.Exists(backupPath))
                        {
                            Directory.CreateDirectory(backupPath);
                        }

                        string filePath = Path.Combine(backupPath, settings.Name + "-Backup-" + DateTimeOffset.Now.ToString("MM-dd-yyyy") + "." + SettingsV3Model.SettingsBackupFileExtension);

                        await this.SavePackagedBackup(settings, filePath);

                        settings.SettingsLastBackup = DateTimeOffset.Now;
                    }
                    catch (Exception ex)
                    {
                        Logger.Log(LogLevel.Error, "Failed to create automatic backup directory");
                        Logger.Log(ex);
                        return false;
                    }
                }
            }
            return true;
        }

        private async Task<SettingsV3Model> LoadSettings(string filePath)
        {
            return await SettingsV3Upgrader.UpgradeSettingsToLatest(filePath);
        }
    }

    public static class SettingsV3Upgrader
    {
        public static bool OverlayV3UpgradeOccurred;

        public static Task<SettingsV3Model> UpgradeSettingsToLatest(string filePath)
        {
            return SettingsUpdateService.Load(filePath);
        }

        public static async Task Version8Upgrade(int version, string filePath)
        {
            if (version < 8)
            {
                await ReplaceOAuthTokenModelClass(filePath);

                SettingsV3Model settings = await FileSerializerHelper.DeserializeFromFile<SettingsV3Model>(filePath);
                await settings.Initialize(failOnCommandErrors: true);

                if (settings.TTSMonsterOAuthToken != null)
                {
#pragma warning disable CS0612 // Type or member is obsolete
                    settings.TTSMonsterOAuthToken.accessToken = settings.TTSMonsterOAuthToken.clientSecret;
#pragma warning restore CS0612 // Type or member is obsolete
                }

                await ServiceManager.Get<SettingsService>().Save(settings, throwOnError: true);
            }
        }

        private static async Task ReplaceOAuthTokenModelClass(string filePath)
        {
            string settingsFileContents = await ServiceManager.Get<IFileService>().ReadFile(filePath);
            settingsFileContents = settingsFileContents.Replace("StreamingClient.Base.Model.OAuth.OAuthTokenModel, StreamingClient.Base", "MixItUp.Base.Model.Web.OAuthTokenModel, MixItUp.Base");
            await File.WriteAllTextAsync(filePath, settingsFileContents);
        }

        public static async Task Version7Upgrade(int version, string filePath)
        {
            if (version < 7)
            {
                await ReplaceOAuthTokenModelClass(filePath);

                SettingsV3Model settings = await FileSerializerHelper.DeserializeFromFile<SettingsV3Model>(filePath);
                await settings.Initialize(failOnCommandErrors: true);

                ChannelSession.SetChannelSessionSettings(settings);

                settings.OverlayEndpointsV3.Add(new OverlayEndpointV3Model(OverlayEndpointV3Model.DefaultOverlayName)
                {
                    ID = Guid.Empty
                });

#pragma warning disable CS0612 // Type or member is obsolete
                foreach (var kvp in settings.OverlayCustomNameAndPorts)
                {
                    settings.OverlayEndpointsV3.Add(new OverlayEndpointV3Model(kvp.Key));
                }
                settings.OverlayCustomNameAndPorts.Clear();

                foreach (var kvp in settings.Commands)
                {
                    if (kvp.Value is ActionGroupCommandModel)
                    {
                        ActionGroupCommandModel command = (ActionGroupCommandModel)kvp.Value;
                        if (command.RunOneRandomly)
                        {
                            RandomActionModel randomAction = new RandomActionModel(amount: "1", noDuplicates: false, persistNoDuplicates: false, command.Actions.ToList());
                            command.Actions.Clear();
                            command.Actions.Add(randomAction);
                            settings.Commands.ManualValueChanged(command.ID);
                        }
                    }
                    else if (kvp.Value is GameCommandModelBase)
                    {
                        GameCommandModelBase command = (GameCommandModelBase)kvp.Value;
                        foreach (CommandModelBase subCommand in command.GetInnerCommands())
                        {
                            UpdateActionsV7(settings, subCommand.Actions);
                        }
                        settings.Commands.ManualValueChanged(kvp.Key);
                    }

                    if (UpdateActionsV7(settings, kvp.Value.Actions))
                    {
                        settings.Commands.ManualValueChanged(kvp.Key);
                    }
                }

                foreach (OverlayWidgetModel widget in settings.OverlayWidgets)
                {
                    OverlayWidgetV3Model newWidget = new OverlayWidgetV3Model();

                    OverlayEndpointV3Model endpoint = settings.OverlayEndpointsV3.FirstOrDefault(e => string.Equals(e.Name, widget.OverlayName));

                    newWidget.Name = widget.Name;
                    newWidget.IsEnabled = widget.IsEnabled;
                    if (widget.Item.ItemType == OverlayItemModelTypeEnum.HTML || widget.Item.ItemType == OverlayItemModelTypeEnum.Image ||
                        widget.Item.ItemType == OverlayItemModelTypeEnum.Text || widget.Item.ItemType == OverlayItemModelTypeEnum.Video ||
                        widget.Item.ItemType == OverlayItemModelTypeEnum.YouTube)
                    {
                        newWidget.RefreshTime = widget.RefreshTime;
                    }

                    OverlayItemV3ModelBase item = SettingsV3Upgrader.ConvertOldOverlayItem(widget.Item, settings);
                    if (item != null)
                    {
                        item.ID = widget.Item.ID;
                        newWidget.Item = item;
                        if (endpoint != null && endpoint.ID != Guid.Empty)
                        {
                            newWidget.Item.OverlayEndpointID = endpoint.ID;
                        }

                        if (newWidget.Type == OverlayItemV3Type.EndCredits)
                        {
                            newWidget.IsEnabled = true;
                        }

                        if (newWidget.Type == OverlayItemV3Type.Text)
                        {
                            newWidget.Item.Javascript = OverlayResources.OverlayTextWidgetDefaultJavascript;
                        }
                        else if (newWidget.Type == OverlayItemV3Type.Image)
                        {
                            newWidget.Item.Javascript = OverlayResources.OverlayImageWidgetDefaultJavascript;
                        }
                        else if (newWidget.Type == OverlayItemV3Type.Video)
                        {
                            newWidget.Item.Javascript = OverlayResources.OverlayVideoWidgetDefaultJavascript;
                        }
                        else if (newWidget.Type == OverlayItemV3Type.YouTube)
                        {
                            newWidget.Item.Javascript = OverlayResources.OverlayYouTubeWidgetDefaultJavascript;
                        }
                        else if (newWidget.Type == OverlayItemV3Type.HTML)
                        {
                            newWidget.Item.Javascript = OverlayResources.OverlayHTMLWidgetDefaultJavascript;
                        }

                        settings.OverlayWidgetsV3.Add(newWidget);
                    }
                }
                settings.OverlayWidgets.Clear();
#pragma warning restore CS0612 // Type or member is obsolete

                ChannelSession.SetChannelSessionSettings(null);

                await ServiceManager.Get<SettingsService>().Save(settings, throwOnError: true);

                SettingsV3Upgrader.OverlayV3UpgradeOccurred = true;
            }
        }

        public static bool UpdateActionsV7(SettingsV3Model settings, IEnumerable<ActionModelBase> actions)
        {
            bool updated = false;
            foreach (ActionModelBase actionModel in actions)
            {
                if (actionModel is OverlayActionModel)
                {
                    OverlayActionModel action = (OverlayActionModel)actionModel;

#pragma warning disable CS0612 // Type or member is obsolete
                    if (action.WidgetID == Guid.Empty && action.OverlayItem != null)
                    {
                        action.Duration = action.OverlayItem.Effects.Duration.ToString();
                        if (action.OverlayItem.Effects.EntranceAnimation != OverlayItemEffectEntranceAnimationTypeEnum.None)
                        {
                            action.EntranceAnimation = new OverlayAnimationV3Model()
                            {
                                AnimateCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(action.OverlayItem.Effects.EntranceAnimation.ToString())
                            };
                        }
                        else
                        {
                            action.EntranceAnimation = new OverlayAnimationV3Model()
                            {
                                AnimateCSSAnimation = OverlayAnimateCSSAnimationType.None
                            };
                        }

                        if (action.OverlayItem.Effects.VisibleAnimation != OverlayItemEffectVisibleAnimationTypeEnum.None)
                        {
                            action.CustomAnimations.Add(new OverlayAnimationV3Model()
                            {
                                AnimateCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(action.OverlayItem.Effects.VisibleAnimation.ToString()),
                                StartTime = action.OverlayItem.Effects.Duration / 2
                            });
                        }

                        if (action.OverlayItem.Effects.ExitAnimation != OverlayItemEffectExitAnimationTypeEnum.None)
                        {
                            action.ExitAnimation = new OverlayAnimationV3Model()
                            {
                                AnimateCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(action.OverlayItem.Effects.ExitAnimation.ToString())
                            };
                        }
                        else
                        {
                            action.ExitAnimation = new OverlayAnimationV3Model()
                            {
                                AnimateCSSAnimation = OverlayAnimateCSSAnimationType.None
                            };
                        }

                        OverlayItemV3ModelBase item = SettingsV3Upgrader.ConvertOldOverlayItem(action.OverlayItem, settings);
                        if (item != null)
                        {
                            action.OverlayItemV3 = item;
                            OverlayEndpointV3Model endpoint = settings.OverlayEndpointsV3.FirstOrDefault(e => string.Equals(e.Name, action.OverlayName));
                            if (endpoint != null && endpoint.ID != Guid.Empty)
                            {
                                action.OverlayItemV3.OverlayEndpointID = endpoint.ID;
                            }
                        }
                    }
                    else if (action.WidgetID != Guid.Empty)
                    {
                        OverlayWidgetModel widget = settings.OverlayWidgets.FirstOrDefault(w => w.Item.ID == action.WidgetID);
                        if (widget != null)
                        {
                            if (widget.Item.ItemType == OverlayItemModelTypeEnum.EndCredits && action.ShowWidget)
                            {
                                action.EndCreditsID = action.WidgetID;
                                action.WidgetID = Guid.Empty;
                            }
                        }
                        else
                        {
                            OverlayWidgetV3Model widgetv3 = settings.OverlayWidgetsV3.FirstOrDefault(w => w.ID == action.WidgetID);
                            if (widget != null)
                            {
                                if (widgetv3.Type == OverlayItemV3Type.EndCredits && action.ShowWidget)
                                {
                                    action.EndCreditsID = action.WidgetID;
                                    action.WidgetID = Guid.Empty;
                                }
                            }
                        }
                    }
#pragma warning restore CS0612 // Type or member is obsolete
                    updated = true;
                }
                else if (actionModel is TextToSpeechActionModel)
                {
                    TextToSpeechActionModel action = (TextToSpeechActionModel)actionModel;
                    updated = true;
                }
                else if (actionModel is GroupActionModel)
                {
                    GroupActionModel action = (GroupActionModel)actionModel;
                    if (UpdateActionsV7(settings, action.Actions))
                    {
                        updated = true;
                    }

                    if (actionModel is ConditionalActionModel)
                    {
                        ConditionalActionModel conditionalAction = (ConditionalActionModel)actionModel;
                        if (conditionalAction.Clauses.Count == 0)
                        {
                            conditionalAction.Clauses.Add(new ConditionalClauseModel(ConditionalComparisionTypeEnum.Equals, "1", "1", null));
                            updated = true;
                        }
                    }
                }
            }
            return updated;
        }

        public static async Task<int> GetSettingsVersion(string filePath)
        {
            try
            {
                string fileData = await ServiceManager.Get<IFileService>().ReadFile(filePath);
                if (string.IsNullOrWhiteSpace(fileData) || fileData.Contains('\0'))
                {
                    return -1;
                }

                JObject settingsJObj = JObject.Parse(fileData);
                JToken versionToken = settingsJObj["Version"];
                if (versionToken == null || versionToken.Type != JTokenType.Integer)
                {
                    return -1;
                }

                return versionToken.Value<int>();
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
                return -1;
            }
        }

        private static readonly Dictionary<string, string> HTMLColorSchemeDictionary = new Dictionary<string, string>()
        {
            { "#ffb300", "Amber" },
            { "#000000", "Black" },
            { "#2196f3", "Blue" },
            { "#795548", "Brown" },
            { "#00bcd4", "Cyan" },
            { "#ff5722", "DeepOrange" },
            { "#673ab7", "DeepPurple" },
            { "#4caf50", "Green" },
            { "#9e9e9e", "Grey" },
            { "#3f51b5", "Indigo" },
            { "#03a9f4", "LightBlue" },
            { "#8bc34a", "LightGreen" },
            { "#cddc39", "Lime" },
            { "#ff9800", "Orange" },
            { "#e91e63", "Pink" },
            { "#9c27b0", "Purple" },
            { "#f44336", "Red" },
            { "#009688", "Teal" },
            { "#ffffff", "White" },
            { "#ffeb3b", "Yellow" },
        };

        private static string UpgradeOldOverlayColor(string oldFontColor)
        {
            if (!string.IsNullOrEmpty(oldFontColor) && HTMLColorSchemeDictionary.ContainsKey(oldFontColor))
            {
                return HTMLColorSchemeDictionary[oldFontColor];
            }
            return oldFontColor;
        }

#pragma warning disable CS0612 // Type or member is obsolete
        private static OverlayItemV3ModelBase ConvertOldOverlayItem(OverlayItemModelBase item, SettingsV3Model settings)
        {
            OverlayItemV3ViewModelBase vmResult = null;
            OverlayItemV3ModelBase result = null;
            if (item.ItemType == OverlayItemModelTypeEnum.ChatMessages)
            {
                OverlayChatMessagesListItemModel oldItem = (OverlayChatMessagesListItemModel)item;
                OverlayChatV3ViewModel newItem = new OverlayChatV3ViewModel();
                vmResult = newItem;

                newItem.BackgroundColor = UpgradeOldOverlayColor(oldItem.BackgroundColor);
                newItem.BorderColor = UpgradeOldOverlayColor(oldItem.BorderColor);
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.FontName = oldItem.TextFont;
                newItem.FontSize = oldItem.Height;
                newItem.MessageRemovalTime = oldItem.FadeOut;

                newItem.MessageAddedAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.Effects.EntranceAnimation.ToString());
                newItem.MessageRemovedAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.Effects.ExitAnimation.ToString());
                result = newItem.GetItem();
                result.OldCustomHTML = oldItem.HTML;
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.EndCredits)
            {
                OverlayEndCreditsItemModel oldItem = (OverlayEndCreditsItemModel)item;
                OverlayEndCreditsV3ViewModel newItem = new OverlayEndCreditsV3ViewModel();
                vmResult = newItem;

                newItem.BackgroundColor = UpgradeOldOverlayColor(oldItem.BackgroundColor);
                newItem.Header.FontColor = UpgradeOldOverlayColor(oldItem.SectionTextColor);
                newItem.Header.FontName = oldItem.SectionTextFont;
                newItem.Header.FontSize = oldItem.SectionTextSize;
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.ItemTextColor);
                newItem.FontName = oldItem.ItemTextFont;
                newItem.FontSize = oldItem.ItemTextSize;
                newItem.SelectedScrollSpeed = EnumHelper.GetEnumValueFromString<OverlayEndCreditsSpeedV3TypeEnum>(oldItem.Speed.ToString());

                foreach (var oldSection in oldItem.SectionTemplates)
                {
                    OverlayEndCreditsSectionV3ViewModel newSection = new OverlayEndCreditsSectionV3ViewModel(newItem);
                    switch (oldSection.Key)
                    {
                        case OverlayEndCreditsSectionTypeEnum.Followers:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.Followers;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.NewSubscribers:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.NewSubscribers;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.Resubscribers:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.Resubscribers;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.GiftedSubs:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.GiftedSubscriptions;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.Donations:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.Donations;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.Subscribers:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.Subscribers;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.Moderators:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.Moderators;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.FreeFormHTML:
                        case OverlayEndCreditsSectionTypeEnum.FreeFormHTML2:
                        case OverlayEndCreditsSectionTypeEnum.FreeFormHTML3:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.HTML;
                            newSection.Name = oldSection.Value.SectionHTML;
                            newSection.ItemTemplate = oldSection.Value.UserHTML;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.Bits:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.TwitchBits;
                            break;
                        case OverlayEndCreditsSectionTypeEnum.Hosts:
                        case OverlayEndCreditsSectionTypeEnum.Raids:
                            newSection.SelectedType = OverlayEndCreditsSectionV3Type.Raids;
                            break;
                    }

                    if (newSection != null)
                    {
                        newSection.Name = EnumLocalizationHelper.GetLocalizedName(newSection.SelectedType);
                        newItem.Sections.Add(newSection);
                    }
                }
                result = newItem.GetItem();
                result.OldCustomHTML = string.Join("\n\n", oldItem.HTML, oldItem.TitleTemplate);
                foreach (var oldSection in oldItem.SectionTemplates)
                {
                    result.OldCustomHTML += "\n\n";
                    result.OldCustomHTML += string.Join("\n\n", oldSection.Value.SectionHTML, oldSection.Value.UserHTML);
                }
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.EventList)
            {
                OverlayEventListItemModel oldItem = (OverlayEventListItemModel)item;
                OverlayEventListV3ViewModel newItem = new OverlayEventListV3ViewModel();
                vmResult = newItem;

                newItem.TotalToShow = oldItem.TotalToShow;
                newItem.BorderColor = UpgradeOldOverlayColor(oldItem.BorderColor);
                newItem.BackgroundColor = UpgradeOldOverlayColor(oldItem.BackgroundColor);
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.FontName = oldItem.TextFont;
                newItem.Header.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.Header.FontName = oldItem.TextFont;
                newItem.Width = oldItem.Width.ToString();
                newItem.Height = oldItem.Height.ToString();

                newItem.AddToTop = true;
                newItem.ItemAddedAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.Effects.EntranceAnimation.ToString());
                newItem.ItemRemovedAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.Effects.ExitAnimation.ToString());
                if (oldItem.ItemTypes.Contains(OverlayEventListItemTypeEnum.Followers))
                {
                    newItem.Follows = true;
                }
                if (oldItem.ItemTypes.Contains(OverlayEventListItemTypeEnum.Hosts) || oldItem.ItemTypes.Contains(OverlayEventListItemTypeEnum.Raids))
                {
                    newItem.Raids = true;
                }
                if (oldItem.ItemTypes.Contains(OverlayEventListItemTypeEnum.Subscribers))
                {
                    newItem.TwitchSubscriptions = true;
                    newItem.YouTubeMemberships = true;
                }
                if (oldItem.ItemTypes.Contains(OverlayEventListItemTypeEnum.Donations))
                {
                    newItem.Donations = true;
                }
                if (oldItem.ItemTypes.Contains(OverlayEventListItemTypeEnum.Bits))
                {
                    newItem.TwitchBits = true;
                }
                result = newItem.GetItem();
                result.OldCustomHTML = oldItem.HTML;
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.GameQueue)
            {
                OverlayGameQueueListItemModel oldItem = (OverlayGameQueueListItemModel)item;
                OverlayGameQueueV3ViewModel newItem = new OverlayGameQueueV3ViewModel();
                vmResult = newItem;

                newItem.TotalToShow = oldItem.TotalToShow;
                newItem.BorderColor = UpgradeOldOverlayColor(oldItem.BorderColor);
                newItem.BackgroundColor = UpgradeOldOverlayColor(oldItem.BackgroundColor);
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.FontName = oldItem.TextFont;
                newItem.Width = oldItem.Width.ToString();
                newItem.Height = oldItem.Height.ToString();

                newItem.ItemAddedAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.Effects.EntranceAnimation.ToString());
                newItem.ItemRemovedAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.Effects.ExitAnimation.ToString());
                result = newItem.GetItem();
                result.OldCustomHTML = oldItem.HTML;
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.HTML)
            {
                OverlayHTMLItemModel oldItem = (OverlayHTMLItemModel)item;
                OverlayHTMLV3ViewModel newItem = new OverlayHTMLV3ViewModel();
                vmResult = newItem;
                result = newItem.GetItem();
                result.HTML = oldItem.HTML;
                result.OldCustomHTML = oldItem.HTML;
                result.HTML = oldItem.HTML;
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.Image)
            {
                OverlayImageItemModel oldItem = (OverlayImageItemModel)item;
                OverlayImageV3ViewModel newItem = new OverlayImageV3ViewModel();
                vmResult = newItem;
                newItem.FilePath = oldItem.FilePath;
                newItem.Width = oldItem.Width.ToString();
                newItem.Height = oldItem.Height.ToString();
                result = newItem.GetItem();
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.Leaderboard)
            {
                OverlayLeaderboardListItemModel oldItem = (OverlayLeaderboardListItemModel)item;
                OverlayLeaderboardV3ViewModel newItem = new OverlayLeaderboardV3ViewModel();
                vmResult = newItem;

                newItem.TotalToShow = oldItem.TotalToShow;
                newItem.BorderColor = UpgradeOldOverlayColor(oldItem.BorderColor);
                newItem.BackgroundColor = UpgradeOldOverlayColor(oldItem.BackgroundColor);
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.FontName = oldItem.TextFont;
                newItem.Header.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.Header.FontName = oldItem.TextFont;
                newItem.Width = oldItem.Width.ToString();
                newItem.Height = oldItem.Height.ToString();

                if (oldItem.LeaderboardType == OverlayLeaderboardListItemTypeEnum.CurrencyRank && ChannelSession.Settings.Currency.TryGetValue(oldItem.CurrencyID, out CurrencyModel currency))
                {
                    newItem.SelectedConsumable = currency;
                    newItem.SelectedLeaderboardType = OverlayLeaderboardTypeV3Enum.Consumable;
                }
                else if (oldItem.LeaderboardType == OverlayLeaderboardListItemTypeEnum.Bits)
                {
                    newItem.SelectedLeaderboardType = OverlayLeaderboardTypeV3Enum.TwitchBits;
                    switch (oldItem.BitsLeaderboardDateRange)
                    {
                        case BitsLeaderboardPeriodEnum.Day: newItem.SelectedTwitchBitsDataRange = OverlayLeaderboardDateRangeV3Enum.Daily; break;
                        case BitsLeaderboardPeriodEnum.Week: newItem.SelectedTwitchBitsDataRange = OverlayLeaderboardDateRangeV3Enum.Weekly; break;
                        case BitsLeaderboardPeriodEnum.Month: newItem.SelectedTwitchBitsDataRange = OverlayLeaderboardDateRangeV3Enum.Monthly; break;
                        case BitsLeaderboardPeriodEnum.Year: newItem.SelectedTwitchBitsDataRange = OverlayLeaderboardDateRangeV3Enum.Yearly; break;
                        case BitsLeaderboardPeriodEnum.All: newItem.SelectedTwitchBitsDataRange = OverlayLeaderboardDateRangeV3Enum.AllTime; break;
                    }
                }
                else
                {
                    newItem.SelectedLeaderboardType = OverlayLeaderboardTypeV3Enum.ViewingTime;
                }

                newItem.ItemAddedAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.Effects.EntranceAnimation.ToString());
                newItem.ItemRemovedAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.Effects.ExitAnimation.ToString());
                result = newItem.GetItem();
                result.OldCustomHTML = oldItem.HTML;
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.ProgressBar)
            {
                OverlayProgressBarItemModel oldItem = (OverlayProgressBarItemModel)item;
                OverlayGoalV3ViewModel newItem = new OverlayGoalV3ViewModel();
                vmResult = newItem;

                newItem.ProgressColor = UpgradeOldOverlayColor(oldItem.ProgressColor);
                newItem.GoalColor = UpgradeOldOverlayColor(oldItem.BackgroundColor);
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.FontName = oldItem.TextFont;
                newItem.Width = oldItem.Width.ToString();
                newItem.Height = oldItem.Height.ToString();

                if (oldItem.ProgressBarType == OverlayProgressBarItemTypeEnum.Followers)
                {
                    newItem.FollowAmount = 1;
                }
                else if (oldItem.ProgressBarType == OverlayProgressBarItemTypeEnum.Subscribers)
                {
                    newItem.TwitchSubscriptionTier1Amount = 1;
                    newItem.TwitchSubscriptionTier2Amount = 1;
                    newItem.TwitchSubscriptionTier3Amount = 1;
                    foreach (var membership in newItem.YouTubeMemberships)
                    {
                        membership.Amount = 1;
                    }
                }
                else if (oldItem.ProgressBarType == OverlayProgressBarItemTypeEnum.Donations)
                {
                    newItem.DonationAmount = 1;
                }
                else if (oldItem.ProgressBarType == OverlayProgressBarItemTypeEnum.Bits)
                {
                    newItem.TwitchBitsAmount = 1;
                }
                else if (oldItem.ProgressBarType == OverlayProgressBarItemTypeEnum.Custom)
                {
                    string counterName = oldItem.CurrentAmountCustom.Replace("$", string.Empty).ToLowerInvariant();
                    if (settings.Counters.TryGetValue(counterName, out CounterModel counter))
                    {
                        newItem.SelectedGoalType = OverlayGoalV3Type.Counter;
                        newItem.SelectedCounter = counter;
                    }
                }

                newItem.Segments.Clear();
                newItem.Segments.Add(new OverlayGoalSegmentV3ViewModel(newItem)
                {
                    Amount = oldItem.GoalAmount
                });

                result = newItem.GetItem();
                result.OldCustomHTML = oldItem.HTML;
                ((OverlayGoalV3Model)result).TotalAmount = oldItem.CurrentAmount;
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.StreamBoss)
            {
                OverlayStreamBossItemModel oldItem = (OverlayStreamBossItemModel)item;
                OverlayStreamBossV3ViewModel newItem = new OverlayStreamBossV3ViewModel();
                vmResult = newItem;
                newItem.Height = oldItem.Height.ToString();
                newItem.Width = oldItem.Width.ToString();
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.FontName = UpgradeOldOverlayColor(oldItem.TextFont);
                newItem.BorderColor = UpgradeOldOverlayColor(oldItem.BorderColor);
                newItem.HealthColor = UpgradeOldOverlayColor(oldItem.BackgroundColor);
                newItem.DamageColor = UpgradeOldOverlayColor(oldItem.ProgressColor);
                newItem.BaseHealth = oldItem.StartingHealth;
                newItem.DamageOcurredAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.DamageAnimation.ToString());
                newItem.NewBossAnimation.SelectedAnimatedCSSAnimation = EnumHelper.GetEnumValueFromString<OverlayAnimateCSSAnimationType>(oldItem.NewBossAnimation.ToString());
                newItem.FollowAmount = oldItem.FollowBonus;
                newItem.RaidAmount = oldItem.RaidBonus;
                newItem.TwitchSubscriptionTier1Amount = oldItem.SubscriberBonus;
                newItem.TwitchSubscriptionTier2Amount = oldItem.SubscriberBonus;
                newItem.TwitchSubscriptionTier3Amount = oldItem.SubscriberBonus;
                foreach (var membership in newItem.YouTubeMemberships)
                {
                    membership.Amount = oldItem.SubscriberBonus;
                }
                newItem.DonationAmount = oldItem.DonationBonus;
                newItem.TwitchBitsAmount = oldItem.BitsBonus;
                newItem.SelfHealingMultiplier = oldItem.HealingBonus;
                newItem.OverkillBonusHealthMultiplier = oldItem.OverkillBonus;
                newItem.KillBonusHealth = 0;
                newItem.YouTubeSuperChatAmount = 0;
                result = newItem.GetItem();
                result.OldCustomHTML = oldItem.HTML;

                if (oldItem.CurrentHealth > 0)
                {
                    ((OverlayStreamBossV3Model)result).CurrentHealth = oldItem.CurrentHealth;
                }
                ((OverlayStreamBossV3Model)result).CurrentBoss = oldItem.CurrentBossID;
                ((OverlayStreamBossV3Model)result).NewBossCommandID = oldItem.StreamBossChangedCommandID;
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.Text)
            {
                OverlayTextItemModel oldItem = (OverlayTextItemModel)item;
                OverlayTextV3ViewModel newItem = new OverlayTextV3ViewModel();
                vmResult = newItem;
                newItem.Text = oldItem.Text;
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.Color);
                newItem.FontName = oldItem.Font;
                newItem.FontSize = oldItem.Size;
                newItem.Bold = oldItem.Bold;
                newItem.Underline = oldItem.Underline;
                newItem.Italics = oldItem.Italic;
                newItem.ShadowColor = UpgradeOldOverlayColor(oldItem.ShadowColor);
                result = newItem.GetItem();
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.Timer)
            {
                OverlayTimerItemModel oldItem = (OverlayTimerItemModel)item;
                OverlayPersistentTimerV3ViewModel newItem = new OverlayPersistentTimerV3ViewModel();
                vmResult = newItem;
                newItem.InitialAmount = oldItem.TotalLength;
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.FontName = oldItem.TextFont;
                newItem.FontSize = oldItem.TextSize;
                result = newItem.GetItem();
                ((OverlayPersistentTimerV3Model)result).TimerCompletedCommandID = oldItem.TimerFinishedCommandID;
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.TimerTrain)
            {
                OverlayTimerTrainItemModel oldItem = (OverlayTimerTrainItemModel)item;
                OverlayPersistentTimerV3ViewModel newItem = new OverlayPersistentTimerV3ViewModel();
                vmResult = newItem;
                newItem.FontColor = UpgradeOldOverlayColor(oldItem.TextColor);
                newItem.FontName = oldItem.TextFont;
                newItem.FontSize = oldItem.TextSize;
                newItem.FollowAmount = oldItem.FollowBonus;
                newItem.RaidAmount = oldItem.RaidBonus;
                newItem.TwitchSubscriptionTier1Amount = oldItem.SubscriberBonus;
                newItem.TwitchSubscriptionTier2Amount = oldItem.SubscriberBonus;
                newItem.TwitchSubscriptionTier3Amount = oldItem.SubscriberBonus;
                foreach (var membership in newItem.YouTubeMemberships)
                {
                    membership.Amount = oldItem.SubscriberBonus;
                }
                newItem.DonationAmount = oldItem.DonationBonus;
                newItem.TwitchBitsAmount = oldItem.BitsBonus;
                result = newItem.GetItem();
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.Video)
            {
                OverlayVideoItemModel oldItem = (OverlayVideoItemModel)item;
                OverlayVideoV3ViewModel newItem = new OverlayVideoV3ViewModel();
                vmResult = newItem;
                newItem.FilePath = oldItem.FilePath;
                newItem.Volume = oldItem.Volume;
                newItem.Loop = oldItem.Loop;
                newItem.Width = oldItem.Width.ToString();
                newItem.Height = oldItem.Height.ToString();
                result = newItem.GetItem();
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.WebPage)
            {
                OverlayWebPageItemModel oldItem = (OverlayWebPageItemModel)item;
                OverlayHTMLV3ViewModel newItem = new OverlayHTMLV3ViewModel();
                vmResult = newItem;

                result = newItem.GetItem();

                result.HTML = $"<iframe width={oldItem.Width} height={oldItem.Height} frameBorder=0 src=\"{oldItem.FilePath}\"></iframe>";
            }
            else if (item.ItemType == OverlayItemModelTypeEnum.YouTube)
            {
                OverlayYouTubeItemModel oldItem = (OverlayYouTubeItemModel)item;
                OverlayYouTubeV3ViewModel newItem = new OverlayYouTubeV3ViewModel();
                vmResult = newItem;
                newItem.VideoID = oldItem.FilePath;
                newItem.Volume = oldItem.Volume;
                newItem.StartTime = oldItem.StartTime.ToString();
                newItem.Width = oldItem.Width.ToString();
                newItem.Height = oldItem.Height.ToString();
                result = newItem.GetItem();
            }

            if (result != null)
            {
                if (string.IsNullOrEmpty(result.HTML))
                {
                    result.HTML = OverlayItemV3ModelBase.GetPositionWrappedHTML(vmResult.DefaultHTML);
                }
                else
                {
                    result.HTML = OverlayItemV3ModelBase.GetPositionWrappedHTML(result.HTML);
                }
                result.CSS = OverlayItemV3ModelBase.GetPositionWrappedCSS(vmResult.DefaultCSS);
                result.Javascript = vmResult.DefaultJavascript;

                result.Layer = item.Position.Layer;
                result.XPosition = item.Position.Horizontal;
                result.YPosition = item.Position.Vertical;

                if (item.Position.PositionType == OverlayItemPositionType.Pixel)
                {
                    result.PositionType = OverlayPositionV3Type.Pixel;
                }
                else if (item.Position.PositionType == OverlayItemPositionType.Percentage)
                {
                    result.PositionType = OverlayPositionV3Type.Percentage;
                }
            }

            return result;
        }
#pragma warning restore CS0612 // Type or member is obsolete
    }
}
