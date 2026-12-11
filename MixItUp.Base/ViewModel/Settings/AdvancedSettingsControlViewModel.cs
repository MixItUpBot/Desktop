using MixItUp.Base.Model.Settings;
using MixItUp.Base.Services;
using MixItUp.Base.Util;
using MixItUp.Base.ViewModel.Settings.Generic;
using MixItUp.Base.ViewModels;
using System.IO;

namespace MixItUp.Base.ViewModel.Settings
{
    public class AdvancedSettingsControlViewModel : UIViewModelBase
    {
        public GenericButtonSettingsOptionControlViewModel BackupSettings { get; set; }
        public GenericButtonSettingsOptionControlViewModel RestoreSettings { get; set; }
        public GenericComboBoxSettingsOptionControlViewModel<SettingsBackupRateEnum> AutomaticBackupRate { get; set; }
        public GenericButtonSettingsOptionControlViewModel AutomaticBackupLocation { get; set; }

        public string AutomaticBackupLocationFolderPath { get { return !string.IsNullOrEmpty(ChannelSession.Settings.SettingsBackupLocation) ? ChannelSession.Settings.SettingsBackupLocation : MixItUp.Base.Resources.MixItUpInstallFolder; } }

        public string ProfileUserID { get { return $"User ID: {ChannelSession.Settings.ID:D}"; } }

        public GenericToggleSettingsOptionControlViewModel PreviewProgram { get; set; }
        public GenericToggleSettingsOptionControlViewModel ShowUpdateHighlights { get; set; }

        public GenericButtonSettingsOptionControlViewModel InstallationFolder { get; set; }
        public GenericToggleSettingsOptionControlViewModel DiagnosticLogging { get; set; }
        public GenericToggleSettingsOptionControlViewModel DisableHardwareAcceleration { get; set; }
        public GenericButtonSettingsOptionControlViewModel RunNewUserWizard { get; set; }
        public GenericButtonSettingsOptionControlViewModel DeleteSettings { get; set; }

        public AdvancedSettingsControlViewModel()
        {
            this.BackupSettings = new GenericButtonSettingsOptionControlViewModel(MixItUp.Base.Resources.BackupYourCurrentSettings, MixItUp.Base.Resources.BackupSettings, this.CreateCommand(async () =>
            {
                string filePath = ServiceManager.Get<IFileService>().ShowSaveFileDialog(ChannelSession.Settings.Name + "." + SettingsV3Model.SettingsBackupFileExtension, MixItUp.Base.Resources.MixItUpBackupFileFormatFilter);
                if (!string.IsNullOrEmpty(filePath))
                {
                    await ServiceManager.Get<SettingsService>().SavePackagedBackup(ChannelSession.Settings, filePath);
                }
            }));

            this.RestoreSettings = new GenericButtonSettingsOptionControlViewModel(MixItUp.Base.Resources.RestoreASettingsBackup, MixItUp.Base.Resources.RestoreSettings, this.CreateCommand(async () =>
            {
                await SettingsV3Model.RestoreSettingsBackup();
            }));

            this.AutomaticBackupRate = new GenericComboBoxSettingsOptionControlViewModel<SettingsBackupRateEnum>(MixItUp.Base.Resources.AutomatedSettingsBackupRate, EnumHelper.GetEnumList<SettingsBackupRateEnum>(),
                ChannelSession.Settings.SettingsBackupRate, (value) => { ChannelSession.Settings.SettingsBackupRate = value; });

            this.AutomaticBackupLocation = new GenericButtonSettingsOptionControlViewModel(MixItUp.Base.Resources.AutomatedSettingsBackupLocation, MixItUp.Base.Resources.SetLocation, this.CreateCommand(() =>
            {
                string folderPath = ServiceManager.Get<IFileService>().ShowOpenFolderDialog();
                if (!string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
                {
                    ChannelSession.Settings.SettingsBackupLocation = folderPath;
                    this.NotifyPropertyChanged("AutomaticBackupLocationFolderPath");
                }
            }));

            this.PreviewProgram = new GenericToggleSettingsOptionControlViewModel(
                MixItUp.Base.Resources.UpdatePreviewProgram,
                ChannelSession.AppSettings.PreviewProgram,
                async (value) =>
                {
                    if (ChannelSession.AppSettings.PreviewProgram == value)
                    {
                        return;
                    }
                    ChannelSession.AppSettings.PreviewProgram = value;
                    ChannelSession.AppSettings.UpdateChannel = value ? "Preview" : "Public";
                    await ChannelSession.AppSettings.Save();
                    await DialogHelper.ShowMessage(MixItUp.Base.Resources.UpdatePreviewProgramTooltip);
                },
                MixItUp.Base.Resources.UpdatePreviewProgramTooltip);

            this.ShowUpdateHighlights = new GenericToggleSettingsOptionControlViewModel(
                Resources.ShowUpdateHighlights,
                !ChannelSession.Settings.DontShowUpdateHighlights,
                async (value) =>
                {
                    var settings = ChannelSession.Settings;
                    if (settings.DontShowUpdateHighlights == !value) { return; }
                    settings.DontShowUpdateHighlights = !value;
                    await ChannelSession.SaveSettings();
                },
                Resources.ShowUpdateHighlightsTooltip);

            this.InstallationFolder = new GenericButtonSettingsOptionControlViewModel(MixItUp.Base.Resources.AccessTheFolderWhereMixItUpIsInstalled, MixItUp.Base.Resources.InstallationFolder, this.CreateCommand(() =>
            {
                ServiceManager.Get<IProcessService>().LaunchFolder(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location));
            }));

            this.DiagnosticLogging = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.DiagnosticLogging, ChannelSession.AppSettings.DiagnosticLogging,
                (value) => { ChannelSession.AppSettings.DiagnosticLogging = value; }, MixItUp.Base.Resources.DiagnosticLoggingToolip);

            this.DisableHardwareAcceleration = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.DisableHardwareAcceleration, ChannelSession.AppSettings.DisableHardwareAcceleration,
                async (value) =>
                {
                    ChannelSession.AppSettings.DisableHardwareAcceleration = value; ChannelSession.AppSettings.SettingsChangeRestartRequired = true;
                    await DialogHelper.ShowMessage(MixItUp.Base.Resources.DisableHardwareAccelerationRestartMessage); }, MixItUp.Base.Resources.DisableHardwareAccelerationTooltip);

            this.RunNewUserWizard = new GenericButtonSettingsOptionControlViewModel(MixItUp.Base.Resources.ReRunNewUserWizard, MixItUp.Base.Resources.NewUserWizard, this.CreateCommand(async () =>
            {
                if (await DialogHelper.ShowConfirmation(Resources.RunNewUserWizardWarning))
                {
                    ChannelSession.Settings.ReRunWizard = true;
                    ChannelSession.RestartRequested();
                }
            }));

            this.DeleteSettings = new GenericButtonSettingsOptionControlViewModel(MixItUp.Base.Resources.DeleteCurrentSettingsData, MixItUp.Base.Resources.DeleteSettings, this.CreateCommand(async () =>
            {
                if (await DialogHelper.ShowConfirmation(Resources.DeleteSettingsWarning))
                {
                    ChannelSession.AppSettings.SettingsToDelete = ChannelSession.Settings.ID;
                    ChannelSession.RestartRequested();
                }
            }));
        }

        protected override System.Threading.Tasks.Task OnOpenInternal()
        {
            this.ShowUpdateHighlights.Value = !ChannelSession.Settings.DontShowUpdateHighlights;
            return base.OnOpenInternal();
        }
    }
}
