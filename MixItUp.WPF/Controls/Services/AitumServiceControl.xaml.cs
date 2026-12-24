using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.ViewModel.Services;
using MixItUp.WPF.Branding;
using System;
using System.Threading.Tasks;

namespace MixItUp.WPF.Controls.Services
{
    public partial class AitumServiceControl : ServiceControlBase
    {
        public override Brand Brand { get { return Brands.Aitum; } }
        private readonly AitumServiceControlViewModel viewModel;
        private readonly AitumService service = ServiceManager.Get<AitumService>();

        public AitumServiceControl()
        {
            this.DataContext = this.ViewModel = this.viewModel = new AitumServiceControlViewModel();
            InitializeComponent();
            this.Unloaded += (sender, args) => this.service.ConnectionChanged -= this.ConnectionChanged;
        }

        protected override Task OnLoaded()
        {
            this.service.ConnectionChanged -= this.ConnectionChanged;
            this.service.ConnectionChanged += this.ConnectionChanged;
            this.viewModel.UpdateStatus();
            return this.viewModel.OnOpen();
        }

        private void ConnectionChanged(object sender, EventArgs args)
        {
            this.Dispatcher.BeginInvoke(new Action(this.viewModel.UpdateStatus));
        }
    }
}
