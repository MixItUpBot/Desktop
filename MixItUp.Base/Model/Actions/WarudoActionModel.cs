using MixItUp.Base.Model.Commands;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Threading.Tasks;

namespace MixItUp.Base.Model.Actions
{
    public enum WarudoActionType
    {
        SendJson = 0, GetAssetState, ShowAsset, HideAsset, ToggleVisibility, SetPosition, SetRotation,
        SetScale, EnableExpression, DisableExpression, ToggleExpression, GetExpressionState, RunBlueprintTrigger
    }

    [DataContract]
    public class WarudoActionModel : ActionModelBase
    {
        [DataMember] public WarudoActionType ActionType { get; set; }
        [DataMember] public string Message { get; set; }
        [DataMember] public string TargetId { get; set; }
        [DataMember] public string TargetName { get; set; }
        [DataMember] public string Expression { get; set; }
        [DataMember] public float X { get; set; }
        [DataMember] public float Y { get; set; }
        [DataMember] public float Z { get; set; }

        public WarudoActionModel(string message) : this(WarudoActionType.SendJson) { this.Message = message; }
        public WarudoActionModel(WarudoActionType type) : base(ActionTypeEnum.Warudo) { this.ActionType = type; }

        [Obsolete]
        public WarudoActionModel() { }

        internal static bool UsesExpression(WarudoActionType type) => type is WarudoActionType.EnableExpression
            or WarudoActionType.DisableExpression or WarudoActionType.ToggleExpression or WarudoActionType.GetExpressionState;

        internal static bool UsesVector(WarudoActionType type) => type is WarudoActionType.SetPosition or WarudoActionType.SetRotation or WarudoActionType.SetScale;

        protected override async Task PerformInternal(CommandParametersModel parameters)
        {
            var service = ServiceManager.Get<WarudoService>();
            if (this.ActionType == WarudoActionType.SendJson)
            {
                Result valid = WarudoService.ValidateMessage(this.Message);
                if (!valid.Success) { throw new InvalidOperationException(valid.Message); }
                string message = await SpecialIdentifierStringBuilder.ProcessSpecialIdentifiers(this.Message, parameters,
                    replacement => JsonEncodedText.Encode(replacement).ToString());
                Result result = await service.SendMessage(message);
                if (!result.Success) { throw new InvalidOperationException(this.Name + " - " + result.Message, result.Exception); }
                return;
            }

            var identifiers = parameters.SpecialIdentifiers;
            foreach (string key in new[] { "scene", "assetid", "assetname", "visible", "expressionactive", "position", "rotation", "scale" })
            {
                identifiers.Remove("warudo" + key);
            }
            var request = new JObject { ["action"] = this.ActionType.ToString(), ["target"] = this.TargetId };
            if (UsesExpression(this.ActionType)) { request["expression"] = this.Expression; }
            if (UsesVector(this.ActionType))
            {
                if (!float.IsFinite(this.X) || !float.IsFinite(this.Y) || !float.IsFinite(this.Z)) { throw new InvalidOperationException(Resources.InvalidPosition); }
                request["x"] = this.X; request["y"] = this.Y; request["z"] = this.Z;
            }
            JObject reply = await WarudoSceneControls.Request(service, request);
            identifiers["warudoscene"] = (string)reply["scene"];
            if (reply["id"] == null) { return; }
            identifiers["warudoassetid"] = (string)reply["id"];
            identifiers["warudoassetname"] = (string)reply["name"];
            identifiers["warudovisible"] = ((bool)reply["visible"]).ToString();
            if (reply["expressionActive"] != null) { identifiers["warudoexpressionactive"] = ((bool)reply["expressionActive"]).ToString(); }
            foreach (string key in new[] { "position", "rotation", "scale" })
            {
                if (reply[key] != null) { identifiers["warudo" + key] = reply[key].ToString(Formatting.None); }
            }
        }
    }
}
