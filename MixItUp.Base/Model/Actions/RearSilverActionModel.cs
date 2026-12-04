using MixItUp.Base.Model.Commands;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace MixItUp.Base.Model.Actions
{
    public enum RearSilverActionTypeEnum
    {
        RearSilverRunSavedAction,
        RearSilverActivatePreset,
        RearSilverLayerVisibility,
        RearSilverGroupVisibility,
        RearSilverEffectEnabled,
        RearSilverEffectSetting,
        RearSilverEffectRestore,
        RearSilverRunSequence,
        Wait,
    }

    [DataContract]
    public class RearSilverActionModel : ActionModelBase
    {
        [DataMember]
        public RearSilverActionTypeEnum ActionType { get; set; }
        [DataMember(EmitDefaultValue = false)]
        public string ItemID { get; set; }
        [DataMember(EmitDefaultValue = false)]
        public List<RearSilverStep> Steps { get; set; }

        public RearSilverActionModel(RearSilverActionTypeEnum type) : base(ActionTypeEnum.RearSilver) { this.ActionType = type; }

        [Obsolete]
        public RearSilverActionModel() { }

        internal static string StepName(RearSilverActionTypeEnum type)
        {
            return type switch
            {
                RearSilverActionTypeEnum.RearSilverActivatePreset => "preset.activate",
                RearSilverActionTypeEnum.RearSilverLayerVisibility => "layer.visibility",
                RearSilverActionTypeEnum.RearSilverGroupVisibility => "group.visibility",
                RearSilverActionTypeEnum.RearSilverEffectEnabled => "effect.enabled",
                RearSilverActionTypeEnum.RearSilverEffectSetting => "effect.setting",
                RearSilverActionTypeEnum.RearSilverEffectRestore => "effect.restore",
                RearSilverActionTypeEnum.Wait => "wait",
                _ => null,
            };
        }

        internal Result Validate()
        {
            if (this.ActionType == RearSilverActionTypeEnum.RearSilverRunSavedAction || this.ActionType == RearSilverActionTypeEnum.RearSilverActivatePreset)
            {
                return string.IsNullOrWhiteSpace(this.ItemID) ? new Result(Resources.RearSilverSelectTarget) : new Result();
            }
            if (this.ActionType != RearSilverActionTypeEnum.RearSilverRunSequence &&
                (this.ActionType == RearSilverActionTypeEnum.Wait || StepName(this.ActionType) == null ||
                 this.Steps?.Count != 1 || this.Steps[0]?.Action != StepName(this.ActionType)))
            {
                return new Result(Resources.RearSilverSelectTarget);
            }
            return RearSilverService.ValidateSequence(this.Steps);
        }

        protected override async Task PerformInternal(CommandParametersModel parameters)
        {
            Result valid = this.Validate();
            if (!valid.Success) { throw new InvalidOperationException(valid.Message); }
            var service = ServiceManager.Get<RearSilverService>();
            if (service == null) { throw new InvalidOperationException(Resources.RearSilverEditorOffline); }
            Result result = this.ActionType switch
            {
                RearSilverActionTypeEnum.RearSilverRunSavedAction => await service.RunSavedAction(this.ItemID),
                RearSilverActionTypeEnum.RearSilverActivatePreset => await service.ActivatePreset(this.ItemID),
                _ => await service.RunSequence(this.Steps),
            };
            if (!result.Success) { throw new InvalidOperationException(result.Message, result.Exception); }
        }
    }
}
