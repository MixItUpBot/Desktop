using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MixItUp.Base.Services.External
{
    internal sealed class VelumStudioInstance
    {
        public int Port { get; init; }
        public string Token { get; init; }
        public string Name { get; init; }
    }

    internal static class VelumStudioDiscovery
    {
        internal static IEnumerable<string> WindowsPaths(string roamingDirectory)
        {
            return new[] { "CLEARLYlogic", "Legendre Media", "Velora" }
                .Select(company => Path.Combine(roamingDirectory, company, "Velum Studio", "control.json"));
        }

        private static IEnumerable<string> DefaultPaths()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsWindows())
            {
                string roaming = Environment.GetEnvironmentVariable("APPDATA");
                return WindowsPaths(string.IsNullOrWhiteSpace(roaming) ? Path.Combine(home, "AppData", "Roaming") : roaming);
            }
            if (OperatingSystem.IsMacOS())
            {
                return new[] { Path.Combine(home, "Library", "Application Support", "com.legendremedia.velumstudio", "control.json") };
            }
            string config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            return new[]
            {
                Path.Combine(Path.IsPathRooted(config) ? config : Path.Combine(home, ".config"), "velum-studio", "control.json"),
                Path.Combine(home, ".var", "app", "com.legendremedia.velumstudio", "config", "velum-studio", "control.json")
            };
        }

        internal static IReadOnlyList<VelumStudioInstance> FindRunning(IEnumerable<string> paths = null)
        {
            var instances = new List<VelumStudioInstance>();
            var seen = new HashSet<(int Port, int Pid)>();
            foreach (string path in paths ?? DefaultPaths())
            {
                try
                {
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var document = JsonDocument.Parse(file);
                    if (document.RootElement.ValueKind != JsonValueKind.Object ||
                        !document.RootElement.TryGetProperty("instances", out var entries) || entries.ValueKind != JsonValueKind.Array) { continue; }

                    foreach (var entry in entries.EnumerateArray())
                    {
                        if (entry.ValueKind != JsonValueKind.Object ||
                            !TryGetNumber(entry, "port", out int port) || port < 1 || port > 65535 ||
                            !TryGetNumber(entry, "pid", out int pid) || !IsRunning(pid) ||
                            !entry.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.String ||
                            string.IsNullOrWhiteSpace(token.GetString()) || !seen.Add((port, pid))) { continue; }

                        string name = entry.TryGetProperty("instanceName", out var value) && value.ValueKind == JsonValueKind.String
                            ? value.GetString() : "Velum Studio";
                        instances.Add(new VelumStudioInstance { Port = port, Token = token.GetString(), Name = name });
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    // Studio may be replacing control.json during startup. Other installations can still be available.
                }
            }
            return instances;
        }

        private static bool TryGetNumber(JsonElement entry, string field, out int number)
        {
            number = 0;
            return entry.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number);
        }

        private static bool IsRunning(int pid)
        {
            if (pid <= 0) { return false; }
            try
            {
                using var process = Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
            {
                return false;
            }
        }
    }
}
