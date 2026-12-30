using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PlayniteToolkit
{
    /// <summary>The About page: the theme in use, the Toolkit, Playnite, help when something goes wrong, and credits.</summary>
    public partial class ToolkitPlugin
    {
        private const string PageAbout = "About";
        private const string ReleasePage = "https://github.com/Kyzoku/Zokutech/releases/tag/";

        // Helium Tweaked (Teal) and (Pink); before 1.71.5.49 they were Helium Tweaked and Helium Tweaked (Pastel)
        private static readonly string[] OwnThemes = { "d16aec2d-1fae-403c-939c-3c731e991b21", "7d2c4e9a-5b31-4c8f-a6e2-f1c3a8b5d790" };

        /// <summary>What the theme in use says about itself in its theme.yaml.</summary>
        private class ThemeInfo
        {
            public string Name = "Playnite's Own Theme";
            public string Version;
            public string Author;
            public string Folder;
            public string Url;
            public bool Own;
        }

        private ThemeInfo CurrentTheme()
        {
            var info = new ThemeInfo();
            try
            {
                var id = Util.JsonStringValue(Path.Combine(PlayniteApi.Paths.ConfigurationPath, "config.json"), "Theme");
                if (string.IsNullOrEmpty(id))
                {
                    return info;
                }

                foreach (var root in new[] { PlayniteApi.Paths.ConfigurationPath, PlayniteApi.Paths.ApplicationPath }.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var themes = Path.Combine(root, "Themes", "Desktop");
                    if (!Directory.Exists(themes))
                    {
                        continue;
                    }

                    foreach (var folder in Directory.GetDirectories(themes))
                    {
                        var yaml = Path.Combine(folder, "theme.yaml");
                        if (!File.Exists(yaml))
                        {
                            continue;
                        }

                        var text = Util.ReadText(yaml);
                        if (!string.Equals(Util.YamlValue(text, "Id"), id, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var link = Regex.Match(text, @"(?m)^\s*-?\s*Url:\s*(https?://\S+)");
                        info.Name = Util.YamlValue(text, "Name") ?? Path.GetFileName(folder);
                        info.Version = Util.YamlValue(text, "Version");
                        info.Author = Util.YamlValue(text, "Author");
                        info.Folder = folder;
                        info.Url = link.Success ? link.Groups[1].Value : null;
                        info.Own = OwnThemes.Contains(id, StringComparer.OrdinalIgnoreCase);
                        return info;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read the theme for the About page");
            }

            return info;
        }

        /// <summary>Is Nunito Black installed? Windows lists it as Nunito with a Black weight, or as Nunito Black.</summary>
        private static bool HasTitleFont()
        {
            try
            {
                foreach (var family in Fonts.SystemFontFamilies)
                {
                    var name = (family.Source ?? string.Empty).Split('#').Last();
                    if (name.Equals("Nunito Black", StringComparison.OrdinalIgnoreCase)
                        || (name.Equals("Nunito", StringComparison.OrdinalIgnoreCase)
                            && family.FamilyTypefaces.Any(face => face.Weight.ToOpenTypeWeight() >= 900)))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't look for the title font");
            }

            return false;
        }

        private static UIElement FontState()
        {
            // at the top, like the label beside it: the space under the row must not count when the mark is centered on the words
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var has = HasTitleFont();
            row.Children.Add(Ui.Text(has ? "Nunito Black, Installed" : "Nunito Black, Not Installed"));
            if (has)
            {
                // drawn, not typed: a check mark from a font sits lower than the words
                row.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 1,5 L 4.5,8.5 L 11,1.5"),
                    Width = 12,
                    Height = 10,
                    Stroke = new SolidColorBrush(Ui.Good),
                    StrokeThickness = 2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Margin = new Thickness(7, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            return row;
        }

        /// <summary>Two columns: a soft label and its value. A row without a value is left out.</summary>
        private static Grid Facts(params object[] pairs)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i + 1 < pairs.Length; i += 2)
            {
                var words = pairs[i + 1] as string;
                var value = pairs[i + 1] as UIElement ?? (string.IsNullOrEmpty(words) ? null : Ui.Text(words));
                if (value == null)
                {
                    continue;
                }

                var at = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = Ui.Text((string)pairs[i]);
                label.Foreground = Tk.MutedBrush;
                label.Margin = new Thickness(0, 0, 0, 7);
                Grid.SetRow(label, at);
                Grid.SetRow(value, at);
                Grid.SetColumn(value, 1);
                grid.Children.Add(label);
                grid.Children.Add(value);
            }

            return grid;
        }

        private static TextBlock Kicker(string text)
        {
            var block = Ui.Bold(text);
            block.FontSize = 12;
            block.Foreground = Tk.MutedBrush;
            return block;
        }

        private static Border AboutTile(string kicker, string name, UIElement body, params Button[] buttons)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
            foreach (var button in buttons.Where(b => b != null))
            {
                row.Children.Add(button);
            }

            var title = Ui.Bold(name);
            title.FontSize = 20;
            title.Margin = new Thickness(0, 1, 0, 10);
            var top = new StackPanel();
            top.Children.Add(Kicker(kicker));
            top.Children.Add(title);
            top.Children.Add(body);

            // the buttons sit at the bottom, so they line up with the tile beside this one
            var panel = new DockPanel();
            DockPanel.SetDock(row, Dock.Bottom);
            panel.Children.Add(row);
            panel.Children.Add(top);
            var tile = Dlg.Tile(panel, new Thickness(16, 14, 16, 14));
            tile.Margin = new Thickness(0, 0, 14, 14);
            return tile;
        }

        private static void OpenPage(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't open the browser");
            }
        }

        private UIElement AboutView(Action<ToolEntry> pick, ToolEntry[] tools)
        {
            var theme = CurrentTheme();
            var version = ToolkitVersion();
            var tasks = new[]
            {
                AutoTasks.IsOn(AutoTasks.AppUpdates), AutoTasks.IsOn(AutoTasks.Guides), AutoTasks.IsOn(AutoTasks.Installed), ages.IsOn,
                launchBox.IsAuto, AutoTasks.IsOn(AutoTasks.Owned), AutoTasks.IsOn(AutoTasks.DataBackup), AutoTasks.IsOn(AutoTasks.Expiry)
            };

            Button themePage = null;
            if (theme.Own && !string.IsNullOrEmpty(theme.Version))
            {
                themePage = Ui.Button("Release Notes", () => OpenPage(ReleasePage + "helium-tweaked-v" + theme.Version));
            }
            else if (theme.Url != null)
            {
                themePage = Ui.Button("Theme Page", () => OpenPage(theme.Url));
            }

            var severalAuthors = theme.Author != null && theme.Author.Contains(",");
            var tiles = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -14, 0) }; // the tiles bring their own 14px gaps
            tiles.Children.Add(AboutTile("Theme", theme.Name,
                Facts("Version", theme.Version, severalAuthors ? "Authors" : "Author", theme.Author, "Title Font", theme.Own ? FontState() : null),
                themePage,
                theme.Folder == null ? null : Ui.Button("Open Theme Folder", () => OpenFolder(theme.Folder))));
            tiles.Children.Add(AboutTile("Add-on", Title,
                Facts("Version", version, "Author", "Kryzalin", "Automatic Tasks", tasks.Count(on => on) + " of " + tasks.Length + " on"),
                Ui.Button("Release Notes", () => OpenPage(ReleasePage + "playnite-toolkit-v" + version)),
                Ui.Button("Open Data Folder", () => OpenFolder(GetPluginUserDataPath()))));
            tiles.Children.Add(AboutTile("Program", "Playnite",
                Facts("Version", PlayniteVersion(), "Entries", PlayniteApi.Database.Games.Count.ToString("N0"), "Folder", PlayniteApi.Paths.ApplicationPath),
                Ui.Button("Open Playnite Folder", () => OpenFolder(PlayniteApi.Paths.ApplicationPath))));
            tiles.Children.Add(AboutTile("Support", "Something Not Working?",
                Ui.Muted("Copy Diagnostics puts the versions, theme, automatic tasks and last log lines on the clipboard, to paste into a chat. No keys or tokens."),
                Ui.Button("Copy Diagnostics", CopyDiagnostics),
                Ui.Button("Open Log", () => pick(tools.First(t => t.Name == "Open Toolkit Log")))));

            var credits = new StackPanel();
            var head = Kicker("Credits");
            head.Margin = new Thickness(0, 0, 0, 8);
            credits.Children.Add(head);
            credits.Children.Add(Facts(
                "Theme", theme.Own ? "Based on Helium by darklinkpower and the kkcd fork by KKCD (MIT License)" : null,
                "Title Font", theme.Own ? "Nunito by Vernon Adams and contributors (SIL Open Font License)" : null,
                "Images", "Steam, SteamGridDB, GOG, IGDB, RAWG and LaunchBox"));

            var page = new StackPanel();
            page.Children.Add(tiles);
            page.Children.Add(Dlg.Tile(credits, new Thickness(16, 14, 16, 7)));
            return PageParts.Scroll(page);
        }
    }
}
