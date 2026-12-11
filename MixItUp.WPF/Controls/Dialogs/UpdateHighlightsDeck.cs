using MixItUp.Base.Util;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MixItUp.WPF.Controls.Dialogs
{
    internal sealed class UpdateHighlightsDeck
    {
        internal const string FileName = "CHANGELOG-HIGHLIGHTS.txt";
        internal const int MaxCards = 4;
        private const int MaxDeckBytes = 64 * 1024;
        private const int MaxImageBytes = 16 * 1024 * 1024;

        internal sealed record Card(string Title, string Description, ImageSource Image);

        internal string Version { get; }
        internal IReadOnlyList<Card> Cards { get; }

        private UpdateHighlightsDeck(string version, IReadOnlyList<Card> cards)
        {
            this.Version = version;
            this.Cards = cards;
        }

        internal static UpdateHighlightsDeck Load(string appDirectory, string installedVersion, string lastSeenVersion, bool preview)
        {
            string path = Path.Combine(appDirectory, FileName);
            var deckFile = new FileInfo(path);
            if (!deckFile.Exists || deckFile.Length > MaxDeckBytes || deckFile.Attributes.HasFlag(FileAttributes.ReparsePoint)) { return null; }

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadLines(path))
            {
                string entry = line.Trim();
                if (entry.Length == 0 || entry.StartsWith('#')) { continue; }
                int equals = entry.IndexOf('=');
                if (equals < 1) { continue; }
                string value = entry[(equals + 1)..].Trim();
                if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
                {
                    value = value[1..^1].Trim();
                }
                values[entry[..equals].Trim()] = value;
            }

            if (!values.TryGetValue("VERSION", out string rawVersion) ||
                !System.Version.TryParse(rawVersion, out var parsed) || parsed.Build < 0 || parsed.Revision > 0)
            {
                return null;
            }
            string version = VersionHelper.NormalizeSemVer(parsed);
            if (!preview && (!string.Equals(installedVersion, version, StringComparison.Ordinal) ||
                string.Equals(lastSeenVersion, version, StringComparison.Ordinal)))
            {
                return null;
            }

            string imageDirectory = Path.Combine(appDirectory, "Assets", "UpdateHighlights");
            if (!Directory.Exists(imageDirectory) ||
                File.GetAttributes(Path.GetDirectoryName(imageDirectory)).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(imageDirectory).HasFlag(FileAttributes.ReparsePoint))
            {
                return null;
            }

            var cards = new List<Card>();
            for (int slot = 1; slot <= MaxCards; slot++)
            {
                string prefix = $"CARD_{slot}_";
                if (!values.TryGetValue(prefix + "TITLE", out string title) || string.IsNullOrWhiteSpace(title) ||
                    !values.TryGetValue(prefix + "DESCRIPTION", out string description) || string.IsNullOrWhiteSpace(description) ||
                    !values.TryGetValue(prefix + "IMAGE", out string fileName) || string.IsNullOrWhiteSpace(fileName))
                {
                    continue;
                }
                ImageSource image = LoadImage(imageDirectory, fileName);
                if (image != null) { cards.Add(new Card(title, description, image)); }
            }

            // A support-only card is not a release highlight; no valid deck means a quiet release.
            return cards.Count > 0 ? new UpdateHighlightsDeck(version, cards) : null;
        }

        private static ImageSource LoadImage(string directory, string fileName)
        {
            // Accept only local filenames in the bundled image folder. Never load a remote URL or absolute path.
            if (fileName.Contains('/') || fileName.Contains('\\') || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { return null; }
            string extension = Path.GetExtension(fileName);
            if (!extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            try
            {
                var file = new FileInfo(Path.Combine(directory, fileName));
                if (!file.Exists || file.Length > MaxImageBytes || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) { return null; }
                using var stream = file.OpenRead();
                var image = new BitmapImage();
                image.BeginInit();
                image.StreamSource = stream;
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 960;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                return null;
            }
        }
    }
}
