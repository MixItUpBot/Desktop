using MixItUp.Base.Model.Actions;
using MixItUp.Base.Util;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MixItUp.Base.ViewModel.Actions
{
    public class StreamfogActionEditorControlViewModel : ActionEditorControlViewModelBase
    {
        private StreamfogActionTypeEnum selectedActionType;
        private string value;
        private string groupID;
        private bool usesOutfitID = true;
        private bool opened;
        private int loadVersion;
        public string Duration { get; set; }
        public bool OwnedOnly { get; set; }
        public bool ShowDuration => this.SelectedActionType is StreamfogActionTypeEnum.ApplyLens or StreamfogActionTypeEnum.RandomLens;
        public bool ShowRandom => this.SelectedActionType == StreamfogActionTypeEnum.RandomLens;
        public bool ShowStatus => this.SelectedActionType == StreamfogActionTypeEnum.CameraStatus;
        public IReadOnlyList<Choice> Choices { get; private set; } = Array.Empty<Choice>();
        public string PickerError { get; private set; }
        public sealed record Choice(string ID, string Name, string Icon);
        public Choice SelectedChoice
        {
            get => this.Choices.FirstOrDefault(c => c.ID == this.Value && (this.SelectedActionType != StreamfogActionTypeEnum.ActivateOutfit || this.usesOutfitID));
            set
            {
                if (value == null) { return; }
                this.usesOutfitID = true;
                this.Value = value.ID;
            }
        }

        public override ActionTypeEnum Type => ActionTypeEnum.Streamfog;
        public IEnumerable<StreamfogActionTypeEnum> ActionTypes => EnumHelper.GetEnumList<StreamfogActionTypeEnum>();
        public bool ShowValue => this.SelectedActionType is StreamfogActionTypeEnum.ApplyLens or StreamfogActionTypeEnum.RandomLens or
            StreamfogActionTypeEnum.LensAction or StreamfogActionTypeEnum.ActivateOutfit or StreamfogActionTypeEnum.PlayAnimation;
        public bool ShowGroup => this.SelectedActionType == StreamfogActionTypeEnum.ApplyLens;
        public string ValueLabel => this.SelectedActionType switch
        {
            StreamfogActionTypeEnum.LensAction => Resources.StreamfogActionIndex,
            StreamfogActionTypeEnum.ActivateOutfit => this.usesOutfitID ? Resources.StreamfogOutfitID : Resources.StreamfogOutfitIndex,
            StreamfogActionTypeEnum.RandomLens => Resources.Category,
            StreamfogActionTypeEnum.PlayAnimation => Resources.Animation,
            _ => Resources.StreamfogLensID
        };

        public StreamfogActionTypeEnum SelectedActionType
        {
            get => this.selectedActionType;
            set
            {
                if (this.selectedActionType == value) { return; }
                this.selectedActionType = value;
                this.usesOutfitID = true;
                this.Value = null;
                this.Duration = null;
                this.OwnedOnly = false;
                this.NotifyPropertyChanged(nameof(this.Duration));
                this.NotifyPropertyChanged(nameof(this.OwnedOnly));
                this.NotifyPropertyChanged(nameof(this.ShowDuration));
                this.NotifyPropertyChanged(nameof(this.ShowRandom));
                this.NotifyPropertyChanged(nameof(this.ShowStatus));
                this.GroupID = null;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(this.ShowValue));
                this.NotifyPropertyChanged(nameof(this.ShowGroup));
                this.NotifyPropertyChanged(nameof(this.ValueLabel));
                if (this.opened) { _ = this.LoadChoices(); }
            }
        }

        public string Value
        {
            get => this.value;
            set { this.value = value; this.NotifyPropertyChanged(); this.NotifyPropertyChanged(nameof(this.SelectedChoice)); }
        }

        public string GroupID
        {
            get => this.groupID;
            set { this.groupID = value; this.NotifyPropertyChanged(); }
        }

        public StreamfogActionEditorControlViewModel() { }
        public StreamfogActionEditorControlViewModel(StreamfogActionModel action) : base(action)
        {
            this.selectedActionType = action.ActionType;
            this.value = action.Value;
            this.groupID = action.GroupID;
            this.usesOutfitID = action.UsesOutfitID;
            this.Duration = action.Duration;
            this.OwnedOnly = action.OwnedOnly;
        }

        protected override async Task OnOpenInternal()
        {
            await base.OnOpenInternal();
            this.opened = true;
            await this.LoadChoices();
        }

        private async Task LoadChoices()
        {
            int version = ++this.loadVersion;
            var type = this.SelectedActionType;
            this.Choices = Array.Empty<Choice>();
            this.PickerError = null;
            this.NotifyPropertyChanged(nameof(this.Choices));
            this.NotifyPropertyChanged(nameof(this.PickerError));
            var service = ServiceManager.Get<StreamfogService>();
            if (!this.ShowValue || service?.IsConnected != true) { return; }
            try
            {
                StreamfogChoiceType list = type switch
                {
                    StreamfogActionTypeEnum.RandomLens => StreamfogChoiceType.Categories,
                    StreamfogActionTypeEnum.LensAction => StreamfogChoiceType.LensActions,
                    StreamfogActionTypeEnum.ActivateOutfit => StreamfogChoiceType.Outfits,
                    StreamfogActionTypeEnum.PlayAnimation => StreamfogChoiceType.Animations,
                    _ => StreamfogChoiceType.Lenses
                };
                var rows = await service.GetChoices(list);
                if (version != this.loadVersion) { return; }
                var choices = rows.Select(row => new Choice((string)(row["id"] ?? row["actionIdx"]),
                    (string)(row["name"] ?? row["label"]), (string)row["iconUrl"])).ToList();
                if (type is StreamfogActionTypeEnum.RandomLens or StreamfogActionTypeEnum.ActivateOutfit)
                {
                    choices.Insert(0, new Choice(null, Resources.None, null));
                }
                this.Choices = choices;
                this.NotifyPropertyChanged(nameof(this.Choices));
                this.NotifyPropertyChanged(nameof(this.SelectedChoice));
            }
            catch (StreamfogException ex)
            {
                if (version == this.loadVersion)
                {
                    this.PickerError = ex.Message;
                    this.NotifyPropertyChanged(nameof(this.PickerError));
                }
            }
        }

        public Result ImportPayload(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) { return new Result(Resources.StreamfogInvalidPayload); }
            JObject payload;
            try { payload = JObject.Parse(text); }
            catch (JsonException) { return new Result(Resources.StreamfogInvalidPayload); }

            StreamfogActionTypeEnum type;
            string value = null;
            string group = null;
            switch (payload["messageType"]?.ToString())
            {
                case "applyLens":
                    type = StreamfogActionTypeEnum.ApplyLens;
                    if (payload["lensId"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)payload["lensId"]))
                    {
                        return new Result(Resources.StreamfogInvalidPayload);
                    }
                    value = (string)payload["lensId"];
                    if (payload.TryGetValue("groupId", out JToken groupToken))
                    {
                        if (groupToken.Type != JTokenType.String) { return new Result(Resources.StreamfogInvalidPayload); }
                        group = (string)groupToken;
                    }
                    break;
                case "removeLens":
                    type = StreamfogActionTypeEnum.RemoveLens;
                    break;
                case "lensAction":
                case "activateOutfit":
                    bool isLensAction = (string)payload["messageType"] == "lensAction";
                    type = isLensAction ? StreamfogActionTypeEnum.LensAction : StreamfogActionTypeEnum.ActivateOutfit;
                    JToken index = payload[isLensAction ? "actionIdx" : "outfitIndex"];
                    if (index?.Type != JTokenType.Integer || !StreamfogActionModel.TryGetIndex(index.ToString(), out _))
                    {
                        return new Result(Resources.StreamfogInvalidIndex);
                    }
                    value = index.ToString();
                    break;
                default:
                    return new Result(Resources.StreamfogInvalidPayload);
            }
            this.SelectedActionType = type;
            this.usesOutfitID = false;
            this.Value = value;
            this.GroupID = group;
            return new Result();
        }

        public override Task<Result> Validate()
        {
            if (!Enum.IsDefined(this.SelectedActionType) || (this.SelectedActionType is StreamfogActionTypeEnum.ApplyLens or StreamfogActionTypeEnum.PlayAnimation or StreamfogActionTypeEnum.LensAction &&
                string.IsNullOrWhiteSpace(this.Value)))
            {
                return Task.FromResult(new Result(Resources.ValidValueMustBeSpecified));
            }
            if (this.SelectedActionType == StreamfogActionTypeEnum.LensAction && !this.Value.Contains('$') && !StreamfogActionModel.TryGetIndex(this.Value, out _))
            {
                return Task.FromResult(new Result(Resources.StreamfogInvalidIndex));
            }
            if (this.ShowDuration && !string.IsNullOrWhiteSpace(this.Duration) && !this.Duration.Contains('$') &&
                (!StreamfogActionModel.TryGetIndex(this.Duration, out int milliseconds) || milliseconds == 0))
            {
                return Task.FromResult(new Result(Resources.ValidValueMustBeSpecified));
            }
            return Task.FromResult(new Result());
        }

        protected override Task<ActionModelBase> GetActionInternal() =>
            Task.FromResult<ActionModelBase>(new StreamfogActionModel(this.SelectedActionType, this.ShowValue ? this.Value : null, this.ShowGroup ? this.GroupID : null)
            {
                UsesOutfitID = this.usesOutfitID,
                Duration = this.ShowDuration ? this.Duration : null,
                OwnedOnly = this.ShowRandom && this.OwnedOnly
            });
    }
}
