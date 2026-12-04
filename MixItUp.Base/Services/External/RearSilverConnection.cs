using MixItUp.Base.Util;
using MixItUp.Base.Web;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    // Avatar Suite runs waits on the socket's worker. Only one request may occupy that worker at a time.
    internal sealed class RearSilverConnection : IDisposable
    {
        private const int MaximumRequestBytes = 65535;
        internal const int MaximumQueuedRequests = 32;
        internal const int ProcessingTimeoutMs = 5000;
        private readonly ClientWebSocket socket = new ClientWebSocket();
        private readonly CancellationTokenSource closed = new CancellationTokenSource();
        private readonly SemaphoreSlim requestLock = new SemaphoreSlim(1, 1);
        private int queueCount;
        private int disposed;
        private volatile PendingRequest pending;

        internal readonly SemaphoreSlim CatalogRequested = new SemaphoreSlim(0, 1);
        internal readonly SemaphoreSlim CatalogLock = new SemaphoreSlim(1, 1);
        internal int CatalogWaiters;
        internal readonly HashSet<string> Capabilities = new HashSet<string>(StringComparer.Ordinal);
        internal volatile RearSilverCatalog Catalog;
        internal CancellationToken Closed { get; }
        internal bool Ready => this.Catalog != null && !this.Closed.IsCancellationRequested;

        internal RearSilverConnection() { this.Closed = this.closed.Token; }

        internal async Task Open(Uri endpoint, CancellationToken cancellationToken)
        {
            // A local automation connection must never leave loopback via a proxy or redirect.
            using var transport = HttpConnectionFactory.CreateHandler(allowAutoRedirect: false);
            transport.UseProxy = false;
            this.socket.Options.Proxy = null;
            using var invoker = new HttpMessageInvoker(HttpConnectionFactory.CreateRequestHandler(transport));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this.Closed);
            timeout.CancelAfter(ProcessingTimeoutMs);
            await this.socket.ConnectAsync(endpoint, invoker, timeout.Token).ConfigureAwait(false);
            _ = this.Receive();
        }

        internal async Task<Result<JObject>> Request(string action, JObject fields = null, decimal timeoutMs = ProcessingTimeoutMs)
        {
            if (Interlocked.Increment(ref this.queueCount) > MaximumQueuedRequests)
            {
                Interlocked.Decrement(ref this.queueCount);
                return new Result<JObject>(Resources.RearSilverQueueFull);
            }
            string id = Guid.NewGuid().ToString("N");
            bool entered = false;
            bool sent = false;
            try
            {
                // Owner.13 requires the top-level action to precede the actions nested inside steps.
                var data = new JObject { ["action"] = action, ["requestId"] = id };
                if (fields != null)
                {
                    data.Add(fields.Properties());
                }
                byte[] bytes = Encoding.UTF8.GetBytes(data.ToString(Formatting.None));
                if (bytes.Length > MaximumRequestBytes) { return new Result<JObject>(Resources.RearSilverRequestTooLarge); }
                await this.requestLock.WaitAsync(this.Closed).ConfigureAwait(false);
                entered = true;
                var request = new PendingRequest(id);
                this.pending = request;
                using (var writeTimeout = CancellationTokenSource.CreateLinkedTokenSource(this.Closed))
                {
                    writeTimeout.CancelAfter(ProcessingTimeoutMs);
                    sent = true;
                    await this.socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, writeTimeout.Token).ConfigureAwait(false);
                }
                JObject response = await WaitForResponse(request.Response.Task, timeoutMs, this.Closed).ConfigureAwait(false);
                if (response["ok"]?.Type != JTokenType.Boolean) { return new Result<JObject>(Resources.RearSilverInvalidReply); }
                if ((bool)response["ok"]) { return new Result<JObject>(response); }

                string code = response["code"]?.ToString();
                string error = response["error"]?.ToString() ?? Resources.RearSilverInvalidReply;
                Logger.Log(LogLevel.Warning, $"RearSilver {action} [{id}] {code} {error}");
                if (code == "LICENCE_REQUIRED") { error = Resources.RearSilverLicenseRequired + Environment.NewLine + error; }
                if (code == "BUILD_EXPIRED") { error = Resources.RearSilverBuildExpired + Environment.NewLine + error; }
                return new Result<JObject>(false, response) { Message = error };
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or TimeoutException or IOException or ObjectDisposedException or InvalidOperationException)
            {
                if (sent)
                {
                    Logger.Log(LogLevel.Warning, $"RearSilver {action} [{id}] ended before its reply: {ex.Message}");
                    this.Dispose();
                }
                return new Result<JObject>(sent ? Resources.RearSilverNoReply : Resources.RearSilverOffline);
            }
            finally
            {
                if (entered) { this.pending = null; this.requestLock.Release(); }
                Interlocked.Decrement(ref this.queueCount);
            }
        }

        // Each timer has a platform limit. Long sequences retain their entire advertised wait budget.
        private static async Task<JObject> WaitForResponse(Task<JObject> response, decimal durationMs, CancellationToken token)
        {
            while (durationMs > int.MaxValue)
            {
                try { return await response.WaitAsync(TimeSpan.FromMilliseconds(int.MaxValue), token).ConfigureAwait(false); }
                catch (TimeoutException) { durationMs -= int.MaxValue; }
            }
            return await response.WaitAsync(TimeSpan.FromMilliseconds((double)durationMs), token).ConfigureAwait(false);
        }

        private async Task Receive()
        {
            byte[] buffer = new byte[16384];
            using var message = new MemoryStream();
            try
            {
                while (!this.Closed.IsCancellationRequested)
                {
                    var received = await this.socket.ReceiveAsync(new ArraySegment<byte>(buffer), this.Closed).ConfigureAwait(false);
                    if (received.MessageType != WebSocketMessageType.Text) { break; }
                    message.Write(buffer, 0, received.Count);
                    if (!received.EndOfMessage) { continue; }
                    // Catalogue names, IDs and option labels are opaque strings, even when they look like timestamps.
                    using var text = new StringReader(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                    using var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
                    JObject data = JObject.Load(reader);
                    message.SetLength(0);
                    if (data.ContainsKey("event"))
                    {
                        if (data["event"].Type == JTokenType.String && (string)data["event"] == "catalog.changed")
                        {
                            try { this.CatalogRequested.Release(); } catch (SemaphoreFullException) { }
                        }
                    }
                    else
                    {
                        var request = this.pending;
                        if (request != null && data["requestId"]?.Type == JTokenType.String && (string)data["requestId"] == request.Id)
                        {
                            request.Response.TrySetResult(data);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (!this.Closed.IsCancellationRequested) { Logger.Log(LogLevel.Debug, $"RearSilver receive ended: {ex.Message}"); }
            }
            finally { this.Dispose(); }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.disposed, 1) != 0) { return; }
            this.closed.Cancel();
            this.socket.Dispose();
            this.closed.Dispose();
        }

        private sealed class PendingRequest
        {
            internal string Id { get; }
            internal TaskCompletionSource<JObject> Response { get; } = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal PendingRequest(string id) { this.Id = id; }
        }
    }
}
