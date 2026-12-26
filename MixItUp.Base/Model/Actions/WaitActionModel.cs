using MixItUp.Base.Model.Commands;
using MixItUp.Base.Util;
using System;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace MixItUp.Base.Model.Actions
{
    [DataContract]
    public class WaitActionModel : ActionModelBase
    {
        [DataMember]
        public string Amount { get; set; }

        public WaitActionModel(string amount)
            : base(ActionTypeEnum.Wait)
        {
            this.Amount = amount;
        }

        [Obsolete]
        public WaitActionModel() { }

        internal virtual Task Delay(int milliseconds) => Task.Delay(milliseconds);

        protected override async Task PerformInternal(CommandParametersModel parameters)
        {
            string amountText = await ReplaceStringWithSpecialModifiers(this.Amount, parameters);
            double amount = MathHelper.ProcessMathEquation(amountText);

            if (amount > 0.0)
            {
                double remaining = amount;
                while (remaining > 0.0 && !parameters.ExitCommand)
                {
                    double chunk = Math.Min(remaining, 1.0);
                    await this.Delay((int)(1000 * chunk));
                    remaining -= chunk;
                }
            }
        }
    }
}
