using MixItUp.Base.Model.Actions;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Actions
{
    public class RearSilverActionEditorControlViewModel : ActionEditorControlViewModelBase
    {
        private static readonly IReadOnlyList<RearSilverActionTypeEnum> modes =
            Enum.GetValues<RearSilverActionTypeEnum>().Where(mode => mode != RearSilverActionTypeEnum.Wait).ToArray();
        private readonly RearSilverStepEditorViewModel direct;
        private readonly Dictionary<string, Task<byte[]>> previews = new Dictionary<string, Task<byte[]>>();
        private RearSilverService observed;
        private RearSilverCatalog catalog;
        private RearSilverActionTypeEnum actionType;
        private RearSilverStepEditorViewModel selectedStep, editingStep;
        private byte[] thumbnail;

        public override ActionTypeEnum Type => ActionTypeEnum.RearSilver;
        public IReadOnlyList<RearSilverActionTypeEnum> ActionTypes { get; private set; } = modes;
        public ObservableCollection<RearSilverStepEditorViewModel> SequenceSteps { get; } = new ObservableCollection<RearSilverStepEditorViewModel>();
        public bool IsSequence => this.ActionType == RearSilverActionTypeEnum.RearSilverRunSequence;
        public bool IsOffline => this.catalog == null;
        public bool IsUnsupported => !this.SupportsMode(this.ActionType);
        public bool HasEditingStep => this.editingStep != null;
        public bool CanAddStep => this.SequenceSteps.Count < 32;
        public bool CanMoveStepUp => this.selectedStep != null && this.SequenceSteps.IndexOf(this.selectedStep) > 0;
        public bool CanMoveStepDown => this.selectedStep != null && this.SequenceSteps.IndexOf(this.selectedStep) < this.SequenceSteps.Count - 1;
        public byte[] Thumbnail
        {
            get { return this.thumbnail; }
            private set { if (!ReferenceEquals(value, this.thumbnail)) { this.thumbnail = value; this.NotifyPropertyChanged(); this.NotifyPropertyChanged(nameof(ShowThumbnail)); } }
        }
        public bool ShowThumbnail => this.Thumbnail != null;
        public RearSilverStepEditorViewModel EditingStep => this.editingStep;

        public RearSilverActionTypeEnum ActionType
        {
            get { return this.actionType; }
            set
            {
                if (value == this.actionType) { return; }
                this.actionType = value;
                if (!this.IsSequence) { this.direct.Mode = value; }
                this.UpdateEditingStep();
                this.UpdateAvailableModes();
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(IsSequence));
                this.NotifyPropertyChanged(nameof(IsUnsupported));
            }
        }
        public RearSilverStepEditorViewModel SelectedStep
        {
            get { return this.selectedStep; }
            set
            {
                if (this.selectedStep == value) { return; }
                this.selectedStep = value;
                this.UpdateEditingStep();
                this.NotifyPropertyChanged();
            }
        }

        public ICommand RefreshCommand { get; private set; }
        public ICommand AddStepCommand { get; private set; }
        public ICommand RemoveStepCommand { get; private set; }
        public ICommand MoveUpCommandForStep { get; private set; }
        public ICommand MoveDownCommandForStep { get; private set; }
        public ICommand IncreaseNumberCommand { get; private set; }
        public ICommand DecreaseNumberCommand { get; private set; }

        private bool SupportsMode(RearSilverActionTypeEnum mode)
        {
            if (this.observed?.IsConnected != true) { return true; }
            string capability = mode switch
            {
                RearSilverActionTypeEnum.RearSilverRunSavedAction => "saved-action.run",
                RearSilverActionTypeEnum.RearSilverActivatePreset => "preset.activate",
                _ => "sequence.run",
            };
            return this.observed.Supports(capability);
        }

        private void UpdateAvailableModes()
        {
            var available = modes.Where(mode => mode == this.ActionType || this.SupportsMode(mode)).ToArray();
            if (!this.ActionTypes.SequenceEqual(available))
            {
                this.ActionTypes = available;
                this.NotifyPropertyChanged(nameof(ActionTypes));
            }
        }

        public RearSilverActionEditorControlViewModel()
        {
            this.direct = new RearSilverStepEditorViewModel(RearSilverActionTypeEnum.RearSilverRunSavedAction);
            this.InitializeCommands();
        }

        public RearSilverActionEditorControlViewModel(RearSilverActionModel action) : base(action)
        {
            this.actionType = action.ActionType;
            this.direct = new RearSilverStepEditorViewModel(action.ActionType, this.IsSequence ? null : action.Steps?.FirstOrDefault(), action.ItemID);
            if (this.IsSequence && action.Steps != null)
            {
                foreach (var step in action.Steps)
                {
                    var mode = RearSilverStepEditorViewModel.StepModes.FirstOrDefault(m => RearSilverActionModel.StepName(m) == step?.Action, (RearSilverActionTypeEnum)(-1));
                    this.SequenceSteps.Add(new RearSilverStepEditorViewModel(mode, step));
                }
                this.selectedStep = this.SequenceSteps.FirstOrDefault();
            }
            this.InitializeCommands();
        }

        private void InitializeCommands()
        {
            this.SequenceSteps.CollectionChanged += (_, _) =>
            {
                this.NotifyPropertyChanged(nameof(CanAddStep));
                this.NotifyPropertyChanged(nameof(CanMoveStepUp));
                this.NotifyPropertyChanged(nameof(CanMoveStepDown));
            };
            this.AddStepCommand = this.CreateCommand(() =>
            {
                if (this.SequenceSteps.Count >= 32) { return; }
                var step = new RearSilverStepEditorViewModel(RearSilverActionTypeEnum.Wait);
                step.ApplyCatalog(this.catalog);
                this.SequenceSteps.Add(step);
                this.SelectedStep = step;
            });
            this.RemoveStepCommand = this.CreateCommand(() =>
            {
                int index = this.SequenceSteps.IndexOf(this.SelectedStep);
                if (index < 0) { return; }
                this.SequenceSteps.RemoveAt(index);
                this.SelectedStep = this.SequenceSteps.Count == 0 ? null : this.SequenceSteps[Math.Min(index, this.SequenceSteps.Count - 1)];
            });
            this.MoveUpCommandForStep = this.CreateCommand(() => this.MoveStep(-1));
            this.MoveDownCommandForStep = this.CreateCommand(() => this.MoveStep(1));
            this.IncreaseNumberCommand = this.CreateCommand(() => this.EditingStep?.AdjustNumber(1));
            this.DecreaseNumberCommand = this.CreateCommand(() => this.EditingStep?.AdjustNumber(-1));
            this.RefreshCommand = this.CreateCommand(async () =>
            {
                var service = ServiceManager.Get<RearSilverService>();
                if (service?.IsConnected != true) { await DialogHelper.ShowMessage(Resources.RearSilverEditorOffline); return; }
                var result = await service.RefreshCatalog();
                if (!result.Success) { await DialogHelper.ShowMessage(result.Message); }
                this.ApplyCatalog(service.Catalog);
            });
            this.UpdateEditingStep();
        }

        private void MoveStep(int offset)
        {
            var step = this.SelectedStep;
            int from = this.SequenceSteps.IndexOf(step);
            int to = from + offset;
            if (from < 0 || to < 0 || to >= this.SequenceSteps.Count) { return; }
            this.SequenceSteps.Move(from, to);
            this.SelectedStep = step;
        }

        public void StartObserving()
        {
            var service = ServiceManager.Get<RearSilverService>();
            if (this.observed != service)
            {
                this.StopObserving();
                this.observed = service;
                if (service != null) { service.CatalogChanged += this.ServiceCatalogChanged; }
            }
            this.ApplyCatalog(service?.Catalog);
        }

        public void StopObserving()
        {
            if (this.observed != null) { this.observed.CatalogChanged -= this.ServiceCatalogChanged; }
            this.observed = null;
            this.Thumbnail = null;
        }

        private void ServiceCatalogChanged(object sender, EventArgs e)
        {
            DispatcherHelper.Dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(this.observed, sender)) { this.ApplyCatalog(this.observed?.Catalog); }
                return Task.CompletedTask;
            });
        }

        protected override async Task OnOpenInternal()
        {
            await base.OnOpenInternal();
            this.ApplyCatalog(ServiceManager.Get<RearSilverService>()?.Catalog);
        }

        internal void ApplyCatalog(RearSilverCatalog value)
        {
            if (!ReferenceEquals(this.catalog, value)) { this.previews.Clear(); }
            this.catalog = value;
            this.direct.ApplyCatalog(value);
            foreach (var step in this.SequenceSteps) { step.ApplyCatalog(value); }
            this.NotifyPropertyChanged(nameof(IsOffline));
            this.NotifyPropertyChanged(nameof(IsUnsupported));
            this.UpdateAvailableModes();
            this.NotifyPropertyChanged(nameof(ActionType));
            this.UpdatePreview();
        }

        private void UpdateEditingStep()
        {
            if (this.editingStep != null) { this.editingStep.PropertyChanged -= this.EditingStepChanged; }
            this.editingStep = this.IsSequence ? this.selectedStep : this.direct;
            if (this.editingStep != null) { this.editingStep.PropertyChanged += this.EditingStepChanged; }
            this.NotifyPropertyChanged(nameof(EditingStep));
            this.NotifyPropertyChanged(nameof(HasEditingStep));
            this.NotifyPropertyChanged(nameof(CanMoveStepUp));
            this.NotifyPropertyChanged(nameof(CanMoveStepDown));
            this.UpdatePreview();
        }

        private void EditingStepChanged(object sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName)) { this.UpdatePreview(); }
        }

        private async void UpdatePreview()
        {
            var service = this.observed;
            var preset = this.EditingStep?.PreviewPreset;
            var currentCatalog = this.catalog;
            if (preset == null || service?.IsConnected != true || !service.Supports("preset.thumbnail.get")) { this.Thumbnail = null; return; }
            if (!this.previews.TryGetValue(preset.Id, out var task))
            {
                task = LoadPreview(service, preset.Id);
                this.previews.Add(preset.Id, task);
            }
            if (!task.IsCompleted) { this.Thumbnail = null; }
            byte[] data = await task;
            if (this.observed == service && this.catalog == currentCatalog && this.EditingStep?.PreviewPreset?.Id == preset.Id) { this.Thumbnail = data; }
        }

        private static async Task<byte[]> LoadPreview(RearSilverService service, string id)
        {
            try
            {
                var result = await service.GetPresetThumbnail(id);
                const string prefix = "data:image/png;base64,";
                if (!result.Success || result.Value?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) != true) { return null; }
                return Convert.FromBase64String(result.Value.Substring(prefix.Length));
            }
            catch (Exception ex) { Logger.Log(ex); return null; }
        }

        public override Task<Result> Validate()
        {
            if (this.IsSequence && (this.SequenceSteps.Count < 1 || this.SequenceSteps.Count > 32))
            {
                return Task.FromResult(new Result(Resources.RearSilverSequenceLength));
            }
            IEnumerable<RearSilverStepEditorViewModel> steps = this.IsSequence ? this.SequenceSteps : new[] { this.direct };
            bool useCurrentCatalog = true;
            foreach (var step in steps)
            {
                var result = step.Validate(useCurrentCatalog);
                if (!result.Success) { return Task.FromResult(result); }
                if (step.Mode == RearSilverActionTypeEnum.RearSilverActivatePreset)
                {
                    // Avatar Suite resolves later effect settings against the preset activated by this step.
                    useCurrentCatalog = false;
                }
            }
            return Task.FromResult(this.BuildAction().Validate());
        }

        private RearSilverActionModel BuildAction()
        {
            var model = new RearSilverActionModel(this.ActionType);
            if (this.IsSequence) { model.Steps = this.SequenceSteps.Select(s => s.BuildStep()).ToList(); }
            else if (this.ActionType == RearSilverActionTypeEnum.RearSilverRunSavedAction || this.ActionType == RearSilverActionTypeEnum.RearSilverActivatePreset) { model.ItemID = this.direct.ItemID; }
            else { model.Steps = new List<RearSilverStep> { this.direct.BuildStep() }; }
            return model;
        }

        protected override Task<ActionModelBase> GetActionInternal() { return Task.FromResult<ActionModelBase>(this.BuildAction()); }
    }
}
