using MixItUp.Base.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    public class StreamfogService : IExternalService
    {
        public const int DefaultPort = 41234;

        private readonly SemaphoreSlim operationLock = new SemaphoreSlim(1, 1);

        public string Name => Resources.Streamfog;
        public bool IsEnabled => ChannelSession.Settings.StreamfogEnabled;
        public bool IsConnected { get; private set; }
        public event EventHandler ConnectionChanged = delegate { };

        public Task<Result> Connect() => this.Connect(ChannelSession.Settings.StreamfogPort, false);

        public async Task<Result> Connect(int port, bool enable)
        {
            await this.operationLock.WaitAsync();
            try
            {
                if (!enable && !this.IsEnabled) { return new Result(Resources.NotConnected); }
                Result result = await this.CheckListener(port);
                if (result.Success && enable)
                {
                    ChannelSession.Settings.StreamfogPort = port;
                    ChannelSession.Settings.StreamfogEnabled = true;
                }
                return result;
            }
            finally { this.operationLock.Release(); }
        }

        public Task Disconnect() => this.Disconnect(false);

        public async Task Disconnect(bool disable)
        {
            await this.operationLock.WaitAsync();
            try
            {
                if (disable)
                {
                    ChannelSession.Settings.StreamfogEnabled = false;
                }
                this.SetConnectionState(false);
            }
            finally { this.operationLock.Release(); }
        }

        public async Task<Result> Send(JObject payload)
        {
            await this.operationLock.WaitAsync();
            try
            {
                if (!this.IsEnabled)
                {
                    return new Result(Resources.Streamfog + " - " + Resources.NotConnected);
                }
                int port = ChannelSession.Settings.StreamfogPort;
                Result result = await this.CheckListener(port);
                if (!result.Success)
                {
                    return result;
                }

                byte[] data = Encoding.UTF8.GetBytes(payload.ToString(Formatting.None));
                using var client = new UdpClient(AddressFamily.InterNetwork);
                await client.SendAsync(data, data.Length, new IPEndPoint(IPAddress.Loopback, port));
                // Streamfog shows the result in its own UI. The listener does not reply to the sender.
                return new Result();
            }
            catch (SocketException ex)
            {
                this.SetConnectionState(false);
                return new Result(ex);
            }
            finally { this.operationLock.Release(); }
        }

        private async Task<Result> CheckListener(int port)
        {
            try
            {
                bool found = port > 0 && port <= IPEndPoint.MaxPort &&
                    await Task.Run(() => ServiceManager.Get<IProcessService>().OwnsLocalUdpPort("Streamfog", port));
                if (found && !this.IsConnected)
                {
                    ServiceManager.Get<ITelemetryService>()?.TrackService("Streamfog");
                }
                this.SetConnectionState(found);
                return found ? new Result() : new Result(string.Format(Resources.StreamfogUnavailable, port));
            }
            catch (Exception ex)
            {
                this.SetConnectionState(false);
                return new Result(ex);
            }
        }

        private void SetConnectionState(bool connected)
        {
            if (this.IsConnected != connected)
            {
                this.IsConnected = connected;
                this.ConnectionChanged(this, EventArgs.Empty);
            }
        }
    }
}
