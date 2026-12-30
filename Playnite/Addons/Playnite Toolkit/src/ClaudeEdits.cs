using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    /// <summary>
    /// Round trip for bulk metadata edits:
    ///  1. Export games (current values + library name lists) to a JSON file.
    ///  2. Claude researches them and writes an edits file (only the fields it fills; each one replaced as a whole).
    ///  3. Apply edits: preview old -> new with checkboxes, back up the old values, apply through the API,
    ///     add the review category. "Undo Last Claude Edits" puts the backed-up values back.
    /// </summary>
    internal class ClaudeEdits
    {
        public const string ExportFormat = "PlayniteToolkitClaudeExport";
        public const string EditsFormat = "PlayniteToolkitClaudeEdits";
        public const string BackupFormat = "PlayniteToolkitClaudeBackup";

        // "🔎 Claude - Review" (emoji written as escapes so the source file's encoding doesn't matter)
        public static readonly string ReviewCategory = "🔎 Claude - Review";

        // Category names (after any leading emoji) that mean "I've finished this game's entry".
        private static readonly string[] FinishedNames = { "Games", "Games (Adult)", "Games (Emulation)", "Games (Offline)" };

        // Fields an edits file may set. Categories is only allowed when undoing (backups).
        private static readonly string[] ListFields = { "Genres", "Developers", "Publishers", "Features", "Series", "Tags" };
        private static readonly string[] TextFields = { "Name", "SortingName", "Description", "Version" };
        private static readonly string[] NumberFields = { "CriticScore", "CommunityScore" };
        private static readonly string[] FieldOrder =
        {
            "Name", "SortingName", "Genres", "Developers", "Publishers", "Features", "Tags", "ReleaseDate",
            "Series", "CompletionStatus", "CriticScore", "CommunityScore", "Version", "Description", "Links", "Categories"
        };


        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly IPlayniteAPI api;
        private readonly string dataDir;

        public ClaudeEdits(IPlayniteAPI api, string pluginDataDir)
        {
            this.api = api;
            dataDir = Path.Combine(pluginDataDir, "claude-edits");
        }

        private string Title
        {
            get { return ToolkitPlugin.Title; }
        }

        private string SettingsFile
        {
            get { return Path.Combine(dataDir, "settings.json"); }
        }

        private string BackupDir
        {
            get { return Path.Combine(dataDir, "Backups"); }
        }

        private string LastBackupFile
        {
            get { return Path.Combine(dataDir, "last-backup.txt"); }
        }

        // ================================================================ settings

        private string LoadExportFolder()
        {
            try
            {
                if (File.Exists(SettingsFile))
                {
                    var folder = Util.Str(JToken.Parse(Util.ReadText(SettingsFile)), "ExportFolder");
                    if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    {
                        return folder;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read Claude edits settings");
            }

            return null;
        }

        /// <summary>The remembered exchange folder, or null when none was chosen yet.</summary>
        public string CurrentFolder()
        {
            return LoadExportFolder();
        }

        private void SaveExportFolder(string folder)
        {
            Directory.CreateDirectory(dataDir);
            var o = new JObject();
            o["ExportFolder"] = folder;
            Util.WriteText(SettingsFile, o.ToString(Formatting.Indented));
        }

        /// <summary>The remembered exchange folder, or asks for one.</summary>
        private string ExportFolder(bool forceAsk)
        {
            var folder = forceAsk ? null : LoadExportFolder();
            if (folder != null)
            {
                return folder;
            }

            Dlg.Say(api, "Choose the Export Folder",
                "Game exports for Claude are saved here, and Claude puts its edits files here.\n\n" +
                "Use a folder Claude can reach, and not one inside a public GitHub repo.");
            folder = api.Dialogs.SelectFolder();
            if (string.IsNullOrEmpty(folder))
            {
                return null;
            }

            SaveExportFolder(folder);
            return folder;
        }

        public void ChooseFolder()
        {
            var folder = ExportFolder(true);
            if (folder != null)
            {
                Dlg.Say(api, "Export Folder Set", "Exports for Claude will be saved in:\n" + folder);
            }
        }

        // ================================================================ auto-generated links

        private string DroppedFile
        {
            get { return Path.Combine(dataDir, "dropped-links.txt"); }
        }

        private const string DroppedHeader =
            "# Links that add-ons create by themselves. They are left out of exports for Claude.\r\n" +
            "# Applying edits replaces a game's links with Claude's list. \"Directory\" is never removed.\r\n";

        private const string OldDroppedHeader =
            "# Links that add-ons create by themselves. They are left out of exports for Claude, and removed\r\n" +
            "# when you apply edits. Every other link you have is kept, and \"Directory\" is never dropped.\r\n";

        private const string DroppedDefaults =
            DroppedHeader +
            "#   name: a link with exactly this name\r\n" +
            "#   url: a link whose address contains this\r\n" +
            "#   repeat: extra links with this name, after the first one\r\n" +
            "name: Community Hub\r\n" +
            "name: Discussions\r\n" +
            "name: Guides\r\n" +
            "name: News\r\n" +
            "name: Store Page\r\n" +
            "name: Achievements\r\n" +
            "url: pcgamingwiki.com/api/appid.php\r\n" +
            "url: /discussions/\r\n" +
            "url: store.steampowered.com/news/\r\n" +
            "url: steamcommunity.com/stats/\r\n" +
            "repeat: Official Store\r\n";

        private class Dropped
        {
            public HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Repeats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Urls = new List<string>();
        }

        private void MakeDroppedFile()
        {
            if (!File.Exists(DroppedFile))
            {
                Directory.CreateDirectory(dataDir);
                Util.WriteText(DroppedFile, DroppedDefaults);
                return;
            }

            var text = Util.ReadText(DroppedFile);
            if (text.Contains(OldDroppedHeader))
            {
                Util.WriteText(DroppedFile, text.Replace(OldDroppedHeader, DroppedHeader));
            }
        }

        private Dropped LoadDropped()
        {
            var text = DroppedDefaults;
            try
            {
                MakeDroppedFile();
                text = Util.ReadText(DroppedFile);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read dropped-links.txt");
            }

            var list = new Dropped();
            foreach (var line in text.Split('\n'))
            {
                var colon = line.IndexOf(':');
                if (colon < 0 || line.TrimStart().StartsWith("#"))
                {
                    continue;
                }

                var kind = line.Substring(0, colon).Trim().ToLowerInvariant();
                var value = line.Substring(colon + 1).Trim();
                if (value.Length == 0)
                {
                    continue;
                }

                if (kind == "name")
                {
                    list.Names.Add(value);
                }
                else if (kind == "url")
                {
                    list.Urls.Add(value);
                }
                else if (kind == "repeat")
                {
                    list.Repeats.Add(value);
                }
            }

            return list;
        }

        /// <summary>A small editor for the list of auto-generated links.</summary>
        public void EditDroppedLinks()
        {
            MakeDroppedFile();
            var box = Dlg.Field(new TextBox
            {
                Text = Util.ReadText(DroppedFile),
                AcceptsReturn = true,
                FontFamily = new FontFamily("Consolas"),
                VerticalContentAlignment = VerticalAlignment.Stretch,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            var save = new Button { Content = "Save", Tag = Look.Primary };
            var window = Dlg.Shell(api, "Edit Dropped Links", "One rule per line. Lines starting with # are notes.",
                box, null, cancel, save);
            window.Width = 640;
            window.Height = 500;
            save.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() == true)
            {
                Util.WriteText(DroppedFile, box.Text);
            }
        }

        /// <summary>Which of these links are auto-generated, one answer per link.</summary>
        private static List<bool> AutoLinks(List<JToken> links, Dropped dropped)
        {
            var result = new List<bool>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var link in links)
            {
                var name = (Util.Str(link, "Name") ?? string.Empty).Trim();
                var url = (Util.Str(link, "Url") ?? string.Empty).Trim();
                var repeated = dropped.Repeats.Contains(name) && !seen.Add(name);
                // the Directory link, files on this PC and the Toolkit's Steam Guides links always stay
                var keep = url.Length == 0 || IsLocalLink(url) || string.Equals(name, "Directory", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Steam Guides", StringComparison.OrdinalIgnoreCase);
                result.Add(!keep && (repeated || dropped.Names.Contains(name) ||
                    dropped.Urls.Any(u => url.IndexOf(u, StringComparison.OrdinalIgnoreCase) >= 0)));
            }

            return result;
        }

        private static JArray WithoutAutoLinks(JArray links, Dropped dropped)
        {
            var list = links.ToList();
            var auto = AutoLinks(list, dropped);
            return new JArray(list.Where((l, i) => !auto[i]).ToArray());
        }

        private class LinkRow
        {
            public string Kind; // Added, Changed, Removed or Kept
            public string Name;
            public string Detail;
        }

        private static string UrlKey(JToken link)
        {
            return (Util.Str(link, "Url") ?? string.Empty).Trim().TrimEnd('/').ToLowerInvariant();
        }

        private static string NameKey(JToken link)
        {
            return (Util.Str(link, "Name") ?? string.Empty).Trim().ToLowerInvariant();
        }

        /// <summary>
        /// Claude's list replaces the game's links. Only Directory, links to files on this PC and the Steam Guides
        /// link of a game kept as Steam Guides stay when the list leaves them out. Also says what changes.
        /// </summary>
        private static JArray ReplaceLinks(JArray old, JArray edit, bool keptGuides, List<LinkRow> rows)
        {
            var oldList = old.ToList();
            var result = edit.ToList();
            var urls = new HashSet<string>(edit.Select(UrlKey));
            var names = new HashSet<string>(edit.Select(NameKey));
            var after = -1; // where in the result the previous old link sits
            for (var i = 0; i < oldList.Count; i++)
            {
                var link = oldList[i];
                var url = UrlKey(link);
                var name = NameKey(link);
                var at = result.FindIndex(x => UrlKey(x) == url && NameKey(x) == name);
                if (at >= 0)
                {
                    after = at;
                    continue;
                }

                if (url.Length == 0)
                {
                    continue; // divider lines follow the new list
                }

                var shownName = Util.Str(link, "Name") ?? string.Empty;
                var shownUrl = Util.Str(link, "Url") ?? string.Empty;
                if (urls.Contains(url) || (name.Length > 0 && names.Contains(name)))
                {
                    continue; // a new name or a new address for the same link: listed as Changed below
                }

                var directory = string.Equals(name, "directory", StringComparison.Ordinal);
                if (!directory && !IsLocalLink(shownUrl.Trim()) && !(keptGuides && name.StartsWith("steam guides", StringComparison.Ordinal)))
                {
                    rows.Add(new LinkRow { Kind = "Removed", Name = shownName, Detail = shownUrl });
                    continue;
                }

                after = directory ? 0 : (after < 0 ? result.Count : Math.Min(after + 1, result.Count));
                result.Insert(after, link.DeepClone());
                rows.Add(new LinkRow { Kind = "Kept", Name = shownName, Detail = shownUrl });
            }

            foreach (var link in edit)
            {
                var url = UrlKey(link);
                var name = NameKey(link);
                if (url.Length == 0 || oldList.Any(x => UrlKey(x) == url && NameKey(x) == name))
                {
                    continue;
                }

                var was = oldList.FirstOrDefault(x => UrlKey(x) == url) ??
                    oldList.FirstOrDefault(x => name.Length > 0 && NameKey(x) == name && !urls.Contains(UrlKey(x)));
                rows.Add(new LinkRow
                {
                    Kind = was == null ? "Added" : "Changed",
                    Name = Util.Str(link, "Name") ?? string.Empty,
                    Detail = was == null ? Util.Str(link, "Url") :
                        UrlKey(was) == url ? "was named " + Util.Str(was, "Name") : Util.Str(link, "Url") + "  (was " + Util.Str(was, "Url") + ")"
                });
            }

            return new JArray(result.ToArray());
        }

        // ================================================================ last export and apply

        private static string NewestStamp(string folder, string pattern, string format, out string file)
        {
            file = null;
            var newest = DateTime.MinValue;
            try
            {
                if (folder == null || !Directory.Exists(folder))
                {
                    return "Never";
                }

                foreach (var path in Directory.GetFiles(folder, pattern))
                {
                    var match = Regex.Match(Path.GetFileName(path), @"\d{4}-\d{2}-\d{2} \d+");
                    DateTime when;
                    if (match.Success && DateTime.TryParseExact(match.Value, format, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out when) && when >= newest)
                    {
                        newest = when;
                        file = Path.GetFileName(path);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't look through " + folder);
            }

            return newest == DateTime.MinValue ? "Never" : newest.ToString(newest.Year == DateTime.Now.Year ? "MMM d" : "MMM d, yyyy");
        }

        /// <summary>When games were last exported, and how many the newest export holds (0 if unknown).</summary>
        public string LastExport(out int games)
        {
            string file;
            var when = NewestStamp(LoadExportFolder(), "export *.json", "yyyy-MM-dd HHmm", out file);
            games = 0;
            var count = Regex.Match(file ?? string.Empty, @"\((\d+) games?\)");
            if (count.Success)
            {
                int.TryParse(count.Groups[1].Value, out games);
            }

            return when;
        }

        public string LastApply()
        {
            string file;
            return NewestStamp(BackupDir, "backup *.json", "yyyy-MM-dd HHmmss", out file);
        }

        // ================================================================ helpers

        /// <summary>Name reduced to lowercase letters and digits, so store copies of the same game match
        /// ("Abandon Ship" = "Abandon Ship™", "9 Years of Shadows" = "9 years of shadows").</summary>
        private static string CopyKey(string name)
        {
            var s = (name ?? string.Empty).ToLowerInvariant();
            return Regex.Replace(s, @"[^\p{L}\p{N}]+", string.Empty);
        }

        // Set during an export: every game in the library grouped by CopyKey.
        private Dictionary<string, List<Game>> copyIndex;

        private List<Game> OtherCopies(Game g)
        {
            List<Game> list;
            var key = CopyKey(g.Name);
            if (copyIndex == null || key.Length == 0 || !copyIndex.TryGetValue(key, out list))
            {
                return new List<Game>();
            }

            return list.Where(x => x.Id != g.Id).ToList();
        }

        private static string NormalizeCategory(string name)
        {
            return Regex.Replace(name ?? string.Empty, @"^[^\p{L}\p{N}(]+", string.Empty).Trim();
        }

        private bool IsFinished(Game g)
        {
            foreach (var name in CategoryNames(g))
            {
                var n = NormalizeCategory(name);
                if (FinishedNames.Any(f => string.Equals(f, n, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsInReview(Game g)
        {
            return CategoryNames(g).Any(n => n == ReviewCategory);
        }

        private List<string> CategoryNames(Game g)
        {
            return NamesOf(api.Database.Categories, g.CategoryIds);
        }

        private static List<string> NamesOf<T>(IItemCollection<T> collection, List<Guid> ids) where T : DatabaseObject
        {
            var list = new List<string>();
            if (ids == null)
            {
                return list;
            }

            foreach (var id in ids)
            {
                var item = collection.Get(id);
                if (item != null && !string.IsNullOrEmpty(item.Name))
                {
                    list.Add(item.Name);
                }
            }

            return list;
        }

        private static JArray Arr(IEnumerable<string> items)
        {
            var a = new JArray();
            foreach (var s in items)
            {
                a.Add(s);
            }

            return a;
        }

        private static JArray SortedNames<T>(IItemCollection<T> collection) where T : DatabaseObject
        {
            return Arr(collection.Where(x => !string.IsNullOrWhiteSpace(x.Name)).Select(x => x.Name.Trim())
                .Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        }

        private static string DateText(ReleaseDate? date)
        {
            if (!date.HasValue)
            {
                return null;
            }

            var d = date.Value;
            var s = d.Year.ToString("0000");
            if (d.Month.HasValue)
            {
                s += "-" + d.Month.Value.ToString("00");
                if (d.Day.HasValue)
                {
                    s += "-" + d.Day.Value.ToString("00");
                }
            }

            return s;
        }

        private static bool TryParseDate(string text, out ReleaseDate? date)
        {
            date = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            var m = Regex.Match(text.Trim(), @"^(\d{4})(?:-(\d{1,2})(?:-(\d{1,2}))?)?$");
            if (!m.Success)
            {
                return false;
            }

            try
            {
                var y = int.Parse(m.Groups[1].Value);
                if (!m.Groups[2].Success)
                {
                    date = new ReleaseDate(y);
                }
                else if (!m.Groups[3].Success)
                {
                    date = new ReleaseDate(y, int.Parse(m.Groups[2].Value));
                }
                else
                {
                    date = new ReleaseDate(y, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static JArray LinksJson(IEnumerable<Link> links)
        {
            var a = new JArray();
            if (links == null)
            {
                return a;
            }

            foreach (var l in links)
            {
                var o = new JObject();
                o["Name"] = l.Name ?? string.Empty;
                o["Url"] = l.Url ?? string.Empty;
                a.Add(o);
            }

            return a;
        }

        private static bool IsLocalLink(string url)
        {
            return !string.IsNullOrWhiteSpace(url) && !Util.IsUrl(url);
        }

        private Dictionary<Guid, string> libraryNames;

        private string LibraryName(Guid pluginId)
        {
            if (pluginId == Guid.Empty)
            {
                return null;
            }

            if (libraryNames == null)
            {
                libraryNames = new Dictionary<Guid, string>();
                foreach (var p in api.Addons.Plugins)
                {
                    var lp = p as LibraryPlugin;
                    if (lp != null && !libraryNames.ContainsKey(lp.Id))
                    {
                        libraryNames[lp.Id] = lp.Name;
                    }
                }
            }

            string name;
            return libraryNames.TryGetValue(pluginId, out name) ? name : pluginId.ToString();
        }

        /// <summary>Current value of one editable field, as JSON (names for lists).</summary>
        private JToken CurrentValue(Game g, string field)
        {
            var db = api.Database;
            switch (field)
            {
                case "Name": return g.Name;
                case "SortingName": return g.SortingName;
                case "Description": return g.Description;
                case "Version": return g.Version;
                case "Genres": return Arr(NamesOf(db.Genres, g.GenreIds));
                case "Developers": return Arr(NamesOf(db.Companies, g.DeveloperIds));
                case "Publishers": return Arr(NamesOf(db.Companies, g.PublisherIds));
                case "Features": return Arr(NamesOf(db.Features, g.FeatureIds));
                case "Series": return Arr(NamesOf(db.Series, g.SeriesIds));
                case "Tags": return Arr(NamesOf(db.Tags, g.TagIds));
                case "Categories": return Arr(NamesOf(db.Categories, g.CategoryIds));
                case "ReleaseDate": return DateText(g.ReleaseDate);
                case "CriticScore": return g.CriticScore.HasValue ? (JToken)g.CriticScore.Value : JValue.CreateNull();
                case "CommunityScore": return g.CommunityScore.HasValue ? (JToken)g.CommunityScore.Value : JValue.CreateNull();
                case "Links": return LinksJson(g.Links);
                case "CompletionStatus":
                    var cs = g.CompletionStatusId == Guid.Empty ? null : db.CompletionStatuses.Get(g.CompletionStatusId);
                    return cs == null ? JValue.CreateNull() : (JToken)cs.Name;
            }

            return JValue.CreateNull();
        }

        private JObject GameJson(Game g)
        {
            var o = new JObject();
            o["Id"] = g.Id.ToString();
            o["Name"] = g.Name;
            o["SortingName"] = g.SortingName;
            o["Library"] = LibraryName(g.PluginId);
            o["StoreGameId"] = g.PluginId == Guid.Empty ? null : g.GameId;
            var src = g.SourceId == Guid.Empty ? null : api.Database.Sources.Get(g.SourceId);
            o["Source"] = src == null ? null : src.Name;
            o["Platforms"] = Arr(NamesOf(api.Database.Platforms, g.PlatformIds));
            o["Installed"] = g.IsInstalled;
            o["Finished"] = IsFinished(g);
            o["Categories"] = CurrentValue(g, "Categories");
            o["CompletionStatus"] = CurrentValue(g, "CompletionStatus");
            foreach (var f in new[] { "Genres", "Developers", "Publishers", "Features", "Tags", "ReleaseDate", "Series",
                                      "CriticScore", "CommunityScore", "Version", "Description", "Links" })
            {
                o[f] = CurrentValue(g, f);
            }

            // Other store copies of the same game (all of them are in this export's Games too).
            var copies = new JArray();
            foreach (var c in OtherCopies(g))
            {
                var co = new JObject();
                co["Id"] = c.Id.ToString();
                co["Name"] = c.Name;
                co["Library"] = LibraryName(c.PluginId);
                co["CompletionStatus"] = CurrentValue(c, "CompletionStatus");
                copies.Add(co);
            }

            o["OtherCopies"] = copies;
            return o;
        }

        // ================================================================ export

        public void ExportSelected(List<Game> games, Dictionary<Guid, string> reasons = null)
        {
            if (games == null || games.Count == 0)
            {
                return;
            }

            var edited = games.Where(IsEdited).ToList();
            if (edited.Count > 0)
            {
                var one = games.Count == 1;
                var text = one ? "This game is already tagged " + EditedTag + "." :
                    edited.Count.ToString("N0") + " of the " + games.Count.ToString("N0") + " selected games are already tagged " + EditedTag + ".";
                var choice = Dlg.Ask(api, "Already Edited", text, one ? new[] { "Cancel", "Export Anyway" } :
                    new[] { "Cancel", "Include Them", "Skip Them" });
                if (choice < 1)
                {
                    return;
                }

                if (choice == 2)
                {
                    games = games.Except(edited).ToList();
                    if (games.Count == 0)
                    {
                        Toast.Show(api, "No games left to export.");
                        return;
                    }
                }
            }

            Export(games, reasons);
        }

        private bool IsEdited(Game g)
        {
            return NamesOf(api.Database.Tags, g.TagIds).Contains(EditedTag, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The tag Claude's edits add to every game they change.</summary>
        private const string EditedTag = "[Claude Edit]";

        /// <summary>Set by the plugin: is this game kept as Steam Guides?</summary>
        public Func<Guid, bool> KeepsGuides;

        public int UnfinishedCount()
        {
            return api.Database.Games.ToList().Count(g => !AppUpdates.IsApp(g) && !IsFinished(g) && !IsInReview(g));
        }

        public void ExportUnfinished()
        {
            var all = api.Database.Games.ToList();
            var games = all.Where(g => !AppUpdates.IsApp(g)).ToList(); // app entries have their own tools
            var open = games.Where(g => !IsFinished(g) && !IsInReview(g)).ToList();
            var countBox = Dlg.Field(new TextBox { Text = "10", Width = 70 });
            var installedBox = new CheckBox { Content = "Installed Games Only", Margin = new Thickness(0, 12, 0, 0) };
            var hiddenBox = new CheckBox { Content = "Include Hidden Games", Margin = new Thickness(0, 8, 0, 0) };
            var editedBox = new CheckBox { Content = "Skip Games Already Edited", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
            var countRow = new DockPanel { LastChildFill = false };
            var label = Ui.Text("How Many Games");
            label.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(countBox, Dock.Right);
            countRow.Children.Add(label);
            countRow.Children.Add(countBox);
            var options = new StackPanel();
            options.Children.Add(countRow);
            options.Children.Add(installedBox);
            options.Children.Add(hiddenBox);
            options.Children.Add(editedBox);
            options.Children.Add(new TextBlock
            {
                Text = "Sorted by series, then name. The last series is finished, even if over the count.",
                FontSize = 12,
                Foreground = Tk.MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0)
            });

            var cancel = new Button { Content = "Cancel", IsCancel = true };
            var ok = new Button { Content = "Export", IsDefault = true, Tag = Look.Primary };
            var window = Dlg.Shell(api, "Export Unfinished Games",
                open.Count.ToString("N0") + " of " + games.Count.ToString("N0") + " games aren't finished or waiting for review.",
                Dlg.Tile(options, new Thickness(14)), null, cancel, ok);
            window.SizeToContent = SizeToContent.Height;
            window.Width = 470;
            window.ResizeMode = ResizeMode.NoResize;
            ok.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() != true)
            {
                return;
            }

            int count;
            if (!int.TryParse(countBox.Text.Trim(), out count) || count < 1)
            {
                Dlg.Say(api, "How Many Games?", "Enter a number of 1 or more.");
                return;
            }

            var installedOnly = installedBox.IsChecked == true;
            var includeHidden = hiddenBox.IsChecked == true;
            var skipEdited = editedBox.IsChecked == true;
            var pick = BySeries(open.Where(g => (!installedOnly || g.IsInstalled) && (includeHidden || !g.Hidden) &&
                (!skipEdited || !IsEdited(g))).ToList(), count);
            if (pick.Count == 0)
            {
                Toast.Show(api, "No games match.");
                return;
            }

            Export(pick);
        }

        /// <summary>
        /// The first games by series name (a game without a series counts under its own name), then by name.
        /// The last series is finished even when that goes over the count.
        /// </summary>
        private List<Game> BySeries(List<Game> games, int count)
        {
            var sorted = games.Select(g =>
            {
                var name = string.IsNullOrWhiteSpace(g.SortingName) ? (g.Name ?? string.Empty) : g.SortingName;
                var series = NamesOf(api.Database.Series, g.SeriesIds).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                return new { Game = g, Name = name, Series = series, Key = series ?? name };
            })
                .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Series == null ? 1 : 0)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var take = Math.Min(count, sorted.Count);
            while (take > 0 && take < sorted.Count && sorted[take - 1].Series != null &&
                string.Equals(sorted[take - 1].Series, sorted[take].Series, StringComparison.OrdinalIgnoreCase))
            {
                take++;
            }

            return sorted.Take(take).Select(x => x.Game).ToList();
        }

        private void Export(List<Game> games, Dictionary<Guid, string> reasons = null)
        {
            var folder = ExportFolder(false);
            if (folder == null)
            {
                return;
            }

            var db = api.Database;

            // Bring in the other store copies of every chosen game, so duplicates are edited together.
            copyIndex = new Dictionary<string, List<Game>>();
            foreach (var g in db.Games)
            {
                var key = CopyKey(g.Name);
                if (key.Length == 0)
                {
                    continue;
                }

                List<Game> list;
                if (!copyIndex.TryGetValue(key, out list))
                {
                    list = new List<Game>();
                    copyIndex[key] = list;
                }

                list.Add(g);
            }

            var chosenIds = new HashSet<Guid>(games.Select(g => g.Id));
            var extra = new List<Game>();
            foreach (var g in games)
            {
                foreach (var c in OtherCopies(g))
                {
                    if (chosenIds.Add(c.Id))
                    {
                        extra.Add(c);
                    }
                }
            }

            var chosenCount = games.Count;
            games = games.Concat(extra).ToList();

            var root = new JObject();
            root["Format"] = ExportFormat;
            root["Version"] = 1;
            root["Exported"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            root["ReviewCategory"] = ReviewCategory;

            var lib = new JObject();
            lib["Genres"] = SortedNames(db.Genres);
            lib["Features"] = SortedNames(db.Features);
            lib["Series"] = SortedNames(db.Series);
            lib["Tags"] = SortedNames(db.Tags);
            lib["Categories"] = SortedNames(db.Categories);
            lib["Platforms"] = SortedNames(db.Platforms);
            lib["Sources"] = SortedNames(db.Sources);
            lib["CompletionStatuses"] = SortedNames(db.CompletionStatuses);
            lib["Companies"] = SortedNames(db.Companies);
            root["Library"] = lib;

            var arr = new JArray();
            var dropped = LoadDropped();
            foreach (var g in games)
            {
                var o = GameJson(g);
                o["Links"] = WithoutAutoLinks((JArray)o["Links"], dropped);
                string why;
                if (reasons != null && reasons.TryGetValue(g.Id, out why))
                {
                    o["WhyExported"] = why;
                }

                arr.Add(o);
            }

            root["Games"] = arr;

            var baseName = "export " + DateTime.Now.ToString("yyyy-MM-dd HHmm") + " (" + games.Count + (games.Count == 1 ? " game)" : " games)");
            var target = Util.FreePath(folder, baseName, ".json");
            Util.WriteText(target, root.ToString(Formatting.Indented));
            copyIndex = null;

            try
            {
                Clipboard.SetText(Path.GetFileName(target));
            }
            catch
            {
            }

            Dlg.Say(api, "Export Saved",
                "Exported " + chosenCount + (chosenCount == 1 ? " game" : " games") +
                (extra.Count > 0 ? " plus " + extra.Count + (extra.Count == 1 ? " other store copy" : " other store copies") : string.Empty) +
                " to:\n" + target +
                "\n\nThe file name is on the clipboard; give it to Claude.");
        }

        // ================================================================ edits model

        private class FieldChange
        {
            public string Field;
            public JToken OldValue;
            public JToken NewValue;
            public bool Include = true;
            public List<string> NewNames = new List<string>();   // list items not in the library yet
            public List<LinkRow> Links;                          // what happens to each link (edits files)
        }

        private class GameChange
        {
            public Game Game;
            public string Note;
            public bool Include = true;
            public List<FieldChange> Fields = new List<FieldChange>();
            public List<string> Warnings = new List<string>();
        }

        private static bool SameJson(JToken a, JToken b)
        {
            return JToken.DeepEquals(Canon(a), Canon(b));
        }

        private static JToken Canon(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null)
            {
                return JValue.CreateNull();
            }

            if (t.Type == JTokenType.String && string.IsNullOrEmpty(t.ToString()))
            {
                return JValue.CreateNull();
            }

            if (t.Type == JTokenType.Array && !t.HasValues)
            {
                return JValue.CreateNull();
            }

            return t;
        }

        private List<string> LibraryNamesFor(string field)
        {
            var db = api.Database;
            IEnumerable<string> names;
            switch (field)
            {
                case "Genres": names = db.Genres.Select(x => x.Name); break;
                case "Developers":
                case "Publishers": names = db.Companies.Select(x => x.Name); break;
                case "Features": names = db.Features.Select(x => x.Name); break;
                case "Series": names = db.Series.Select(x => x.Name); break;
                case "Tags": names = db.Tags.Select(x => x.Name); break;
                case "Categories": names = db.Categories.Select(x => x.Name); break;
                default: names = new string[0]; break;
            }

            return names.Where(n => n != null).Select(n => n.Trim()).ToList();
        }

        /// <summary>Checks one field value from an edits file and returns it cleaned up, or null with an error.</summary>
        private JToken CleanValue(string field, JToken v, out string error)
        {
            error = null;
            if (v == null || v.Type == JTokenType.Null)
            {
                return JValue.CreateNull();
            }

            if (ListFields.Contains(field) || field == "Categories")
            {
                var names = Util.Names(v).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())
                    .Distinct(StringComparer.Ordinal).ToList();
                return Arr(names);
            }

            if (TextFields.Contains(field))
            {
                return v.ToString();
            }

            if (NumberFields.Contains(field))
            {
                double d;
                if (!double.TryParse(v.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                {
                    error = field + ": '" + v + "' isn't a number";
                    return null;
                }

                var n = (int)Math.Round(d);
                if (n < 0 || n > 100)
                {
                    error = field + ": " + n + " is outside 0-100";
                    return null;
                }

                return n;
            }

            if (field == "ReleaseDate")
            {
                ReleaseDate? date;
                if (!TryParseDate(v.ToString(), out date))
                {
                    error = "ReleaseDate: '" + v + "' should look like 2013, 2013-11 or 2013-11-08";
                    return null;
                }

                return DateText(date);
            }

            if (field == "CompletionStatus")
            {
                return v.ToString().Trim();
            }

            if (field == "Links")
            {
                var a = new JArray();
                foreach (var item in Util.Items(v))
                {
                    var o = new JObject();
                    o["Name"] = (Util.Str(item, "Name") ?? string.Empty).Trim();
                    o["Url"] = (Util.Str(item, "Url") ?? string.Empty).Trim();
                    a.Add(o);
                }

                return a;
            }

            error = "unknown field '" + field + "' (skipped)";
            return null;
        }

        /// <summary>Reads an edits (or backup) file into changes against the current library.</summary>
        private List<GameChange> ReadChanges(JToken root, bool allowCategories, List<string> problems)
        {
            var changes = new List<GameChange>();
            var libCache = new Dictionary<string, HashSet<string>>();
            foreach (var item in Util.Items(root["Games"]))
            {
                var idText = Util.Str(item, "Id");
                var nameText = Util.Str(item, "Name");
                Guid id;
                var g = Guid.TryParse(idText ?? string.Empty, out id) ? api.Database.Games.Get(id) : null;
                if (g == null)
                {
                    problems.Add((nameText ?? idText ?? "(no Id)") + ": not found in this library (skipped)");
                    continue;
                }

                var gc = new GameChange { Game = g, Note = Util.Str(item, "Note") };
                if (!string.IsNullOrEmpty(nameText) && !string.Equals(nameText.Trim(), (g.Name ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    gc.Warnings.Add("The edits file calls this game '" + nameText + "'. Check it's the right game.");
                }

                var set = item["Set"] as JObject;
                if (set == null)
                {
                    gc.Warnings.Add("No \"Set\" section; nothing to change.");
                    set = new JObject();
                }

                foreach (var prop in set.Properties())
                {
                    var field = prop.Name;
                    if (field == "Categories" && !allowCategories)
                    {
                        gc.Warnings.Add("Categories can't be set from an edits file (skipped).");
                        continue;
                    }

                    if (!FieldOrder.Contains(field))
                    {
                        gc.Warnings.Add("Unknown field '" + field + "' (skipped).");
                        continue;
                    }

                    string error;
                    var nv = CleanValue(field, prop.Value, out error);
                    if (error != null)
                    {
                        gc.Warnings.Add(error);
                        continue;
                    }

                    if (field == "CompletionStatus" && nv.Type != JTokenType.Null && FindStatus(nv.ToString()) == null)
                    {
                        gc.Warnings.Add("Completion status '" + nv + "' doesn't exist in your library (skipped).");
                        continue;
                    }

                    var ov = CurrentValue(g, field);
                    List<LinkRow> rows = null;

                    if (field == "Links" && nv is JArray)
                    {
                        if (!allowCategories)
                        {
                            // an edits file: its list replaces the game's links
                            rows = new List<LinkRow>();
                            nv = ReplaceLinks((JArray)ov, (JArray)nv, KeepsGuides != null && KeepsGuides(g.Id), rows);
                        }
                        else
                        {
                            // Undo: never drop the game's local file links (Directory, Maps, Walkthroughs...).
                            var newArr = (JArray)nv;
                            var newUrls = new HashSet<string>(newArr.Select(x => Util.Str(x, "Url") ?? string.Empty), StringComparer.OrdinalIgnoreCase);
                            foreach (var old in ((JArray)ov).ToList())
                            {
                                var url = Util.Str(old, "Url");
                                if (IsLocalLink(url) && !newUrls.Contains(url))
                                {
                                    newArr.Add(old.DeepClone());
                                }
                            }
                        }
                    }

                    if (SameJson(ov, nv))
                    {
                        continue;
                    }

                    var fc = new FieldChange { Field = field, OldValue = ov, NewValue = nv, Links = rows };
                    if (nv.Type == JTokenType.Array && (ListFields.Contains(field) || field == "Categories"))
                    {
                        HashSet<string> known;
                        if (!libCache.TryGetValue(field, out known))
                        {
                            known = new HashSet<string>(LibraryNamesFor(field), StringComparer.Ordinal);
                            libCache[field] = known;
                        }

                        foreach (var n in nv)
                        {
                            if (!known.Contains(n.ToString()))
                            {
                                fc.NewNames.Add(n.ToString());
                            }
                        }
                    }

                    gc.Fields.Add(fc);
                }

                gc.Fields = gc.Fields.OrderBy(f => Array.IndexOf(FieldOrder, f.Field)).ToList();
                if (gc.Fields.Count > 0 || gc.Warnings.Count > 0)
                {
                    changes.Add(gc);
                }
            }

            return changes;
        }

        // ================================================================ apply

        public void Apply()
        {
            var folder = LoadExportFolder();
            var file = folder == null
                ? api.Dialogs.SelectFile("Claude edits|*.json")
                : api.Dialogs.SelectFile("Claude edits|*.json", folder);
            if (string.IsNullOrEmpty(file))
            {
                return;
            }

            JToken root;
            try
            {
                root = JToken.Parse(Util.ReadText(file));
            }
            catch (Exception ex)
            {
                Dlg.Say(api, "Can't Read That File", "That file isn't valid JSON:\n" + ex.Message);
                return;
            }

            var format = Util.Str(root, "Format");
            if (format == ExportFormat)
            {
                Dlg.Say(api, "That's an Export File", "An export is what Claude reads. Pick the edits file Claude wrote.");
                return;
            }

            if (format != EditsFormat)
            {
                Dlg.Say(api, "Not an Edits File", "That isn't a Claude edits file (Format should be \"" + EditsFormat + "\").");
                return;
            }

            var problems = new List<string>();
            var changes = ReadChanges(root, false, problems);
            if (changes.Count(c => c.Fields.Count > 0) == 0)
            {
                var msg = "Nothing to change: every field in the edits file already matches.";
                if (problems.Count > 0)
                {
                    msg += "\n\n" + string.Join("\n", problems);
                }

                Dlg.Say(api, "Nothing to Change", msg);
                return;
            }

            bool addReview;
            if (!ShowPreview(Path.GetFileName(file), changes, problems, out addReview))
            {
                return;
            }

            var chosen = changes.Where(c => c.Include && c.Fields.Any(f => f.Include)).ToList();
            if (chosen.Count == 0)
            {
                return;
            }

            // Back up the current values of everything that's about to change.
            var backup = new JObject();
            backup["Format"] = BackupFormat;
            backup["Version"] = 1;
            backup["Applied"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            backup["EditsFile"] = file;
            var bGames = new JArray();
            foreach (var c in chosen)
            {
                var o = new JObject();
                o["Id"] = c.Game.Id.ToString();
                o["Name"] = c.Game.Name;
                var set = new JObject();
                foreach (var f in c.Fields.Where(x => x.Include))
                {
                    set[f.Field] = f.OldValue;
                }

                if (addReview)
                {
                    set["Categories"] = CurrentValue(c.Game, "Categories");
                }

                o["Set"] = set;
                bGames.Add(o);
            }

            backup["Games"] = bGames;
            Directory.CreateDirectory(BackupDir);
            var backupPath = Util.FreePath(BackupDir, "backup " + DateTime.Now.ToString("yyyy-MM-dd HHmmss"), ".json");
            Util.WriteText(backupPath, backup.ToString(Formatting.Indented));
            Util.WriteText(LastBackupFile, backupPath);

            var errors = new List<string>();
            var updated = new List<Guid>();

            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                using (api.Database.BufferedUpdate())
                {
                    foreach (var c in chosen)
                    {
                        try
                        {
                            var g = api.Database.Games.Get(c.Game.Id);
                            if (g == null)
                            {
                                errors.Add(c.Game.Name + ": removed from the library meanwhile");
                                continue;
                            }

                            foreach (var f in c.Fields.Where(x => x.Include))
                            {
                                SetField(g, f.Field, f.NewValue);
                            }

                            g.Modified = DateTime.Now;
                            api.Database.Games.Update(g);
                            updated.Add(g.Id);
                        }
                        catch (Exception ex)
                        {
                            logger.Error(ex, "Playnite Toolkit: applying Claude edits failed for " + c.Game.Name);
                            errors.Add(c.Game.Name + ": " + ex.Message);
                        }
                    }
                }
            }, new GlobalProgressOptions("Applying edits…", false));

            // The review category is added here, on the main window's thread and outside the
            // bulk update, so Playnite notices an emptied category is in use again and shows it.
            var missed = addReview ? AddReviewCategory(updated) : new List<string>();
            foreach (var name in missed)
            {
                errors.Add(name + ": edited, but couldn't be added to the review category");
            }

            var done = chosen.Count - (errors.Count - missed.Count);
            if (done > 0)
            {
                ActivityLog.Add(new ActivityLog.Entry
                {
                    Kind = ActivityLog.Metadata,
                    Topic = "claude",
                    Game = chosen.Count == 1 ? chosen[0].Game.Id : (Guid?)null,
                    Name = chosen.Count == 1 ? chosen[0].Game.Name : done.ToString("N0") + (done == 1 ? " game" : " games"),
                    Did = "Claude edits applied",
                    Undo = ActivityLog.UndoClaude,
                    Key = Path.GetFileName(backupPath)
                });
            }

            var summary = "Updated " + done + (done == 1 ? " game." : " games.");
            if (addReview)
            {
                summary += "\nThey're in the '" + ReviewCategory + "' category for you to check.";
            }

            summary += "\n\nBackup of the old values:\n" + backupPath + "\n(Undo Last Apply on the Metadata page puts them back.)";
            if (errors.Count > 0)
            {
                summary += "\n\nProblems:\n - " + string.Join("\n - ", errors);
                Dlg.Say(api, "Edits Applied, With Problems", summary);
                return;
            }

            Toast.Show(api, summary.Replace("\n\nBackup of the old values:\n" + backupPath + "\n", "\n\n"), Path.GetDirectoryName(backupPath));
        }

        // Puts the edited games in the review category, one normal update per game.
        // Returns the names of games that couldn't be added.
        private List<string> AddReviewCategory(List<Guid> gameIds)
        {
            var failed = new List<string>();
            var reviewId = Resolve(api.Database.Categories, new List<string> { ReviewCategory })[0];
            foreach (var gameId in gameIds)
            {
                var g = api.Database.Games.Get(gameId);
                if (g == null || (g.CategoryIds != null && g.CategoryIds.Contains(reviewId)))
                {
                    continue;
                }

                try
                {
                    var ids = g.CategoryIds == null ? new List<Guid>() : new List<Guid>(g.CategoryIds);
                    ids.Add(reviewId);
                    g.CategoryIds = ids;
                    api.Database.Games.Update(g);
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: couldn't add the review category to " + g.Name);
                    failed.Add(g.Name);
                }
            }

            return failed;
        }

        private void SetField(Game g, string field, JToken v)
        {
            var db = api.Database;
            var isNull = v == null || v.Type == JTokenType.Null;
            switch (field)
            {
                case "Name": g.Name = isNull ? g.Name : v.ToString(); break;
                case "SortingName": g.SortingName = isNull || v.ToString().Length == 0 ? null : v.ToString(); break;
                case "Description": g.Description = isNull || v.ToString().Length == 0 ? null : v.ToString(); break;
                case "Version": g.Version = isNull || v.ToString().Length == 0 ? null : v.ToString(); break;
                case "Genres": g.GenreIds = Resolve(db.Genres, Util.Names(v)); break;
                case "Developers": g.DeveloperIds = Resolve(db.Companies, Util.Names(v)); break;
                case "Publishers": g.PublisherIds = Resolve(db.Companies, Util.Names(v)); break;
                case "Features": g.FeatureIds = Resolve(db.Features, Util.Names(v)); break;
                case "Series": g.SeriesIds = Resolve(db.Series, Util.Names(v)); break;
                case "Tags": g.TagIds = Resolve(db.Tags, Util.Names(v)); break;
                case "Categories": g.CategoryIds = Resolve(db.Categories, Util.Names(v)); break;
                case "CompletionStatus":
                    var status = isNull ? null : FindStatus(v.ToString());
                    g.CompletionStatusId = status == null ? Guid.Empty : status.Id;
                    break;
                case "CriticScore": g.CriticScore = isNull ? (int?)null : v.Value<int>(); break;
                case "CommunityScore": g.CommunityScore = isNull ? (int?)null : v.Value<int>(); break;
                case "ReleaseDate":
                    ReleaseDate? date;
                    g.ReleaseDate = !isNull && TryParseDate(v.ToString(), out date) ? date : null;
                    break;
                case "Links":
                    var links = new ObservableCollection<Link>();
                    foreach (var item in Util.Items(v))
                    {
                        links.Add(new Link(Util.Str(item, "Name") ?? string.Empty, Util.Str(item, "Url") ?? string.Empty));
                    }

                    g.Links = links.Count == 0 ? null : links;
                    break;
            }
        }

        /// <summary>An existing completion status by name (never created: they're part of your setup).</summary>
        private CompletionStatus FindStatus(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            name = name.Trim();
            return api.Database.CompletionStatuses.FirstOrDefault(x => x.Name != null && string.Equals(x.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Names to ids, matching this library's items by name and creating missing ones (same as Import).</summary>
        private static List<Guid> Resolve<T>(IItemCollection<T> collection, List<string> names) where T : DatabaseObject, new()
        {
            var ids = new List<Guid>();
            foreach (var raw in names)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var name = raw.Trim();
                var item = collection.FirstOrDefault(x => x.Name != null && x.Name.Trim() == name);
                if (item == null)
                {
                    item = new T();
                    item.Name = name;
                    collection.Add(item);
                }

                if (!ids.Contains(item.Id))
                {
                    ids.Add(item.Id);
                }
            }

            return ids.Count == 0 ? null : ids;
        }

        // ================================================================ undo

        /// <summary>True when Undo would put back this backup now.</summary>
        public bool IsLastBackup(string name)
        {
            try
            {
                var path = File.Exists(LastBackupFile) ? Util.ReadText(LastBackupFile).Trim() : string.Empty;
                return path.Length > 0 && string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase) && File.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void Undo()
        {
            var path = File.Exists(LastBackupFile) ? Util.ReadText(LastBackupFile).Trim() : null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Dlg.Say(api, "Nothing to Undo", "There's no Claude edit to undo.\n\nOlder backups are in:\n" + BackupDir);
                return;
            }

            JToken root;
            try
            {
                root = JToken.Parse(Util.ReadText(path));
            }
            catch (Exception ex)
            {
                Dlg.Say(api, "Can't Read the Backup", ex.Message);
                return;
            }

            var count = Util.Items(root["Games"]).Count;
            var answer = Dlg.Ask(api, "Undo the Last Apply?",
                "Edits applied " + (Util.Str(root, "Applied") ?? "last time") + " to " + count +
                (count == 1 ? " game." : " games.") + "\n\nThis puts back the old values of every field that was changed, and the old categories. " +
                "Any changes you made to those fields since then are lost.", "Cancel", "Undo Edits");
            if (answer != 1)
            {
                return;
            }

            var problems = new List<string>();
            var changes = ReadChanges(root, true, problems);
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                using (api.Database.BufferedUpdate())
                {
                    foreach (var c in changes)
                    {
                        try
                        {
                            foreach (var f in c.Fields)
                            {
                                SetField(c.Game, f.Field, f.NewValue);
                            }

                            c.Game.Modified = DateTime.Now;
                            api.Database.Games.Update(c.Game);
                        }
                        catch (Exception ex)
                        {
                            problems.Add(c.Game.Name + ": " + ex.Message);
                        }
                    }
                }
            }, new GlobalProgressOptions("Undoing edits…", false));

            try
            {
                File.Move(path, Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + " (undone).json"));
                File.Delete(LastBackupFile);
            }
            catch
            {
            }

            ActivityLog.MarkUndone(ActivityLog.UndoClaude, Path.GetFileName(path));
            var msg = "Put back the old values for " + changes.Count + (changes.Count == 1 ? " game." : " games.");
            if (problems.Count > 0)
            {
                msg += "\n\nProblems:\n - " + string.Join("\n - ", problems);
                Dlg.Say(api, "Undone, With Problems", msg);
                return;
            }

            Toast.Show(api, msg);
        }

        // ================================================================ preview window

        private const string PreviewXaml = @"
<Grid xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
      xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"">
    <Grid.RowDefinitions>
        <RowDefinition Height=""Auto""/>
        <RowDefinition Height=""*""/>
        <RowDefinition Height=""Auto""/>
    </Grid.RowDefinitions>
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width=""300""/>
        <ColumnDefinition Width=""*""/>
    </Grid.ColumnDefinitions>

    <StackPanel Grid.ColumnSpan=""2"" Margin=""0,0,0,12"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtHeader"" FontSize=""17"" FontWeight=""SemiBold"" TextWrapping=""Wrap""/>
        <TextBlock x:Name=""txtProblems"" TextWrapping=""Wrap"" Foreground=""@WARN@"" Margin=""0,4,0,0""/>
    </StackPanel>

    <Border Grid.Row=""1"" Margin=""0,0,12,0"" Padding=""8"" CornerRadius=""10"" BorderThickness=""1"" Background=""@TILE@"" BorderBrush=""@TILEBORDER@"">
        <DockPanel>
            <StackPanel DockPanel.Dock=""Top"" Margin=""4,2,4,6"">
                <StackPanel Orientation=""Horizontal"">
                    <Button x:Name=""btnAll"" Content=""Select All"" Padding=""10,3"" Margin=""0,0,6,0""/>
                    <Button x:Name=""btnNone"" Content=""Deselect All"" Padding=""10,3""/>
                </StackPanel>
                <TextBlock x:Name=""txtCount"" Foreground=""@MUTED@"" FontSize=""12"" Margin=""0,6,0,0""/>
            </StackPanel>
            <ListBox x:Name=""lstGames"" ScrollViewer.HorizontalScrollBarVisibility=""Disabled""/>
        </DockPanel>
    </Border>

    <Border Grid.Row=""1"" Grid.Column=""1"" Padding=""14,10,6,10"" CornerRadius=""10"" BorderThickness=""1"" Background=""@TILE@"" BorderBrush=""@TILEBORDER@"">
        <ScrollViewer VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"">
            <StackPanel x:Name=""pnlDetail"" Margin=""0,0,8,0""/>
        </ScrollViewer>
    </Border>

    <DockPanel Grid.Row=""2"" Grid.ColumnSpan=""2"" Margin=""0,14,0,0"" LastChildFill=""False"">
        <CheckBox x:Name=""chkReview"" IsChecked=""True"" VerticalAlignment=""Center""/>
        <Button x:Name=""btnOk"" DockPanel.Dock=""Right"" Content=""Apply"" IsDefault=""True"" Padding=""16,6""/>
        <Button x:Name=""btnCancel"" DockPanel.Dock=""Right"" Content=""Cancel"" IsCancel=""True"" Padding=""16,6"" Margin=""0,0,8,0""/>
    </DockPanel>
</Grid>";

        private bool ShowPreview(string fileName, List<GameChange> changes, List<string> problems, out bool addReview)
        {
            addReview = false;
            var content = (FrameworkElement)XamlReader.Parse(Tk.Fill(PreviewXaml));
            Dlg.Dress(content);
            Dlg.Rows((ListBox)content.FindName("lstGames"));
            ((Button)content.FindName("btnOk")).Tag = Look.Primary;
            var opts = new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true };
            var window = api.Dialogs.CreateWindow(opts);
            Look.Apply(window);
            window.Title = "Apply Edits from Claude";
            window.Content = content;
            window.Width = 1180;
            window.Height = 760;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "apply-edits");
            window.Owner = Dlg.Front(api);
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var fieldCount = changes.Sum(c => c.Fields.Count);
            ((TextBlock)content.FindName("txtHeader")).Text = fileName + ": " + changes.Count + (changes.Count == 1 ? " game, " : " games, ") +
                fieldCount + (fieldCount == 1 ? " field to change" : " fields to change");
            var txtProblems = (TextBlock)content.FindName("txtProblems");
            if (problems.Count > 0)
            {
                txtProblems.Text = string.Join("\n", problems);
            }
            else
            {
                txtProblems.Visibility = Visibility.Collapsed;
            }

            ((CheckBox)content.FindName("chkReview")).Content = "Add the '" + ReviewCategory + "' Category to Updated Games";

            var list = (ListBox)content.FindName("lstGames");
            var detail = (StackPanel)content.FindName("pnlDetail");
            var boxes = new List<CheckBox>();
            foreach (var c in changes)
            {
                var gc = c;
                var label = gc.Game.Name + "  (" + gc.Fields.Count + ")";
                if (gc.Warnings.Count > 0)
                {
                    label += "  ⚠";
                }

                // Checkbox and name are separate, so clicking the name selects the game instead of unticking it.
                var cb = new CheckBox { IsChecked = gc.Fields.Count > 0, IsEnabled = gc.Fields.Count > 0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 2, 8, 2) };
                gc.Include = gc.Fields.Count > 0;
                cb.Checked += delegate { gc.Include = true; };
                cb.Unchecked += delegate { gc.Include = false; };
                boxes.Add(cb);
                var name = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                var row = new DockPanel { Background = Brushes.Transparent };
                row.Children.Add(cb);
                row.Children.Add(name);
                var lbi = new ListBoxItem { Content = row, Tag = gc };
                cb.Click += delegate { lbi.IsSelected = true; };
                list.Items.Add(lbi);
            }

            list.SelectionChanged += delegate
            {
                var lbi = list.SelectedItem as ListBoxItem;
                detail.Children.Clear();
                if (lbi != null)
                {
                    RenderDetail(detail, (GameChange)lbi.Tag);
                }
            };

            ListTools.Track(boxes, (TextBlock)content.FindName("txtCount"), (Button)content.FindName("btnOk"), "Apply");
            ((Button)content.FindName("btnAll")).Click += delegate { boxes.Where(b => b.IsEnabled).ToList().ForEach(b => b.IsChecked = true); };
            ((Button)content.FindName("btnNone")).Click += delegate { boxes.ForEach(b => b.IsChecked = false); };
            ((Button)content.FindName("btnOk")).Click += delegate { window.DialogResult = true; };

            if (list.Items.Count > 0)
            {
                list.SelectedIndex = 0;
            }

            var ok = window.ShowDialog() == true;
            addReview = Util.IsChecked(content, "chkReview");
            return ok;
        }

        private static TextBlock Text(string s, double size, bool bold, double opacity)
        {
            var t = new TextBlock { Text = s ?? string.Empty, TextWrapping = TextWrapping.Wrap, FontSize = size, Opacity = opacity };
            if (bold)
            {
                t.FontWeight = FontWeights.Bold;
            }

            t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return t;
        }

        private static TextBlock Warn(string s)
        {
            return new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Ui.Warn), Margin = new Thickness(0, 2, 0, 2) };
        }

        private static string Display(string field, JToken v)
        {
            if (v == null || v.Type == JTokenType.Null || (v.Type == JTokenType.String && v.ToString().Length == 0) ||
                (v.Type == JTokenType.Array && !v.HasValues))
            {
                return "(empty)";
            }

            if (field == "Links")
            {
                var lines = new List<string>();
                foreach (var l in v)
                {
                    var name = Util.Str(l, "Name") ?? string.Empty;
                    var url = Util.Str(l, "Url") ?? string.Empty;
                    lines.Add(name.Length == 0 && url.Length == 0 ? "──────" : name + "  →  " + url);
                }

                return string.Join("\n", lines);
            }

            if (v.Type == JTokenType.Array)
            {
                return string.Join(", ", v.Select(x => x.ToString()));
            }

            return v.ToString();
        }

        private void RenderDetail(StackPanel panel, GameChange gc)
        {
            panel.Children.Add(Text(gc.Game.Name, 18, true, 1));
            if (!string.IsNullOrWhiteSpace(gc.Note))
            {
                // Make Claude's note hard to miss: its own tinted box right under the title.
                var noteBox = new Border
                {
                    Background = Tk.TintBrush,
                    BorderBrush = Tk.AccentBrush,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 6, 0, 6)
                };
                var noteStack = new StackPanel();
                noteStack.Children.Add(Text("Claude's note", 12, true, 0.8));
                noteStack.Children.Add(Text(gc.Note, 13, false, 1));
                noteBox.Child = noteStack;
                panel.Children.Add(noteBox);
            }

            foreach (var w in gc.Warnings)
            {
                panel.Children.Add(Warn("⚠ " + w));
            }

            foreach (var f in gc.Fields)
            {
                var fc = f;
                var box = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 8), Margin = new Thickness(0, 6, 0, 0) };
                box.BorderBrush = Tk.TileBorderBrush;
                var sp = new StackPanel();
                var cb = new CheckBox { IsChecked = fc.Include, Margin = new Thickness(0, 0, 0, 4) };
                cb.Content = Text(fc.Field, 14, true, 1);
                cb.Checked += delegate { fc.Include = true; };
                cb.Unchecked += delegate { fc.Include = false; };
                sp.Children.Add(cb);

                var multi = fc.Field == "Description" || fc.Field == "Links";
                if (fc.Links != null)
                {
                    sp.Children.Add(LinkTable(fc.Links));
                }
                else if (multi)
                {
                    sp.Children.Add(Text("Old", 12, true, 0.6));
                    sp.Children.Add(Box(Display(fc.Field, fc.OldValue)));
                    sp.Children.Add(Text("New", 12, true, 0.6));
                    sp.Children.Add(Box(Display(fc.Field, fc.NewValue)));
                }
                else
                {
                    sp.Children.Add(Text("Old:  " + Display(fc.Field, fc.OldValue), 13, false, 0.6));
                    sp.Children.Add(Text("New:  " + Display(fc.Field, fc.NewValue), 13, false, 1));
                }

                if (fc.NewNames.Count > 0)
                {
                    sp.Children.Add(Warn("Not in your library yet (will be created): " + string.Join(", ", fc.NewNames)));
                }

                box.Child = sp;
                panel.Children.Add(box);
            }
        }

        private static FrameworkElement LinkTable(List<LinkRow> rows)
        {
            if (rows.Count == 0)
            {
                return Text("Only the order changes.", 13, false, 1);
            }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var order = new[] { "Added", "Changed", "Removed", "Kept" };
            var r = 0;
            foreach (var row in rows.OrderBy(x => Array.IndexOf(order, x.Kind)))
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var cells = new[] { Text(row.Kind, 12, true, 1), Text(row.Name, 12, false, 1), Text(row.Detail, 12, false, 1) };
                cells[0].Foreground = new SolidColorBrush(row.Kind == "Removed" ? Ui.Bad : row.Kind == "Changed" ? Ui.Warn : Ui.Good);
                cells[2].Foreground = Tk.MutedBrush;
                for (var c = 0; c < cells.Length; c++)
                {
                    cells[c].Margin = new Thickness(0, 2, 8, 2);
                    Grid.SetRow(cells[c], r);
                    Grid.SetColumn(cells[c], c);
                    grid.Children.Add(cells[c]);
                }

                r++;
            }

            return grid;
        }

        private static TextBox Box(string s)
        {
            var t = new TextBox
            {
                Text = s,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                MaxHeight = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 2, 0, 6)
            };
            return Dlg.Field(t);
        }
    }
}
