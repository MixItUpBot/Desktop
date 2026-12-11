using MixItUp.Base.ViewModel.Services;
using MixItUp.Base;
using MixItUp.WPF.Branding;

namespace MixItUp.WPF.Controls.Services
{
    public partial class VelumAvatarsServiceControl : ServiceControlBase
    {
        public override Brand Brand => Brands.VelumAvatars;
        public VelumAvatarsServiceControl()
        {
            this.DataContext = this.ViewModel = new VelumAvatarsServiceControlViewModel();
            this.InitializeComponent();
            this.TokenPasswordBox.Password = ChannelSession.Settings.VelumAvatarsToken ?? string.Empty;
            ((VelumAvatarsServiceControlViewModel)this.ViewModel).Token = () => this.Dispatcher.Invoke(() => this.TokenPasswordBox.Password);
        }
    }
}
