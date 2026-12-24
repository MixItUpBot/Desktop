using MixItUp.Base;
using MixItUp.Base.Services;
using MixItUp.Base.Util;
using NAudio;
using NAudio.Wave;
using NAudio.Vorbis;
using MixItUp.Base.Web;
using System.Net.Http;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.WPF.Services
{
    public class WindowsAudioService : IAudioService
    {
        public string DefaultAudioDevice { get { return MixItUp.Base.Resources.DefaultOutput; } }
        public string MixItUpOverlay { get { return MixItUp.Base.Resources.MixItUpOverlay; } }

        public ISet<string> ApplicableAudioFileExtensions => new HashSet<string>() { ".mp3", ".wav", ".flac", ".mp4", ".m4a", ".aac", ".wma", ".ogg" };

        private readonly Dictionary<CancellationTokenSource, Task> audioTasks = new Dictionary<CancellationTokenSource, Task>();
        private static readonly HttpClient audioClient = HttpConnectionFactory.CreateClient();

        private readonly Dictionary<Guid, Task> activeOverlaySounds = new Dictionary<Guid, Task>();
        private OverlayEndpointV3Service activeSoundEndpoint;
        private static readonly TimeSpan WaitForFinishTimeout = TimeSpan.FromMinutes(5);

        public async Task Play(string filePath, int volume, string deviceName, bool waitForFinish = false)
        {
            try
            {
                if (!string.IsNullOrEmpty(filePath))
                {
                    deviceName = this.GetOutputDeviceName(deviceName);
                    if (this.MixItUpOverlay.Equals(deviceName))
                    {
                        await this.PlayOnOverlay(filePath, volume, waitForFinish);
                    }
                    else
                    {
                        await this.PlayNative(token => this.OpenAudio(filePath, token), deviceName, volume, waitForFinish);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }
        }

        public async Task PlayMP3Stream(Stream stream, int volume, string deviceName, bool waitForFinish = false)
        {
            try
            {
                if (stream != null && stream.Length > 0)
                {
                    deviceName = this.GetOutputDeviceName(deviceName);
                    if (this.MixItUpOverlay.Equals(deviceName))
                    {
                        string tempFilePath = Path.Combine(ServiceManager.Get<IFileService>().GetTempFolder(), $"{Guid.NewGuid()}.mp3");
                        await ServiceManager.Get<IFileService>().SaveFile(tempFilePath, stream);
                        await this.PlayOnOverlay(tempFilePath, volume, waitForFinish);
                    }
                    else
                    {
                        await this.PlayWaveStream(new StreamMediaFoundationReader(stream), deviceName, volume, waitForFinish);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }
        }

        public async Task PlayPCMStream(Stream stream, int volume, string deviceName, bool waitForFinish = false)
        {
            try
            {
                if (stream != null && stream.Length > 0)
                {
                    deviceName = this.GetOutputDeviceName(deviceName);
                    if (this.MixItUpOverlay.Equals(deviceName))
                    {
                        Logger.ForceLog(LogLevel.Error, "Mix It Up Overlay not supported for playing PCM streams");
                        if (ChannelSession.IsDebug())
                        {
                            throw new Exception("Mix It Up Overlay not supported for playing PCM streams");
                        }
                        return;
                    }
                    await this.PlayWaveStream(new RawSourceWaveStream(stream, new WaveFormat(88200, 16, 1)), deviceName, volume, waitForFinish);
                }
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }
        }

        public async Task PlayOnOverlay(string filePath, double volume, bool waitForFinish = false)
        {
            OverlayEndpointV3Service overlay = ServiceManager.Get<OverlayV3Service>().GetDefaultOverlayEndpointService();
            if (overlay == null) { return; }

            Guid id = Guid.NewGuid();
            var sent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (this.activeOverlaySounds)
            {
                if (overlay.ConnectedClients == 0 && (waitForFinish || !overlay.IsBatching)) { return; }
                if (this.activeSoundEndpoint != overlay)
                {
                    this.activeOverlaySounds.Clear();
                    this.activeSoundEndpoint = overlay;
                }
                this.activeOverlaySounds.Add(id, sent.Task);
            }
            try
            {
                await overlay.PlayAudio(filePath, volume, id).WaitAsync(WaitForFinishTimeout);
            }
            catch { this.OverlaySoundFinished(id); throw; }
            finally { sent.TrySetResult(true); }
            if (!waitForFinish) { return; }

            TimeSpan timeout = WaitForFinishTimeout;
            try
            {
                if (File.Exists(filePath)) { timeout = GetWaitForFinishTimeout(TimeSpan.FromSeconds(new ATL.Track(filePath).Duration)); }
            }
            catch (Exception ex) { Logger.Log(ex); }

            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (overlay.ConnectedClients > 0)
            {
                lock (this.activeOverlaySounds) { if (!this.activeOverlaySounds.ContainsKey(id)) { return; } }
                if (elapsed.Elapsed >= timeout)
                {
                    Logger.Log(LogLevel.Warning, "Timed out waiting for overlay audio to finish");
                    return;
                }
                await Task.Delay(100);
            }
            this.OverlaySoundFinished(id);
        }

        public async Task PlayNotification(string filePath, int volume)
        {
            try
            {
                if (!string.IsNullOrEmpty(filePath))
                {
                    if (ChannelSession.Settings.NotificationCooldownAmount > 0)
                    {
                        if (ChannelSession.Settings.NotificationLastTrigger.TotalSecondsFromNow() < ChannelSession.Settings.NotificationCooldownAmount)
                        {
                            return;
                        }
                        ChannelSession.Settings.NotificationLastTrigger = DateTimeOffset.Now;
                    }
                    await this.Play(filePath, volume, ChannelSession.Settings.NotificationsAudioOutput);
                }
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }
        }

        public async Task StopAllSounds()
        {
            Task[] stopping;
            lock (this.audioTasks)
            {
                stopping = this.audioTasks.Values.ToArray();
                foreach (var source in this.audioTasks.Keys.ToArray()) { source.Cancel(); }
            }
            KeyValuePair<Guid, Task>[] overlaySounds;
            OverlayEndpointV3Service overlay;
            lock (this.activeOverlaySounds)
            {
                overlaySounds = this.activeOverlaySounds.ToArray();
                overlay = this.activeSoundEndpoint;
                this.activeOverlaySounds.Clear();
                this.activeSoundEndpoint = null;
            }
            async Task StopOverlaySound(KeyValuePair<Guid, Task> sound)
            {
                // A stop can arrive while the sound's Add packet is being prepared.
                await sound.Value;
                await overlay.Function(sound.Key.ToString(), "remove", new Dictionary<string, object>());
            }
            var cleanup = overlay == null ? stopping.AsEnumerable() : stopping.Concat(overlaySounds.Select(StopOverlaySound));
            try { await Task.WhenAll(cleanup).WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (TimeoutException) { Logger.Log(LogLevel.Warning, "Timed out stopping audio playback"); }
        }

        public void OverlaySoundFinished(Guid id)
        {
            lock (this.activeOverlaySounds)
            {
                this.activeOverlaySounds.Remove(id);
                if (this.activeOverlaySounds.Count == 0) { this.activeSoundEndpoint = null; }
            }
        }

        public void OverlaySoundsDisconnected(OverlayEndpointV3Service endpoint)
        {
            lock (this.activeOverlaySounds)
            {
                if (endpoint == this.activeSoundEndpoint)
                {
                    this.activeOverlaySounds.Clear();
                    this.activeSoundEndpoint = null;
                }
            }
        }

        public IEnumerable<string> GetSelectableAudioDevices(bool includeOverlay = false, string retainedDevice = null)
        {
            List<string> audioOptions = new List<string>();
            audioOptions.Add(this.DefaultAudioDevice);
            audioOptions.Add(this.MixItUpOverlay);
            audioOptions.AddRange(ServiceManager.Get<IAudioService>().GetOutputDevices());

            if (!string.IsNullOrEmpty(retainedDevice) && !audioOptions.Contains(retainedDevice))
            {
                audioOptions.Add(retainedDevice);
            }

            return audioOptions;
        }

        public IEnumerable<string> GetOutputDevices()
        {
            List<string> results = new List<string>();
            for (int i = 0; i < WaveOut.DeviceCount; i++)
            {
                try
                {
                    WaveOutCapabilities capabilities = WaveOut.GetCapabilities(i);
                    results.Add(capabilities.ProductName);
                }
                catch (Exception ex) { Logger.Log(ex); }
            }
            return results;
        }

        public Tuple<WaveOutEvent, WaveStream> PlayWithOutput(string filePath, int volume, string deviceName)
        {
            WaveStream stream = null;
            try
            {
                stream = this.OpenAudio(filePath, CancellationToken.None).GetAwaiter().GetResult();
                return Tuple.Create(this.StartOutput(stream, deviceName, volume), stream);
            }
            catch (Exception ex) { stream?.Dispose(); Logger.Log(ex); return null; }
        }

        private static WaveStream OpenLocalAudio(string path)
        {
            return string.Equals(Path.GetExtension(path), ".ogg", StringComparison.OrdinalIgnoreCase)
                ? new VorbisWaveReader(path) : new AudioFileReader(path);
        }

        private async Task<WaveStream> OpenAudio(string path, CancellationToken token)
        {
            if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            {
                return OpenLocalAudio(path);
            }
            if (!string.Equals(Path.GetExtension(uri.AbsolutePath), ".ogg", StringComparison.OrdinalIgnoreCase))
            {
                return new MediaFoundationReader(path);
            }

            using var response = await audioClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var buffer = new MemoryStream();
            try
            {
                await response.Content.CopyToAsync(buffer, token).ConfigureAwait(false);
                buffer.Position = 0;
                return new VorbisWaveReader(buffer, true);
            }
            catch { buffer.Dispose(); throw; }
        }

        private WaveOutEvent StartOutput(WaveStream stream, string deviceName, int volume)
        {
            WaveOutEvent output = null;
            try
            {
                output = this.CreateWaveOutEvent(deviceName);
                try
                {
                    output.Init(stream);
                }
                catch (MmException ex) when (output.DeviceNumber >= 0 &&
                    ex.Result is MmResult.BadDeviceId or MmResult.NoDriver or MmResult.AlreadyAllocated)
                {
                    Logger.Log(LogLevel.Warning, $"Audio output device \"{deviceName}\" became unavailable ({ex.Result}), using the default output for this sound.");
                    output.Dispose();
                    output = new WaveOutEvent();
                    output.Init(stream);
                }
                if (stream is AudioFileReader file) { file.Volume = this.ConvertVolumeAmount(volume); }
                else { output.Volume = this.ConvertVolumeAmount(volume); }
                output.Play();
                return output;
            }
            catch { output?.Dispose(); throw; }
        }

        public float ConvertVolumeAmount(int amount) { return MathHelper.Clamp(amount, 0, 100) / 100.0f; }

        public string GetOutputDeviceName(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName))
            {
                return ChannelSession.Settings.DefaultAudioOutput;
            }
            return deviceName;
        }

        private WaveOutEvent CreateWaveOutEvent(string deviceName)
        {
            int deviceNumber = -1;
            if (!string.IsNullOrEmpty(deviceName))
            {
                deviceNumber = this.GetOutputDeviceID(deviceName);
            }
            return (deviceNumber < 0) ? new WaveOutEvent() : new WaveOutEvent() { DeviceNumber = deviceNumber };
        }

        private static TimeSpan GetWaitForFinishTimeout(TimeSpan duration)
        {
            return duration > WaitForFinishTimeout ? duration + TimeSpan.FromSeconds(30) : WaitForFinishTimeout;
        }

        private async Task PlayNative(Func<CancellationToken, Task<WaveStream>> open, string deviceName, int volume, bool waitForFinish)
        {
            var source = new CancellationTokenSource();
            CancellationToken token = source.Token;
            var started = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
            var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (this.audioTasks) { this.audioTasks.Add(source, finished.Task); }

            async Task PlayToEnd()
            {
                try
                {
                    using var stream = await open(token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    using var output = this.StartOutput(stream, deviceName, volume);
                    TimeSpan timeout = WaitForFinishTimeout;
                    if (waitForFinish)
                    {
                        try { timeout = GetWaitForFinishTimeout(stream.TotalTime); }
                        catch (Exception ex) { Logger.Log(ex); }
                    }
                    started.TrySetResult(timeout);
                    while (output.PlaybackState == PlaybackState.Playing) { await Task.Delay(50, token).ConfigureAwait(false); }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex) { Logger.Log(ex); }
                finally
                {
                    lock (this.audioTasks) { this.audioTasks.Remove(source); }
                    finished.TrySetResult(true);
                    started.TrySetResult(TimeSpan.Zero);
                    source.Dispose();
                }
            }

            // A Windows media reader can block synchronously while opening a remote source.
            _ = waitForFinish ? Task.Run(PlayToEnd) : PlayToEnd();
            try
            {
                TimeSpan timeout = await started.Task.WaitAsync(WaitForFinishTimeout, token);
                if (waitForFinish) { await finished.Task.WaitAsync(timeout, token); }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (TimeoutException)
            {
                if (!started.Task.IsCompleted)
                {
                    lock (this.audioTasks) { if (this.audioTasks.ContainsKey(source)) { source.Cancel(); } }
                }
                Logger.Log(LogLevel.Warning, "Timed out waiting for audio playback");
            }
        }

        private Task PlayWaveStream(WaveStream stream, string deviceName, int volume, bool waitForFinish = false)
        {
            return this.PlayNative(token => Task.FromResult(stream), deviceName, volume, waitForFinish);
        }

        private int GetOutputDeviceID(string deviceName)
        {
            if (!string.IsNullOrEmpty(deviceName))
            {
                for (int i = 0; i < WaveOut.DeviceCount; i++)
                {
                    try
                    {
                        WaveOutCapabilities capabilities = WaveOut.GetCapabilities(i);
                        if (deviceName.Equals(capabilities.ProductName))
                        {
                            return i;
                        }
                    }
                    catch (Exception ex) { Logger.Log(ex); }
                }

                // The named device is gone and playback is about to fall back to the default output device.
                // The two sentinel options never match a real device, so they are not a resolution failure.
                if (!deviceName.Equals(this.DefaultAudioDevice) && !deviceName.Equals(this.MixItUpOverlay))
                {
                    Logger.Log(LogLevel.Warning, $"Audio output device \"{deviceName}\" could not be found, falling back to the default output device");
                }
            }
            return -1;
        }
    }
}
