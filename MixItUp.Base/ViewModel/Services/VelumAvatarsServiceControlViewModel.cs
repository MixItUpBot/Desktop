using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using System;
using System.Threading;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Services
{
    public class VelumAvatarsServiceControlViewModel : ServiceControlViewModelBase
    {
        public const string DefaultWebSocketAddress = "ws://127.0.0.1:28710";
        public ICommand ConnectCommand { get; }
        public ICommand DisconnectCommand { get; }
        public string WebSocketAddress { get; set; }
        public string CertificateFingerprint { get; set; }
        public Func<string> Token { get; set; }
        public bool CanDisconnect => ChannelSession.Settings.VelumAvatarsEnabled;
        public override string WikiPageName => "velum-studio";

        public VelumAvatarsServiceControlViewModel() : base(Resources.VelumAvatars)
        {
            this.WebSocketAddress = string.IsNullOrWhiteSpace(ChannelSession.Settings.VelumAvatarsWebSocketAddress)
                ? DefaultWebSocketAddress : ChannelSession.Settings.VelumAvatarsWebSocketAddress;
            this.CertificateFingerprint = ChannelSession.Settings.VelumAvatarsCertificateFingerprint;
            this.HelpCommand = this.CreateCommand(() => ServiceManager.Get<IProcessService>().LaunchLink("https://velumstudio.dev/docs/api/"));
            this.IsConnected = ServiceManager.Get<VelumAvatarsService>().IsConnected;
            this.ConnectCommand = this.CreateCommand(async () =>
            {
                var service = ServiceManager.Get<VelumAvatarsService>();
                ChannelSession.Settings.VelumAvatarsWebSocketAddress = this.WebSocketAddress?.Trim();
                ChannelSession.Settings.VelumAvatarsCertificateFingerprint = this.CertificateFingerprint?.Trim();
                ChannelSession.Settings.VelumAvatarsToken = this.Token?.Invoke() ?? ChannelSession.Settings.VelumAvatarsToken;
                var result = await service.ManualConnect(CancellationToken.None);
                if (result.Success)
                {
                    ChannelSession.Settings.VelumAvatarsEnabled = true;
                    this.IsConnected = true;
                    this.NotifyPropertyChanged(nameof(this.CanDisconnect));
                }
                else { await this.ShowConnectFailureMessage(result); }
            });
            this.DisconnectCommand = this.CreateCommand(async () =>
            {
                await ServiceManager.Get<VelumAvatarsService>().Disable();
                this.IsConnected = false;
                this.NotifyPropertyChanged(nameof(this.CanDisconnect));
            });
        }
    }
}
