using MixItUp.Base.ViewModel.Wizard;
using System.Threading.Tasks;

namespace MixItUp.WPF.Windows.Wizard
{
    /// <summary>
    /// Interaction logic for NewUserWizardWindow.xaml
    /// </summary>
    public partial class NewUserWizardWindow : LoadingWindowBase
    {
        private NewUserWizardWindowViewModel viewModel;

        public NewUserWizardWindow()
            : base(new NewUserWizardWindowViewModel())
        {
            this.viewModel = (NewUserWizardWindowViewModel)this.ViewModel;
            this.viewModel.WizardCompleteEvent += ViewModel_WizardCompleteEvent;
            this.viewModel.StartLoadingOperationOccurred += (sender, args) =>
            {
                this.StartLoadingOperation();
            };
            this.viewModel.EndLoadingOperationOccurred += (sender, args) =>
            {
                this.EndLoadingOperation();
            };

            InitializeComponent();

            this.Initialize(this.StatusBar);
        }

        protected override async Task OnLoaded()
        {
            await this.viewModel.OnOpen();

            await base.OnLoaded();
        }

        private void ViewModel_WizardCompleteEvent(object sender, System.EventArgs e)
        {
            this.DialogResult = true;
        }
    }
}
