using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Services
{
    public class AitumServiceControlViewModel : ServiceControlViewModelBase
    {
        private readonly AitumService service = ServiceManager.Get<AitumService>();
        public override string WikiPageName { get { return "obs-studio"; } }
        public string VerticalVersion { get { return this.service.VerticalVersion ?? Resources.AitumUndetected; } }
        public string MultistreamVersion { get { return this.service.MultistreamVersion ?? Resources.AitumUndetected; } }
        public bool IsEnabled { get { return ChannelSession.Settings.AitumEnabled; } }
        public bool IsDisabled { get { return !this.IsEnabled; } }
        public ICommand ConnectCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand DisconnectCommand { get; }

        public AitumServiceControlViewModel() : base(Resources.Aitum)
        {
            this.ConnectCommand = this.CreateCommand(async () =>
            {
                Result result = await this.service.Connect();
                if (result.Success)
                {
                    ChannelSession.Settings.AitumEnabled = true;
                }
                else
                {
                    await this.ShowConnectFailureMessage(result);
                }
                this.UpdateStatus();
            });
            this.RefreshCommand = this.CreateCommand(async () =>
            {
                Result result = await this.service.Connect();
                if (!result.Success) { await this.ShowConnectFailureMessage(result); }
                this.UpdateStatus();
            });
            this.DisconnectCommand = this.CreateCommand(async () =>
            {
                ChannelSession.Settings.AitumEnabled = false;
                await this.service.Disconnect();
                this.UpdateStatus();
            });
            this.UpdateStatus();
        }

        public void UpdateStatus()
        {
            this.IsConnected = this.service.IsConnected && this.IsEnabled;
            this.NotifyPropertyChanged(nameof(this.VerticalVersion));
            this.NotifyPropertyChanged(nameof(this.MultistreamVersion));
            this.NotifyPropertyChanged(nameof(this.IsEnabled));
            this.NotifyPropertyChanged(nameof(this.IsDisabled));
        }
    }
}
