using MixItUp.Base.Model.Actions;
using MixItUp.Base.Services;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Actions
{
    public class VelumAvatarsActionEditorControlViewModel : ActionEditorControlViewModelBase
    {
        public override ActionTypeEnum Type => ActionTypeEnum.VelumAvatars;

        public IReadOnlyList<VelumAvatarsService.AvatarSource> AvatarSources { get; private set; } = Array.Empty<VelumAvatarsService.AvatarSource>();
        public IReadOnlyList<VelumAvatarsService.AvatarSetting> AvatarSettings => this.SelectedAvatar?.Settings ?? Array.Empty<VelumAvatarsService.AvatarSetting>();
        public string AvatarStatus { get; private set; }
        public ICommand RefreshAvatarsCommand { get; private set; }
        private string avatarID;
        private string avatarSettingKey;
        private string savedAvatarValue;
        private bool avatarValueEdited;
        private bool refreshingAvatars;
        private VelumAvatarsService.AvatarSource selectedAvatar;
        private VelumAvatarsService.AvatarSetting selectedAvatarSetting;

        public VelumAvatarsService.AvatarSource SelectedAvatar
        {
            get => this.selectedAvatar;
            set
            {
                if (value == null || this.selectedAvatar == value || this.refreshingAvatars) { return; }
                this.selectedAvatar = value;
                this.avatarID = value.ID;
                this.avatarSettingKey = null;
                this.savedAvatarValue = null;
                this.avatarValueEdited = false;
                this.ApplyAvatarSelection(null);
            }
        }

        public VelumAvatarsService.AvatarSetting SelectedAvatarSetting
        {
            get => this.selectedAvatarSetting;
            set
            {
                if (value == null || this.selectedAvatarSetting == value || this.refreshingAvatars) { return; }
                this.avatarSettingKey = value.Key;
                this.savedAvatarValue = null;
                this.avatarValueEdited = false;
                this.ApplyAvatarSelection(value);
            }
        }

        public IReadOnlyList<VelumAvatarsService.AvatarOption> AvatarOptions => this.SelectedAvatarSetting?.Kind == "toggle"
            ? new[] { new VelumAvatarsService.AvatarOption("true", Resources.On), new VelumAvatarsService.AvatarOption("false", Resources.Off),
                new VelumAvatarsService.AvatarOption("toggle", Resources.Toggle) }
            : this.SelectedAvatarSetting?.Options ?? Array.Empty<VelumAvatarsService.AvatarOption>();
        public bool ShowAvatarOptions => this.SelectedAvatarSetting?.Kind is "choice" or "toggle";
        public bool ShowAvatarText => this.SelectedAvatarSetting != null && !this.ShowAvatarOptions && this.SelectedAvatarSetting.Kind != "trigger";
        private string avatarInput;
        public string AvatarInput
        {
            get => this.avatarInput;
            set
            {
                if (value == null && this.ShowAvatarOptions || this.refreshingAvatars) { return; }
                this.avatarInput = value;
                this.avatarValueEdited = true;
                this.NotifyPropertyChanged();
            }
        }

        private void ApplyAvatarSelection(VelumAvatarsService.AvatarSetting setting)
        {
            this.selectedAvatarSetting = setting;
            JsonElement value = setting?.Value ?? default;
            if (this.savedAvatarValue != null)
            {
                using var saved = JsonDocument.Parse(this.savedAvatarValue);
                value = saved.RootElement.Clone();
            }
            if (!this.avatarValueEdited)
            {
                this.avatarInput = value.ValueKind switch
                {
                    JsonValueKind.Number => value.GetDouble().ToString("G", CultureInfo.CurrentCulture),
                    JsonValueKind.String => value.GetString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => string.Empty,
                };
            }
            this.NotifyPropertyChanged(nameof(this.SelectedAvatar));
            this.NotifyPropertyChanged(nameof(this.AvatarSettings));
            this.NotifyPropertyChanged(nameof(this.SelectedAvatarSetting));
            this.NotifyPropertyChanged(nameof(this.AvatarOptions));
            this.NotifyPropertyChanged(nameof(this.ShowAvatarOptions));
            this.NotifyPropertyChanged(nameof(this.ShowAvatarText));
            this.NotifyPropertyChanged(nameof(this.AvatarInput));
        }

        private async Task RefreshAvatars()
        {
            if (this.refreshingAvatars) { return; }
            this.refreshingAvatars = true;
            try
            {
                this.AvatarSources = await ServiceManager.Get<VelumAvatarsService>().GetAvatars();
                this.selectedAvatar = this.AvatarSources.FirstOrDefault(source => source.ID == this.avatarID);
                this.NotifyPropertyChanged(nameof(this.AvatarSources));
                this.ApplyAvatarSelection(this.AvatarSettings.FirstOrDefault(setting => setting.Key == this.avatarSettingKey));
                this.AvatarStatus = this.AvatarSources.Count == 0
                    ? "No Avatar layers found. In Velum Studio, open Gallery → Plugins to install Velum Avatars, then add an Avatar layer and refresh."
                    : (this.avatarID != null && this.selectedAvatar == null ? "The saved Avatar layer is not in this collection." :
                        this.avatarSettingKey != null && this.SelectedAvatarSetting == null ? "The saved Avatar setting is not available." : string.Empty);
            }
            catch (Exception ex)
            {
                this.AvatarStatus = "Could not read Avatar layers from Velum Studio. Connect the Velum Avatars service, then refresh.";
                this.AvatarSources = Array.Empty<VelumAvatarsService.AvatarSource>();
                this.selectedAvatar = null;
                this.NotifyPropertyChanged(nameof(this.AvatarSources));
                this.ApplyAvatarSelection(null);
                Logger.Log(ex);
            }
            finally
            {
                this.refreshingAvatars = false;
                this.NotifyPropertyChanged(nameof(this.AvatarStatus));
            }
        }

        private bool TryGetAvatarValue(out string json)
        {
            json = this.savedAvatarValue;
            if (this.SelectedAvatarSetting == null) { return this.avatarID != null && this.avatarSettingKey != null; }

            switch (this.SelectedAvatarSetting.Kind)
            {
                case "trigger": json = null; break;
                case "toggle":
                    if (this.AvatarInput is "true" or "false") { json = this.AvatarInput; }
                    else if (this.AvatarInput == "toggle") { json = JsonSerializer.Serialize("toggle"); }
                    else { return false; }
                    break;
                case "number":
                case "integer":
                    if (!double.TryParse(this.AvatarInput, NumberStyles.Float, CultureInfo.CurrentCulture, out double number) || !double.IsFinite(number))
                    { return false; }
                    json = JsonSerializer.Serialize(number);
                    break;
                default: json = JsonSerializer.Serialize(this.AvatarInput ?? string.Empty); break;
            }
            using var value = json == null ? null : JsonDocument.Parse(json);
            return VelumAvatarsService.IsAvatarValueValid(this.SelectedAvatarSetting, value?.RootElement ?? default);
        }

        public VelumAvatarsActionEditorControlViewModel() { }

        public VelumAvatarsActionEditorControlViewModel(VelumAvatarsActionModel action) : base(action)
        {
            this.avatarID = action.SourceID;
            this.avatarSettingKey = action.SettingKey;
            this.savedAvatarValue = action.SerializedValue;
        }

        protected override async Task OnOpenInternal()
        {
            this.RefreshAvatarsCommand = this.CreateCommand(this.RefreshAvatars);
            this.NotifyPropertyChanged(nameof(this.RefreshAvatarsCommand));
            await base.OnOpenInternal();
            await this.RefreshAvatars();
        }

        public override Task<Result> Validate() => Task.FromResult(this.TryGetAvatarValue(out _)
            ? new Result() : new Result(Resources.ValidValueMustBeSpecified));

        protected override Task<ActionModelBase> GetActionInternal()
        {
            this.TryGetAvatarValue(out string value);
            return Task.FromResult<ActionModelBase>(new VelumAvatarsActionModel(this.avatarID, this.avatarSettingKey, value));
        }
    }
}
