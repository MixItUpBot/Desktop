using MixItUp.Base.Model.Commands;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using System;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace MixItUp.Base.Model.Actions
{
    [DataContract]
    public class VelumAvatarsActionModel : ActionModelBase
    {
        [DataMember] public string SourceID { get; set; }
        [DataMember] public string SettingKey { get; set; }
        [DataMember] public string SerializedValue { get; set; }

        public VelumAvatarsActionModel(string sourceID, string settingKey, string serializedValue) : base(ActionTypeEnum.VelumAvatars)
        {
            this.SourceID = sourceID;
            this.SettingKey = settingKey;
            this.SerializedValue = serializedValue;
        }

        [Obsolete] public VelumAvatarsActionModel() { }

        protected override Task PerformInternal(CommandParametersModel parameters)
            => ServiceManager.Get<VelumAvatarsService>().PerformAvatarAction(this.SourceID, this.SettingKey, this.SerializedValue);
    }
}
