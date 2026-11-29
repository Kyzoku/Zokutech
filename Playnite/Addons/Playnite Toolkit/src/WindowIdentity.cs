using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>Gives this Playnite's window its own icon and title (taskbar, Alt+Tab, title bar).</summary>
    internal class WindowIdentity
    {
        private const string DialogTitle = "Window icon & name";
        private static readonly ILogger logger = LogManager.GetLogger();

        private readonly IPlayniteAPI api;
        private readonly string dir;

        public WindowIdentity(IPlayniteAPI api, string dataDir)
        {
            this.api = api;
            dir = Path.Combine(dataDir, "window-identity");
            Directory.CreateDirectory(dir);
        }

        private string IconPath
        {
            get
            {
                foreach (var n in new[] { "icon.ico", "icon.png" })
                {
                    var p = Path.Combine(dir, n);
                    if (File.Exists(p))
                    {
                        return p;
                    }
                }

                return null;
            }
        }

        private string SavedName
        {
            get
            {
                var p = Path.Combine(dir, "name.txt");
                return File.Exists(p) ? File.ReadAllText(p).Trim() : null;
            }
        }

        /// <summary>Brings over an icon/name set with the old PowerShell Toolkit or the old Window Identity add-on (once).</summary>
        public void MigrateOldData()
        {
            if (IconPath != null || !string.IsNullOrEmpty(SavedName))
            {
                return;
            }

            var root = api.Paths.ExtensionsDataPath;
            var candidates = new[]
            {
                Path.Combine(root, "GameTransfer_d3b6f1a2-6c1e-4f0b-9a57-3e2c8b7d4f10", "window-identity"), // PowerShell Toolkit 2.0
                Path.Combine(root, "WindowIdentity_4e8a1c62-93b7-4d05-b1f4-7a2e6c9d0b35"),                  // Window Identity add-on
                Path.Combine(root, "4e8a1c62-93b7-4d05-b1f4-7a2e6c9d0b35")
            };

            foreach (var old in candidates)
            {
                if (!Directory.Exists(old))
                {
                    continue;
                }

                var copied = false;
                foreach (var n in new[] { "icon.ico", "icon.png", "name.txt" })
                {
                    var f = Path.Combine(old, n);
                    if (File.Exists(f))
                    {
                        File.Copy(f, Path.Combine(dir, n), true);
                        copied = true;
                    }
                }

                if (copied)
                {
                    logger.Info("Playnite Toolkit: copied window icon/name from " + old);
                    return;
                }
            }
        }

        private static BitmapSource ReadIcon(string path)
        {
            var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            // Use the largest frame (a .ico holds several sizes) so the taskbar icon stays sharp.
            var best = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
            best.Freeze();
            return best;
        }

        public void Apply()
        {
            var window = api.Dialogs.GetCurrentAppWindow();
            if (window == null)
            {
                return;
            }

            var icon = IconPath;
            if (icon != null)
            {
                try
                {
                    window.Icon = ReadIcon(icon);
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: couldn't load window icon " + icon);
                }
            }

            var name = SavedName;
            if (!string.IsNullOrEmpty(name))
            {
                window.Title = name;
            }
        }

        public void Choose()
        {
            var file = api.Dialogs.SelectFile("Icon (*.ico;*.png)|*.ico;*.png");
            if (!string.IsNullOrEmpty(file))
            {
                try
                {
                    ReadIcon(file);
                }
                catch (Exception ex)
                {
                    api.Dialogs.ShowErrorMessage("That file couldn't be read as an icon:\n" + ex.Message, DialogTitle);
                    return;
                }

                foreach (var n in new[] { "icon.ico", "icon.png" })
                {
                    var p = Path.Combine(dir, n);
                    if (File.Exists(p))
                    {
                        File.Delete(p);
                    }
                }

                File.Copy(file, Path.Combine(dir, "icon" + Path.GetExtension(file).ToLowerInvariant()), true);
            }

            var current = SavedName;
            if (string.IsNullOrEmpty(current))
            {
                current = "Playnite";
            }

            var res = api.Dialogs.SelectString("Name to show on the taskbar and title bar:", DialogTitle, current);
            if (res != null && res.Result && !string.IsNullOrWhiteSpace(res.SelectedString))
            {
                File.WriteAllText(Path.Combine(dir, "name.txt"), res.SelectedString.Trim());
            }

            Apply();
        }

        public void Reset()
        {
            foreach (var n in new[] { "icon.ico", "icon.png", "name.txt" })
            {
                var p = Path.Combine(dir, n);
                if (File.Exists(p))
                {
                    File.Delete(p);
                }
            }

            api.Dialogs.ShowMessage("Cleared. Restart Playnite to get the default icon and name back.", DialogTitle);
        }
    }
}
