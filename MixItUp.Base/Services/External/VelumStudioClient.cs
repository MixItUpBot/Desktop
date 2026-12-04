using MixItUp.Base.Web;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    // Native control protocol: https://velumstudio.dev/docs/api/connecting
    internal sealed class VelumStudioClient : IAsyncDisposable
    {
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
        private readonly Uri address;
        private readonly string token;
        private readonly byte[] certificatePin;
        private readonly Func<IReadOnlyList<VelumStudioInstance>> discover;
        private readonly object stateLock = new object();
        private readonly Dictionary<long, TaskCompletionSource<JsonElement>> pending = new Dictionary<long, TaskCompletionSource<JsonElement>>();
        private readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private ClientWebSocket currentSocket;
        private Task reader = Task.CompletedTask;
        private long nextId;
        private int disposed;
        private string instanceName;

        private VelumStudioClient(Uri address, string token, byte[] certificatePin, Func<IReadOnlyList<VelumStudioInstance>> discover)
        {
            this.address = address;
            this.token = token;
            this.certificatePin = certificatePin;
            this.discover = discover;
        }

        public bool IsConnected
        {
            get { lock (this.stateLock) { return this.disposed == 0 && this.currentSocket?.State == WebSocketState.Open; } }
        }

        internal static async Task<VelumStudioClient> ConnectAsync(Uri address, string token, byte[] certificatePin,
            Func<IReadOnlyList<VelumStudioInstance>> discover, CancellationToken cancellationToken)
        {
            var client = new VelumStudioClient(address, token, certificatePin, discover);
            try
            {
                client.currentSocket = await client.OpenAsync(cancellationToken).ConfigureAwait(false);
                client.reader = client.ReadAndReconnectAsync(client.currentSocket);
                return client;
            }
            catch
            {
                await client.DisposeAsync();
                throw;
            }
        }

        private IEnumerable<(Uri Address, string Token, string Name)> GetEndpoints()
        {
            if (this.address != null)
            {
                string authorization = this.token;
                if (this.address.IsLoopback && string.IsNullOrEmpty(authorization))
                {
                    authorization = this.discover().FirstOrDefault(instance => instance.Port == this.address.Port)?.Token;
                }
                yield return (this.address, authorization, null);
                yield break;
            }
            foreach (var instance in this.discover().OrderByDescending(instance => instance.Name == this.instanceName))
            {
                yield return (new Uri($"ws://127.0.0.1:{instance.Port}/"), instance.Token, instance.Name);
            }
        }

        private async Task<ClientWebSocket> OpenAsync(CancellationToken cancellationToken)
        {
            Exception lastError = null;
            foreach (var endpoint in this.GetEndpoints())
            {
                var socket = new ClientWebSocket();
                try
                {
                    socket.Options.AddSubProtocol("velum.v1");
                    socket.Options.SetRequestHeader("X-Velum-Client", "Mix It Up");
                    if (!string.IsNullOrEmpty(endpoint.Token)) { socket.Options.SetRequestHeader("Authorization", "Bearer " + endpoint.Token); }
                    if (this.certificatePin != null)
                    {
                        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate != null &&
                            CryptographicOperations.FixedTimeEquals(certificate.GetCertHash(HashAlgorithmName.SHA256), this.certificatePin);
                    }
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(ConnectTimeout);
                    await WebSocketConnectionFactory.ConnectAsync(socket, endpoint.Address, timeout.Token).ConfigureAwait(false);
                    using var hello = await ReceiveAsync(socket, timeout.Token).ConfigureAwait(false);
                    var message = hello.RootElement;
                    if ((!string.IsNullOrEmpty(socket.SubProtocol) && socket.SubProtocol != "velum.v1") ||
                        !HasString(message, "jsonrpc", "2.0") || !HasString(message, "method", "hello") ||
                        !message.TryGetProperty("params", out var parameters) || !HasString(parameters, "protocol", "velum/1"))
                    {
                        throw new InvalidDataException("Velum Studio did not send a velum/1 hello.");
                    }

                    timeout.CancelAfter(RequestTimeout);
                    var subscription = new JsonObject
                    {
                        ["topics"] = new JsonArray("scenes", "layers", "sources", "audio", "stream", "record", "replay"),
                        ["typed_events"] = true
                    };
                    // No commands enter this socket before Studio acknowledges the subscription.
                    await SendAsync(socket, 0, "subscribe", subscription, timeout.Token).ConfigureAwait(false);
                    while (true)
                    {
                        using var packet = await ReceiveAsync(socket, timeout.Token).ConfigureAwait(false);
                        foreach (var reply in Messages(packet.RootElement))
                        {
                            if (TryGetId(reply, out long id) && id == 0)
                            {
                                ReadResult(reply);
                                cancellationToken.ThrowIfCancellationRequested();
                                this.instanceName = endpoint.Name;
                                return socket;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    socket.Dispose();
                    cancellationToken.ThrowIfCancellationRequested();
                    lastError = ex is OperationCanceledException ? new TimeoutException("Velum Studio did not finish connecting in time.", ex) : ex;
                }
            }
            throw new IOException(lastError?.Message ?? "No running Velum Studio instance was found.", lastError);
        }

        internal async Task<JsonElement> CallAsync(string method, JsonObject parameters, CancellationToken cancellationToken = default)
        {
            var response = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            long id;
            ClientWebSocket socket;
            CancellationTokenSource timeout;
            lock (this.stateLock)
            {
                socket = this.currentSocket;
                if (this.disposed != 0 || socket?.State != WebSocketState.Open) { throw new IOException("Velum Studio is disconnected."); }
                id = ++this.nextId;
                this.pending.Add(id, response);
                timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this.lifetime.Token);
            }
            using (timeout)
            {
                timeout.CancelAfter(RequestTimeout);
                try
                {
                    await this.sendLock.WaitAsync(timeout.Token).ConfigureAwait(false);
                    try { await SendAsync(socket, id, method, parameters, timeout.Token).ConfigureAwait(false); }
                    finally { this.sendLock.Release(); }
                    return await response.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && this.disposed == 0)
                {
                    throw new TimeoutException($"Velum Studio did not answer {method} in time.");
                }
                finally { lock (this.stateLock) { this.pending.Remove(id); } }
            }
        }

        private static Task SendAsync(ClientWebSocket socket, long id, string method, JsonObject parameters, CancellationToken token)
        {
            byte[] packet = JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", id, method, @params = parameters });
            return socket.SendAsync(new ArraySegment<byte>(packet), WebSocketMessageType.Text, true, token);
        }

        private static async Task<JsonDocument> ReceiveAsync(ClientWebSocket socket, CancellationToken token)
        {
            const int maximumMessageBytes = 32 * 1024 * 1024;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
            try
            {
                using var message = new MemoryStream();
                while (true)
                {
                    var result = await socket.ReceiveAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) { throw new IOException("Velum Studio closed the connection."); }
                    if (result.MessageType != WebSocketMessageType.Text || message.Length + result.Count > maximumMessageBytes)
                    {
                        throw new InvalidDataException("Invalid Velum Studio WebSocket message.");
                    }
                    message.Write(buffer, 0, result.Count);
                    if (result.EndOfMessage) { return JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length)); }
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }

        private static IEnumerable<JsonElement> Messages(JsonElement packet)
        {
            if (packet.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in packet.EnumerateArray()) { yield return item; }
            }
            else { yield return packet; }
        }

        private static bool TryGetId(JsonElement reply, out long id)
        {
            id = 0;
            return reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("id", out var value) &&
                value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out id);
        }

        private static bool HasString(JsonElement source, string name, string expected)
        {
            return source.ValueKind == JsonValueKind.Object && source.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.String && value.ValueEquals(expected);
        }

        private static JsonElement ReadResult(JsonElement reply)
        {
            if (!HasString(reply, "jsonrpc", "2.0")) { throw new InvalidDataException("Velum Studio returned an invalid JSON-RPC response."); }
            if (reply.TryGetProperty("error", out var error))
            {
                string message = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var text) && text.ValueKind == JsonValueKind.String
                    ? text.GetString() : "Velum Studio rejected the request.";
                throw new InvalidOperationException(message);
            }
            if (!reply.TryGetProperty("result", out var result)) { throw new InvalidDataException("Velum Studio returned an incomplete response."); }
            return result;
        }

        private async Task ReadAndReconnectAsync(ClientWebSocket socket)
        {
            CancellationToken token = this.lifetime.Token;
            while (true)
            {
                Exception failure = null;
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        using var packet = await ReceiveAsync(socket, token).ConfigureAwait(false);
                        foreach (var reply in Messages(packet.RootElement))
                        {
                            if (!TryGetId(reply, out long id)) { continue; }
                            TaskCompletionSource<JsonElement> response;
                            lock (this.stateLock) { this.pending.Remove(id, out response); }
                            if (response == null) { continue; }
                            try { response.TrySetResult(ReadResult(reply).Clone()); }
                            catch (Exception ex) { response.TrySetException(ex); }
                        }
                    }
                }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    lock (this.stateLock)
                    {
                        this.currentSocket = null;
                        foreach (var request in this.pending.Values)
                        {
                            request.TrySetException(failure ?? new IOException("Velum Studio is disconnected."));
                        }
                        this.pending.Clear();
                    }
                    socket.Dispose();
                }

                int delayMilliseconds = 250;
                while (!token.IsCancellationRequested && this.disposed == 0)
                {
                    try
                    {
                        await Task.Delay(delayMilliseconds, token).ConfigureAwait(false);
                        socket = await this.OpenAsync(token).ConfigureAwait(false);
                        lock (this.stateLock) { this.currentSocket = socket; }
                        break;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                    catch (Exception) { delayMilliseconds = Math.Min(delayMilliseconds * 2, 5000); }
                }
                if (token.IsCancellationRequested || this.disposed != 0)
                {
                    socket.Dispose();
                    return;
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            ClientWebSocket socket;
            lock (this.stateLock)
            {
                if (this.disposed != 0) { return; }
                this.disposed = 1;
                socket = this.currentSocket;
            }
            if (socket?.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    await this.sendLock.WaitAsync(timeout.Token);
                    try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, string.Empty, timeout.Token); }
                    finally { this.sendLock.Release(); }
                }
                catch (Exception ex) when (ex is WebSocketException or InvalidOperationException or OperationCanceledException or IOException) { }
            }
            this.lifetime.Cancel();
            await this.reader;
            this.lifetime.Dispose();
        }
    }
}
