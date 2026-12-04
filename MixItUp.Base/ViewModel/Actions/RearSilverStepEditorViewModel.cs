using MixItUp.Base.Model.Actions;
using MixItUp.Base.Services.External;
using MixItUp.Base.Util;
using MixItUp.Base.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace MixItUp.Base.ViewModel.Actions
{
    public enum RearSilverVisibilityEnum { RearSilverShow, Hide, Toggle }

    public sealed class RearSilverEditorChoice : ViewModelBase
    {
        public string Id { get; }
        public string Name { get; private set; }
        internal bool Missing { get; private set; }

        internal RearSilverEditorChoice(string id, string name, bool missing = false)
        {
            this.Id = id;
            this.Name = string.IsNullOrEmpty(name) ? id : name;
            this.Missing = missing;
        }

        internal void Update(RearSilverEditorChoice choice)
        {
            this.Missing = choice.Missing;
            if (this.Name != choice.Name)
            {
                this.Name = choice.Name;
                this.NotifyPropertyChanged(nameof(Name));
            }
        }
    }

    public class RearSilverStepEditorViewModel : ViewModelBase
    {
        private RearSilverCatalog catalog;
        private string itemID, effectID, settingID, numberText;
        private RearSilverActionTypeEnum mode;
        private RearSilverVisibilityEnum visibility;
        private bool enabled = true;
        private string waitText = "100";

        public static IReadOnlyList<RearSilverActionTypeEnum> StepModes { get; } =
            Enum.GetValues<RearSilverActionTypeEnum>().Where(t => RearSilverActionModel.StepName(t) != null).ToList();
        public static IReadOnlyList<RearSilverVisibilityEnum> VisibilityChoices { get; } = Enum.GetValues<RearSilverVisibilityEnum>();

        public RearSilverActionTypeEnum Mode
        {
            get { return this.mode; }
            set
            {
                if (this.mode == value) { return; }
                this.mode = value;
                this.itemID = this.effectID = this.settingID = this.numberText = null;
                this.RefreshTargets();
            }
        }

        public bool IsWait => this.Mode == RearSilverActionTypeEnum.Wait;
        public bool IsVisibility => this.Mode == RearSilverActionTypeEnum.RearSilverLayerVisibility || this.Mode == RearSilverActionTypeEnum.RearSilverGroupVisibility;
        public bool IsEffect => this.Mode == RearSilverActionTypeEnum.RearSilverEffectEnabled || this.IsSetting || this.Mode == RearSilverActionTypeEnum.RearSilverEffectRestore;
        public bool IsEnable => this.Mode == RearSilverActionTypeEnum.RearSilverEffectEnabled;
        public bool IsSetting => this.Mode == RearSilverActionTypeEnum.RearSilverEffectSetting;
        public bool HasTarget => !this.IsWait && this.Mode != RearSilverActionTypeEnum.RearSilverRunSequence;
        public bool HasOptions => this.IsSetting && this.SettingDefinition?.Options?.Count > 0;
        public bool ShowNumber => this.IsSetting && !string.IsNullOrEmpty(this.settingID) && !this.HasOptions;
        public bool ShowRange => this.ShowNumber && this.SettingDefinition != null;
        public bool CanStepNumber => this.ShowRange && this.RangeStep > 0;
        public double RangeMin => this.SettingDefinition?.Min ?? 0;
        public double RangeMax => this.SettingDefinition?.Max ?? 1;
        public double RangeStep => this.SettingDefinition?.Step ?? 1;
        public string RangeDescription => this.ShowRange ? string.Format(Resources.RearSilverSettingRange, this.RangeMin, this.RangeMax, this.RangeStep) : null;

        public string TargetLabel => this.Mode switch
        {
            RearSilverActionTypeEnum.RearSilverRunSavedAction => Resources.RearSilverSavedAction,
            RearSilverActionTypeEnum.RearSilverActivatePreset => Resources.RearSilverPreset,
            RearSilverActionTypeEnum.RearSilverLayerVisibility => Resources.LayerName,
            RearSilverActionTypeEnum.RearSilverGroupVisibility => Resources.Group,
            _ => Resources.Source,
        };

        public ObservableCollection<RearSilverEditorChoice> Targets { get; } = new ObservableCollection<RearSilverEditorChoice>();
        public ObservableCollection<RearSilverEditorChoice> Effects { get; } = new ObservableCollection<RearSilverEditorChoice>();
        public ObservableCollection<RearSilverEditorChoice> Settings { get; } = new ObservableCollection<RearSilverEditorChoice>();
        public IReadOnlyList<RearSilverOption> Options => this.SettingDefinition?.Options;
        public bool IsStale => this.catalog != null && (this.SelectedTarget?.Missing == true || this.SelectedEffect?.Missing == true || this.SelectedSetting?.Missing == true);
        public string Summary => string.Join(" — ", new[] { EnumLocalizationHelper.GetLocalizedName(this.Mode),
            this.IsWait ? this.WaitText : this.SelectedTarget?.Name, this.SelectedEffect?.Name, this.SelectedSetting?.Name }.Where(v => !string.IsNullOrEmpty(v)));
        internal RearSilverPreset PreviewPreset => this.Mode == RearSilverActionTypeEnum.RearSilverActivatePreset
            ? this.catalog?.Presets?.FirstOrDefault(p => p.Id == this.itemID && p.ThumbnailAvailable) : null;

        public RearSilverEditorChoice SelectedTarget
        {
            get { return this.Targets.FirstOrDefault(c => c.Id == this.itemID); }
            set
            {
                if (value == null || value.Id == this.itemID) { return; }
                this.itemID = value.Id;
                this.effectID = this.settingID = this.numberText = null;
                this.RefreshEffects();
            }
        }
        public RearSilverEditorChoice SelectedEffect
        {
            get { return this.Effects.FirstOrDefault(c => c.Id == this.effectID); }
            set
            {
                if (value == null || value.Id == this.effectID) { return; }
                this.effectID = value.Id;
                this.settingID = this.numberText = null;
                this.RefreshSettings();
            }
        }
        public RearSilverEditorChoice SelectedSetting
        {
            get { return this.Settings.FirstOrDefault(c => c.Id == this.settingID); }
            set
            {
                if (value == null || value.Id == this.settingID) { return; }
                this.settingID = value.Id;
                this.numberText = this.SettingDefinition?.Value.ToString("R", CultureInfo.CurrentCulture);
                this.NotifyChoiceProperties();
            }
        }
        private RearSilverEffect EffectDefinition => this.catalog?.Effects?.FirstOrDefault(e => e.OwnerId == this.itemID && e.Id == this.effectID);
        private RearSilverSetting SettingDefinition => this.EffectDefinition?.Settings?.FirstOrDefault(s => s.Id == this.settingID);
        public double? SelectedOptionValue
        {
            get { return this.TryReadNumber(out double value) ? value : null; }
            set { if (value.HasValue) { this.NumberText = value.Value.ToString("R", CultureInfo.CurrentCulture); } }
        }
        public string NumberText
        {
            get { return this.numberText; }
            set
            {
                if (value == this.numberText) { return; }
                this.numberText = value;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(SelectedOptionValue));
            }
        }
        public string WaitText
        {
            get { return this.waitText; }
            set { this.waitText = value; this.NotifyPropertyChanged(); this.NotifyPropertyChanged(nameof(Summary)); }
        }
        public RearSilverVisibilityEnum Visibility
        {
            get { return this.visibility; }
            set { this.visibility = value; this.NotifyPropertyChanged(); }
        }
        public bool Enabled
        {
            get { return this.enabled; }
            set { this.enabled = value; this.NotifyPropertyChanged(); }
        }
        internal string ItemID => this.itemID;

        internal RearSilverStepEditorViewModel(RearSilverActionTypeEnum mode, RearSilverStep step = null, string itemID = null)
        {
            this.mode = mode;
            this.itemID = itemID ?? step?.PresetId ?? step?.TargetId;
            this.effectID = step?.EffectId;
            this.settingID = step?.SettingId;
            this.numberText = step?.Value?.ToString("R", CultureInfo.CurrentCulture);
            this.waitText = step?.DurationMs?.ToString(CultureInfo.CurrentCulture) ?? "100";
            this.enabled = step?.Enabled ?? true;
            this.visibility = step?.Toggle == true ? RearSilverVisibilityEnum.Toggle : step?.Enabled == false ? RearSilverVisibilityEnum.Hide : RearSilverVisibilityEnum.RearSilverShow;
            this.RefreshTargets();
        }

        internal void ApplyCatalog(RearSilverCatalog value)
        {
            this.catalog = value;
            this.RefreshTargets();
        }

        private void RefreshTargets()
        {
            IEnumerable<RearSilverEditorChoice> choices = Enumerable.Empty<RearSilverEditorChoice>();
            if (this.catalog != null)
            {
                if (this.Mode == RearSilverActionTypeEnum.RearSilverRunSavedAction)
                {
                    choices = this.catalog.SavedActions.Select(a => new RearSilverEditorChoice(a.Id, a.Name));
                }
                else if (this.Mode == RearSilverActionTypeEnum.RearSilverActivatePreset)
                {
                    choices = this.catalog.Presets.Select(p => new RearSilverEditorChoice(p.Id, p.Active ? $"{p.Name} ({Resources.Active})" : p.Name));
                }
                else if (this.IsVisibility)
                {
                    var targets = this.Mode == RearSilverActionTypeEnum.RearSilverLayerVisibility ? this.catalog.Layers : this.catalog.Groups;
                    choices = targets.Where(t => t.Scope == "shared" || t.Scope == "preset").Select(t => new RearSilverEditorChoice(t.Id,
                        $"{(t.Scope == "shared" ? Resources.RearSilverShared : this.catalog.ActivePreset?.Name ?? Resources.RearSilverPreset)} — {t.Name}"));
                }
                else if (this.IsEffect)
                {
                    choices = this.catalog.Effects.Where(e => e.OwnerType == "primary" || e.OwnerType == "layer" || e.OwnerType == "group")
                        .GroupBy(e => e.OwnerId).Select(g =>
                        {
                            var owner = g.First();
                            string category = owner.OwnerType == "primary" ? Resources.Primary : owner.OwnerType == "group" ? Resources.Group : Resources.LayerName;
                            return new RearSilverEditorChoice(owner.OwnerId, string.IsNullOrWhiteSpace(owner.OwnerName) ? category : $"{category} — {owner.OwnerName}");
                        });
                }
            }
            SyncChoices(this.Targets, choices, this.itemID);
            this.RefreshEffects();
        }

        private void RefreshEffects()
        {
            var effects = this.catalog?.Effects?.Where(e => this.IsEffect && e.OwnerId == this.itemID)
                .Select(e => new RearSilverEditorChoice(e.Id, e.Name));
            SyncChoices(this.Effects, effects, this.effectID);
            this.RefreshSettings();
        }

        private void RefreshSettings()
        {
            var settings = this.EffectDefinition?.Settings?.Where(s => this.IsSetting)
                .Select(s => new RearSilverEditorChoice(s.Id, s.Name));
            SyncChoices(this.Settings, settings, this.settingID);
            this.NotifyChoiceProperties();
        }

        private void NotifyChoiceProperties()
        {
            this.NotifyPropertyChanged(string.Empty);
            this.NotifyPropertyChanged(nameof(SelectedOptionValue));
        }

        private static void SyncChoices(ObservableCollection<RearSilverEditorChoice> choices, IEnumerable<RearSilverEditorChoice> available, string savedID)
        {
            var existing = choices.ToDictionary(c => c.Id, StringComparer.Ordinal);
            var wanted = (available ?? Enumerable.Empty<RearSilverEditorChoice>()).DistinctBy(c => c.Id)
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (!string.IsNullOrEmpty(savedID) && !wanted.Any(c => c.Id == savedID))
            {
                existing.TryGetValue(savedID, out var previous);
                wanted.Insert(0, new RearSilverEditorChoice(savedID, previous?.Name, true));
            }
            var wantedIDs = wanted.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            for (int i = choices.Count - 1; i >= 0; i--)
            {
                if (!wantedIDs.Contains(choices[i].Id)) { choices.RemoveAt(i); }
            }
            // A WPF Selector keeps its SelectedItem by reference, including while a child picker is changing.
            // Preserve those references on refresh, updating labels and positions in place.
            for (int i = 0; i < wanted.Count; i++)
            {
                var next = wanted[i];
                if (existing.TryGetValue(next.Id, out var choice))
                {
                    choice.Update(next);
                    if (choices[i] != choice) { choices.Move(choices.IndexOf(choice), i); }
                }
                else { choices.Insert(i, next); }
            }
        }

        private bool TryReadNumber(out double number)
        {
            return double.TryParse(this.numberText, NumberStyles.Float, CultureInfo.CurrentCulture, out number) && double.IsFinite(number);
        }

        internal void AdjustNumber(int direction)
        {
            var setting = this.SettingDefinition;
            if (setting == null || setting.Step <= 0) { return; }
            double current = this.TryReadNumber(out double input) && setting.Accepts(input) ? input : setting.Value;
            double index = Math.Round((current - setting.Min) / setting.Step) + direction;
            double value = Math.Clamp(setting.Min + index * setting.Step, setting.Min, setting.Max);
            if (setting.Accepts(value)) { this.NumberText = value.ToString("G15", CultureInfo.CurrentCulture); }
        }

        internal Result Validate(bool useCurrentCatalog)
        {
            if (this.HasTarget && string.IsNullOrWhiteSpace(this.itemID) ||
                this.IsEffect && string.IsNullOrWhiteSpace(this.effectID) || this.IsSetting && string.IsNullOrWhiteSpace(this.settingID))
            {
                return new Result(Resources.RearSilverSelectTarget);
            }
            if (this.IsWait && (!long.TryParse(this.waitText, out long wait) || wait < 100)) { return new Result(Resources.RearSilverInvalidWait); }
            if (this.IsSetting && (!this.TryReadNumber(out double value) || useCurrentCatalog && this.SettingDefinition?.Accepts(value) == false))
            {
                return new Result(Resources.RearSilverInvalidSettingValue);
            }
            return new Result();
        }

        internal RearSilverStep BuildStep()
        {
            var step = new RearSilverStep { Action = RearSilverActionModel.StepName(this.Mode) };
            if (this.IsWait)
            {
                if (long.TryParse(this.waitText, out long wait)) { step.DurationMs = wait; }
            }
            else if (this.Mode == RearSilverActionTypeEnum.RearSilverActivatePreset) { step.PresetId = this.itemID; }
            else
            {
                step.TargetId = this.itemID;
                if (this.IsVisibility)
                {
                    if (this.visibility == RearSilverVisibilityEnum.Toggle) { step.Toggle = true; }
                    else { step.Enabled = this.visibility == RearSilverVisibilityEnum.RearSilverShow; }
                }
                if (this.IsEffect) { step.EffectId = this.effectID; }
                if (this.IsEnable) { step.Enabled = this.enabled; }
                if (this.IsSetting)
                {
                    step.SettingId = this.settingID;
                    if (this.TryReadNumber(out double value)) { step.Value = value; }
                }
            }
            return step;
        }
    }
}
