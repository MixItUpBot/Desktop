using MixItUp.Base.Model.Commands;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace MixItUp.Base.Model.Actions
{
    public enum RahiTuberActionTypeEnum
    {
        TriggerState,
        StopState,
        GetStateStatus,
    }

    [DataContract]
    public class RahiTuberActionModel : ActionModelBase
    {
        public const string StateStatusSpecialIdentifier = "rahituberstatestatus";

        public static RahiTuberActionModel CreateForState(RahiTuberActionTypeEnum actionType, string state)
        {
            return new RahiTuberActionModel(actionType) { State = state };
        }

        [DataMember]
        public RahiTuberActionTypeEnum ActionType { get; set; }

        /// <summary>
        /// The State name, or a zero-based index for a trigger or stop action.
        /// </summary>
        [DataMember]
        public string State { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public bool AllStates { get; set; }

        public RahiTuberActionModel(RahiTuberActionTypeEnum actionType)
            : base(ActionTypeEnum.RahiTuber)
        {
            this.ActionType = actionType;
        }

        [Obsolete]
        public RahiTuberActionModel() { }

        protected override async Task PerformInternal(CommandParametersModel parameters)
        {
            RahiTuberService service = ServiceManager.Get<RahiTuberService>();
            bool query = this.ActionType == RahiTuberActionTypeEnum.GetStateStatus;
            if (query)
            {
                parameters.SpecialIdentifiers.Remove(StateStatusSpecialIdentifier);
                if (service == null || !ChannelSession.Settings.RahiTuberEnabled)
                {
                    throw new InvalidOperationException(Resources.RahiTuberNotConnected);
                }
            }
            if (service == null) { return; }
            if (ChannelSession.Settings.RahiTuberEnabled && !service.IsConnected)
            {
                Result connection = await service.Connect();
                if (!connection.Success)
                {
                    if (query) { throw new InvalidOperationException(connection.Message, connection.Exception); }
                    return;
                }
            }

            if (!query && !service.IsConnected) { return; }
            string state = query && this.AllStates ? null : await ReplaceStringWithSpecialModifiers(this.State, parameters);
            if (query)
            {
                Result<string> status = await service.GetStateStatus(state, this.AllStates);
                if (!status.Success) { throw new InvalidOperationException(status.Message, status.Exception); }
                parameters.SpecialIdentifiers[StateStatusSpecialIdentifier] = status.Value;
                return;
            }

            Result result = await service.SetState(state, this.ActionType == RahiTuberActionTypeEnum.TriggerState);
            if (!result.Success)
            {
                Logger.Log(LogLevel.Error, "RahiTuber Action - State " + state + " did not change: " + result.Message);
            }
        }
    }
}
