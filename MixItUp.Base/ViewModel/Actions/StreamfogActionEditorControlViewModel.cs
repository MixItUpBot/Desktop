using MixItUp.Base.Model.Actions;
using MixItUp.Base.Util;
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

        public override ActionTypeEnum Type => ActionTypeEnum.Streamfog;
        public IEnumerable<StreamfogActionTypeEnum> ActionTypes => EnumHelper.GetEnumList<StreamfogActionTypeEnum>();
        public bool ShowValue => this.SelectedActionType != StreamfogActionTypeEnum.RemoveLens;
        public bool ShowGroup => this.SelectedActionType == StreamfogActionTypeEnum.ApplyLens;
        public string ValueLabel => this.SelectedActionType switch
        {
            StreamfogActionTypeEnum.LensAction => Resources.StreamfogActionIndex,
            StreamfogActionTypeEnum.ActivateOutfit => Resources.StreamfogOutfitIndex,
            _ => Resources.StreamfogLensID
        };

        public StreamfogActionTypeEnum SelectedActionType
        {
            get => this.selectedActionType;
            set
            {
                if (this.selectedActionType == value) { return; }
                this.selectedActionType = value;
                this.Value = null;
                this.GroupID = null;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(this.ShowValue));
                this.NotifyPropertyChanged(nameof(this.ShowGroup));
                this.NotifyPropertyChanged(nameof(this.ValueLabel));
            }
        }

        public string Value
        {
            get => this.value;
            set { this.value = value; this.NotifyPropertyChanged(); }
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
            this.Value = value;
            this.GroupID = group;
            return new Result();
        }

        public override Task<Result> Validate()
        {
            if (!Enum.IsDefined(this.SelectedActionType) || (this.ShowValue && string.IsNullOrWhiteSpace(this.Value)))
            {
                return Task.FromResult(new Result(Resources.ValidValueMustBeSpecified));
            }
            if (this.ShowValue && !this.ShowGroup && !this.Value.Contains('$') && !StreamfogActionModel.TryGetIndex(this.Value, out _))
            {
                return Task.FromResult(new Result(Resources.StreamfogInvalidIndex));
            }
            return Task.FromResult(new Result());
        }

        protected override Task<ActionModelBase> GetActionInternal() =>
            Task.FromResult<ActionModelBase>(new StreamfogActionModel(this.SelectedActionType, this.ShowValue ? this.Value : null, this.ShowGroup ? this.GroupID : null));
    }
}
