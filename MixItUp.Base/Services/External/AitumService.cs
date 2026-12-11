using MixItUp.Base.Model.Actions;
using MixItUp.Base.Model.Commands;
using MixItUp.Base.Util;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    public class AitumService : IExternalService
    {
        private const string VerticalVendor = "aitum-vertical-canvas";
        private const string MultistreamVendor = "aitum-multistream";

        private static readonly IReadOnlyDictionary<string, EventTypeEnum> verticalEvents = new Dictionary<string, EventTypeEnum>
        {
            ["switch_scene"] = EventTypeEnum.AitumVerticalSceneChanged,
            ["streaming_starting"] = EventTypeEnum.AitumVerticalStreamingStarting,
            ["streaming_started"] = EventTypeEnum.AitumVerticalStreamingStarted,
            ["streaming_stopping"] = EventTypeEnum.AitumVerticalStreamingStopping,
            ["streaming_stopped"] = EventTypeEnum.AitumVerticalStreamingStopped,
            ["recording_starting"] = EventTypeEnum.AitumVerticalRecordingStarting,
            ["recording_started"] = EventTypeEnum.AitumVerticalRecordingStarted,
            ["recording_stopping"] = EventTypeEnum.AitumVerticalRecordingStopping,
            ["recording_stopped"] = EventTypeEnum.AitumVerticalRecordingStopped,
            ["backtrack_starting"] = EventTypeEnum.AitumVerticalBacktrackStarting,
            ["backtrack_started"] = EventTypeEnum.AitumVerticalBacktrackStarted,
            ["backtrack_stopping"] = EventTypeEnum.AitumVerticalBacktrackStopping,
            ["backtrack_stopped"] = EventTypeEnum.AitumVerticalBacktrackStopped,
            ["backtrack_saving"] = EventTypeEnum.AitumVerticalBacktrackSaving,
            ["backtrack_saved"] = EventTypeEnum.AitumVerticalBacktrackSaved,
            ["virtual_camera_starting"] = EventTypeEnum.AitumVerticalVirtualCameraStarting,
            ["virtual_camera_started"] = EventTypeEnum.AitumVerticalVirtualCameraStarted,
            ["virtual_camera_stopping"] = EventTypeEnum.AitumVerticalVirtualCameraStopping,
            ["virtual_camera_stopped"] = EventTypeEnum.AitumVerticalVirtualCameraStopped,
        };

        private static readonly IReadOnlyDictionary<string, EventTypeEnum> multistreamEvents = new Dictionary<string, EventTypeEnum>
        {
            ["output_started"] = EventTypeEnum.AitumMultistreamOutputStarted,
            ["output_stopped"] = EventTypeEnum.AitumMultistreamOutputStopped,
        };

        private readonly object discoveryLock = new object();
        private int discoveryGeneration;
        private IOBSStudioService OBS { get { return ServiceManager.Get<IOBSStudioService>(); } }

        public string Name { get { return Resources.Aitum; } }
        public bool IsConnected { get { return this.OBS?.IsConnected == true && (this.VerticalVersion != null || this.MultistreamVersion != null); } }
        public string VerticalVersion { get; private set; }
        public string MultistreamVersion { get; private set; }
        public event EventHandler ConnectionChanged = delegate { };

        public async Task<Result> Connect()
        {
            if (this.OBS?.IsConnected != true)
            {
                this.ClearConnection();
                return new Result(Resources.AitumConnectOBS);
            }
            int generation;
            lock (this.discoveryLock)
            {
                generation = ++this.discoveryGeneration;
            }
            var vertical = await this.CallVendor(VerticalVendor, "version", new JObject());
            var multistream = await this.CallVendor(MultistreamVendor, "version", new JObject());
            lock (this.discoveryLock)
            {
                if (this.discoveryGeneration != generation || !this.OBS.IsConnected)
                {
                    return new Result(Resources.AitumConnectOBS);
                }
                this.VerticalVersion = GetVersion(vertical);
                this.MultistreamVersion = GetVersion(multistream);
            }
            this.ConnectionChanged(this, EventArgs.Empty);
            if (!this.IsConnected)
            {
                return new Result($"{Resources.AitumVertical} — {vertical.Message ?? Resources.AitumInvalidResponse}{Environment.NewLine}{Resources.AitumMultistream} — {multistream.Message ?? Resources.AitumInvalidResponse}");
            }
            return new Result();
        }

        private static string GetVersion(Result<JObject> result)
        {
            string version = (string)result.Value?["version"];
            return !string.IsNullOrWhiteSpace(version) ? version : null;
        }

        public void ClearConnection()
        {
            lock (this.discoveryLock)
            {
                this.discoveryGeneration++;
                this.VerticalVersion = null;
                this.MultistreamVersion = null;
            }
            this.ConnectionChanged(this, EventArgs.Empty);
        }

        public Task Disconnect()
        {
            this.ClearConnection();
            return Task.CompletedTask;
        }

        public async Task<Result<JObject>> Perform(AitumPluginTypeEnum plugin, AitumActionTypeEnum action, JObject data)
        {
            if (ChannelSession.Settings?.AitumEnabled != true)
            {
                return new Result<JObject>(Resources.AitumNotConnected);
            }
            if (this.OBS?.IsConnected != true) { return new Result<JObject>(Resources.AitumConnectOBS); }
            if (!AitumActionModel.GetActionTypes(plugin).Contains(action))
            {
                return new Result<JObject>(Resources.AitumUnsupportedAction);
            }
            bool vertical = plugin == AitumPluginTypeEnum.AitumVertical;
            if ((vertical ? this.VerticalVersion : this.MultistreamVersion) == null)
            {
                return new Result<JObject>(string.Format(Resources.AitumPluginUnavailable, EnumLocalizationHelper.GetLocalizedName(plugin)));
            }

            if (action == AitumActionTypeEnum.AitumSourceVisibility)
            {
                var layers = await this.GetLayers((string)data["scene"]);
                if (!layers.Success) { return new Result<JObject>(layers.Message); }
                var layer = layers.Value.FirstOrDefault(item => item.ID == (int?)data["sceneItemId"] &&
                    item.Name == (string)data["sourceName"] && item.Group == (string)data["groupName"]);
                if (layer == null) { return new Result<JObject>(Resources.SourceName + " - " + Resources.ValidValueMustBeSpecified); }
                var request = (JObject)layer.Owner.DeepClone();
                request["sceneItemId"] = layer.ID;
                request["sceneItemEnabled"] = (bool)data["sceneItemEnabled"];
                return await this.OBS.SendRequest("SetSceneItemEnabled", request);
            }
            if (action == AitumActionTypeEnum.AitumSourceFilterVisibility)
            {
                return await this.SetVerticalFilter(data);
            }
            if (action == AitumActionTypeEnum.AitumGetOutputStatus)
            {
                return await this.GetOutputStatus((string)data["name"]);
            }
            if (action == AitumActionTypeEnum.AitumGetOutputs)
            {
                return await this.GetOutputs();
            }
            return await this.CallVendor(vertical ? VerticalVendor : MultistreamVendor, AitumActionModel.RequestNames[action], data);
        }

        internal const int SceneFilterOwnerID = -1;

        public sealed record Layer(string Name, string Group, int ID, JObject Owner, string SourceUUID = null)
        {
            public string Label => this.ID == SceneFilterOwnerID ? $"{Resources.SceneName}: {this.Name}"
                : (this.Group == null ? "" : this.Group + " / ") + this.Name + " (#" + this.ID + ")";
        }

        private async Task<Result<JObject>> SetVerticalFilter(JObject data)
        {
            string filter = (string)data["filterName"];
            if (string.IsNullOrWhiteSpace(filter) || data["filterEnabled"]?.Type != JTokenType.Boolean)
            {
                return new Result<JObject>(Resources.FilterName + " - " + Resources.ValidValueMustBeSpecified);
            }

            var layers = await this.GetLayers((string)data["scene"], includeScene: true);
            if (!layers.Success) { return new Result<JObject>(layers.Message); }
            var layer = layers.Value.FirstOrDefault(item => item.ID == (int?)data["sceneItemId"] &&
                item.Name == (string)data["sourceName"] && item.Group == (string)data["groupName"]);
            if (layer == null) { return new Result<JObject>(Resources.SourceName + " - " + Resources.ValidValueMustBeSpecified); }

            var request = new JObject { ["filterName"] = filter, ["filterEnabled"] = data["filterEnabled"] };
            if (this.UsesLegacyVerticalScenes)
            {
                request["sourceName"] = layer.Name;
            }
            else if (!string.IsNullOrWhiteSpace(layer.SourceUUID))
            {
                request["sourceUuid"] = layer.SourceUUID;
            }
            else
            {
                // A name alone can resolve to a different source on the main canvas.
                return new Result<JObject>(Resources.AitumInvalidResponse);
            }
            return await this.OBS.SendRequest("SetSourceFilterEnabled", request);
        }

        public async Task<Result<List<Layer>>> GetLayers(string scene, bool includeScene = false)
        {
            var inventory = await this.Perform(AitumPluginTypeEnum.AitumVertical, AitumActionTypeEnum.AitumGetScenes, new JObject());
            if (!inventory.Success) { return new Result<List<Layer>>(inventory.Message); }
            if (string.IsNullOrEmpty(scene) || !inventory.Value["scenes"].Any(row => (string)row["name"] == scene))
            {
                return new Result<List<Layer>>(Resources.SceneName + " - " + Resources.ValidValueMustBeSpecified);
            }

            var owner = await this.ResolveVerticalScene(scene);
            if (!owner.Success) { return new Result<List<Layer>>(owner.Message); }
            var items = await this.OBS.SendRequest("GetSceneItemList", owner.Value);
            if (!items.Success || items.Value?["sceneItems"] is not JArray rows)
            {
                return new Result<List<Layer>>(items.Message ?? Resources.AitumInvalidResponse);
            }
            var layers = new List<Layer>();
            if (includeScene)
            {
                layers.Add(new Layer(scene, null, SceneFilterOwnerID, owner.Value, (string)owner.Value["sceneUuid"]));
            }
            foreach (var row in rows)
            {
                string name = (string)row["sourceName"];
                layers.Add(new Layer(name, null, (int)row["sceneItemId"], owner.Value, (string)row["sourceUuid"]));
                if ((bool?)row["isGroup"] != true) { continue; }

                var group = (JObject)owner.Value.DeepClone();
                group.Remove("sceneUuid");
                group["sceneName"] = name;
                if (row["sourceUuid"]?.Type == JTokenType.String)
                {
                    group.Remove("sceneName");
                    group["sceneUuid"] = (string)row["sourceUuid"];
                }
                var children = await this.OBS.SendRequest("GetGroupSceneItemList", group);
                if (!children.Success || children.Value?["sceneItems"] is not JArray groupRows)
                {
                    return new Result<List<Layer>>(children.Message ?? Resources.AitumInvalidResponse);
                }
                foreach (var child in groupRows)
                {
                    layers.Add(new Layer((string)child["sourceName"], name, (int)child["sceneItemId"], group, (string)child["sourceUuid"]));
                }
            }
            return new Result<List<Layer>>(layers);
        }

        private bool UsesLegacyVerticalScenes => Version.TryParse(this.VerticalVersion, out var version) && version < new Version(1, 6);

        private async Task<Result<JObject>> ResolveVerticalScene(string scene)
        {
            // Older Vertical releases use globally named scenes. Newer releases use a separate OBS canvas.
            if (this.UsesLegacyVerticalScenes)
            {
                return new Result<JObject>(new JObject { ["sceneName"] = scene });
            }
            var canvases = await this.OBS.SendRequest("GetCanvasList", new JObject());
            if (!canvases.Success)
            {
                return canvases;
            }
            JObject owner = null;
            foreach (var canvas in (canvases.Value["canvases"] as JArray ?? new JArray())
                .Where(canvas => (string)canvas["canvasName"] == "Aitum Vertical"))
            {
                var scenes = await this.OBS.SendRequest("GetSceneList", new JObject { ["canvasUuid"] = canvas["canvasUuid"] });
                if (!scenes.Success) { return scenes; }
                foreach (var match in scenes.Value["scenes"].Where(row => (string)row["sceneName"] == scene))
                {
                    if (owner != null || string.IsNullOrEmpty((string)match["sceneUuid"])) { return new Result<JObject>(Resources.AitumInvalidResponse); }
                    owner = new JObject { ["sceneUuid"] = match["sceneUuid"] };
                }
            }
            return owner == null ? new Result<JObject>(Resources.SceneName + " - " + Resources.ValidValueMustBeSpecified) : new Result<JObject>(owner);
        }

        private async Task<Result<JObject>> CallVendor(string vendor, string requestType, JObject data)
        {
            var envelope = await this.OBS.SendRequest("CallVendorRequest", new JObject
            {
                ["vendorName"] = vendor,
                ["requestType"] = requestType,
                ["requestData"] = data,
            });
            if (!envelope.Success)
            {
                return envelope;
            }
            JObject reply = envelope.Value?["responseData"] as JObject;
            if (reply?["success"]?.Type != JTokenType.Boolean)
            {
                return new Result<JObject>(Resources.AitumInvalidResponse);
            }
            if (!(bool)reply["success"]) { return new Result<JObject>((string)reply["error"] ?? Resources.AitumRequestFailed); }
            bool valid = requestType switch
            {
                "version" => reply["version"]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)reply["version"]),
                "current_scene" => reply["scene"]?.Type == JTokenType.String,
                "get_scenes" => reply["scenes"] is JArray scenes && scenes.All(s => s is JObject && s["name"]?.Type == JTokenType.String),
                "get_outputs" => reply["outputs"] is JArray outputs && outputs.All(o => o is JObject && o["name"]?.Type == JTokenType.String && o["vertical"]?.Type == JTokenType.Boolean),
                "status" => reply["streaming"]?.Type == JTokenType.Boolean && reply["recording"]?.Type == JTokenType.Boolean &&
                    reply["backtrack"]?.Type == JTokenType.Boolean && reply["virtual_camera"]?.Type == JTokenType.Boolean,
                _ => true,
            };
            return valid ? new Result<JObject>(reply) : new Result<JObject>(Resources.AitumInvalidResponse);
        }

        private async Task<Result<JObject>> GetOutputs()
        {
            var inventory = await this.CallVendor(MultistreamVendor, "get_outputs", new JObject());
            if (!inventory.Success)
            {
                return inventory;
            }
            JArray outputs = (JArray)inventory.Value["outputs"];
            var native = await this.OBS.SendRequest("GetOutputList", new JObject());
            JArray obsOutputs = native.Value?["outputs"] as JArray;
            if (obsOutputs == null)
            {
                // Configured destinations are still usable even if OBS couldn't enumerate its output objects.
                inventory.Value["outputStatusError"] = native.Message ?? Resources.AitumInvalidResponse;
                obsOutputs = new JArray();
            }
            var byName = obsOutputs.OfType<JObject>().ToLookup(output => (string)output["outputName"], StringComparer.Ordinal);
            var matchedNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (JObject output in outputs.OfType<JObject>())
            {
                string destination = (string)output["name"];
                string name = "aitum_multi_output_" + destination;
                if ((bool?)output["vertical"] == true)
                {
                    name = string.IsNullOrEmpty(destination) ? "vertical_canvas_stream" : "vertical_canvas_stream_" + destination;
                }
                // Within one canvas a duplicate name can only be addressed through its first match.
                JObject match = matchedNames.Add(name) ? byName[name].FirstOrDefault() : null;
                // A configured output may not have been created in OBS. Its active state is then unknown.
                output["outputName"] = match?["outputName"];
                output["outputActive"] = match?["outputActive"];
            }
            return inventory;
        }

        private async Task<Result<JObject>> GetOutputStatus(string name)
        {
            var inventory = await this.GetOutputs();
            if (!inventory.Success)
            {
                return inventory;
            }
            // Multistream lists main outputs first, which is also how it resolves duplicate names.
            JObject output = inventory.Value["outputs"].OfType<JObject>().FirstOrDefault(o => (string)o["name"] == name);
            if (output == null)
            {
                return new Result<JObject>(Resources.AitumOutputNotFound);
            }
            string outputName = (string)output["outputName"];
            if (outputName == null)
            {
                return new Result<JObject>((string)inventory.Value["outputStatusError"] ?? Resources.AitumOutputNotCreated);
            }
            var result = await this.OBS.SendRequest("GetOutputStatus", new JObject { ["outputName"] = outputName });
            if (result.Success)
            {
                if (result.Value["outputActive"]?.Type != JTokenType.Boolean || result.Value["outputReconnecting"]?.Type != JTokenType.Boolean)
                {
                    return new Result<JObject>(Resources.AitumInvalidResponse);
                }
                result.Value["outputName"] = outputName;
            }
            return result;
        }

        public async Task HandleVendorEvent(JObject envelope)
        {
            if (ChannelSession.Settings?.AitumEnabled != true || this.OBS?.IsConnected != true)
            {
                return;
            }
            Dictionary<string, string> identifiers = new Dictionary<string, string>();
            if (TryReadVendorEvent(envelope, identifiers, out EventTypeEnum eventType))
            {
                await ServiceManager.Get<EventService>().PerformEvent(eventType, new CommandParametersModel(specialIdentifiers: identifiers));
            }
        }

        private static bool TryReadVendorEvent(JObject envelope, Dictionary<string, string> identifiers, out EventTypeEnum eventType)
        {
            eventType = default;
            if (envelope?["eventData"] is not JObject data) { return false; }
            string vendor = (string)envelope["vendorName"];
            string name = (string)envelope["eventType"];
            if (vendor == VerticalVendor && name != null && verticalEvents.TryGetValue(name, out eventType))
            {
                identifiers["aitumwidth"] = data["width"]?.ToString() ?? string.Empty;
                identifiers["aitumheight"] = data["height"]?.ToString() ?? string.Empty;
                if (eventType == EventTypeEnum.AitumVerticalSceneChanged)
                {
                    identifiers["aitumscene"] = (string)data["new_scene"] ?? string.Empty;
                    identifiers["aitumpreviousscene"] = (string)data["old_scene"] ?? string.Empty;
                }
                if (eventType == EventTypeEnum.AitumVerticalStreamingStopped || eventType == EventTypeEnum.AitumVerticalRecordingStopped)
                {
                    identifiers["aitumcode"] = data["code"]?.ToString() ?? string.Empty;
                    identifiers["aitumlasterror"] = (string)data["last_error"] ?? string.Empty;
                }
            }
            else if (vendor == MultistreamVendor && name != null && multistreamEvents.TryGetValue(name, out eventType))
            {
                identifiers["aitumoutputname"] = (string)data["name"] ?? string.Empty;
            }
            else
            {
                return false;
            }
            return true;
        }
    }
}
