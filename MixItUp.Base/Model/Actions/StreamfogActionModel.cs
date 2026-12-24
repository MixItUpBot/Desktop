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
        [Name("StreamfogActivateOutfit")] ActivateOutfit,
        [Name("StreamfogRandomLens")] RandomLens,
        [Name("StreamfogPlayAnimation")] PlayAnimation,
        [Name("StreamfogStopAnimation")] StopAnimation,
        [Name("StreamfogBeautyOn")] BeautyOn,
        [Name("StreamfogBeautyOff")] BeautyOff,
        [Name("StreamfogCameraStatus")] CameraStatus
    }

    [DataContract]
    public class StreamfogActionModel : ActionModelBase
    {
        [DataMember] public StreamfogActionTypeEnum ActionType { get; set; }
        [DataMember] public string Value { get; set; }
        [DataMember] public string GroupID { get; set; }

        [DataMember(EmitDefaultValue = false)] public string Duration { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool OwnedOnly { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool UsesOutfitID { get; set; }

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
            if (service == null) { throw new InvalidOperationException(Resources.NotConnected); }
            if (this.ActionType == StreamfogActionTypeEnum.CameraStatus)
            {
                var status = (await service.Camera("status"))["data"];
                parameters.SpecialIdentifiers["streamfogconnected"] = ((bool)status["connected"]).ToString();
                parameters.SpecialIdentifiers["streamfogactivelensid"] = (string)status["activeLensId"] ?? string.Empty;
                parameters.SpecialIdentifiers["streamfogbeautyon"] = ((bool)status["beautyOn"]).ToString();
                parameters.SpecialIdentifiers["streamfogplayinganim"] = ((bool)status["playingAnim"]).ToString();
                parameters.SpecialIdentifiers["streamfogsource"] = (string)status["source"] ?? string.Empty;
                return;
            }

            string value = string.IsNullOrEmpty(this.Value) ? null : await ReplaceStringWithSpecialModifiers(this.Value, parameters);
            var body = new JObject();
            string endpoint;
            switch (this.ActionType)
            {
                case StreamfogActionTypeEnum.ApplyLens:
                    if (string.IsNullOrWhiteSpace(value)) { throw new InvalidOperationException(Resources.ValidValueMustBeSpecified); }
                    endpoint = "lens/activate";
                    body["lensId"] = value;
                    break;
                case StreamfogActionTypeEnum.RandomLens:
                    endpoint = "lens/random";
                    body["ownedOnly"] = this.OwnedOnly;
                    if (!string.IsNullOrWhiteSpace(value)) { body["category"] = value; }
                    break;
                case StreamfogActionTypeEnum.RemoveLens:
                    endpoint = "lens/disable";
                    break;
                case StreamfogActionTypeEnum.LensAction:
                    if (!TryGetIndex(value, out int index)) { throw new InvalidOperationException(Resources.StreamfogInvalidIndex); }
                    endpoint = "lens/action";
                    body["actionIdx"] = index;
                    break;
                case StreamfogActionTypeEnum.ActivateOutfit:
                    endpoint = "outfit/activate";
                    if (!this.UsesOutfitID)
                    {
                        // Saved UDP actions addressed outfits by zero-based index.
                        var outfits = await service.GetChoices(StreamfogChoiceType.Outfits);
                        if (!TryGetIndex(value, out int outfitIndex) || outfitIndex >= outfits.Count)
                        {
                            throw new InvalidOperationException(Resources.StreamfogInvalidIndex);
                        }
                        value = (string)outfits[outfitIndex]["id"];
                    }
                    body["outfitId"] = string.IsNullOrWhiteSpace(value) ? null : value;
                    break;
                case StreamfogActionTypeEnum.PlayAnimation:
                    if (string.IsNullOrWhiteSpace(value)) { throw new InvalidOperationException(Resources.ValidValueMustBeSpecified); }
                    endpoint = "anim/play";
                    body["animId"] = value;
                    break;
                case StreamfogActionTypeEnum.StopAnimation:
                    endpoint = "anim/stop";
                    break;
                case StreamfogActionTypeEnum.BeautyOn:
                case StreamfogActionTypeEnum.BeautyOff:
                    endpoint = "beauty";
                    body["enabled"] = this.ActionType == StreamfogActionTypeEnum.BeautyOn;
                    break;
                default:
                    throw new InvalidOperationException(Resources.ValidValueMustBeSpecified);
            }
            if (!string.IsNullOrWhiteSpace(this.Duration) &&
                this.ActionType is StreamfogActionTypeEnum.ApplyLens or StreamfogActionTypeEnum.RandomLens)
            {
                string duration = await ReplaceStringWithSpecialModifiers(this.Duration, parameters);
                if (!TryGetIndex(duration, out int milliseconds) || milliseconds == 0) { throw new InvalidOperationException(Resources.ValidValueMustBeSpecified); }
                body["duration"] = milliseconds;
            }
            var result = await service.Camera(endpoint, body);
            if ((bool?)result["browserConnected"] == false)
            {
                parameters.ActionNotice = Resources.StreamfogCameraOffline;
                Logger.Log(LogLevel.Warning, parameters.ActionNotice);
            }
        }
    }
}
