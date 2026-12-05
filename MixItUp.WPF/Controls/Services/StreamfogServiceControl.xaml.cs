using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.ViewModel.Services;
using MixItUp.WPF.Branding;
using System;
using System.Threading.Tasks;

namespace MixItUp.WPF.Controls.Services
{
    public partial class StreamfogServiceControl : ServiceControlBase
    {
        private readonly StreamfogServiceControlViewModel viewModel;
        public override Brand Brand => Brands.Streamfog;

        public StreamfogServiceControl()
        {
            this.DataContext = this.ViewModel = this.viewModel = new StreamfogServiceControlViewModel();
            this.InitializeComponent();
            this.viewModel.GetRemoteKey = () => this.Dispatcher.Invoke(() => this.RemoteKeyBox.Password);
            this.Unloaded += (sender, args) => ServiceManager.Get<StreamfogService>().ConnectionChanged -= this.Service_ConnectionChanged;
        }

        protected override Task OnLoaded()
        {
            StreamfogService service = ServiceManager.Get<StreamfogService>();
            service.ConnectionChanged -= this.Service_ConnectionChanged;
            service.ConnectionChanged += this.Service_ConnectionChanged;
            return this.viewModel.OnOpen();
        }

        private void Service_ConnectionChanged(object sender, EventArgs e) => this.Dispatcher.InvokeAsync(() =>
        {
            this.RemoteKeyBox.Clear();
            this.viewModel.RefreshConnectionState();
        });
    }
}
