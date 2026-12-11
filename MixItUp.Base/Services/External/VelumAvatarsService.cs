using MixItUp.Base.Util;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    public class VelumAvatarsService : ServiceBase
    {
        private readonly SemaphoreSlim connectionLock = new SemaphoreSlim(1, 1);
        private VelumStudioClient client;

        public override string Name => Resources.VelumAvatars;
        public override bool IsEnabled => ChannelSession.Settings.VelumAvatarsEnabled;
        public override bool IsConnected { get => this.client?.IsConnected == true; protected set { } }

        public override async Task<Result> ManualConnect(CancellationToken cancellationToken)
        {
            await this.connectionLock.WaitAsync(cancellationToken);
            try
            {
                if (this.IsConnected) { return new Result(); }
                if (this.client != null) { await this.client.DisposeAsync(); this.client = null; }
                this.client = await VelumStudioService.OpenClient(ChannelSession.Settings.VelumAvatarsWebSocketAddress, ChannelSession.Settings.VelumAvatarsToken,
                    ChannelSession.Settings.VelumAvatarsCertificateFingerprint, cancellationToken);
                await ReadAvatars(this.client);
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
            ChannelSession.Settings.VelumAvatarsEnabled = false;
            await this.Disconnect();
        }

        internal const string AvatarSourceType = "plugin.app.velumstudio.avatars/avatar";

        public sealed record AvatarOption(string Value, string Label);
        public sealed record AvatarSetting(string Key, string Label, string Kind, JsonElement Value,
            IReadOnlyList<AvatarOption> Options, double? Min, double? Max);
        public sealed record AvatarSource(string ID, string Name, IReadOnlyList<AvatarSetting> Settings);

        private static string StringValue(JsonElement element, string key)
            => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static double? NumberValue(JsonElement element, string key)
            => element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : null;

        internal static IReadOnlyList<AvatarSource> ReadAvatars(JsonElement reply)
        {
            if (reply.ValueKind != JsonValueKind.Object || !reply.TryGetProperty("source_settings", out var topic) ||
                topic.ValueKind != JsonValueKind.Object || !topic.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("This Velum Studio version did not return Avatar source settings.");
            }

            var result = new List<AvatarSource>();
            foreach (var item in items.EnumerateObject())
            {
                var source = item.Value;
                if (StringValue(source, "type") != AvatarSourceType || !source.TryGetProperty("settings", out var rows) ||
                    rows.ValueKind != JsonValueKind.Array ||
                    (source.TryGetProperty("loaded", out var loaded) && loaded.ValueKind == JsonValueKind.False)) { continue; }

                var settings = new List<AvatarSetting>();
                foreach (var row in rows.EnumerateArray())
                {
                    string key = StringValue(row, "key"), kind = StringValue(row, "kind");
                    if (string.IsNullOrWhiteSpace(key) || kind is not ("trigger" or "toggle" or "choice" or "number" or "integer" or "text" or "color") ||
                        (row.TryGetProperty("offered", out var offered) && offered.ValueKind == JsonValueKind.False)) { continue; }
                    var options = new List<AvatarOption>();
                    if (row.TryGetProperty("options", out var values) && values.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var option in values.EnumerateArray())
                        {
                            string id = StringValue(option, "value");
                            if (id != null) { options.Add(new AvatarOption(id, StringValue(option, "label") ?? id)); }
                        }
                    }

                    string label = StringValue(row, "name");
                    if (string.IsNullOrWhiteSpace(label)) { label = StringValue(row, "label"); }
                    if (key.StartsWith("expression_", StringComparison.Ordinal) && label == StringValue(row, "label"))
                    {
                        int end = key.IndexOf('_', "expression_".Length);
                        if (end > 0)
                        {
                            string nameKey = key.Substring(0, end) + "_name";
                            string expression = rows.EnumerateArray().Where(x => StringValue(x, "key") == nameKey)
                                .Select(x => StringValue(x, "value")).FirstOrDefault();
                            if (!string.IsNullOrWhiteSpace(expression) && key != nameKey) { label = $"{expression}: {label ?? key}"; }
                        }
                    }

                    settings.Add(new AvatarSetting(key, label ?? key, kind,
                        row.TryGetProperty("value", out var value) ? value.Clone() : default,
                        options, NumberValue(row, "min"), NumberValue(row, "max")));
                }

                string sourceID = StringValue(source, "id") ?? item.Name;
                if (!string.IsNullOrWhiteSpace(sourceID)) { result.Add(new AvatarSource(sourceID, StringValue(source, "name") ?? sourceID, settings)); }
            }
            return result.OrderBy(source => source.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        private VelumStudioClient GetConnectedClient()
        {
            VelumStudioClient connection = this.client;
            return this.IsEnabled && connection?.IsConnected == true
                ? connection : throw new InvalidOperationException(Resources.ServiceConnectFailed);
        }

        private static async Task<IReadOnlyList<AvatarSource>> ReadAvatars(VelumStudioClient connection)
            => ReadAvatars(await connection.CallAsync("state.get", new JsonObject { ["topics"] = new JsonArray("source_settings") }));

        public async Task<IReadOnlyList<AvatarSource>> GetAvatars()
            => await ReadAvatars(this.GetConnectedClient());

        internal static bool IsAvatarValueValid(AvatarSetting setting, JsonElement value)
        {
            return setting.Kind switch
            {
                "trigger" => value.ValueKind == JsonValueKind.Undefined,
                "toggle" => value.ValueKind is JsonValueKind.True or JsonValueKind.False ||
                    value.ValueKind == JsonValueKind.String && value.GetString() == "toggle",
                "choice" => value.ValueKind == JsonValueKind.String && setting.Options.Any(option => option.Value == value.GetString()),
                "integer" or "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) &&
                    double.IsFinite(number) && (setting.Kind != "integer" || number == Math.Truncate(number)) &&
                    (!setting.Min.HasValue || number >= setting.Min) && (!setting.Max.HasValue || number <= setting.Max),
                "text" => value.ValueKind == JsonValueKind.String,
                "color" => value.ValueKind == JsonValueKind.String && value.GetString() is { Length: 7 } color &&
                    color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit),
                _ => false,
            };
        }

        public async Task PerformAvatarAction(string sourceID, string settingKey, string serializedValue)
        {
            var connection = this.GetConnectedClient();
            var sources = await ReadAvatars(connection);
            var setting = sources.FirstOrDefault(source => source.ID == sourceID)?.Settings.FirstOrDefault(item => item.Key == settingKey);
            if (setting == null) { throw new InvalidOperationException("The saved Velum Avatar or setting is no longer available."); }
            using var value = serializedValue == null ? null : JsonDocument.Parse(serializedValue);
            if (!IsAvatarValueValid(setting, value?.RootElement ?? default))
            {
                throw new InvalidOperationException(Resources.ValidValueMustBeSpecified);
            }
            var arguments = new JsonObject { ["source"] = sourceID, ["setting"] = settingKey };
            if (setting.Kind == "trigger") { await connection.CallAsync("source.trigger", arguments); }
            else
            {
                arguments["value"] = JsonNode.Parse(serializedValue);
                await connection.CallAsync("source.set", arguments);
            }
        }

    }
}
