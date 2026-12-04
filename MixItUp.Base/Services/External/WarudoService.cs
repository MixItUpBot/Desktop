using MixItUp.Base.Util;
using MixItUp.Base.Web;
using System;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    public class WarudoService : IExternalService
    {
        public const string DefaultAddress = "ws://localhost:19190";

        private static readonly TimeSpan SocketTimeout = TimeSpan.FromSeconds(5);
        private readonly SemaphoreSlim operationLock = new SemaphoreSlim(1, 1);
        private volatile WarudoWebSocket socket;
        private Uri connectedAddress;
        private bool connectionLost;

        public string Name { get { return Resources.Warudo; } }
        public bool IsConnected { get { return this.socket?.IsOpen() == true; } }
        public event EventHandler ConnectionChanged = delegate { };

        internal static Result ValidateMessage(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) { return new Result(Resources.WarudoInvalidMessage); }
            try
            {
                using JsonDocument document = JsonDocument.Parse(message);
                return new Result();
            }
            catch (JsonException ex) { return new Result(Resources.WarudoInvalidMessage + " " + ex.Message); }
        }

        public Task<Result> Connect() { return this.Connect(ChannelSession.Settings.WarudoWebSocketAddress, false); }

        public async Task<Result> Connect(string address, bool enable)
        {
            await this.operationLock.WaitAsync();
            try
            {
                if (!enable && !ChannelSession.Settings.WarudoEnabled) { return new Result(Resources.NotConnected); }
                Result result = await this.ConnectInternal(address);
                if (result.Success && enable)
                {
                    ChannelSession.Settings.WarudoWebSocketAddress = address.Trim();
                    ChannelSession.Settings.WarudoEnabled = true;
                }
                return result;
            }
            finally { this.operationLock.Release(); }
        }

        public Task Disconnect() { return this.Disconnect(false); }

        public async Task Disconnect(bool disable)
        {
            await this.operationLock.WaitAsync();
            try
            {
                if (disable) { ChannelSession.Settings.WarudoEnabled = false; }
                this.connectionLost = false;
                await this.CloseSocket();
                this.ConnectionChanged(this, EventArgs.Empty);
            }
            finally { this.operationLock.Release(); }
        }

        public async Task<Result> SendMessage(string message)
        {
            Result valid = ValidateMessage(message);
            if (!valid.Success) { return valid; }

            await this.operationLock.WaitAsync();
            try
            {
                if (!ChannelSession.Settings.WarudoEnabled) { return new Result(Resources.NotConnected); }

                Result result = await this.ConnectInternal(ChannelSession.Settings.WarudoWebSocketAddress);
                if (!result.Success) { return result; }

                using (CancellationTokenSource timeout = new CancellationTokenSource(SocketTimeout))
                {
                    await this.socket.SendMessage(message, timeout.Token);
                }
                return new Result();
            }
            catch (Exception ex)
            {
                // A failed write may have reached Warudo. A later action can reconnect, but this message is never replayed.
                await this.CloseSocket();
                this.ReportConnectionLost();
                return new Result(ex);
            }
            finally { this.operationLock.Release(); }
        }

        private async Task<Result> ConnectInternal(string address)
        {
            if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out Uri endpoint) ||
                (endpoint.Scheme != "ws" && endpoint.Scheme != "wss") || string.IsNullOrEmpty(endpoint.Host) ||
                !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Fragment))
            {
                return new Result(Resources.WarudoInvalidAddress);
            }
            if (this.IsConnected && endpoint == this.connectedAddress) { return new Result(); }

            if (this.socket != null && !this.IsConnected) { this.ReportConnectionLost(); }
            await this.CloseSocket();

            WarudoWebSocket candidate = new WarudoWebSocket();
            candidate.Closed += this.SocketClosed;
            try
            {
                using (CancellationTokenSource timeout = new CancellationTokenSource(SocketTimeout))
                {
                    if (!await candidate.Connect(endpoint.AbsoluteUri, timeout.Token)) { return new Result(Resources.NotConnected); }
                }
                this.socket = candidate;
                this.connectedAddress = endpoint;
                if (this.connectionLost)
                {
                    this.connectionLost = false;
                    ChannelSession.ReconnectionOccurred(this.Name);
                }
                return new Result();
            }
            catch (Exception ex) { return new Result(ex); }
            finally
            {
                if (candidate != this.socket)
                {
                    candidate.Closed -= this.SocketClosed;
                    await candidate.Disconnect();
                }
                this.ConnectionChanged(this, EventArgs.Empty);
            }
        }

        private async Task CloseSocket()
        {
            WarudoWebSocket previous = this.socket;
            this.socket = null;
            this.connectedAddress = null;
            if (previous != null)
            {
                previous.Closed -= this.SocketClosed;
                await previous.Disconnect();
            }
        }

        private async void SocketClosed(object sender, EventArgs e)
        {
            await this.operationLock.WaitAsync();
            try
            {
                if (sender == this.socket)
                {
                    this.socket = null;
                    this.connectedAddress = null;
                    this.ReportConnectionLost();
                }
            }
            finally { this.operationLock.Release(); }
        }

        private void ReportConnectionLost()
        {
            if (!this.connectionLost)
            {
                this.connectionLost = true;
                ChannelSession.DisconnectionOccurred(this.Name);
                this.ConnectionChanged(this, EventArgs.Empty);
            }
        }

        private sealed class WarudoWebSocket : AdvancedClientWebSocket
        {
            public event EventHandler Closed;

            public async Task SendMessage(string message, CancellationToken cancellationToken)
            {
                ClientWebSocket active = this.webSocket;
                if (active?.State != WebSocketState.Open) { throw new InvalidOperationException(Resources.NotConnected); }
                await active.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(message)), WebSocketMessageType.Text, true, cancellationToken);
            }

            protected override async Task<WebSocketCloseStatus> Receive(ClientWebSocket active, CancellationToken token)
            {
                WebSocketCloseStatus status = await base.Receive(active, token);
                this.Closed?.Invoke(this, EventArgs.Empty);
                return status;
            }
        }
    }
}
