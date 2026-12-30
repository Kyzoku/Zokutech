using System;
using System.IO;
using System.Linq;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Portable apps whose files the user moved, usually into Data behind a starter or wrapper, and versions that are already there.</summary>
    internal partial class AppUpdates
    {
        /// <summary>True when the saved folder can still be updated: it is there, belongs to the app and doesn't have the wrapper in it.</summary>
        internal static bool FolderFits(string root, string folder)
        {
            return root != null && !string.IsNullOrEmpty(folder) && Directory.Exists(folder) && PortableFiles.Inside(folder, root) &&
                   !(PortableFiles.Inside(root, folder) && PortableFiles.HasWrapper(root));
        }

        /// <summary>FolderFits, after following the app's files to where they are now. The setup is saved when that worked.</summary>
        private bool FollowFolder(Game game, string root, PortableSetup setup)
        {
            if (FolderFits(root, setup.Folder))
            {
                return true;
            }

            try
            {
                var before = setup.Folder;
                if (root == null || !PortableFiles.FollowMove(setup, root))
                {
                    return false;
                }

                SavePortable(game.Id, setup);
                Util.Log("Portable setup: the files of " + game.Name + " moved from " + before + " to " + setup.Folder + ", so updates follow them");
                return true;
            }
            catch (Exception ex)
            {
                Util.Log("Portable setup: couldn't look for the moved files of " + game.Name + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>What still counts of a setup whose files are somewhere else now: where they come from, not which ones they were.</summary>
        internal static PortableSetup WithoutFolder(PortableSetup setup)
        {
            return new PortableSetup
            {
                From = setup.From, Address = setup.Address, Asset = setup.Asset, Pick = setup.Pick,
                RenameFrom = setup.RenameFrom, RenameTo = setup.RenameTo, SaveAs = setup.SaveAs,
                ForceClose = setup.ForceClose, CloseIdle = setup.CloseIdle, Built = setup.Built, Version = setup.Version
            };
        }

        /// <summary>
        /// True when the app's program already is the version that is waiting as an update; the entry then gets it. Only when
        /// the program says exactly that number and the entry has a lower one.
        /// </summary>
        private bool AlreadyThere(Game game)
        {
            var found = Load().Pending.FirstOrDefault(p => p.Id == game.Id);
            if (found == null)
            {
                return false;
            }

            var program = ReadProgram(game, found.OldVersion, found.NewVersion);
            if (program == null || !IsWaitingVersion(program.Raw, found.OldVersion, found.NewVersion))
            {
                return false;
            }

            Util.Log(game.Name + " is already " + found.NewVersion + " (" + program.File + "), so only its entry was behind");
            WriteVersion(found, "Already updated");
            return true;
        }

        internal static bool IsWaitingVersion(string raw, string oldVersion, string newVersion)
        {
            return Numbers(raw).Count > 1 && CompareNumbers(raw, Bare(newVersion)) == 0 && CompareNumbers(Bare(oldVersion), Bare(newVersion)) < 0;
        }
    }
}
