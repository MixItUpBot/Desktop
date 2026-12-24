using MixItUp.Base.Model.Actions;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MixItUp.Base.ViewModel.Actions
{
    public class RahiTuberActionEditorControlViewModel : ActionEditorControlViewModelBase
    {
        public override ActionTypeEnum Type { get { return ActionTypeEnum.RahiTuber; } }

        public bool RahiTuberConnected { get { return ServiceManager.Get<RahiTuberService>()?.IsConnected == true; } }
        public bool RahiTuberNotConnected { get { return !this.RahiTuberConnected; } }

        public IEnumerable<RahiTuberActionTypeEnum> ActionTypes { get { return EnumHelper.GetEnumList<RahiTuberActionTypeEnum>(); } }

        public RahiTuberActionTypeEnum SelectedActionType
        {
            get { return this.selectedActionType; }
            set
            {
                this.selectedActionType = value;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(IsStateStatus));
                this.NotifyPropertyChanged(nameof(ShowState));
                this.NotifyPropertyChanged(nameof(StateLabel));
                this.NotifyPropertyChanged(nameof(StateInstructions));
            }
        }
        private RahiTuberActionTypeEnum selectedActionType;

        public bool IsStateStatus { get { return this.SelectedActionType == RahiTuberActionTypeEnum.GetStateStatus; } }
        public bool ShowState { get { return !this.IsStateStatus || !this.AllStates; } }
        public string StateLabel { get { return this.IsStateStatus ? Resources.RahiTuberNamedState : Resources.RahiTuberState; } }
        public string StateInstructions { get { return this.IsStateStatus ? Resources.RahiTuberStateStatusInfo : Resources.RahiTuberStateInfo; } }

        public bool AllStates
        {
            get { return this.allStates; }
            set
            {
                this.allStates = value;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(ShowState));
            }
        }
        private bool allStates;

        public string State
        {
            get { return this.state; }
            set
            {
                this.state = value;
                this.NotifyPropertyChanged();
            }
        }
        private string state;

        public RahiTuberActionEditorControlViewModel(RahiTuberActionModel action)
            : base(action)
        {
            this.SelectedActionType = action.ActionType;
            this.State = action.State;
            this.AllStates = action.AllStates;
        }

        public RahiTuberActionEditorControlViewModel() : base() { }

        public override Task<Result> Validate()
        {
            if (this.ShowState && (this.IsStateStatus ? string.IsNullOrEmpty(this.State) : string.IsNullOrWhiteSpace(this.State)))
            {
                return Task.FromResult<Result>(new Result(Resources.RahiTuberActionMissingState));
            }
            return Task.FromResult<Result>(new Result());
        }

        protected override Task<ActionModelBase> GetActionInternal()
        {
            var action = RahiTuberActionModel.CreateForState(this.SelectedActionType, this.ShowState ? this.State : null);
            action.AllStates = this.IsStateStatus && this.AllStates;
            return Task.FromResult<ActionModelBase>(action);
        }

        protected override async Task OnOpenInternal()
        {
            RahiTuberService service = ServiceManager.Get<RahiTuberService>();
            if (ChannelSession.Settings.RahiTuberEnabled && service != null && !service.IsConnected)
            {
                await service.Connect();
            }

            this.NotifyPropertyChanged("RahiTuberConnected");
            this.NotifyPropertyChanged("RahiTuberNotConnected");

            await base.OnOpenInternal();
        }
    }
}
