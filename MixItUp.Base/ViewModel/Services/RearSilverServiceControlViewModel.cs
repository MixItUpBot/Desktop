using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Services
{
    public class RearSilverServiceControlViewModel : ServiceControlViewModelBase
    {
        private readonly RearSilverService service = ServiceManager.Get<RearSilverService>();

        public bool IsEnabled => ChannelSession.Settings.RearSilverEnabled;
        public bool IsDisabled => !this.IsEnabled;
        public bool IsOffline => this.IsEnabled && !this.IsConnected;
        public string StatusMessage => this.service.StatusMessage;
        public ICommand ConnectCommand { get; }
        public ICommand DisconnectCommand { get; }
        public override string WikiPageName => string.Empty;

        public RearSilverServiceControlViewModel() : base(Resources.RearSilver)
        {
            this.HelpCommand = this.CreateCommand(() => ServiceManager.Get<IProcessService>().LaunchLink("https://wiki.mixitup.bot/services"));
            this.ConnectCommand = this.CreateCommand(async () =>
            {
                Result result = await this.service.Connect(enable: true);
                this.RefreshConnectionState();
                if (!result.Success) { await this.ShowConnectFailureMessage(result); }
            });
            this.DisconnectCommand = this.CreateCommand(async () =>
            {
                await this.service.Disconnect(disable: true);
                this.RefreshConnectionState();
            });
            this.RefreshConnectionState();
        }

        public void RefreshConnectionState()
        {
            this.IsConnected = this.service.IsConnected;
            this.NotifyPropertyChanged(nameof(this.IsEnabled));
            this.NotifyPropertyChanged(nameof(this.IsDisabled));
            this.NotifyPropertyChanged(nameof(this.IsOffline));
            this.NotifyPropertyChanged(nameof(this.StatusMessage));
        }
    }
}
