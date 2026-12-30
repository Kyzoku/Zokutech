using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Giving a portable app's program another name: the file itself, and what in Playnite points to it.</summary>
    internal partial class AppUpdates
    {
        private static bool SamePath(string a, string b)
        {
            return a != null && b != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The entry's actions that open this file.</summary>
        private List<GameAction> ActionsOn(Game game, string file)
        {
            var found = new List<GameAction>();
            foreach (var action in game.GameActions == null ? new List<GameAction>() : game.GameActions.Where(a => a != null && a.Type == GameActionType.File).ToList())
            {
                try
                {
                    if (SamePath(ActionFile(game, action), file) && action.Path.EndsWith(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(action);
                    }
                }
                catch (Exception)
                {
                    // a path that can't be read isn't this file
                }
            }

            return found;
        }

        private bool IsInstalledFile(Game game, string file)
        {
            string chosen;
            return LoadInstalled().Files.TryGetValue(game.Id, out chosen) && !string.IsNullOrEmpty(chosen) && Path.IsPathRooted(chosen) && SamePath(chosen, file);
        }

        /// <summary>
        /// A typed program name, checked: gets ".exe" when it has none. Null with a problem when it can't be used.
        /// Taken: the other files that are in the folder or come with the download, without the program itself.
        /// </summary>
        internal static string CheckName(string typed, IEnumerable<string> taken, out string problem)
        {
            problem = null;
            var name = (typed ?? string.Empty).Trim();
            if (name.Length > 0 && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                name += ".exe";
            }

            if (name.Length < 5 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
            {
                problem = "A file name can't be empty or have any of these in it: \\ / : * ? \" < > |";
                return null;
            }

            if (taken.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                problem = "Another file of the app is already called " + name + ".";
                return null;
            }

            return name;
        }

        /// <summary>Asks before a program gets a really different name. True to go on.</summary>
        private bool AskRename(Game game, string root, string folder, string file, string name, bool hasConfig)
        {
            var now = Path.GetFileName(file);
            var config = hasConfig ? "\nIt comes with " + now + ".config, which only works with the old name, so it may not start properly." : string.Empty;
            var wrappers = Wrappers(root, folder);
            if (Starters.All(wrappers) && !wrappers.All(w => Starters.Follows(w, file, name)))
            {
                return Dlg.Ask(api, "Your Starter May Not Find " + name, "A starter opens the program in Data with its own name.\nGive the starter the name " + name + " too, and check its menu if it has one. The Toolkit doesn't change it." + config,
                    "Rename Anyway", "Cancel") == 0;
            }

            if (wrappers.Count > 0 && !Starters.All(wrappers))
            {
                return Dlg.Ask(api, "Your Wrapper Opens " + now, "After renaming it to " + name + ", the wrapper can't start the app until you change it to the new name.\nThe Toolkit never changes a wrapper." + config,
                    "Rename Anyway", "Cancel") == 0;
            }

            var also = new List<string>();
            var actions = ActionsOn(game, file);
            if (actions.Count > 0)
            {
                also.Add(actions.Any(a => a.IsPlayAction) ? "Play action" : "action");
            }

            if (IsInstalledFile(game, file))
            {
                also.Add("Installed File");
            }

            return Dlg.Ask(api, "Rename " + now + " to " + name + "?", "The Toolkit renames it in the app's folder and at every update." +
                (also.Count == 0 ? string.Empty : "\nAlso changed: the entry's " + string.Join(" and ", also.ToArray()) + ".") + config, "Cancel", "Rename") == 1;
        }

        /// <summary>Points the entry's actions, its installed file and a restart at the new name. The file has been renamed already.</summary>
        private void FollowRename(Game game, string root, string file, string name)
        {
            var target = Path.Combine(Path.GetDirectoryName(file), name);
            var entry = api.Database.Games.Get(game.Id);
            var actions = entry == null ? new List<GameAction>() : ActionsOn(entry, file);
            foreach (var action in actions)
            {
                action.Path = action.Path.Substring(0, action.Path.Length - Path.GetFileName(file).Length) + name;
            }

            if (actions.Count > 0)
            {
                api.Database.Games.Update(entry);
            }

            if (IsInstalledFile(game, file))
            {
                var state = LoadInstalled();
                state.Files[game.Id] = target;
                SaveInstalled(state);
            }

            List<WasRunning> closed;
            if (closedApps.TryGetValue(root, out closed))
            {
                foreach (var one in closed.Where(c => SamePath(c.File, file)))
                {
                    one.File = target;
                }
            }

            Util.Log("Program renamed: " + game.Name + ", " + Path.GetFileName(file) + " -> " + name + ", " + actions.Count + " action(s) changed");
        }
    }
}
