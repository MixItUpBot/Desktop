using MixItUp.Base.ViewModel.Actions;

namespace MixItUp.WPF.Controls.Actions
{
    public partial class RearSilverActionEditorControl : ActionEditorControlBase
    {
        private RearSilverActionEditorControlViewModel observed;

        public RearSilverActionEditorControl()
        {
            InitializeComponent();
            this.Loaded += (_, _) => this.ObserveEditor();
            this.Unloaded += (_, _) => this.SetObservedEditor(null);
            this.IsVisibleChanged += (_, _) => this.ObserveEditor();
            this.DataContextChanged += (_, _) => this.ObserveEditor();
        }

        private void ObserveEditor()
        {
            this.SetObservedEditor(this.IsLoaded && this.IsVisible ? this.DataContext as RearSilverActionEditorControlViewModel : null);
        }

        private void SetObservedEditor(RearSilverActionEditorControlViewModel current)
        {
            if (current == this.observed) { return; }
            this.observed?.StopObserving();
            this.observed = current;
            this.observed?.StartObserving();
        }
    }
}
