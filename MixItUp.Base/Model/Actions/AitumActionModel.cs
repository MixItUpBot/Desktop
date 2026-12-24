using MixItUp.Base.Model.Commands;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace MixItUp.Base.Model.Actions
{
    public enum AitumPluginTypeEnum
    {
        AitumVertical,
        AitumMultistream,
    }

    public enum AitumActionTypeEnum
    {
        Version,
        AitumGetScenes,
        AitumGetCurrentScene,
        AitumSwitchScene,
        AitumGetStatus,
        AitumStartStreaming,
        AitumStopStreaming,
        AitumToggleStreaming,
        AitumStartRecording,
        AitumStopRecording,
        AitumToggleRecording,
        AitumPauseRecording,
        AitumResumeRecording,
        AitumAddChapter,
        AitumStartBacktrack,
        AitumStopBacktrack,
        AitumSaveBacktrack,
        AitumStartVirtualCamera,
        AitumStopVirtualCamera,
        AitumUpdateStreamServer,
        AitumUpdateStreamKey,
        AitumGetOutputs,
        AitumStartOutput,
        AitumStopOutput,
        AitumGetOutputStatus,
        [Name("SourceVisibility")] AitumSourceVisibility,
        [Name("SourceFilterVisibility")] AitumSourceFilterVisibility,
    }

    [DataContract]
    public class AitumActionModel : ActionModelBase
    {
        internal static readonly IReadOnlyDictionary<AitumActionTypeEnum, string> RequestNames = new Dictionary<AitumActionTypeEnum, string>
        {
            [AitumActionTypeEnum.Version] = "version",
            [AitumActionTypeEnum.AitumGetScenes] = "get_scenes",
            [AitumActionTypeEnum.AitumGetCurrentScene] = "current_scene",
            [AitumActionTypeEnum.AitumSwitchScene] = "switch_scene",
            [AitumActionTypeEnum.AitumGetStatus] = "status",
            [AitumActionTypeEnum.AitumStartStreaming] = "start_streaming",
            [AitumActionTypeEnum.AitumStopStreaming] = "stop_streaming",
            [AitumActionTypeEnum.AitumToggleStreaming] = "toggle_streaming",
            [AitumActionTypeEnum.AitumStartRecording] = "start_recording",
            [AitumActionTypeEnum.AitumStopRecording] = "stop_recording",
            [AitumActionTypeEnum.AitumToggleRecording] = "toggle_recording",
            [AitumActionTypeEnum.AitumPauseRecording] = "pause_recording",
            [AitumActionTypeEnum.AitumResumeRecording] = "unpause_recording",
            [AitumActionTypeEnum.AitumAddChapter] = "add_chapter",
            [AitumActionTypeEnum.AitumStartBacktrack] = "start_backtrack",
            [AitumActionTypeEnum.AitumStopBacktrack] = "stop_backtrack",
            [AitumActionTypeEnum.AitumSaveBacktrack] = "save_backtrack",
            [AitumActionTypeEnum.AitumStartVirtualCamera] = "start_virtual_camera",
            [AitumActionTypeEnum.AitumStopVirtualCamera] = "stop_virtual_camera",
            [AitumActionTypeEnum.AitumUpdateStreamServer] = "update_stream_server",
            [AitumActionTypeEnum.AitumUpdateStreamKey] = "update_stream_key",
            [AitumActionTypeEnum.AitumGetOutputs] = "get_outputs",
            [AitumActionTypeEnum.AitumStartOutput] = "start_output",
            [AitumActionTypeEnum.AitumStopOutput] = "stop_output",
        };

        private static readonly AitumActionTypeEnum[] multistreamActions =
        {
            AitumActionTypeEnum.Version, AitumActionTypeEnum.AitumGetOutputs, AitumActionTypeEnum.AitumStartOutput,
            AitumActionTypeEnum.AitumStopOutput, AitumActionTypeEnum.AitumGetOutputStatus,
        };

        public static IEnumerable<AitumActionTypeEnum> GetActionTypes(AitumPluginTypeEnum plugin)
        {
            if (plugin == AitumPluginTypeEnum.AitumMultistream) { return multistreamActions; }
            if (plugin == AitumPluginTypeEnum.AitumVertical)
            {
                return RequestNames.Keys.Where(a => a == AitumActionTypeEnum.Version || !multistreamActions.Contains(a))
                    .Append(AitumActionTypeEnum.AitumSourceVisibility).Append(AitumActionTypeEnum.AitumSourceFilterVisibility);
            }
            return Array.Empty<AitumActionTypeEnum>();
        }

        public static string GetValueField(AitumActionTypeEnum action)
        {
            switch (action)
            {
                case AitumActionTypeEnum.AitumSourceVisibility:
                case AitumActionTypeEnum.AitumSourceFilterVisibility:
                case AitumActionTypeEnum.AitumSwitchScene: return "scene";
                case AitumActionTypeEnum.AitumAddChapter: return "chapter_name";
                case AitumActionTypeEnum.AitumSaveBacktrack: return "filename";
                case AitumActionTypeEnum.AitumUpdateStreamServer: return "stream_server";
                case AitumActionTypeEnum.AitumUpdateStreamKey: return "stream_key";
                case AitumActionTypeEnum.AitumStartOutput:
                case AitumActionTypeEnum.AitumStopOutput:
                case AitumActionTypeEnum.AitumGetOutputStatus: return "name";
                default: return null;
            }
        }

        public static bool UsesCanvasSize(AitumPluginTypeEnum plugin, AitumActionTypeEnum action)
        {
            return plugin == AitumPluginTypeEnum.AitumVertical && action != AitumActionTypeEnum.Version && GetValueField(action) != "scene";
        }

        public static bool RequiresValue(AitumActionTypeEnum action)
        {
            return GetValueField(action) is "scene" or "name" or "stream_server" or "stream_key";
        }

        public static bool UsesOutputIndex(AitumActionTypeEnum action)
        {
            return action == AitumActionTypeEnum.AitumUpdateStreamKey || action == AitumActionTypeEnum.AitumUpdateStreamServer;
        }

        [DataMember]
        public AitumPluginTypeEnum Plugin { get; set; }
        [DataMember]
        public AitumActionTypeEnum ActionType { get; set; }
        [DataMember]
        public string Value { get; set; }
        [DataMember]
        public int Width { get; set; }
        [DataMember]
        public int Height { get; set; }
        [DataMember]
        public int OutputIndex { get; set; }
        [DataMember(EmitDefaultValue = false)] public string LayerName { get; set; }
        [DataMember(EmitDefaultValue = false)] public string GroupName { get; set; }
        [DataMember(EmitDefaultValue = false)] public int? SceneItemID { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool Visible { get; set; }
        [DataMember(EmitDefaultValue = false)] public string FilterName { get; set; }

        public AitumActionModel(AitumPluginTypeEnum plugin, AitumActionTypeEnum actionType)
            : base(ActionTypeEnum.Aitum)
        {
            this.Plugin = plugin;
            this.ActionType = actionType;
        }

        [Obsolete]
        public AitumActionModel() { }

        protected override async Task PerformInternal(CommandParametersModel parameters)
        {
            string field = GetValueField(this.ActionType);
            string value = field == null ? null : await ReplaceStringWithSpecialModifiers(this.Value ?? string.Empty, parameters);
            Result<JObject> result;
            if (RequiresValue(this.ActionType) && string.IsNullOrWhiteSpace(value))
            {
                result = new Result<JObject>(Resources.AitumValueRequired);
            }
            else if ((UsesCanvasSize(this.Plugin, this.ActionType) && (this.Width < 0 || this.Height < 0)) ||
                (UsesOutputIndex(this.ActionType) && this.OutputIndex < 0))
            {
                result = new Result<JObject>(Resources.AitumInvalidNumber);
            }
            else
            {
                JObject data = new JObject();
                if (UsesCanvasSize(this.Plugin, this.ActionType))
                {
                    if (this.Width > 0) { data["width"] = this.Width; }
                    if (this.Height > 0) { data["height"] = this.Height; }
                }
                if (field != null && (field != "filename" || !string.IsNullOrEmpty(value))) { data[field] = value; }
                if (this.ActionType is AitumActionTypeEnum.AitumSourceVisibility or AitumActionTypeEnum.AitumSourceFilterVisibility)
                {
                    data["sourceName"] = this.LayerName;
                    data["groupName"] = this.GroupName;
                    data["sceneItemId"] = this.SceneItemID;
                    data["sceneItemEnabled"] = this.Visible;
                }
                if (this.ActionType == AitumActionTypeEnum.AitumSourceFilterVisibility)
                {
                    data["filterName"] = await ReplaceStringWithSpecialModifiers(this.FilterName ?? string.Empty, parameters);
                    data["filterEnabled"] = this.Visible;
                }
                if (UsesOutputIndex(this.ActionType)) { data["index"] = this.OutputIndex; }
                result = await ServiceManager.Get<AitumService>().Perform(this.Plugin, this.ActionType, data);
            }

            this.SetResultIdentifiers(parameters, result);
            if (!result.Success)
            {
                Logger.Log(LogLevel.Warning, $"Aitum {this.ActionType}: {result.Message}");
            }
        }

        private void SetResultIdentifiers(CommandParametersModel parameters, Result<JObject> result)
        {
            var identifiers = parameters.SpecialIdentifiers;
            JObject reply = result.Value;
            identifiers["aitumsuccess"] = result.Success.ToString();
            identifiers["aitumerror"] = result.Message ?? string.Empty;
            identifiers["aitumresponse"] = reply?.ToString(Formatting.None) ?? string.Empty;
            switch (this.ActionType)
            {
                case AitumActionTypeEnum.Version:
                    identifiers["aitumversion"] = (string)reply?["version"] ?? string.Empty;
                    break;
                case AitumActionTypeEnum.AitumGetCurrentScene:
                    identifiers["aitumscene"] = (string)reply?["scene"] ?? string.Empty;
                    break;
                case AitumActionTypeEnum.AitumGetScenes:
                    identifiers["aitumscenes"] = reply?["scenes"]?.ToString(Formatting.None) ?? string.Empty;
                    break;
                case AitumActionTypeEnum.AitumGetStatus:
                    identifiers["aitumstreaming"] = reply?["streaming"]?.ToString() ?? string.Empty;
                    identifiers["aitumrecording"] = reply?["recording"]?.ToString() ?? string.Empty;
                    identifiers["aitumbacktrack"] = reply?["backtrack"]?.ToString() ?? string.Empty;
                    identifiers["aitumvirtualcamera"] = reply?["virtual_camera"]?.ToString() ?? string.Empty;
                    break;
                case AitumActionTypeEnum.AitumGetOutputs:
                    identifiers["aitumoutputs"] = reply?["outputs"]?.ToString(Formatting.None) ?? string.Empty;
                    break;
                case AitumActionTypeEnum.AitumGetOutputStatus:
                    identifiers["aitumoutputname"] = (string)reply?["outputName"] ?? string.Empty;
                    identifiers["aitumoutputactive"] = reply?["outputActive"]?.ToString() ?? string.Empty;
                    identifiers["aitumoutputreconnecting"] = reply?["outputReconnecting"]?.ToString() ?? string.Empty;
                    break;
            }
        }
    }
}
