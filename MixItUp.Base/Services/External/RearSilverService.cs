using MixItUp.Base.Util;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    public class RearSilverService : IExternalService
    {
        public const string Address = "ws://127.0.0.1:17891/";
        private readonly Uri endpoint;
        private readonly TimeSpan reconnectDelay;
        private readonly object lifecycle = new object();
        private CancellationTokenSource lifetime;
        private Task worker;
        private Task<Result> firstAttempt;
        private volatile RearSilverConnection connection;
        private volatile string statusMessage;

        public string Name => Resources.RearSilver;
        public bool IsConnected => this.connection?.Ready == true;
        public string StatusMessage => !this.IsConnected && string.IsNullOrEmpty(this.statusMessage)
            ? Resources.RearSilverOffline : this.statusMessage ?? string.Empty;
        public RearSilverCatalog Catalog { get { var active = this.connection; return active?.Ready == true ? active.Catalog : null; } }
        public event EventHandler ConnectionChanged = delegate { };
        public event EventHandler CatalogChanged = delegate { };

        public RearSilverService() : this(new Uri(Address).Port, TimeSpan.FromSeconds(3)) { }
        internal RearSilverService(int loopbackPort, TimeSpan reconnectDelay)
        {
            this.endpoint = new UriBuilder("ws", "127.0.0.1", loopbackPort).Uri;
            this.reconnectDelay = reconnectDelay;
        }

        public bool Supports(string capability)
        {
            var active = this.connection;
            return active?.Ready == true && active.Capabilities.Contains(capability);
        }

        public Task<Result> Connect() => this.Connect(false);

        public Task<Result> Connect(bool enable)
        {
            lock (this.lifecycle)
            {
                if (enable) { ChannelSession.Settings.RearSilverEnabled = true; }
                if (ChannelSession.Settings?.RearSilverEnabled != true) { return Task.FromResult(new Result(Resources.RearSilverOffline)); }
                if (this.lifetime != null)
                {
                    if (!this.firstAttempt.IsCompleted) { return this.firstAttempt; }
                    return Task.FromResult(this.IsConnected ? new Result() : new Result(this.StatusMessage));
                }
                this.lifetime = new CancellationTokenSource();
                var owner = this.lifetime;
                var first = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
                this.firstAttempt = first.Task;
                this.worker = Task.Run(() => this.Run(owner, first));
                return this.firstAttempt;
            }
        }

        public Task Disconnect() => this.Disconnect(false);

        public async Task Disconnect(bool disable)
        {
            CancellationTokenSource previous;
            Task previousWorker;
            RearSilverConnection active;
            lock (this.lifecycle)
            {
                if (disable && ChannelSession.Settings != null) { ChannelSession.Settings.RearSilverEnabled = false; }
                previous = this.lifetime;
                previousWorker = this.worker;
                active = this.connection;
                this.lifetime = null;
                this.worker = null;
                this.connection = null;
                this.statusMessage = null;
            }
            previous?.Cancel();
            active?.Dispose();
            this.CatalogChanged(this, EventArgs.Empty);
            this.ConnectionChanged(this, EventArgs.Empty);
            if (previousWorker != null) { await previousWorker.ConfigureAwait(false); }
            previous?.Dispose();
        }

        private async Task Run(CancellationTokenSource owner, TaskCompletionSource<Result> first)
        {
            CancellationToken token = owner.Token;
            bool reconnecting = false;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    using var candidate = new RearSilverConnection();
                    lock (this.lifecycle)
                    {
                        if (this.lifetime != owner) { break; }
                        this.connection = candidate;
                    }
                    bool discovered = false;
                    try
                    {
                        await candidate.Open(this.endpoint, token).ConfigureAwait(false);
                        Result result = await this.Discover(candidate).ConfigureAwait(false);
                        discovered = result.Success && candidate.Ready;
                        if (discovered)
                        {
                            this.UpdateStatus(candidate, string.Empty);
                            if (reconnecting) { ChannelSession.ReconnectionOccurred(this.Name); }
                            reconnecting = false;
                            ServiceManager.Get<ITelemetryService>()?.TrackService("RearSilver Avatar Suite");
                            first.TrySetResult(new Result());
                            while (!candidate.Closed.IsCancellationRequested)
                            {
                                await candidate.CatalogRequested.WaitAsync(candidate.Closed).ConfigureAwait(false);
                                await Task.Delay(120, candidate.Closed).ConfigureAwait(false);
                                candidate.CatalogRequested.Wait(0);
                                await this.LoadCatalog(candidate, invalidateOnFailure: true).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            this.UpdateStatus(candidate, result.Message ?? Resources.RearSilverOffline);
                            first.TrySetResult(result.Success ? new Result(Resources.RearSilverOffline) : result);
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested || candidate.Closed.IsCancellationRequested) { }
                    catch (Exception ex)
                    {
                        Logger.Log(LogLevel.Debug, $"RearSilver discovery ended: {ex.Message}");
                        this.UpdateStatus(candidate, Resources.RearSilverOffline);
                        first.TrySetResult(new Result(Resources.RearSilverOffline));
                    }
                    finally
                    {
                        candidate.Dispose();
                        if (discovered && !token.IsCancellationRequested && this.connection == candidate)
                        {
                            if (string.IsNullOrEmpty(this.statusMessage)) { this.UpdateStatus(candidate, Resources.RearSilverOffline); }
                            else { this.ConnectionChanged(this, EventArgs.Empty); }
                            this.CatalogChanged(this, EventArgs.Empty);
                            ChannelSession.DisconnectionOccurred(this.Name);
                            reconnecting = true;
                        }
                    }
                    await Task.Delay(this.reconnectDelay, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { first.TrySetResult(new Result(Resources.RearSilverOffline)); }
        }

        private async Task<Result> Discover(RearSilverConnection active)
        {
            var hello = await active.Request("client.hello").ConfigureAwait(false);
            if (!hello.Success) { return hello; }
            if (hello.Value["protocolVersion"]?.Type != JTokenType.Integer || hello.Value["protocolVersion"].ToString() != "1")
            {
                return new Result(Resources.RearSilverUnsupportedProtocol);
            }
            if (hello.Value["capabilities"] is not JArray capabilities) { return new Result(Resources.RearSilverInvalidReply); }
            active.Capabilities.UnionWith(capabilities.Where(c => c.Type == JTokenType.String).Select(c => (string)c));
            if (!active.Capabilities.Contains("catalog.get")) { return new Result(Resources.RearSilverUnsupportedOperation); }
            return await this.LoadCatalog(active).ConfigureAwait(false);
        }

        private void UpdateStatus(RearSilverConnection active, string message)
        {
            lock (this.lifecycle)
            {
                if (active != this.connection || message == this.statusMessage) { return; }
                this.statusMessage = message;
            }
            this.ConnectionChanged(this, EventArgs.Empty);
        }

        public Task<Result> RefreshCatalog()
        {
            var active = this.connection;
            return active?.Ready == true ? this.LoadCatalog(active) : Task.FromResult(new Result(this.StatusMessage));
        }

        private async Task<Result> LoadCatalog(RearSilverConnection active, bool invalidateOnFailure = false)
        {
            if (Interlocked.Increment(ref active.CatalogWaiters) > RearSilverConnection.MaximumQueuedRequests)
            {
                Interlocked.Decrement(ref active.CatalogWaiters);
                return this.CatalogFailure(active, new Result(Resources.RearSilverQueueFull), invalidateOnFailure);
            }
            bool entered = false;
            try
            {
                await active.CatalogLock.WaitAsync(active.Closed).ConfigureAwait(false);
                entered = true;
                var response = await active.Request("catalog.get").ConfigureAwait(false);
                if (!response.Success)
                {
                    return this.CatalogFailure(active, response, invalidateOnFailure || response.Value != null);
                }
                var catalog = RearSilverCatalog.FromResponse(response.Value);
                if (catalog == null)
                {
                    return this.CatalogFailure(active, new Result(Resources.RearSilverInvalidReply), true);
                }
                lock (this.lifecycle)
                {
                    if (active != this.connection || active.Closed.IsCancellationRequested) { return new Result(Resources.RearSilverOffline); }
                    active.Catalog = catalog;
                }
                this.UpdateStatus(active, string.Empty);
                this.CatalogChanged(this, EventArgs.Empty);
                return new Result();
            }
            catch (OperationCanceledException) { return new Result(Resources.RearSilverOffline); }
            catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or ArgumentException or OverflowException or InvalidCastException)
            {
                return this.CatalogFailure(active, new Result(Resources.RearSilverInvalidReply), true);
            }
            finally
            {
                if (entered) { active.CatalogLock.Release(); }
                Interlocked.Decrement(ref active.CatalogWaiters);
            }
        }

        private Result CatalogFailure(RearSilverConnection active, Result result, bool invalidate)
        {
            this.UpdateStatus(active, result.Message);
            // A preset operation or change notification makes the previous catalogue obsolete.
            // Retiring its socket also releases waiting requests and starts a fresh handshake.
            if (invalidate) { active.Dispose(); }
            return result;
        }

        public static Result ValidateSequence(IReadOnlyList<RearSilverStep> steps)
        {
            return steps != null && steps.Count is >= 1 and <= 32 && steps.All(s => s != null && s.IsValid())
                ? new Result() : new Result(Resources.RearSilverInvalidSequence);
        }

        public Task<Result> ActivatePreset(string presetId)
        {
            return this.Execute("preset.activate", new JObject { ["presetId"] = presetId }, catalog =>
                catalog.Presets.Any(p => p.Id == presetId) ? new Result() : new Result(Resources.RearSilverStaleSelection), null, true);
        }

        public async Task<Result> RunSavedAction(string actionId)
        {
            var active = this.connection;
            Result available = this.CheckCapability(active, "saved-action.run");
            if (!available.Success) { return available; }
            // The author may have edited waits since the last notification. Retrieve the current recipe's budget.
            Result refreshed = await this.LoadCatalog(active).ConfigureAwait(false);
            if (!refreshed.Success) { return refreshed; }
            var saved = active.Catalog?.SavedActions.FirstOrDefault(s => s.Id == actionId);
            if (saved == null) { return new Result(Resources.RearSilverStaleSelection); }
            return await this.SendAction(active, "saved-action.run", new JObject { ["actionId"] = actionId }, saved.Steps,
                saved.Steps.Any(s => s.Action == "preset.activate")).ConfigureAwait(false);
        }

        public Task<Result> RunSequence(IReadOnlyList<RearSilverStep> steps)
        {
            Result valid = ValidateSequence(steps);
            if (!valid.Success) { return Task.FromResult(valid); }
            return this.Execute("sequence.run", new JObject { ["steps"] = JArray.FromObject(steps) },
                catalog => catalog.ValidateTargets(steps), steps, steps.Any(s => s.Action == "preset.activate"));
        }

        private async Task<Result> Execute(string action, JObject data, Func<RearSilverCatalog, Result> validate, IReadOnlyList<RearSilverStep> steps, bool refreshAfter)
        {
            var active = this.connection;
            Result available = this.CheckCapability(active, action);
            if (!available.Success) { return available; }
            Result valid = validate(active.Catalog);
            if (!valid.Success)
            {
                Result refreshed = await this.LoadCatalog(active).ConfigureAwait(false);
                if (!refreshed.Success) { return refreshed; }
                valid = validate(active.Catalog);
                if (!valid.Success) { return valid; }
            }
            return await this.SendAction(active, action, data, steps, refreshAfter).ConfigureAwait(false);
        }

        private async Task<Result> SendAction(RearSilverConnection active, string action, JObject data, IReadOnlyList<RearSilverStep> steps, bool refreshAfter)
        {
            decimal waits = steps?.Where(s => s.Action == "wait" && s.DurationMs > 0).Sum(s => (decimal)s.DurationMs.Value) ?? 0;
            var result = await active.Request(action, data, waits + RearSilverConnection.ProcessingTimeoutMs).ConfigureAwait(false);
            if (active.Ready && (refreshAfter || result.Value?["code"]?.ToString() is "TARGET_NOT_FOUND" or "SAVED_ACTION_NOT_FOUND"))
            {
                // Completion belongs to the original command. A subsequent discovery failure can't turn it into a retry.
                await this.LoadCatalog(active, invalidateOnFailure: true).ConfigureAwait(false);
            }
            return result;
        }

        private Result CheckCapability(RearSilverConnection active, string capability)
        {
            if (active?.Ready != true) { return new Result(string.IsNullOrEmpty(this.statusMessage) ? Resources.RearSilverOffline : this.statusMessage); }
            return active.Capabilities.Contains(capability) ? new Result() : new Result(Resources.RearSilverUnsupportedOperation);
        }

        public async Task<Result<string>> GetPresetThumbnail(string presetId)
        {
            var active = this.connection;
            Result available = this.CheckCapability(active, "preset.thumbnail.get");
            if (!available.Success) { return new Result<string>(success: false, message: available.Message); }
            var catalog = active.Catalog;
            var preset = catalog.Presets.FirstOrDefault(p => p.Id == presetId);
            if (preset == null || !preset.ThumbnailAvailable) { return new Result<string>(success: false, message: Resources.RearSilverStaleSelection); }
            if (catalog.Thumbnails.TryGetValue(presetId, out string cached)) { return new Result<string>(success: true, value: cached); }
            var result = await active.Request("preset.thumbnail.get", new JObject { ["presetId"] = presetId }).ConfigureAwait(false);
            if (!result.Success)
            {
                if (result.Value?["code"]?.ToString() is "PRESET_NOT_FOUND" or "TARGET_NOT_FOUND" && active.Ready)
                {
                    await this.LoadCatalog(active, invalidateOnFailure: true).ConfigureAwait(false);
                }
                return new Result<string>(success: false, message: result.Message);
            }
            string image = result.Value["thumbnail"]?.Type == JTokenType.String ? (string)result.Value["thumbnail"] : null;
            if (result.Value["presetId"]?.Type != JTokenType.String || (string)result.Value["presetId"] != presetId || !IsPng(image))
            {
                return new Result<string>(success: false, message: Resources.RearSilverInvalidReply);
            }
            catalog.Thumbnails.TryAdd(presetId, image);
            return new Result<string>(success: true, value: image);
        }

        private static bool IsPng(string image)
        {
            const string prefix = "data:image/png;base64,";
            if (image?.StartsWith(prefix, StringComparison.Ordinal) != true) { return false; }
            try
            {
                byte[] bytes = Convert.FromBase64String(image.Substring(prefix.Length));
                return bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            }
            catch (FormatException) { return false; }
        }
    }
}
