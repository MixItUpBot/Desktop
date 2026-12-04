using MixItUp.Base.Model.Commands;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using Newtonsoft.Json.Linq;
using System;
using System.Globalization;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace MixItUp.Base.Model.Actions
{
    public enum StreamfogActionTypeEnum
    {
        [Name("StreamfogApplyLens")] ApplyLens,
        [Name("StreamfogRemoveLens")] RemoveLens,
        [Name("StreamfogLensAction")] LensAction,
        [Name("StreamfogActivateOutfit")] ActivateOutfit
    }

    [DataContract]
    public class StreamfogActionModel : ActionModelBase
    {
        [DataMember] public StreamfogActionTypeEnum ActionType { get; set; }
        [DataMember] public string Value { get; set; }
        [DataMember] public string GroupID { get; set; }

        public StreamfogActionModel(StreamfogActionTypeEnum actionType, string value, string groupID) : base(ActionTypeEnum.Streamfog)
        {
            this.ActionType = actionType;
            this.Value = value;
            this.GroupID = groupID;
        }

        [Obsolete] public StreamfogActionModel() { }

        internal static bool TryGetIndex(string value, out int index) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) && index >= 0;

        protected override async Task PerformInternal(CommandParametersModel parameters)
        {
            var service = ServiceManager.Get<StreamfogService>();
            if (service == null) { return; }

            JObject payload;
            switch (this.ActionType)
            {
                case StreamfogActionTypeEnum.ApplyLens:
                    string lensId = await ReplaceStringWithSpecialModifiers(this.Value, parameters);
                    if (string.IsNullOrWhiteSpace(lensId))
                    {
                        throw new InvalidOperationException(Resources.ValidValueMustBeSpecified);
                    }
                    payload = new JObject { ["messageType"] = "applyLens", ["lensId"] = lensId };
                    if (!string.IsNullOrWhiteSpace(this.GroupID))
                    {
                        string group = await ReplaceStringWithSpecialModifiers(this.GroupID, parameters);
                        if (!string.IsNullOrWhiteSpace(group)) { payload["groupId"] = group; }
                    }
                    break;
                case StreamfogActionTypeEnum.RemoveLens:
                    payload = new JObject { ["messageType"] = "removeLens" };
                    break;
                case StreamfogActionTypeEnum.LensAction:
                case StreamfogActionTypeEnum.ActivateOutfit:
                    string value = await ReplaceStringWithSpecialModifiers(this.Value, parameters);
                    if (!TryGetIndex(value, out int index))
                    {
                        throw new InvalidOperationException(Resources.StreamfogInvalidIndex);
                    }
                    payload = this.ActionType == StreamfogActionTypeEnum.LensAction
                        ? new JObject { ["messageType"] = "lensAction", ["actionIdx"] = index }
                        : new JObject { ["messageType"] = "activateOutfit", ["outfitIndex"] = index };
                    break;
                default:
                    throw new InvalidOperationException(Resources.ValidValueMustBeSpecified);
            }
            Result result = await service.Send(payload);
            if (!result.Success) { throw new InvalidOperationException(result.Message); }
        }
    }
}
