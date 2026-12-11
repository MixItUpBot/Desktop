using MixItUp.Base.Model.Actions;
using MixItUp.Base.Util;
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    public class VelumStudioService : ServiceBase
    {
        private readonly SemaphoreSlim connectionLock = new SemaphoreSlim(1, 1);
        private VelumStudioClient client;

        public override string Name => Resources.VelumStudio;
        public override bool IsEnabled => ChannelSession.Settings.VelumStudioEnabled;
        public override bool IsConnected { get => this.client?.IsConnected == true; protected set { } }

        public override async Task<Result> ManualConnect(CancellationToken cancellationToken)
        {
            await this.connectionLock.WaitAsync(cancellationToken);
            try
            {
                if (this.IsConnected) { return new Result(); }
                if (this.client != null) { await this.client.DisposeAsync(); this.client = null; }
                this.client = await OpenClient(ChannelSession.Settings.VelumStudioWebSocketAddress, ChannelSession.Settings.VelumStudioToken,
                    ChannelSession.Settings.VelumStudioCertificateFingerprint, cancellationToken);
                return new Result();
            }
            catch (Exception ex)
            {
                if (this.client != null) { await this.client.DisposeAsync(); this.client = null; }
                Logger.Log(ex);
                return new Result(ex);
            }
            finally { this.connectionLock.Release(); }
        }

        public override async Task Disconnect()
        {
            await this.connectionLock.WaitAsync();
            try
            {
                if (this.client != null) { await this.client.DisposeAsync(); this.client = null; }
            }
            finally { this.connectionLock.Release(); }
        }

        public override async Task Disable()
        {
            ChannelSession.Settings.VelumStudioEnabled = false;
            await this.Disconnect();
        }

        internal static async Task<VelumStudioClient> OpenClient(string address, string token, string certificateFingerprint, CancellationToken cancellationToken)
        {
            Uri endpoint = null;
            byte[] certificatePin = null;
            token = token?.Trim();
            address = address?.Trim();
            if (!string.IsNullOrEmpty(address))
            {
                if (!Uri.TryCreate(address, UriKind.Absolute, out endpoint)
                    || (endpoint.Scheme != "ws" && endpoint.Scheme != "wss")
                    || !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Query)
                    || !string.IsNullOrEmpty(endpoint.Fragment))
                {
                    throw new InvalidOperationException(Resources.VelumStudioInvalidConnection);
                }
                string fingerprint = certificateFingerprint?.Replace(":", string.Empty).Replace(" ", string.Empty).Trim();
                if (!string.IsNullOrEmpty(fingerprint))
                {
                    if (endpoint.Scheme != "wss" || fingerprint.Length != 64 || !fingerprint.All(Uri.IsHexDigit))
                    {
                        throw new InvalidOperationException(Resources.VelumStudioInvalidConnection);
                    }
                    certificatePin = Convert.FromHexString(fingerprint);
                }
                if (!endpoint.IsLoopback && string.IsNullOrWhiteSpace(token))
                {
                    throw new InvalidOperationException(Resources.VelumStudioInfo);
                }
            }
            return await VelumStudioClient.ConnectAsync(endpoint, token, certificatePin, () => VelumStudioDiscovery.FindRunning(), cancellationToken);
        }

        private async Task<VelumStudioClient> GetConnectedClient()
        {
            if (!this.IsEnabled) { throw new InvalidOperationException(Resources.ServiceConnectFailed); }
            if (!this.IsConnected)
            {
                Result result = await this.AutomaticConnect();
                if (!result.Success) { throw new InvalidOperationException(result.Message); }
            }
            return this.client ?? throw new InvalidOperationException(Resources.ServiceConnectFailed);
        }

        public static bool SupportsAction(StreamingSoftwareActionTypeEnum type)
        {
            return type == StreamingSoftwareActionTypeEnum.Scene || type == StreamingSoftwareActionTypeEnum.SourceVisibility
                || type == StreamingSoftwareActionTypeEnum.ToggleSourceVisibility || type == StreamingSoftwareActionTypeEnum.TextSource
                || type == StreamingSoftwareActionTypeEnum.SourceFilterVisibility || type == StreamingSoftwareActionTypeEnum.SceneCollection
                || type == StreamingSoftwareActionTypeEnum.StartStopStream || type == StreamingSoftwareActionTypeEnum.StartStopRecording
                || type == StreamingSoftwareActionTypeEnum.SaveReplayBuffer || type == StreamingSoftwareActionTypeEnum.MuteAudioSource
                || type == StreamingSoftwareActionTypeEnum.UnmuteAudioSource || type == StreamingSoftwareActionTypeEnum.ToggleAudioMute;
        }

        public async Task PerformAction(StreamingSoftwareActionTypeEnum type, string name, string parent, bool visible, string text)
        {
            if (!SupportsAction(type))
            {
                throw new NotSupportedException(Resources.NotSupportedStreamingSoftware);
            }
            VelumStudioClient connection = await this.GetConnectedClient();
            string method;
            JsonObject args = new JsonObject();
            switch (type)
            {
                case StreamingSoftwareActionTypeEnum.Scene:
                    method = "scene.switch"; args["scene"] = name; break;
                case StreamingSoftwareActionTypeEnum.SourceVisibility:
                case StreamingSoftwareActionTypeEnum.ToggleSourceVisibility:
                case StreamingSoftwareActionTypeEnum.TextSource:
                    if (type == StreamingSoftwareActionTypeEnum.TextSource)
                    {
                        await connection.CallAsync("text.set", new JsonObject { ["source"] = name, ["text"] = text ?? string.Empty });
                    }
                    method = "layer.visibility";
                    args["layer"] = name;
                    if (!string.IsNullOrWhiteSpace(parent)) { args["scene"] = parent; }
                    args["mode"] = type == StreamingSoftwareActionTypeEnum.ToggleSourceVisibility ? "toggle" : visible ? "show" : "hide";
                    break;
                case StreamingSoftwareActionTypeEnum.SourceFilterVisibility:
                    method = "filter.toggle"; args["filter"] = name; args["owner"] = parent; args["mode"] = visible ? "on" : "off"; break;
                case StreamingSoftwareActionTypeEnum.SceneCollection:
                    method = "collection.switch"; args["collection"] = name; break;
                case StreamingSoftwareActionTypeEnum.StartStopRecording:
                    method = "record.toggle"; break;
                case StreamingSoftwareActionTypeEnum.SaveReplayBuffer:
                    method = "replay.save"; break;
                case StreamingSoftwareActionTypeEnum.StartStopStream:
                    JsonElement streamState = await connection.CallAsync("state.get", new JsonObject { ["topics"] = new JsonArray("stream") });
                    method = streamState.GetProperty("stream").GetProperty("live").GetBoolean() ? "stream.stop" : "stream.golive";
                    if (method == "stream.stop") { args["confirm"] = true; }
                    break;
                default:
                    method = "audio.mute"; args["input"] = name;
                    args["mode"] = type == StreamingSoftwareActionTypeEnum.ToggleAudioMute ? "toggle" : type == StreamingSoftwareActionTypeEnum.MuteAudioSource ? "mute" : "unmute";
                    break;
            }
            await connection.CallAsync(method, args);
        }
    }
}
