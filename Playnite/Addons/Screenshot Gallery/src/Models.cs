using System;
using System.Collections.Generic;

namespace ScreenshotGallery
{
    /// <summary>Which copy of an image is wanted (see ScreenshotService.GetLocalImageAsync).</summary>
    public enum ImageKind
    {
        Thumb,
        Display,
        Full
    }

    /// <summary>One screenshot. Full/Thumb are URLs (http/https) or local file paths.</summary>
    public class Shot
    {
        public string Source { get; set; }
        public string Full { get; set; }
        public string Thumb { get; set; }

        public Shot()
        {
        }

        public Shot(string source, string full, string thumb)
        {
            Source = source;
            Full = full;
            Thumb = string.IsNullOrEmpty(thumb) ? full : thumb;
        }

        public bool IsRemote
        {
            get
            {
                return Full != null &&
                    (Full.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     Full.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    /// <summary>What we found for a game, saved to disk so we don't ask the web every time.</summary>
    public class CacheEntry
    {
        public DateTime Fetched { get; set; }
        public string Source { get; set; }
        public List<Shot> Shots { get; set; }

        /// <summary>A source had a temporary error during this lookup, so it gets re-checked sooner.</summary>
        public bool Incomplete { get; set; }

        /// <summary>Not saved. True when the lookup couldn't reach the sites and found nothing.</summary>
        [Playnite.SDK.Data.DontSerialize]
        public bool Failed { get; set; }

        public CacheEntry()
        {
            Shots = new List<Shot>();
        }
    }

    /// <summary>Per-game manual choices made from the right-click menu.</summary>
    public class GameOverride
    {
        public string SteamAppId { get; set; }
        public string GogId { get; set; }
        public string SearchName { get; set; }
        public bool Excluded { get; set; }

        /// <summary>Don't compare release years when matching this game by name.</summary>
        public bool IgnoreYear { get; set; }

        /// <summary>Sources not to use for this game (e.g. "rawg" after it matched the wrong game).</summary>
        public List<string> BlockedSources { get; set; }

        public bool IsBlocked(string sourceKey)
        {
            return BlockedSources != null && BlockedSources.Contains(sourceKey);
        }

        public bool IsEmpty
        {
            get
            {
                return string.IsNullOrEmpty(SteamAppId) && string.IsNullOrEmpty(GogId) &&
                    string.IsNullOrEmpty(SearchName) && !Excluded && !IgnoreYear &&
                    (BlockedSources == null || BlockedSources.Count == 0);
            }
        }
    }

    public class OverrideStore
    {
        public Dictionary<Guid, GameOverride> Games { get; set; }

        public OverrideStore()
        {
            Games = new Dictionary<Guid, GameOverride>();
        }
    }
}
