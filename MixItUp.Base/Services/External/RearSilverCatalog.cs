using MixItUp.Base.Util;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.Serialization;

namespace MixItUp.Base.Services.External
{
    public class RearSilverPreset
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool Active { get; set; }
        public bool ThumbnailAvailable { get; set; }
    }

    public class RearSilverTarget
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Scope { get; set; }
        public string GroupId { get; set; }
        public bool Visible { get; set; }
    }

    public class RearSilverEffect
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public string OwnerId { get; set; }
        public string OwnerType { get; set; }
        public string OwnerName { get; set; }
        public bool Enabled { get; set; }
        public List<RearSilverSetting> Settings { get; set; } = new List<RearSilverSetting>();
    }

    public class RearSilverOption
    {
        public double Value { get; set; }
        public string Label { get; set; }
    }

    public class RearSilverSetting
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public double Value { get; set; }
        public double Min { get; set; }
        public double Max { get; set; }
        public double Step { get; set; }
        public List<RearSilverOption> Options { get; set; } = new List<RearSilverOption>();

        public bool Accepts(double value)
        {
            if (!double.IsFinite(value)) { return false; }
            if (this.Options.Count > 0) { return this.Options.Any(option => option.Value == value); }
            if (value < this.Min || value > this.Max) { return false; }
            if (this.Step <= 0) { return true; }
            double increment = (value - this.Min) / this.Step;
            return Math.Abs(increment - Math.Round(increment)) <= 1e-8;
        }
    }

    public class RearSilverSavedAction
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Platform { get; set; }
        public List<RearSilverStep> Steps { get; set; } = new List<RearSilverStep>();
    }

    [DataContract]
    public class RearSilverStep
    {
        [DataMember(Name = "action")]
        public string Action { get; set; }
        [DataMember(Name = "presetId", EmitDefaultValue = false)]
        public string PresetId { get; set; }
        [DataMember(Name = "targetId", EmitDefaultValue = false)]
        public string TargetId { get; set; }
        [DataMember(Name = "effectId", EmitDefaultValue = false)]
        public string EffectId { get; set; }
        [DataMember(Name = "settingId", EmitDefaultValue = false)]
        public string SettingId { get; set; }
        [DataMember(Name = "enabled", EmitDefaultValue = false)]
        public bool? Enabled { get; set; }
        [DataMember(Name = "toggle", EmitDefaultValue = false)]
        public bool? Toggle { get; set; }
        [DataMember(Name = "durationMs", EmitDefaultValue = false)]
        public long? DurationMs { get; set; }
        [DataMember(Name = "value", EmitDefaultValue = false)]
        public double? Value { get; set; }

        internal bool IsValid()
        {
            bool target = !string.IsNullOrWhiteSpace(this.TargetId);
            bool effect = target && !string.IsNullOrWhiteSpace(this.EffectId);
            return this.Action switch
            {
                "preset.activate" => !string.IsNullOrWhiteSpace(this.PresetId),
                "wait" => this.DurationMs >= 100,
                "layer.visibility" or "group.visibility" => target &&
                    ((this.Enabled.HasValue && !this.Toggle.HasValue) || (!this.Enabled.HasValue && this.Toggle == true)),
                "effect.enabled" => effect && this.Enabled.HasValue,
                "effect.restore" => effect,
                "effect.setting" => effect && !string.IsNullOrWhiteSpace(this.SettingId) && this.Value.HasValue && double.IsFinite(this.Value.Value),
                _ => false,
            };
        }
    }

    public class RearSilverCatalog
    {
        internal ConcurrentDictionary<string, string> Thumbnails { get; } = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        public RearSilverPreset ActivePreset { get; set; }
        public List<RearSilverPreset> Presets { get; set; } = new List<RearSilverPreset>();
        public List<RearSilverTarget> Groups { get; set; } = new List<RearSilverTarget>();
        public List<RearSilverTarget> Layers { get; set; } = new List<RearSilverTarget>();
        public List<RearSilverEffect> Effects { get; set; } = new List<RearSilverEffect>();
        public List<RearSilverSavedAction> SavedActions { get; set; } = new List<RearSilverSavedAction>();

        internal static RearSilverCatalog FromResponse(JObject response)
        {
            if (response["protocolVersion"]?.Type != JTokenType.Integer || response["protocolVersion"].ToString() != "1" ||
                response["catalog"] is not JObject data ||
                new[] { "presets", "layers", "groups", "effects", "savedActions" }.Any(key => data[key] is not JArray))
            {
                return null;
            }
            var catalog = new RearSilverCatalog
            {
                ActivePreset = data["activePreset"] is JObject preset ? ReadItem<RearSilverPreset>(preset) : null,
                Presets = Items(data["presets"]).Select(ReadItem<RearSilverPreset>).Where(p => p != null).ToList(),
                Groups = Items(data["groups"]).Select(ReadItem<RearSilverTarget>).Where(g => g != null).ToList(),
                Layers = Items(data["layers"]).Select(ReadItem<RearSilverTarget>).Where(l => l != null).ToList(),
            };
            foreach (JObject item in Items(data["effects"]))
            {
                // Future setting formats can coexist with v1 numeric settings on the same effect.
                var header = new JObject(item.Properties().Where(p => p.Name != "settings"));
                RearSilverEffect effect = ReadItem<RearSilverEffect>(header);
                if (effect == null || string.IsNullOrEmpty(effect.OwnerId)) { continue; }
                foreach (JObject settingData in Items(item["settings"]))
                {
                    RearSilverSetting setting = ReadSetting(settingData);
                    if (setting != null) { effect.Settings.Add(setting); }
                }
                catalog.Effects.Add(effect);
            }
            foreach (JObject item in Items(data["savedActions"]))
            {
                RearSilverSavedAction saved = ReadItem<RearSilverSavedAction>(new JObject(item.Properties().Where(p => p.Name != "steps")));
                if (saved == null) { continue; }
                // Only waits affect the client deadline. Avatar Suite resolves the recipe by ID when it runs.
                foreach (JObject step in Items(item["steps"]))
                {
                    try { saved.Steps.Add(step.ToObject<RearSilverStep>()); }
                    catch (Newtonsoft.Json.JsonException) { }
                }
                catalog.SavedActions.Add(saved);
            }
            return catalog;
        }

        private static IEnumerable<JObject> Items(JToken value) => (value as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>();
        private static bool IsNumber(JToken value) => value?.Type is JTokenType.Integer or JTokenType.Float && double.IsFinite((double)value);
        private static RearSilverSetting ReadSetting(JObject data)
        {
            if (data["id"]?.Type != JTokenType.String || string.IsNullOrEmpty((string)data["id"]) || data["name"]?.Type != JTokenType.String) { return null; }
            var options = Items(data["options"]).Where(o => IsNumber(o["value"]) && o["label"]?.Type == JTokenType.String)
                .Select(o => new RearSilverOption { Value = (double)o["value"], Label = (string)o["label"] }).ToList();
            if (options.Count > 0)
            {
                // An option value is authoritative even when a provider supplies different numeric bounds.
                return new RearSilverSetting
                {
                    Id = (string)data["id"], Name = (string)data["name"], Options = options,
                    Value = IsNumber(data["value"]) ? (double)data["value"] : double.NaN,
                    Min = options.Min(o => o.Value), Max = options.Max(o => o.Value),
                };
            }
            if (!new[] { "value", "min", "max", "step" }.All(key => IsNumber(data[key])) ||
                (double)data["max"] < (double)data["min"] || (double)data["step"] < 0) { return null; }
            return new RearSilverSetting
            {
                Id = (string)data["id"], Name = (string)data["name"], Value = (double)data["value"],
                Min = (double)data["min"], Max = (double)data["max"], Step = (double)data["step"],
            };
        }

        private static T ReadItem<T>(JObject value) where T : class
        {
            if (value["id"]?.Type != JTokenType.String || string.IsNullOrEmpty((string)value["id"]) || value["name"]?.Type != JTokenType.String) { return null; }
            try { return value.ToObject<T>(); }
            catch (Newtonsoft.Json.JsonException) { return null; }
        }

        internal Result ValidateTargets(IReadOnlyList<RearSilverStep> steps)
        {
            bool presetChanged = false;
            foreach (RearSilverStep step in steps)
            {
                if (step.Action == "preset.activate")
                {
                    if (!this.Presets.Any(p => p.Id == step.PresetId)) { return new Result(Resources.RearSilverStaleSelection); }
                    // A preset can introduce targets absent from the initial catalogue. The server resolves later steps in order.
                    presetChanged = true;
                }
                else if (!presetChanged && step.Action != "wait")
                {
                    if (step.Action == "group.visibility" && !this.Groups.Any(g => g.Id == step.TargetId) ||
                        step.Action == "layer.visibility" && !this.Layers.Any(l => l.Id == step.TargetId))
                    {
                        return new Result(Resources.RearSilverStaleSelection);
                    }
                    if (step.Action.StartsWith("effect.", StringComparison.Ordinal))
                    {
                        var effect = this.Effects.FirstOrDefault(e => e.OwnerId == step.TargetId && e.Id == step.EffectId);
                        if (effect == null) { return new Result(Resources.RearSilverStaleSelection); }
                        if (step.Action == "effect.setting")
                        {
                            var setting = effect.Settings.FirstOrDefault(s => s.Id == step.SettingId);
                            if (setting == null) { return new Result(Resources.RearSilverStaleSelection); }
                            if (!setting.Accepts(step.Value.Value)) { return new Result(Resources.RearSilverInvalidSetting); }
                        }
                    }
                }
            }
            return new Result();
        }
    }
}
