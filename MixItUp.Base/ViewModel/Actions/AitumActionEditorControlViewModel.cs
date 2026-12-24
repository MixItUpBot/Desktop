using MixItUp.Base.Model.Actions;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Actions
{
    public class AitumActionEditorControlViewModel : ActionEditorControlViewModelBase
    {
        private AitumPluginTypeEnum plugin = AitumPluginTypeEnum.AitumVertical;
        private AitumActionTypeEnum actionType = AitumActionTypeEnum.AitumSwitchScene;
        private string value;
        private IEnumerable<string> scenes = Array.Empty<string>();
        private IEnumerable<string> outputs = Array.Empty<string>();

        public override ActionTypeEnum Type { get { return ActionTypeEnum.Aitum; } }
        public IEnumerable<AitumPluginTypeEnum> Plugins { get { return EnumHelper.GetEnumList<AitumPluginTypeEnum>(); } }
        public IEnumerable<AitumActionTypeEnum> ActionTypes { get { return AitumActionModel.GetActionTypes(this.Plugin); } }
        public AitumPluginTypeEnum Plugin
        {
            get { return this.plugin; }
            set
            {
                if (this.plugin == value) { return; }
                this.plugin = value;
                this.ActionType = value == AitumPluginTypeEnum.AitumVertical ? AitumActionTypeEnum.AitumSwitchScene : AitumActionTypeEnum.AitumStartOutput;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(this.ActionTypes));
                this.NotifyPropertyChanged(nameof(this.ActionType));
                this.NotifyPropertyChanged(nameof(this.ConnectionHint));
            }
        }
        public AitumActionTypeEnum ActionType
        {
            get { return this.actionType; }
            set
            {
                if (AitumActionModel.GetValueField(this.actionType) != AitumActionModel.GetValueField(value)) { this.Value = string.Empty; }
                this.actionType = value;
                if (!this.ShowFilter && this.selectedLayer?.ID == AitumService.SceneFilterOwnerID)
                {
                    this.selectedLayer = null;
                }
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(this.ShowChoices));
                this.NotifyPropertyChanged(nameof(this.ShowLayers));
                this.NotifyPropertyChanged(nameof(this.ShowFilter));
                this.NotifyPropertyChanged(nameof(this.VisibilityLabel));
                _ = this.RefreshLayers();
                this.NotifyPropertyChanged(nameof(this.ShowValue));
                this.NotifyPropertyChanged(nameof(this.ShowDimensions));
                this.NotifyPropertyChanged(nameof(this.ShowIndex));
                this.NotifyPropertyChanged(nameof(this.ValueLabel));
                this.NotifyPropertyChanged(nameof(this.Choices));
                this.NotifyPropertyChanged(nameof(this.ResultIdentifiers));
            }
        }
        public bool ShowLayers => this.ActionType == AitumActionTypeEnum.AitumSourceVisibility || this.ShowFilter;
        public bool ShowFilter => this.ActionType == AitumActionTypeEnum.AitumSourceFilterVisibility;
        public string VisibilityLabel => this.ShowFilter ? Resources.Enable : Resources.Visible;
        public string FilterName { get; set; }
        public bool LayerVisible { get; set; } = true;
        public IReadOnlyList<AitumService.Layer> Layers { get; private set; } = Array.Empty<AitumService.Layer>();
        private AitumService.Layer selectedLayer;
        private int layerRequest;
        public string LayerError { get; private set; }
        public AitumService.Layer SelectedLayer
        {
            get => this.selectedLayer;
            set
            {
                if (value == null) { return; }
                this.selectedLayer = value;
                this.NotifyPropertyChanged();
            }
        }

        public bool ShowChoices { get { return AitumActionModel.GetValueField(this.ActionType) == "scene" || AitumActionModel.GetValueField(this.ActionType) == "name"; } }
        public bool ShowValue { get { return AitumActionModel.GetValueField(this.ActionType) != null && !this.ShowChoices; } }
        public bool ShowDimensions { get { return AitumActionModel.UsesCanvasSize(this.Plugin, this.ActionType); } }
        public bool ShowIndex { get { return AitumActionModel.UsesOutputIndex(this.ActionType); } }
        public IEnumerable<string> Choices { get { return this.Plugin == AitumPluginTypeEnum.AitumVertical ? this.scenes : this.outputs; } }
        public string Value
        {
            get { return this.value; }
            set
            {
                if (this.value == value) { return; }
                this.value = value;
                this.selectedLayer = null;
                this.NotifyPropertyChanged();
                _ = this.RefreshLayers();
            }
        }
        public string Width { get; set; }
        public string Height { get; set; }
        public string OutputIndex { get; set; }
        public ICommand RefreshCommand { get; private set; }

        public string ConnectionHint
        {
            get
            {
                AitumService service = ServiceManager.Get<AitumService>();
                if (service?.IsConnected != true) { return Resources.AitumNotConnected; }
                string version = this.Plugin == AitumPluginTypeEnum.AitumVertical ? service.VerticalVersion : service.MultistreamVersion;
                return version == null ? string.Format(Resources.AitumPluginUnavailable, EnumLocalizationHelper.GetLocalizedName(this.Plugin)) : string.Empty;
            }
        }

        public string ValueLabel
        {
            get
            {
                switch (this.ActionType)
                {
                    case AitumActionTypeEnum.AitumSourceVisibility:
                    case AitumActionTypeEnum.AitumSourceFilterVisibility:
                    case AitumActionTypeEnum.AitumSwitchScene: return Resources.SceneName;
                    case AitumActionTypeEnum.AitumSaveBacktrack: return Resources.AitumReplayFilename;
                    case AitumActionTypeEnum.AitumAddChapter: return $"{Resources.AitumChapterName} ({Resources.Optional})";
                    case AitumActionTypeEnum.AitumUpdateStreamServer: return Resources.AitumStreamServer;
                    case AitumActionTypeEnum.AitumUpdateStreamKey: return Resources.AitumStreamKey;
                    default: return Resources.Output;
                }
            }
        }
        public string ResultIdentifiers
        {
            get
            {
                const string common = "$aitumsuccess  $aitumerror  $aitumresponse";
                switch (this.ActionType)
                {
                    case AitumActionTypeEnum.Version: return common + "  $aitumversion";
                    case AitumActionTypeEnum.AitumGetScenes: return common + "  $aitumscenes";
                    case AitumActionTypeEnum.AitumGetCurrentScene: return common + "  $aitumscene";
                    case AitumActionTypeEnum.AitumGetStatus: return common + "  $aitumstreaming  $aitumrecording  $aitumbacktrack  $aitumvirtualcamera";
                    case AitumActionTypeEnum.AitumGetOutputs: return common + "  $aitumoutputs";
                    case AitumActionTypeEnum.AitumGetOutputStatus: return common + "  $aitumoutputname  $aitumoutputactive  $aitumoutputreconnecting";
                    default: return common;
                }
            }
        }

        public AitumActionEditorControlViewModel() { }

        public AitumActionEditorControlViewModel(AitumActionModel action) : base(action)
        {
            this.plugin = action.Plugin;
            this.actionType = action.ActionType;
            this.value = action.Value;
            this.FilterName = action.FilterName;
            if (action.SceneItemID.HasValue)
            {
                this.selectedLayer = new AitumService.Layer(action.LayerName, action.GroupName, action.SceneItemID.Value, null);
                this.Layers = new[] { this.selectedLayer };
                this.LayerVisible = action.Visible;
            }
            this.Width = action.Width.ToString(CultureInfo.InvariantCulture);
            this.Height = action.Height.ToString(CultureInfo.InvariantCulture);
            this.OutputIndex = action.OutputIndex.ToString(CultureInfo.InvariantCulture);
        }

        public override Task<Result> Validate()
        {
            if ((AitumActionModel.RequiresValue(this.ActionType) && string.IsNullOrWhiteSpace(this.Value)) ||
                (this.ShowLayers && this.SelectedLayer == null) ||
                (this.ShowFilter && string.IsNullOrWhiteSpace(this.FilterName)))
            {
                return Task.FromResult(new Result(Resources.AitumValueRequired));
            }
            if ((this.ShowDimensions && (!TryGetNumber(this.Width, out _) || !TryGetNumber(this.Height, out _))) ||
                (this.ShowIndex && !TryGetNumber(this.OutputIndex, out _)))
            {
                return Task.FromResult(new Result(Resources.AitumInvalidNumber));
            }
            return Task.FromResult(new Result());
        }

        private static bool TryGetNumber(string input, out int number)
        {
            number = 0;
            return string.IsNullOrWhiteSpace(input) || (int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number >= 0);
        }

        protected override Task<ActionModelBase> GetActionInternal()
        {
            TryGetNumber(this.Width, out int width);
            TryGetNumber(this.Height, out int height);
            TryGetNumber(this.OutputIndex, out int index);
            return Task.FromResult<ActionModelBase>(new AitumActionModel(this.Plugin, this.ActionType)
            {
                Value = this.ShowValue || this.ShowChoices ? this.Value : null,
                SceneItemID = this.ShowLayers ? this.SelectedLayer?.ID : null,
                LayerName = this.ShowLayers ? this.SelectedLayer?.Name : null,
                GroupName = this.ShowLayers ? this.SelectedLayer?.Group : null,
                Visible = this.ShowLayers && this.LayerVisible,
                FilterName = this.ShowFilter ? this.FilterName : null,
                Width = this.ShowDimensions ? width : 0,
                Height = this.ShowDimensions ? height : 0,
                OutputIndex = this.ShowIndex ? index : 0,
            });
        }

        protected override async Task OnOpenInternal()
        {
            await base.OnOpenInternal();
            this.RefreshCommand = this.CreateCommand(async () => await this.RefreshChoices(true));
            await this.RefreshChoices(false);
        }

        private async Task RefreshChoices(bool showErrors)
        {
            AitumService service = ServiceManager.Get<AitumService>();
            this.NotifyPropertyChanged(nameof(this.ConnectionHint));
            if (!service.IsConnected)
            {
                if (showErrors) { await DialogHelper.ShowMessage(Resources.AitumNotConnected); }
                return;
            }
            var errors = new List<string>();
            if (service.VerticalVersion != null)
            {
                var result = await service.Perform(AitumPluginTypeEnum.AitumVertical, AitumActionTypeEnum.AitumGetScenes, new JObject());
                if (result.Success) { this.scenes = GetNames(result.Value, "scenes"); }
                else { errors.Add(result.Message); }
            }
            if (service.MultistreamVersion != null)
            {
                var result = await service.Perform(AitumPluginTypeEnum.AitumMultistream, AitumActionTypeEnum.AitumGetOutputs, new JObject());
                if (result.Success) { this.outputs = GetNames(result.Value, "outputs"); }
                else { errors.Add(result.Message); }
            }
            this.NotifyPropertyChanged(nameof(this.Choices));
            await this.RefreshLayers();
            if (showErrors && errors.Count > 0) { await DialogHelper.ShowMessage(string.Join(Environment.NewLine, errors)); }
        }

        private async Task RefreshLayers()
        {
            int request = ++this.layerRequest;
            var selected = this.selectedLayer;
            this.LayerError = null;
            this.Layers = selected == null ? Array.Empty<AitumService.Layer>() : new[] { selected };
            this.NotifyPropertyChanged(nameof(this.Layers));
            this.NotifyPropertyChanged(nameof(this.SelectedLayer));
            this.NotifyPropertyChanged(nameof(this.LayerError));
            if (!this.ShowLayers || !this.scenes.Contains(this.Value) || ServiceManager.Get<AitumService>()?.IsConnected != true) { return; }

            var result = await ServiceManager.Get<AitumService>().GetLayers(this.Value, includeScene: this.ShowFilter);
            if (request != this.layerRequest) { return; }
            if (result.Success)
            {
                this.Layers = result.Value;
                this.selectedLayer = this.Layers.FirstOrDefault(layer => selected != null &&
                    layer.Name == selected.Name && layer.Group == selected.Group && layer.ID == selected.ID);
                this.NotifyPropertyChanged(nameof(this.Layers));
                this.NotifyPropertyChanged(nameof(this.SelectedLayer));
            }
            else
            {
                this.LayerError = result.Message;
                this.NotifyPropertyChanged(nameof(this.LayerError));
            }
        }

        private static IEnumerable<string> GetNames(JObject data, string key)
        {
            return (data[key] as JArray)?.OfType<JObject>().Select(item => (string)item["name"])
                .Where(name => !string.IsNullOrEmpty(name)).Distinct(StringComparer.Ordinal).ToList() ?? new List<string>();
        }
    }
}
