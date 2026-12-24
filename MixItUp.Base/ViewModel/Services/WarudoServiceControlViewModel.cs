using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Services
{
    public class WarudoServiceControlViewModel : ServiceControlViewModelBase
    {
        private readonly WarudoService service;
        private CancellationTokenSource discovery;
        private bool discoveryFailed;
        private string webSocketAddress;
        private string sceneStatus;

        public string WebSocketAddress
        {
            get => this.webSocketAddress;
            set { this.webSocketAddress = value; this.NotifyPropertyChanged(); }
        }

        public bool IsEnabled => ChannelSession.Settings.WarudoEnabled;
        public bool CanConnect => this.discovery == null && (!this.IsConnected || this.discoveryFailed);
        public string SceneStatus
        {
            get => this.sceneStatus;
            private set { this.sceneStatus = value; this.NotifyPropertyChanged(); }
        }
        public ICommand ConnectCommand { get; }
        public ICommand DisconnectCommand { get; }
        public override string WikiPageName => "warudo";

        public WarudoServiceControlViewModel() : base(Resources.Warudo)
        {
            this.service = ServiceManager.Get<WarudoService>();
            this.WebSocketAddress = ChannelSession.Settings.WarudoWebSocketAddress ?? WarudoService.DefaultAddress;
            this.HelpCommand = this.CreateCommand(() => ServiceManager.Get<IProcessService>().LaunchLink("https://docs.warudo.app/docs/scripting/playground"));
            this.ConnectCommand = this.CreateCommand(this.ConnectAndDiscover);
            this.DisconnectCommand = this.CreateCommand(async () =>
            {
                this.discovery?.Cancel();
                await this.service.Disconnect(true);
                this.SceneStatus = string.Empty;
                this.RefreshConnectionState();
            });
            this.RefreshConnectionState();
        }

        protected override async Task OnOpenInternal()
        {
            await base.OnOpenInternal();
            if (this.service.IsConnected && string.IsNullOrEmpty(this.SceneStatus)) { await this.ConnectAndDiscover(); }
        }

        internal async Task ConnectAndDiscover()
        {
            if (this.discovery != null) { return; }
            using var attempt = new CancellationTokenSource();
            this.discovery = attempt;
            this.discoveryFailed = false;
            this.NotifyPropertyChanged(nameof(this.CanConnect));
            this.SceneStatus = Resources.ResourceManager.GetString("WarudoReadingScene");
            try
            {
                Result result = await this.service.Connect(this.WebSocketAddress, true);
                attempt.Token.ThrowIfCancellationRequested();
                if (!result.Success) { this.SceneStatus = result.Message; return; }
                if (!new Uri(this.WebSocketAddress.Trim()).IsLoopback)
                {
                    this.SceneStatus = Resources.ResourceManager.GetString("WarudoRemoteMode");
                    return;
                }
                var catalog = await WarudoSceneControls.Discover(this.service, attempt.Token);
                int expressions = catalog["assets"].Sum(item => item["expressions"]?.Count() ?? 0);
                this.SceneStatus = string.Format(Resources.ResourceManager.GetString("WarudoConnectedScene"),
                    (string)catalog["scene"], catalog["assets"].Count(), expressions, catalog["triggers"].Count());
            }
            catch (OperationCanceledException) when (attempt.IsCancellationRequested) { }
            catch (Exception ex) { this.discoveryFailed = true; this.SceneStatus = ex.Message; }
            finally { this.discovery = null; this.RefreshConnectionState(); }
        }

        public void RefreshConnectionState()
        {
            this.IsConnected = this.service.IsConnected;
            this.NotifyPropertyChanged(nameof(this.IsEnabled));
            this.NotifyPropertyChanged(nameof(this.CanConnect));
        }
    }
}
