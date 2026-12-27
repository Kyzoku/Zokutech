using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PlayniteToolkit
{
    /// <summary>
    /// Screenshots that players posted on Steam. There is no official way to ask for them, so this reads the
    /// game's community page; if Steam changes that page, this source finds nothing until it is fixed here.
    /// </summary>
    internal static class CommunityShots
    {
        /// <summary>One page (from 1) of a game's best rated screenshots. Empty when there are none.</summary>
        public static Task<List<RemoteImage>> Page(string appId, int page)
        {
            return Task.Run(() => Parse(Fetch(long.Parse(appId).ToString(System.Globalization.CultureInfo.InvariantCulture), page)));
        }

        private static string Fetch(string appId, int page)
        {
            var request = (HttpWebRequest)WebRequest.Create("https://steamcommunity.com/app/" + appId + "/screenshots/?p=" + page + "&browsefilter=toprated");
            request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) PlayniteToolkit";
            request.Timeout = 20000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            // answers Steam's age and mature content questions for this one game, as for the Steam Guides
            request.Headers[HttpRequestHeader.Cookie] = "wants_mature_content_apps=" + appId +
                "; wants_mature_content=1; birthtime=0; lastagecheckage=1-0-1970; Steam_Language=english";
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                var html = reader.ReadToEnd();
                var found = Parse(html).Count;
                Util.Log("Steam Community: page " + page + " of app " + appId + " has " + found + " screenshots");
                if (found == 0 && html.Contains("You must be logged in to view this Community Hub"))
                {
                    throw new Exception("Steam only shows this game's screenshots after signing in.");
                }

                if (found == 0 && html.Contains("CONTENT YOU HAVE ASKED NOT TO SEE"))
                {
                    throw new Exception("Steam hides this game's screenshots behind its content warning.");
                }

                return html;
            }
        }

        /// <summary>The screenshots named in a community page. Without its size part an address gives the original picture.</summary>
        public static List<RemoteImage> Parse(string html)
        {
            return Regex.Matches(html ?? string.Empty, @"https://images\.steamusercontent\.com/ugc/\d+/[0-9A-Fa-f]+/")
                .Cast<Match>().Select(m => m.Value).Distinct()
                .Select(u => new RemoteImage { Full = u, Thumb = u + "?imw=450&imh=450&ima=fit&impolicy=Letterbox&letterbox=false" })
                .ToList();
        }
    }
}
