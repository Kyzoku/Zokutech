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

            api.Dialogs.ShowMessage(
                "Choose the folder where game exports for Claude are saved and where Claude puts its edits files.\n\n" +
                "Use a folder Claude can reach, and not one inside a public GitHub repo.", Title);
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
                api.Dialogs.ShowMessage("Exports for Claude will be saved in:\n" + folder, Title);
            }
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

        public void ExportSelected(List<Game> games)
        {
            if (games == null || games.Count == 0)
            {
                return;
            }

            Export(games);
        }

        private const string UnfinishedXaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
            Margin=""20"" MinWidth=""420"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Export unfinished games for Claude"" FontSize=""16"" FontWeight=""Bold"" Margin=""0,0,0,10""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtInfo"" TextWrapping=""Wrap"" MaxWidth=""420"" Margin=""0,0,0,12""/>
    <StackPanel Orientation=""Horizontal"" Margin=""0,3"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""How many games:"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
        <TextBox x:Name=""txtCount"" Width=""60"" Text=""10""/>
    </StackPanel>
    <CheckBox x:Name=""chkInstalled"" Margin=""0,8,0,3"" Content=""Installed games only""/>
    <CheckBox x:Name=""chkHidden"" Margin=""0,3"" Content=""Include hidden games""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Opacity=""0.7"" TextWrapping=""Wrap"" MaxWidth=""420"" Margin=""0,8,0,0""
               Text=""Games are taken in alphabetical order (by sorting name). Games already in a finished Games category or in the review category are skipped, and so are app entries.""/>
    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,20,0,0"">
        <Button x:Name=""btnOk"" Content=""Export"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
</StackPanel>";

        public int UnfinishedCount()
        {
            return api.Database.Games.ToList().Count(g => !AppUpdates.IsApp(g) && !IsFinished(g) && !IsInReview(g));
        }

        public void ExportUnfinished()
        {
            var all = api.Database.Games.ToList();
            var games = all.Where(g => !AppUpdates.IsApp(g)).ToList(); // app entries have their own tools
            var open = games.Where(g => !IsFinished(g) && !IsInReview(g)).ToList();
            var content = Util.ShowXamlDialog(api, Title, UnfinishedXaml, c =>
            {
                ((TextBlock)c.FindName("txtInfo")).Text = open.Count + " of " + games.Count + " games aren't finished or waiting for review yet.";
            });
            if (content == null)
            {
                return;
            }

            int count;
            if (!int.TryParse(((TextBox)content.FindName("txtCount")).Text.Trim(), out count) || count < 1)
            {
                api.Dialogs.ShowErrorMessage("Enter how many games to export (a number of 1 or more).", Title);
                return;
            }

            var installedOnly = Util.IsChecked(content, "chkInstalled");
            var includeHidden = Util.IsChecked(content, "chkHidden");
            var pick = open.Where(g => (!installedOnly || g.IsInstalled) && (includeHidden || !g.Hidden))
                .OrderBy(g => string.IsNullOrWhiteSpace(g.SortingName) ? g.Name : g.SortingName, StringComparer.OrdinalIgnoreCase)
                .Take(count).ToList();
            if (pick.Count == 0)
            {
                Toast.Show(api, "No games match.");
                return;
            }

            Export(pick);
        }

        private void Export(List<Game> games)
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
            foreach (var g in games)
            {
                arr.Add(GameJson(g));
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

            api.Dialogs.ShowMessage(
                "Exported " + chosenCount + (chosenCount == 1 ? " game" : " games") +
                (extra.Count > 0 ? " plus " + extra.Count + (extra.Count == 1 ? " other store copy" : " other store copies") : string.Empty) +
                " to:\n" + target +
                "\n\nThe file name is on the clipboard; give it to Claude.", Title);
        }

        // ================================================================ edits model

        private class FieldChange
        {
            public string Field;
            public JToken OldValue;
            public JToken NewValue;
            public bool Include = true;
            public List<string> NewNames = new List<string>();   // list items not in the library yet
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

                    if (field == "Links" && nv is JArray)
                    {
                        // Never drop the game's local file links (Directory, Maps, Walkthroughs...).
                        var newArr = (JArray)nv;
                        var newUrls = new HashSet<string>(newArr.Select(x => Util.Str(x, "Url") ?? string.Empty), StringComparer.OrdinalIgnoreCase);
                        foreach (var old in ((JArray)ov).ToList())
                        {
                            var url = Util.Str(old, "Url");
                            if (IsLocalLink(url) && !newUrls.Contains(url))
                            {
                                var keep = (JObject)old.DeepClone();
                                if (string.Equals(Util.Str(old, "Name"), "Directory", StringComparison.OrdinalIgnoreCase))
                                {
                                    newArr.Insert(0, keep);
                                }
                                else
                                {
                                    newArr.Add(keep);
                                }

                                gc.Warnings.Add("Kept the local link '" + Util.Str(old, "Name") + "' that the edit left out.");
                            }
                        }
                    }

                    if (SameJson(ov, nv))
                    {
                        continue;
                    }

                    var fc = new FieldChange { Field = field, OldValue = ov, NewValue = nv };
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
                api.Dialogs.ShowErrorMessage("That file isn't valid JSON:\n" + ex.Message, Title);
                return;
            }

            var format = Util.Str(root, "Format");
            if (format == ExportFormat)
            {
                api.Dialogs.ShowErrorMessage("That's an export file (what Claude reads). Pick the edits file Claude wrote.", Title);
                return;
            }

            if (format != EditsFormat)
            {
                api.Dialogs.ShowErrorMessage("That isn't a Claude edits file (Format should be \"" + EditsFormat + "\").", Title);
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

                api.Dialogs.ShowMessage(msg, Title);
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
            var summary = "Updated " + done + (done == 1 ? " game." : " games.");
            if (addReview)
            {
                summary += "\nThey're in the '" + ReviewCategory + "' category for you to check.";
            }

            summary += "\n\nBackup of the old values:\n" + backupPath + "\n(Extensions → Playnite Toolkit → Undo Last Claude Edits puts them back.)";
            if (errors.Count > 0)
            {
                summary += "\n\nProblems:\n - " + string.Join("\n - ", errors);
                api.Dialogs.ShowMessage(summary, Title);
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

        public void Undo()
        {
            var path = File.Exists(LastBackupFile) ? Util.ReadText(LastBackupFile).Trim() : null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                api.Dialogs.ShowMessage("There's no Claude edit to undo.\n\nOlder backups are in:\n" + BackupDir, Title);
                return;
            }

            JToken root;
            try
            {
                root = JToken.Parse(Util.ReadText(path));
            }
            catch (Exception ex)
            {
                api.Dialogs.ShowErrorMessage("Couldn't read the backup:\n" + ex.Message, Title);
                return;
            }

            var count = Util.Items(root["Games"]).Count;
            var answer = api.Dialogs.ShowMessage(
                "Undo the Claude edits applied " + (Util.Str(root, "Applied") ?? "last time") + " to " + count +
                (count == 1 ? " game?" : " games?") + "\n\nThis puts back the old values of every field that was changed, and the old categories. " +
                "Any changes you made to those fields since then are lost.",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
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

            var msg = "Put back the old values for " + changes.Count + (changes.Count == 1 ? " game." : " games.");
            if (problems.Count > 0)
            {
                msg += "\n\nProblems:\n - " + string.Join("\n - ", problems);
                api.Dialogs.ShowMessage(msg, Title);
                return;
            }

            Toast.Show(api, msg);
        }

        // ================================================================ preview window

        private const string PreviewXaml = @"
<Grid xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
      xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""14"">
    <Grid.RowDefinitions>
        <RowDefinition Height=""Auto""/>
        <RowDefinition Height=""*""/>
        <RowDefinition Height=""Auto""/>
    </Grid.RowDefinitions>
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width=""300""/>
        <ColumnDefinition Width=""*""/>
    </Grid.ColumnDefinitions>

    <StackPanel Grid.ColumnSpan=""2"" Margin=""0,0,0,10"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtHeader"" FontSize=""16"" FontWeight=""Bold""/>
        <TextBlock x:Name=""txtProblems"" TextWrapping=""Wrap"" Foreground=""Orange"" Margin=""0,4,0,0""/>
    </StackPanel>

    <DockPanel Grid.Row=""1"" Margin=""0,0,12,0"">
        <StackPanel DockPanel.Dock=""Top"" Orientation=""Horizontal"" Margin=""0,0,0,6"">
            <Button x:Name=""btnAll"" Content=""Select All"" Padding=""8,2"" Margin=""0,0,6,0""/>
            <Button x:Name=""btnNone"" Content=""Deselect All"" Padding=""8,2"" Margin=""0,0,10,0""/>
            <TextBlock x:Name=""txtCount"" Foreground=""{DynamicResource TextBrush}"" Opacity=""0.8"" VerticalAlignment=""Center""/>
        </StackPanel>
        <ListBox x:Name=""lstGames"" ScrollViewer.HorizontalScrollBarVisibility=""Disabled""/>
    </DockPanel>

    <ScrollViewer Grid.Row=""1"" Grid.Column=""1"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"">
        <StackPanel x:Name=""pnlDetail"" Margin=""0,0,8,0""/>
    </ScrollViewer>

    <DockPanel Grid.Row=""2"" Grid.ColumnSpan=""2"" Margin=""0,12,0,0"" LastChildFill=""False"">
        <CheckBox x:Name=""chkReview"" IsChecked=""True"" VerticalAlignment=""Center""/>
        <Button x:Name=""btnCancel"" DockPanel.Dock=""Right"" Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
        <Button x:Name=""btnOk"" DockPanel.Dock=""Right"" Content=""Apply"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
    </DockPanel>
</Grid>";

        private bool ShowPreview(string fileName, List<GameChange> changes, List<string> problems, out bool addReview)
        {
            addReview = false;
            var content = (FrameworkElement)XamlReader.Parse(PreviewXaml);
            var opts = new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true };
            var window = api.Dialogs.CreateWindow(opts);
            Look.Apply(window);
            window.Title = Title + " - Apply edits";
            window.Content = content;
            window.Width = 1180;
            window.Height = 760;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "apply-edits");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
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

            ((CheckBox)content.FindName("chkReview")).Content = "Add the '" + ReviewCategory + "' category to updated games";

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
                name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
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
            return new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Orange, Margin = new Thickness(0, 2, 0, 2) };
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
                    Background = new SolidColorBrush(Color.FromArgb(0x33, 0x4A, 0x90, 0xD9)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, 0x4A, 0x90, 0xD9)),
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
                box.SetResourceReference(Border.BorderBrushProperty, "NormalBorderBrush");
                var sp = new StackPanel();
                var cb = new CheckBox { IsChecked = fc.Include, Margin = new Thickness(0, 0, 0, 4) };
                cb.Content = Text(fc.Field, 14, true, 1);
                cb.Checked += delegate { fc.Include = true; };
                cb.Unchecked += delegate { fc.Include = false; };
                sp.Children.Add(cb);

                var multi = fc.Field == "Description" || fc.Field == "Links";
                if (multi)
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
            return t;
        }
    }
}
