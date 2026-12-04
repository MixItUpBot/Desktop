using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.ViewModel.Services;
using MixItUp.WPF.Branding;
using System;
using System.Threading.Tasks;

namespace MixItUp.WPF.Controls.Services
{
    public partial class WarudoServiceControl : ServiceControlBase
    {
        private readonly WarudoServiceControlViewModel viewModel;
        public override Brand Brand { get { return Brands.Warudo; } }

        public WarudoServiceControl()
        {
            this.DataContext = this.ViewModel = this.viewModel = new WarudoServiceControlViewModel();
            InitializeComponent();
            this.Unloaded += (sender, e) => ServiceManager.Get<WarudoService>().ConnectionChanged -= this.Service_ConnectionChanged;
        }

        protected override Task OnLoaded()
        {
            WarudoService service = ServiceManager.Get<WarudoService>();
            service.ConnectionChanged -= this.Service_ConnectionChanged;
            service.ConnectionChanged += this.Service_ConnectionChanged;
            this.viewModel.RefreshConnectionState();
            return this.viewModel.OnOpen();
        }

        private void Service_ConnectionChanged(object sender, EventArgs e)
        {
            this.Dispatcher.InvokeAsync(this.viewModel.RefreshConnectionState);
        }
    }
}
