using MixItUp.Base.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MixItUp.Base.Services.External
{
    public static class WarudoSceneControls
    {
        private const string ScriptName = "MixItUpSceneControls.cs";

        public static string FindDataFolder()
        {
            foreach (var process in Process.GetProcessesByName("Warudo"))
            {
                using (process)
                {
                    string executable;
                    try { executable = process.MainModule?.FileName; }
                    catch (System.ComponentModel.Win32Exception) { continue; }
                    catch (InvalidOperationException) { continue; }
                    if (string.IsNullOrEmpty(executable)) { continue; }
                    string folder = Path.Combine(Path.GetDirectoryName(executable), "Warudo_Data", "StreamingAssets");
                    if (Directory.Exists(Path.Combine(folder, "Playground"))) { return folder; }
                }
            }
            throw new InvalidOperationException(Resources.ResourceManager.GetString("WarudoStartLocal"));
        }

        public static Task Install() => InstallInto(Path.Combine(FindDataFolder(), "Playground"));

        internal static async Task InstallInto(string playground)
        {
            string destination = Path.Combine(playground, ScriptName);
            using var resource = typeof(WarudoSceneControls).Assembly.GetManifestResourceStream("MixItUp.Warudo.SceneControls")
                ?? throw new FileNotFoundException("This build is missing the bundled Warudo scene controls script.", ScriptName);
            using var reader = new StreamReader(resource);
            string script = await reader.ReadToEndAsync();
            if (File.Exists(destination))
            {
                string existing = await File.ReadAllTextAsync(destination);
                if (existing == script) { return; }
                if (!existing.StartsWith("// Mix It Up Desktop Warudo scene controls", StringComparison.Ordinal))
                {
                    throw new IOException("A different script already exists at " + destination);
                }
            }
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temporary, script);
                File.Move(temporary, destination, true);
            }
            finally { File.Delete(temporary); }
        }

        public static async Task<JObject> Discover(WarudoService service, CancellationToken token = default)
        {
            if (ChannelSession.Settings?.WarudoEnabled != true) { throw new InvalidOperationException(Resources.NotConnected); }
            if (!Uri.TryCreate(ChannelSession.Settings.WarudoWebSocketAddress, UriKind.Absolute, out var address) || !address.IsLoopback)
            {
                throw new InvalidOperationException(Resources.ResourceManager.GetString("WarudoRemoteMode"));
            }
            token.ThrowIfCancellationRequested();
            await Install();
            var wait = Stopwatch.StartNew();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                try { return await Request(service, new JObject { ["action"] = "Catalog" }, token); }
                catch (TimeoutException) when (wait.Elapsed < TimeSpan.FromSeconds(60))
                {
                    // A freshly copied Playground script compiles while Warudo's socket is already accepting messages.
                    await Task.Delay(300, token);
                }
            }
        }

        public static async Task<JObject> Request(WarudoService service, JObject request, CancellationToken token = default)
        {
            if (ChannelSession.Settings?.WarudoEnabled != true) { throw new InvalidOperationException(Resources.NotConnected); }
            if (!Uri.TryCreate(ChannelSession.Settings.WarudoWebSocketAddress, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            {
                throw new InvalidOperationException(Resources.ResourceManager.GetString("WarudoStartLocal"));
            }
            string root = FindDataFolder();
            if (!File.Exists(Path.Combine(root, "Playground", ScriptName)))
            {
                throw new InvalidOperationException(Resources.ResourceManager.GetString("WarudoSetupNeeded"));
            }
            string folder = Path.Combine(root, "MixItUpSceneControls");
            Directory.CreateDirectory(folder);
            string id = Guid.NewGuid().ToString("N");
            string input = Path.Combine(folder, id + ".request");
            string output = Path.Combine(folder, id + ".response");
            try
            {
                request["expires"] = DateTime.UtcNow.AddSeconds(6).Ticks;
                await File.WriteAllTextAsync(input, request.ToString(Formatting.None), token);
                var sent = await service.SendMessage(new JObject { ["mixItUpSceneRequest"] = id }.ToString(Formatting.None));
                if (!sent.Success) { throw new InvalidOperationException(sent.Message, sent.Exception); }
                var timer = Stopwatch.StartNew();
                while (timer.Elapsed < TimeSpan.FromSeconds(6))
                {
                    if (File.Exists(output))
                    {
                        JObject reply = null;
                        try { reply = JObject.Parse(await File.ReadAllTextAsync(output)); }
                        catch (IOException) { }
                        catch (JsonReaderException) { }
                        if (reply != null)
                        {
                            if (reply["error"] != null) { throw new InvalidOperationException((string)reply["error"]); }
                            return reply;
                        }
                    }
                    await Task.Delay(60, token);
                }
                throw new TimeoutException(Resources.ResourceManager.GetString("WarudoSceneTimeout"));
            }
            finally
            {
                DeleteExchangeFile(input);
                DeleteExchangeFile(output);
            }
        }

        private static void DeleteExchangeFile(string path)
        {
            try { File.Delete(path); }
            catch (IOException ex) { Logger.Log(LogLevel.Warning, ex.Message); }
        }
    }
}
