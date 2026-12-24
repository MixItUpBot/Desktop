using MixItUp.Base;
using MixItUp.Base.Model.API;
using MixItUp.Base.Model.Settings;
using MixItUp.Base.Services;
using MixItUp.Base.Util;
using MixItUp.WPF.Util;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;

namespace MixItUp.WPF.Controls
{
    /// <summary>
    /// Interaction logic for LoginControl.xaml
    /// </summary>
    public partial class LoginControl : UserControl
    {
        private readonly MainWindow window;
        private OutageModel currentOutage;
        private string _patreonMemberSocialLink;

        private ThreadSafeObservableCollection<SettingsV3Model> streamerSettings = new ThreadSafeObservableCollection<SettingsV3Model>();
        private bool isBackupOnlyMode = false;

        internal LoginControl(MainWindow window)
        {
            this.window = window;
            InitializeComponent();
#if DEBUG
            this.UpdateIndicator.PreviewReady = Environment.GetCommandLineArgs().Contains("--preview-update-ready", StringComparer.Ordinal);
#endif
        }

        private void LoginLayout_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            this.BrandLogo.MaxHeight = this.ActualHeight * 0.55;
            this.BrandLogo.MaxWidth = e.NewSize.Width * 0.5;
        }

        internal async Task Open()
        {
            _ = this.TryLoadPatreonMemberShoutout();

            string versionString = "v" + VersionHelper.GetFullVersionString();
            versionString += BuildChannelHelper.BUILD_CHANNEL_SUFFIX;

            this.VersionTextBlock.Text = versionString;

            if (ServiceManager.Get<IProcessService>().GetProcessesByName("MixItUp").Count() > 1)
            {
                if (!await DialogHelper.ShowConfirmation(MixItUp.Base.Resources.MixItUpIsAlreadyRunning))
                {
                    this.window.Close();
                    return;
                }
            }

            this.ExistingStreamerComboBox.ItemsSource = streamerSettings;

            await CheckForOutages();

            bool isBuildExpired = await Util.BuildExpirationHelper.CheckBuildExpiration();
            if (isBuildExpired)
            {
                isBackupOnlyMode = true;
                await DialogHelper.ShowMessage(
                    $"This build expired on {Util.BuildExpirationHelper.GetExpirationDate().ToShortDateString()}.\n\n" +
                    "You can use the Backup Settings button to backup your profile.");
            }

            foreach (SettingsV3Model setting in (await ServiceManager.Get<SettingsService>().GetAllSettings()).OrderBy(s => s.Name))
            {
                this.streamerSettings.Add(setting);
            }

            if (this.streamerSettings.Count > 0)
            {
                this.ExistingProfilePanel.Visibility = Visibility.Visible;
                this.StreamerLoginButton.IsEnabled = true;
                if (this.streamerSettings.Count == 1)
                {
                    this.ExistingStreamerComboBox.SelectedIndex = 0;
                }
            }

            if (isBackupOnlyMode)
            {
                this.StreamerLoginButton.Content = MixItUp.Base.Resources.BackupSettings;
                System.Windows.Automation.AutomationProperties.SetName(this.StreamerLoginButton, MixItUp.Base.Resources.BackupSettings);
                this.NewStreamerLoginButton.IsEnabled = false;
                this.NewStreamerLoginButton.Visibility = Visibility.Collapsed;
                this.RestoreBackupButton.IsEnabled = false;
            }

            Guid autoLoginProfileID = StartupOptions.GetAutoLoginProfileID(Environment.GetCommandLineArgs(), ChannelSession.AppSettings.AutoLogInID);
            if (!isBackupOnlyMode && autoLoginProfileID != Guid.Empty)
            {
                var allSettings = this.streamerSettings.ToList();
                SettingsV3Model autoLogInSettings = allSettings.FirstOrDefault(s => s.ID == autoLoginProfileID);
                if (autoLogInSettings != null)
                {
                    await Task.Delay(5000);

                    if (this.IsLoaded)
                    {
                        await this.LoginToProfile(autoLogInSettings);
                    }
                }
            }
        }

        private async Task TryLoadPatreonMemberShoutout()
        {
            try
            {
                PatreonMemberShoutoutModel member = await ServiceManager.Get<MixItUpService>().GetRandomPatreonMemberShoutout();
                if (member == null || string.IsNullOrWhiteSpace(member.DisplayName))
                {
                    return;
                }

                string[] ctaMessages = new string[]
                {
                    "No ads. No investors. No board of directors. Just amazing **Patreon** members.",
                    "Every launch, every update, every feature, made possible by **Patreon** members.",
                    "Mix It Up only exists because of our **Patreon** supporters.",
                    "No corporate overlords. Just community belief and **Patreon** supporters.", 
                    "No venture capital. No compromises. Just **Patreon** love.",
                    "Built for the community, sustained by **Patreon** members.",
                    "Creator-driven. Community-funded.",
                };

                string[] shoutOutMessages = new string[]
                {
                    "This session made possible by **{0}**.",
                    "Brought to you by **{0}**.",
                    "**{0}**, making free software possible.",
                    "This launch, courtesy of **{0}**.",
                    "Sincere thanks to **{0}**.",
                    "Thank you, **{0}**",
                };

                SetBoldInlineText(this.PatreonCTAHyperlink, ctaMessages[RandomHelper.GenerateRandomNumber(ctaMessages.Length)]);
                SetBoldInlineText(this.PatreonShoutOutHyperlink, string.Format(shoutOutMessages[RandomHelper.GenerateRandomNumber(shoutOutMessages.Length)], member.DisplayName));
                _patreonMemberSocialLink = !string.IsNullOrWhiteSpace(member.SocialMediaLink) ? member.SocialMediaLink : "https://mixitup.bot/patreon";
                this.PatreonShoutoutBorder.Visibility = Visibility.Visible;

                if (!string.IsNullOrWhiteSpace(member.AvatarUrl))
                {
                    ImageHelper.SetImageSource(this.PatreonMemberAvatarImage, member.AvatarUrl, 36, 36, member.DisplayName);
                }
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }
        }

        private static void SetBoldInlineText(Span container, string text)
        {
            container.Inlines.Clear();
            int i = 0;
            while (i < text.Length)
            {
                int boldStart = text.IndexOf("**", i, StringComparison.Ordinal);
                if (boldStart < 0)
                {
                    container.Inlines.Add(new Run(text[i..]));
                    break;
                }
                if (boldStart > i)
                    container.Inlines.Add(new Run(text[i..boldStart]));
                int boldEnd = text.IndexOf("**", boldStart + 2, StringComparison.Ordinal);
                if (boldEnd < 0)
                {
                    container.Inlines.Add(new Run(text[boldStart..]));
                    break;
                }
                container.Inlines.Add(new Run(text[(boldStart + 2)..boldEnd]) { FontWeight = FontWeights.Bold });
                i = boldEnd + 2;
            }
        }

        private async void StreamerLoginButton_Click(object sender, RoutedEventArgs e)
        {
            await this.window.RunAsyncOperation(async () =>
            {
                if (this.ExistingStreamerComboBox.SelectedIndex >= 0)
                {
                    SettingsV3Model setting = (SettingsV3Model)this.ExistingStreamerComboBox.SelectedItem;
                    if (setting.ID != Guid.Empty)
                    {
                        if (isBackupOnlyMode)
                        {
                            await this.BackupProfileSettings(setting);
                        }
                        else
                        {
                            await this.LoginToProfile(setting);
                        }
                    }
                }
                else
                {
                    await DialogHelper.ShowMessage(MixItUp.Base.Resources.LoginErrorNoStreamerAccount);
                }
            });
        }

        private async Task CheckForOutages()
        {
            try
            {
                currentOutage = await ServiceManager.Get<MixItUpService>().CheckOutageStatus();

                if (currentOutage != null && currentOutage.Enabled && !string.IsNullOrEmpty(currentOutage.Message))
                {
                    OutageBanner.Visibility = Visibility.Visible;
                    OutageMessage.Text = currentOutage.Message;

                    switch (currentOutage.Severity?.ToLower())
                    {
                        case "info":
                            OutageBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1976D2"));
                            OutageIcon.IconName = "info";
                            break;

                        case "warning":
                            OutageBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F57C00"));
                            OutageIcon.IconName = "warning";
                            break;

                        case "critical":
                            OutageBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D32F2F"));
                            OutageIcon.IconName = "error";
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log(LogLevel.Warning, $"Failed to check for outages: {ex.Message}");
            }
        }

        private async Task LoginToProfile(SettingsV3Model setting)
        {
            Result result = await ChannelSession.Connect(setting);
            if (result.Success)
            {
                result = await ChannelSession.InitializeSession();
                if (result.Success)
                {
                    await this.window.OpenSession(ChannelSession.Settings.ReRunWizard);
                    return;
                }
            }
            await DialogHelper.ShowMessage(result.Message);
        }

        private async Task BackupProfileSettings(SettingsV3Model setting)
        {
            string filePath = ServiceManager.Get<IFileService>().ShowSaveFileDialog(
                setting.Name + "." + SettingsV3Model.SettingsBackupFileExtension,
                MixItUp.Base.Resources.MixItUpBackupFileFormatFilter);

            if (!string.IsNullOrEmpty(filePath))
            {
                await ServiceManager.Get<SettingsService>().SavePackagedBackup(setting, filePath);
                await DialogHelper.ShowMessage(
                    $"Backup saved to:\n{filePath}\n\nYou may now close the program.");
            }
        }

        private async void NewStreamerLoginButton_Click(object sender, RoutedEventArgs e)
        {
            await this.window.RunAsyncOperation(() => this.window.OpenSession(runWizard: true));
        }

        private async void RestoreBackupButton_Click(object sender, RoutedEventArgs e)
        {
            await SettingsV3Model.RestoreSettingsBackup();
        }

        public void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            ServiceManager.Get<IProcessService>().LaunchLink(e.Uri.AbsoluteUri);
            e.Handled = true;
        }

        private void PatreonShoutOutHyperlink_Click(object sender, RoutedEventArgs e)
        {
            ServiceManager.Get<IProcessService>().LaunchLink(_patreonMemberSocialLink);
        }

        private void OpenInstallFolder_Click(object sender, RoutedEventArgs e)
        {
            ServiceManager.Get<IProcessService>().LaunchFolder(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location));
        }

        private void OpenDiscord_Click(object sender, RoutedEventArgs e)
        {
            ServiceManager.Get<IProcessService>().LaunchLink("https://mixitup.bot/discord");
        }

        private async void ResetWindowPosition_Click(object sender, RoutedEventArgs e)
        {
            ChannelSession.AppSettings.Top = 0;
            ChannelSession.AppSettings.Left = 0;
            ChannelSession.AppSettings.Width = 0;
            ChannelSession.AppSettings.Height = 0;
            ChannelSession.AppSettings.IsMaximized = false;
            ChannelSession.AppSettings.DashboardTop = 0;
            ChannelSession.AppSettings.DashboardLeft = 0;
            ChannelSession.AppSettings.DashboardWidth = 0;
            ChannelSession.AppSettings.DashboardHeight = 0;
            ChannelSession.AppSettings.IsDashboardMaximized = false;

            await ChannelSession.AppSettings.Save();

            await DialogHelper.ShowMessage(MixItUp.Base.Resources.ResetWindowPositionDialog);
        }

        private void CloseOutageBannerButton_Click(object sender, RoutedEventArgs e)
        {
            OutageBanner.Visibility = Visibility.Collapsed;
        }
    }
}
