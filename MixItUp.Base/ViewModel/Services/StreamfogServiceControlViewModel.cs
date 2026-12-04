using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System.Globalization;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Services
{
    public class StreamfogServiceControlViewModel : ServiceControlViewModelBase
    {
        private readonly StreamfogService service = ServiceManager.Get<StreamfogService>();

        public string PortNumber { get; set; }
        public bool IsEnabled => this.service.IsEnabled;
        public ICommand ConnectCommand { get; }
        public ICommand DisconnectCommand { get; }
        public override string WikiPageName => "streamfog";

        public StreamfogServiceControlViewModel() : base(Resources.Streamfog)
        {
            this.PortNumber = ChannelSession.Settings.StreamfogPort.ToString(CultureInfo.InvariantCulture);
            this.IsConnected = this.service.IsConnected;
            this.HelpCommand = this.CreateCommand(() => ServiceManager.Get<IProcessService>().LaunchLink("https://streamfog.com/help/"));
            this.ConnectCommand = this.CreateCommand(async () =>
            {
                if (!int.TryParse(this.PortNumber, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) ||
                    port <= 0 || port > IPEndPoint.MaxPort)
                {
                    await this.ShowConnectFailureMessage(new Result(Resources.PortNumber + " - " + Resources.ValidValueMustBeSpecified));
                    return;
                }
                Result result = await this.service.Connect(port, true);
                this.RefreshConnectionState();
                if (!result.Success) { await this.ShowConnectFailureMessage(result); }
            });
            this.DisconnectCommand = this.CreateCommand(async () =>
            {
                await this.service.Disconnect(true);
                this.RefreshConnectionState();
            });
        }

        protected override async Task OnOpenInternal()
        {
            if (this.IsEnabled) { await this.service.Connect(); }
            this.RefreshConnectionState();
            await base.OnOpenInternal();
        }

        public void RefreshConnectionState()
        {
            this.IsConnected = this.service.IsConnected;
            this.NotifyPropertyChanged(nameof(this.IsEnabled));
        }
    }
}
