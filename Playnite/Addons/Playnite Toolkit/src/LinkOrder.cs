using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Puts a Steam Guides link into a game's links without moving any other link. Order of the groups,
    /// one blank entry between them: Directory; store; IGDB / Official Site; Co-Optimus, GOGDB,
    /// PCGamingWiki, SteamDB; wiki and Steam Guides (alphabetical); mods; maps and walkthroughs.
    /// </summary>
    internal static class LinkOrder
    {
        private const int Community = 5;
        private const int Mods = 6;

        private static readonly string[] ModNames = { "CurseForge", "GitHub (Mods)", "Nexus Mods", "Mod.io", "Steam Workshop", "The Gibberlings 3" };

        private static bool IsBlank(Link link)
        {
            return string.IsNullOrWhiteSpace(link.Name) && string.IsNullOrWhiteSpace(link.Url);
        }

        private static int Group(Link link)
        {
            var name = (link.Name ?? string.Empty).Trim();
            var url = (link.Url ?? string.Empty).Trim();
            if (IsBlank(link))
            {
                return 0;
            }

            if (url.Length > 0 && !Regex.IsMatch(url, "^https?://", RegexOptions.IgnoreCase))
            {
                return name.Equals("Directory", StringComparison.OrdinalIgnoreCase) ? 1 : 7;
            }

            if (ModNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return Mods;
            }

            var wiki = name.IndexOf("wiki", StringComparison.OrdinalIgnoreCase) >= 0 &&
                !name.Equals("PCGamingWiki", StringComparison.OrdinalIgnoreCase);
            if (wiki || name.Equals("Fandom", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("MapGenie", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Steam Guides", StringComparison.OrdinalIgnoreCase) ||
                url.IndexOf(".fandom.com", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return Community;
            }

            return 4; // stores and information sites: all come before the wiki group
        }

        public static List<Link> Insert(IEnumerable<Link> existing, Link added)
        {
            var links = existing == null ? new List<Link>() : existing.ToList();
            var first = links.FindIndex(l => Group(l) == Community);
            if (first >= 0)
            {
                // join the wiki group, by name
                var at = first;
                while (at < links.Count && Group(links[at]) == Community &&
                    string.Compare((links[at].Name ?? string.Empty).Trim(), added.Name, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    at++;
                }

                links.Insert(at, added);
                return links;
            }

            // a new group of its own, ahead of mods and walkthroughs
            var next = links.FindIndex(l => Group(l) >= Mods);
            var head = next < 0 ? links.ToList() : links.Take(next).ToList();
            var tail = next < 0 ? new List<Link>() : links.Skip(next).ToList();
            while (head.Count > 0 && IsBlank(head[head.Count - 1]))
            {
                head.RemoveAt(head.Count - 1);
            }

            if (head.Count > 0)
            {
                head.Add(new Link(string.Empty, string.Empty));
            }

            head.Add(added);
            if (tail.Count > 0)
            {
                head.Add(new Link(string.Empty, string.Empty));
            }

            head.AddRange(tail);
            return head;
        }
    }
}
