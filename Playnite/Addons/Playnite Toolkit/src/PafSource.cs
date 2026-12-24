using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>The source "paf:category/name": apps from PortableApps.com. Their installer is unpacked with 7-Zip, never run.</summary>
    internal partial class AppUpdates
    {
        private static string pafNotes; // the data folder
        private const string FromPaf = "paf";
        private const string PafMaker = "RARE IDEAS, LLC"; // PortableApps.com signs with this name

        /// <summary>The page in a "paf:" source, or null.</summary>
        private static string PafPage(string source)
        {
            return source != null && source.StartsWith("paf:", StringComparison.OrdinalIgnoreCase) ? PafFiles.Page(source.Substring(4)) : null;
        }

        private static PafFiles.Offer PafOffer(string page)
        {
            var text = PageText(PafFiles.Site + "apps/" + page);
            var offer = PafFiles.Find(text, page);
            if (offer == null)
            {
                try
                {
                    // for finding out how the site has changed
                    Util.WriteText(Path.Combine(pafNotes, "portableapps-page.html"), text);
                    Util.Log("PortableApps.com: no download recognized on " + page + ", " + text.Length + " characters; saved as portableapps-page.html");
                }
                catch (Exception)
                {
                }

                throw new InvalidOperationException("no download found on its PortableApps.com page");
            }

            return offer;
        }

        private static Release FromPortableApps(string source)
        {
            var page = PafPage(source);
            if (page == null)
            {
                throw new InvalidOperationException("a PortableApps.com source looks like internet/filezilla_portable");
            }

            return new Release { Version = PafOffer(page).Version, Page = PafFiles.Site + "apps/" + page };
        }

        /// <summary>The page of a PortableApps.com app the user has: from its links, else from its own files. Null = unknown.</summary>
        private static string PafPageOf(Game game, string folder)
        {
            var links = game.Links == null ? new List<string>() : game.Links.Select(l => l.Url).ToList();
            var note = Path.Combine(folder, "App", "AppInfo", "appinfo.ini");
            links.Add(File.Exists(note) ? Regex.Match(File.ReadAllText(note), @"(?mi)^\s*Homepage\s*=\s*(\S+)").Groups[1].Value : null);
            return links.Where(IsPortableAppsPage).Select(PafFiles.Page).FirstOrDefault(p => p != null);
        }

        /// <summary>The download as a release file. Its name goes without ".exe": it isn't a program to keep, but an archive.</summary>
        private static Newtonsoft.Json.Linq.JObject PafAsset(PafFiles.Offer offer)
        {
            var file = OneFile(Regex.Replace(offer.File, @"\.exe$", string.Empty, RegexOptions.IgnoreCase));
            file["browser_download_url"] = offer.Address;
            return file;
        }

        /// <summary>The file itself, when the site puts a page in between that starts the download.</summary>
        private static string PafAddress(string address, string page)
        {
            for (var i = 0; i < 3; i++)
            {
                var next = PafStep(address, page);
                if (next == address)
                {
                    return address;
                }

                address = next;
            }

            throw new InvalidOperationException("PortableApps.com answered with a page instead of the file. Try again later.");
        }

        private static string PafStep(string address, string page)
        {
            var request = GitHubRequest(address);
            request.Referer = PafFiles.Site + "apps/" + page; // the site only answers downloads that come from its own page, as these do
            using (var response = (System.Net.HttpWebResponse)request.GetResponse())
            {
                if (!(response.ContentType ?? string.Empty).StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                {
                    request.Abort(); // it is the file; it is fetched in the normal way
                    return address;
                }

                using (var reader = new StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8))
                {
                    var next = PafFiles.Next(reader.ReadToEnd(), address);
                    if (next == null)
                    {
                        throw new InvalidOperationException("PortableApps.com answered with a page instead of the file. Try again later.");
                    }

                    return next;
                }
            }
        }

        /// <summary>Sets an app over to PortableApps.com. What the old source found is looked up again there.</summary>
        private void UsePaf(Game game, string page)
        {
            SetSource(game.Id, "paf:" + page);
            var app = Apps(Load()).First(a => a.Id == game.Id);
            var update = Compare(app, FromPortableApps(app.Source));
            if (update != null)
            {
                var state = Load();
                var fresh = Fresh(state, new List<Found> { update });
                state.Pending.RemoveAll(p => p.Id == game.Id);
                state.Pending.AddRange(fresh);
                Save(state);
            }
        }

        private static string DownloadPaf(string address, string page, string folder, CancellationToken cancel, Action<long, long> step)
        {
            var file = DownloadAddress(PafAddress(address, page), folder, cancel, step, PafFiles.Site + "apps/" + page);
            var maker = IsSigned(file) ? SignedBy(file) : null;
            if (!string.Equals(maker, PafMaker, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The download isn't signed by PortableApps.com, so it wasn't used.");
            }

            var archive = Path.Combine(folder, "app.paf");
            File.Delete(archive);
            File.Move(file, archive);
            return archive;
        }

        /// <summary>Unpacks a download for one app. Of a PortableApps.com one only what belongs in the app's folder is left.</summary>
        private string UnpackFor(Game game, string file, string temp, CancellationToken cancel)
        {
            if (file.EndsWith(KitEnding, StringComparison.OrdinalIgnoreCase))
            {
                var place = Path.Combine(temp, "files");
                Directory.CreateDirectory(place);
                RunKit(file, place, KitOf(SourceOf(game)), cancel);
                return place;
            }

            var folder = Unpack(file, temp, cancel);
            if (file.EndsWith(".paf", StringComparison.OrdinalIgnoreCase))
            {
                var home = PortableAppsFolder(game);
                if (home == null)
                {
                    throw new PortableFiles.LayoutException("The app in this folder isn't from PortableApps.com.");
                }

                PafFiles.Clean(folder, home);
            }

            return folder;
        }

        /// <summary>What differs in the parts every version replaces isn't the user's, also when it is a settings file.</summary>
        private static void NotYours(string origin, List<PortableFiles.Learned> learned)
        {
            foreach (var item in learned.Where(l => origin == FromPaf && PafFiles.IsProgramPart(l.Rel)))
            {
                item.Ticked = false;
            }
        }
    }
}
