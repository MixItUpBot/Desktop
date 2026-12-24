using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.ViewModel.Services;
using MixItUp.WPF.Branding;
using System;
using System.Threading.Tasks;

namespace MixItUp.WPF.Controls.Services
{
    public partial class RearSilverServiceControl : ServiceControlBase
    {
        private readonly RearSilverServiceControlViewModel viewModel;
        public override Brand Brand => Brands.RearSilver;

        public RearSilverServiceControl()
        {
            this.DataContext = this.ViewModel = this.viewModel = new RearSilverServiceControlViewModel();
            InitializeComponent();
            this.Unloaded += (sender, args) => ServiceManager.Get<RearSilverService>().ConnectionChanged -= this.Service_ConnectionChanged;
        }

        protected override Task OnLoaded()
        {
            RearSilverService service = ServiceManager.Get<RearSilverService>();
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
