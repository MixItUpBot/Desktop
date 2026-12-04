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
    public class WarudoActionEditorControlViewModel : ActionEditorControlViewModelBase
    {
        public sealed class Target
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string[] Expressions { get; set; }
            public float[] Position { get; set; }
            public float[] Rotation { get; set; }
            public float[] Scale { get; set; }
        }

        private List<Target> assets = new List<Target>();
        private List<Target> triggers = new List<Target>();
        private Target target;
        private string expression;
        private WarudoActionType actionType = WarudoActionType.ToggleVisibility;
        private string status;
        private bool bindingChoices;
        private int refreshNumber;

        public override ActionTypeEnum Type => ActionTypeEnum.Warudo;
        public IEnumerable<KeyValuePair<WarudoActionType, string>> Actions => Enum.GetValues<WarudoActionType>()
            .OrderBy(type => type == WarudoActionType.SendJson)
            .Select(type => new KeyValuePair<WarudoActionType, string>(type, Label("WarudoAction" + type)));

        public WarudoActionType SelectedActionType
        {
            get => this.actionType;
            set
            {
                if (value == this.actionType) { return; }
                bool wasTrigger = this.IsTrigger;
                this.actionType = value;
                if (wasTrigger != this.IsTrigger || (this.IsExpression && this.target?.Expressions == null))
                {
                    this.target = null;
                    this.expression = null;
                }
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(IsRaw));
                this.NotifyPropertyChanged(nameof(IsGuided));
                this.NotifyPropertyChanged(nameof(IsVector));
                this.NotifyPropertyChanged(nameof(IsExpression));
                this.NotifyPropertyChanged(nameof(TargetLabel));
                this.NotifyPropertyChanged(nameof(Help));
                this.UpdateChoices();
                this.LoadTransform();
            }
        }
        public bool IsRaw => this.actionType == WarudoActionType.SendJson;
        public bool IsGuided => !this.IsRaw;
        public bool IsVector => WarudoActionModel.UsesVector(this.actionType);
        public bool IsExpression => WarudoActionModel.UsesExpression(this.actionType);
        private bool IsTrigger => this.actionType == WarudoActionType.RunBlueprintTrigger;
        public string TargetLabel => Label(this.IsTrigger ? "WarudoTriggerLabel" : this.IsExpression ? "WarudoCharacterLabel" : "WarudoAssetLabel");
        public string Help => Label(this.IsExpression ? "WarudoExpressionHelp" : this.IsTrigger ? "WarudoTriggerHelp" : this.IsVector ? "WarudoVectorHelp" : "WarudoAssetHelp");
        public string ExpressionLabel => Label("WarudoExpressionLabel");
        public string Status { get => this.status; private set { this.status = value; this.NotifyPropertyChanged(); } }
        public IEnumerable<Target> Targets { get; private set; } = Array.Empty<Target>();
        public Target SelectedTarget
        {
            get => this.target;
            set
            {
                if (this.bindingChoices || value == null || value == this.target) { return; }
                this.target = value;
                this.expression = null;
                this.LoadTransform();
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(Expressions));
                this.NotifyPropertyChanged(nameof(SelectedExpression));
            }
        }
        public IEnumerable<string> Expressions => this.target?.Expressions ?? Array.Empty<string>();
        public string SelectedExpression
        {
            get => this.expression;
            set { if (!this.bindingChoices && value != null) { this.expression = value; this.NotifyPropertyChanged(); } }
        }
        public string X { get; set; } = "0";
        public string Y { get; set; } = "0";
        public string Z { get; set; } = "0";
        public string Message { get; set; }
        public ICommand RefreshCommand { get; private set; }

        public WarudoActionEditorControlViewModel() { this.InitializeEditor(); }
        public WarudoActionEditorControlViewModel(WarudoActionModel action) : base(action)
        {
            this.InitializeEditor();
            if (action != null)
            {
                this.actionType = action.ActionType;
                this.Message = action.Message;
                this.expression = action.Expression;
                if (action.TargetId != null)
                {
                    this.target = new Target { Id = action.TargetId, Name = action.TargetName,
                        Expressions = this.expression == null ? null : new[] { this.expression } };
                }
                this.X = action.X.ToString(CultureInfo.CurrentCulture);
                this.Y = action.Y.ToString(CultureInfo.CurrentCulture);
                this.Z = action.Z.ToString(CultureInfo.CurrentCulture);
                this.UpdateChoices();
            }
        }

        private void InitializeEditor() { this.RefreshCommand = this.CreateCommand(async () => await this.Refresh()); }

        private static string Label(string key) => Resources.ResourceManager.GetString(key);
        protected override async Task OnOpenInternal()
        {
            await base.OnOpenInternal();
            if (this.IsGuided) { await this.Refresh(); }
        }

        private async Task Refresh()
        {
            int number = ++this.refreshNumber;
            try
            {
                this.Status = Label("WarudoReadingScene");
                var reply = await WarudoSceneControls.Discover(ServiceManager.Get<WarudoService>());
                if (number != this.refreshNumber) { return; }
                this.assets = ReadTargets(reply["assets"]);
                this.triggers = ReadTargets(reply["triggers"]);
                this.Status = string.Format(Label("WarudoSceneSummary"), (string)reply["scene"], this.assets.Count, this.triggers.Count);
                this.UpdateChoices();
            }
            catch (Exception ex)
            {
                if (number == this.refreshNumber) { this.Status = ex.Message; }
            }
        }

        private static List<Target> ReadTargets(JToken list) => list.Select(item => new Target
        {
            Id = (string)item["id"], Name = (string)item["name"], Expressions = item["expressions"]?.ToObject<string[]>(),
            Position = item["position"]?.ToObject<float[]>(), Rotation = item["rotation"]?.ToObject<float[]>(), Scale = item["scale"]?.ToObject<float[]>()
        }).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        private void LoadTransform()
        {
            if (!this.IsVector) { return; }
            float[] vector = this.actionType switch
            {
                WarudoActionType.SetPosition => this.target?.Position,
                WarudoActionType.SetRotation => this.target?.Rotation,
                _ => this.target?.Scale
            };
            float fallback = this.actionType == WarudoActionType.SetScale ? 1f : 0f;
            this.X = (vector?[0] ?? fallback).ToString(CultureInfo.CurrentCulture);
            this.Y = (vector?[1] ?? fallback).ToString(CultureInfo.CurrentCulture);
            this.Z = (vector?[2] ?? fallback).ToString(CultureInfo.CurrentCulture);
            this.NotifyPropertyChanged(nameof(this.X));
            this.NotifyPropertyChanged(nameof(this.Y));
            this.NotifyPropertyChanged(nameof(this.Z));
        }

        private void UpdateChoices()
        {
            var choices = (this.IsTrigger ? this.triggers : this.assets).Where(t => !this.IsExpression || t.Expressions != null).ToList();
            this.bindingChoices = true;
            try
            {
                if (this.target != null)
                {
                    Target current = choices.FirstOrDefault(item => item.Id == this.target.Id);
                    if (current != null) { this.target = current; }
                    else { choices.Add(this.target); }
                }
                this.Targets = choices;
                this.NotifyPropertyChanged(nameof(Targets));
                this.NotifyPropertyChanged(nameof(SelectedTarget));
                this.NotifyPropertyChanged(nameof(Expressions));
                this.NotifyPropertyChanged(nameof(SelectedExpression));
            }
            finally { this.bindingChoices = false; }
        }

        private static bool Number(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && float.IsFinite(value);

        public override Task<Result> Validate()
        {
            if (this.IsRaw) { return Task.FromResult(WarudoService.ValidateMessage(this.Message)); }
            bool valid = this.target != null && (!this.IsExpression || this.Expressions.Contains(this.expression))
                && (!this.IsVector || (Number(this.X, out _) && Number(this.Y, out _) && Number(this.Z, out _)));
            return Task.FromResult(valid ? new Result() : new Result(Label("WarudoInvalidSelection")));
        }

        protected override Task<ActionModelBase> GetActionInternal()
        {
            if (this.IsRaw) { return Task.FromResult<ActionModelBase>(new WarudoActionModel(this.Message)); }
            var model = new WarudoActionModel(this.actionType) { TargetId = this.target?.Id, TargetName = this.target?.Name,
                Expression = this.IsExpression ? this.expression : null };
            if (this.IsVector)
            {
                Number(this.X, out float x); Number(this.Y, out float y); Number(this.Z, out float z);
                model.X = x; model.Y = y; model.Z = z;
            }
            return Task.FromResult<ActionModelBase>(model);
        }
    }
}
