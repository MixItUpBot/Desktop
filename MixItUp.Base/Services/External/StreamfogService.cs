using Microsoft.AspNetCore.DataProtection;
using MixItUp.Base.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    public class StreamfogService : IExternalService
    {
        private static readonly Uri BaseUri = new Uri("https://api.streamfog.com/api/v3/");
        private static readonly HttpClient SharedClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        private static readonly IDataProtector RemoteKeys = DataProtectionProvider.Create("Mix It Up Desktop").CreateProtector("Streamfog.RemoteKey");
        private readonly HttpClient client;
        private readonly SemaphoreSlim operationLock = new SemaphoreSlim(1);
        private readonly Dictionary<string, (JObject Page, EntityTagHeaderValue Tag, DateTime Expires)> lensPages = new();
        private string remoteKey;

        public StreamfogService(HttpClient client = null) { this.client = client ?? SharedClient; }
        public string Name => Resources.Streamfog;
        public bool IsEnabled => ChannelSession.Settings.StreamfogEnabled;
        public bool IsConnected => this.remoteKey != null;
        public event EventHandler ConnectionChanged = delegate { };

        public Task<Result> Connect() => this.Connect(null, false);

        public async Task<Result> Connect(string key, bool enable)
        {
            await this.operationLock.WaitAsync();
            try
            {
                if (!enable && this.IsEnabled && !string.IsNullOrEmpty(ChannelSession.Settings.StreamfogRemoteKey))
                {
                    key = RemoteKeys.Unprotect(ChannelSession.Settings.StreamfogRemoteKey);
                }
                key = key?.Trim();
                if (string.IsNullOrEmpty(key)) { return new Result(Resources.StreamfogRemoteKey); }
                var response = await this.Request("users/" + Uri.EscapeDataString(key) + "/verify", key: key);
                if ((bool?)response["data"]?["verified"] != true) { return new Result("Streamfog - USER_NOT_FOUND"); }
                if (enable)
                {
                    ChannelSession.Settings.StreamfogRemoteKey = RemoteKeys.Protect(key);
                    ChannelSession.Settings.StreamfogEnabled = true;
                }
                if (this.remoteKey != key) { this.lensPages.Clear(); }
                bool wasConnected = this.IsConnected;
                this.remoteKey = key;
                if (!wasConnected)
                {
                    this.ConnectionChanged(this, EventArgs.Empty);
                    ServiceManager.Get<ITelemetryService>()?.TrackService("Streamfog");
                }
                return new Result();
            }
            catch (StreamfogException ex) { return new Result(ex.Message); }
            catch (CryptographicException) { return new Result(Resources.StreamfogRemoteKey); }
            finally { this.operationLock.Release(); }
        }

        public Task Disconnect() => this.Disconnect(false);

        public async Task Disconnect(bool disable)
        {
            await this.operationLock.WaitAsync();
            try
            {
                if (disable)
                {
                    ChannelSession.Settings.StreamfogEnabled = false;
                    ChannelSession.Settings.StreamfogRemoteKey = null;
                }
                this.ClearConnection();
            }
            finally { this.operationLock.Release(); }
        }

        private void ClearConnection()
        {
            this.lensPages.Clear();
            bool wasConnected = this.IsConnected;
            this.remoteKey = null;
            if (wasConnected) { this.ConnectionChanged(this, EventArgs.Empty); }
        }

        public async Task<JArray> GetChoices(StreamfogChoiceType type)
        {
            await this.operationLock.WaitAsync();
            try
            {
                string key = this.GetConnectedKey();
                string query = "userKey=" + Uri.EscapeDataString(key);
                if (type == StreamfogChoiceType.LensActions)
                {
                    var current = await this.Request("lenses/current?" + query);
                    return current["data"]?["lens"] is JObject lens && lens["actions"] is JArray actions ? actions : new JArray();
                }
                string route = type switch
                {
                    StreamfogChoiceType.Lenses => "lenses?" + query + "&fields=id,name,iconUrl,actions&limit=100",
                    StreamfogChoiceType.Categories => "lenses/categories?" + query,
                    StreamfogChoiceType.Outfits => "users/" + Uri.EscapeDataString(key) + "/outfits?",
                    StreamfogChoiceType.Animations => "anims?" + query,
                    _ => throw new ArgumentOutOfRangeException(nameof(type))
                };
                route += route.EndsWith("?") ? "shape=v2" : "&shape=v2";
                var choices = new JArray();
                var cursors = new HashSet<string>();
                string cursor = null;
                do
                {
                    string pageRoute = route + (cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
                    var page = await this.Request(pageRoute, cache: type == StreamfogChoiceType.Lenses);
                    if (page["data"] is not JArray items) { throw new StreamfogException("INVALID_RESPONSE"); }
                    foreach (var item in items) { choices.Add(item.DeepClone()); }
                    cursor = (string)page["pagination"]?["nextCursor"];
                    if (!string.IsNullOrEmpty(cursor) && !cursors.Add(cursor)) { throw new StreamfogException("INVALID_RESPONSE"); }
                } while (!string.IsNullOrEmpty(cursor));
                return choices;
            }
            finally { this.operationLock.Release(); }
        }

        public async Task<JObject> Camera(string operation, JObject body = null)
        {
            await this.operationLock.WaitAsync();
            try
            {
                string key = this.GetConnectedKey();
                if (body == null) { return await this.Request("cam/status?userKey=" + Uri.EscapeDataString(key)); }
                body["userKey"] = key;
                return await this.Request("cam/" + operation, body);
            }
            finally { this.operationLock.Release(); }
        }

        private string GetConnectedKey() => this.IsEnabled && this.IsConnected ? this.remoteKey :
            throw new StreamfogException(Resources.NotConnected);

        private async Task<JObject> Request(string route, JObject body = null, string key = null, bool cache = false)
        {
            string partner = ServiceManager.Get<SecretsService>()?.GetSecret("StreamFogClientSecret");
            if (string.IsNullOrWhiteSpace(partner)) { throw new StreamfogException("UNAUTHORIZED"); }
            this.lensPages.TryGetValue(route, out var cached);
            if (cache && cached.Expires > DateTime.UtcNow) { return cached.Page; }

            // This API puts the streamer key in GET URLs. Keep requests and raw provider errors out of the shared HTTP logger.
            try
            {
                for (int attempt = 0; ; attempt++)
                {
                    using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, new Uri(BaseUri, route));
                    request.Headers.Add("X-API-Key", partner);
                    if (cache && cached.Tag != null) { request.Headers.IfNoneMatch.Add(cached.Tag); }
                    if (body != null) { request.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json"); }
                    using var response = await this.client.SendAsync(request);
                    if (cache && response.StatusCode == HttpStatusCode.NotModified && cached.Page != null)
                    {
                        this.lensPages[route] = (cached.Page, cached.Tag, DateTime.UtcNow.AddMinutes(3));
                        return cached.Page;
                    }
                    if (attempt == 0 && (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.InternalServerError))
                    {
                        var delay = response.Headers.RetryAfter?.Delta ?? response.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow ?? TimeSpan.FromSeconds(1);
                        if (delay <= TimeSpan.FromSeconds(10))
                        {
                            if (delay > TimeSpan.Zero) { await Task.Delay(delay); }
                            continue;
                        }
                    }
                    var json = JObject.Parse(await response.Content.ReadAsStringAsync());
                    if (!response.IsSuccessStatusCode || (bool?)json["success"] != true)
                    {
                        string code = (string)json["code"];
                        if (key == null && (code == "USER_NOT_FOUND" || code == "UNAUTHORIZED")) { this.ClearConnection(); }
                        throw new StreamfogException(code switch
                        {
                            "VALIDATION_ERROR" or "UNAUTHORIZED" or "USER_NOT_FOUND" or "LENS_NOT_FOUND" or
                            "OUTFIT_NOT_FOUND" or "AVATAR_NOT_FOUND" or "ANIM_NOT_FOUND" or "RATE_LIMITED" or "INTERNAL_ERROR" => code,
                            _ => "HTTP " + (int)response.StatusCode
                        });
                    }
                    if (cache) { this.lensPages[route] = (json, response.Headers.ETag, DateTime.UtcNow.AddMinutes(3)); }
                    return json;
                }
            }
            catch (StreamfogException) { throw; }
            catch (Exception) { throw new StreamfogException(Resources.NotConnected); }
        }
    }

    public enum StreamfogChoiceType { Lenses, Categories, LensActions, Outfits, Animations }

    public class StreamfogException : InvalidOperationException
    {
        public StreamfogException(string reason) : base("Streamfog - " + reason) { }
    }
}
