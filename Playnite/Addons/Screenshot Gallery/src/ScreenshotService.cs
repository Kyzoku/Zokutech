using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Playnite.SDK;
using Playnite.SDK.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;

namespace ScreenshotGallery
{
    /// <summary>Finds screenshots, keeps the per-game cache, and downloads images to disk.</summary>
    public class ScreenshotService
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        private readonly ScreenshotGalleryPlugin plugin;
        private readonly string cacheDir;
        private readonly string imageDir;
        private readonly string overridesPath;
        private readonly object sync = new object();
        private readonly Dictionary<Guid, CacheEntry> memory = new Dictionary<Guid, CacheEntry>();
        private readonly Dictionary<Guid, Task<CacheEntry>> running = new Dictionary<Guid, Task<CacheEntry>>();
        private readonly Dictionary<string, Task<string>> downloads = new Dictionary<string, Task<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly SemaphoreSlim downloadGate = new SemaphoreSlim(4);
        private OverrideStore overrides;
        private readonly Dictionary<Guid, List<string>> lastLogs = new Dictionary<Guid, List<string>>();

        public ScreenshotService(ScreenshotGalleryPlugin plugin)
        {
            this.plugin = plugin;
            var data = plugin.GetPluginUserDataPath();
            cacheDir = Path.Combine(data, "cache");
            imageDir = Path.Combine(data, "images");
            overridesPath = Path.Combine(data, "overrides.json");
            Directory.CreateDirectory(cacheDir);
            Directory.CreateDirectory(imageDir);
            LoadOverrides();
        }

        public string ImageDirectory
        {
            get { return imageDir; }
        }

        private GallerySettings Settings
        {
            get { return plugin.SettingsVm.Settings; }
        }

        // ------------------------------------------------------------ cache

        public CacheEntry GetCached(Game game)
        {
            if (game == null)
            {
                return null;
            }

            lock (sync)
            {
                CacheEntry e;
                if (memory.TryGetValue(game.Id, out e))
                {
                    return e;
                }
            }

            var path = CachePath(game.Id);
            CacheEntry loaded = null;
            if (File.Exists(path))
            {
                try
                {
                    loaded = Serialization.FromJsonFile<CacheEntry>(path);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "ScreenshotGallery: unreadable cache file " + path);
                }
            }

            if (loaded != null)
            {
                if (loaded.Shots == null)
                {
                    loaded.Shots = new List<Shot>();
                }

                lock (sync)
                {
                    memory[game.Id] = loaded;
                }
            }

            return loaded;
        }

        public bool IsStale(CacheEntry entry)
        {
            if (entry == null)
            {
                return true;
            }

            if (entry.Failed)
            {
                return true;
            }

            var days = entry.Shots.Count > 0 ? Settings.RefreshDays : Settings.EmptyRetryDays;
            if (entry.Incomplete)
            {
                days = Math.Min(days, 1); // a source had a hiccup last time: give it another go tomorrow
            }

            return entry.Fetched < DateTime.Now.AddDays(-days);
        }

        /// <summary>Runs the source chain for a game. Calls for the same game while one is running share the result.</summary>
        public Task<CacheEntry> FetchAsync(Game game, CancellationToken ct)
        {
            lock (sync)
            {
                Task<CacheEntry> t;
                if (running.TryGetValue(game.Id, out t))
                {
                    return t;
                }

                t = Task.Run(() => FetchCoreAsync(game, ct));
                running[game.Id] = t;
                t.ContinueWith(done =>
                {
                    lock (sync)
                    {
                        running.Remove(game.Id);
                    }
                });
                return t;
            }
        }

        private async Task<CacheEntry> FetchCoreAsync(Game game, CancellationToken ct)
        {
            var settings = Settings;
            var ov = GetOverride(game.Id);
            var ctx = new SourceContext
            {
                Game = game,
                Override = ov,
                Settings = settings,
                Token = ct,
                ExpandVariables = delegate(Game g, string s) { return plugin.PlayniteApi.ExpandGameVariables(g, s); }
            };

            var entry = new CacheEntry { Fetched = DateTime.Now };
            if (ov != null && ov.Excluded)
            {
                lock (sync)
                {
                    lastLogs[game.Id] = new List<string> { "Screenshots are turned off for this game (right-click menu)." };
                }

                return entry;
            }

            if (!settings.Sources.Any(x => x.Enabled))
            {
                ctx.Note("No sources are ticked in the add-on's settings.");
            }

            // Stop once we have this many (combine mode: never stop early).
            var enough = settings.CombineSources ? int.MaxValue : Math.Max(1, settings.MinShots);
            var failures = 0;
            var sourceNames = new List<string>();
            var hashes = new Dictionary<string, ulong?>(StringComparer.Ordinal);

            foreach (var item in settings.Sources.Where(s => s.Enabled).ToList())
            {
                ct.ThrowIfCancellationRequested();
                var source = CreateSource(item.Key);
                if (source == null)
                {
                    continue;
                }

                if (ov != null && ov.IsBlocked(item.Key))
                {
                    ctx.Note(source.Name + ": not used for this game (blocked from the right-click menu)");
                    continue;
                }

                List<Shot> shots = null;
                try
                {
                    shots = await source.GetAsync(ctx).ConfigureAwait(false);
                }
                catch (OperationCanceledException ex)
                {
                    if (ct.IsCancellationRequested)
                    {
                        throw;
                    }

                    // HttpClient reports its own timeout as a cancellation: that's a temporary failure, not "no screenshots".
                    failures++;
                    ctx.Note(source.Name + ": timed out (will try again)");
                    logger.Warn(ex, "ScreenshotGallery: " + source.Name + " timed out for " + game.Name);
                }
                catch (Exception ex)
                {
                    failures++;
                    ctx.Note(source.Name + ": temporary error, " + ex.Message + " (will try again)");
                    logger.Warn(ex, "ScreenshotGallery: " + source.Name + " failed for " + game.Name);
                }

                if (shots != null && shots.Count > 0)
                {
                    var added = 0;
                    if (entry.Shots.Count == 0)
                    {
                        entry.Shots.AddRange(shots);
                        added = shots.Count;
                    }
                    else
                    {
                        // Second (or later) source: skip pictures we already have from an earlier source.
                        foreach (var shot in shots)
                        {
                            if (!await IsDuplicateAsync(game.Id, shot, entry.Shots, hashes).ConfigureAwait(false))
                            {
                                entry.Shots.Add(shot);
                                added++;
                            }
                        }
                    }

                    if (added > 0)
                    {
                        sourceNames.Add(source.Name);
                    }

                    if (added < shots.Count)
                    {
                        ctx.Note(source.Name + ": skipped " + (shots.Count - added) + " that were copies of ones already found");
                    }
                }

                if (entry.Shots.Count >= enough)
                {
                    if (!settings.CombineSources && settings.Sources.Where(x => x.Enabled).Last() != item)
                    {
                        ctx.Note("Stopped here: " + entry.Shots.Count + " is enough (the setting is " + enough + ")");
                    }

                    break;
                }
            }

            if (settings.MaxShots > 0 && entry.Shots.Count > settings.MaxShots)
            {
                entry.Shots = entry.Shots.Take(settings.MaxShots).ToList();
            }

            entry.Source = string.Join(" + ", sourceNames);
            entry.Incomplete = failures > 0;
            lock (sync)
            {
                lastLogs[game.Id] = new List<string>(ctx.Log);
            }

            // A site had a hiccup and we found nothing: don't remember "no screenshots" - try again next time.
            if (entry.Shots.Count == 0 && failures > 0)
            {
                var previous = GetCached(game);
                if (previous != null && previous.Shots.Count > 0)
                {
                    return previous;
                }

                entry.Failed = true;
                return entry;
            }

            Save(game.Id, entry);
            return entry;
        }

        // ------------------------------------------------------------ duplicate detection

        private async Task<bool> IsDuplicateAsync(Guid gameId, Shot candidate, List<Shot> existing, Dictionary<string, ulong?> hashes)
        {
            if (existing.Any(e => string.Equals(e.Full, candidate.Full, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            var mine = await GetHashAsync(gameId, candidate, hashes).ConfigureAwait(false);
            if (mine == null)
            {
                return false;
            }

            foreach (var e in existing)
            {
                var other = await GetHashAsync(gameId, e, hashes).ConfigureAwait(false);
                if (other != null && BitCount(mine.Value ^ other.Value) <= 6)
                {
                    return true;
                }
            }

            return false;
        }

        private async Task<ulong?> GetHashAsync(Guid gameId, Shot shot, Dictionary<string, ulong?> hashes)
        {
            ulong? h;
            if (hashes.TryGetValue(shot.Thumb ?? shot.Full, out h))
            {
                return h;
            }

            var path = await GetLocalImageAsync(gameId, shot.Thumb ?? shot.Full, ImageKind.Thumb).ConfigureAwait(false);
            h = path == null ? null : DifferenceHash(path);
            hashes[shot.Thumb ?? shot.Full] = h;
            return h;
        }

        /// <summary>
        /// 64-bit "difference hash": shrink to 9x8 greyscale and record whether each pixel is brighter than its
        /// right-hand neighbour. The same picture at a different size or compression gives (nearly) the same hash.
        /// </summary>
        private static ulong? DifferenceHash(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile;
                    bmp.DecodePixelWidth = 9;
                    bmp.DecodePixelHeight = 8;
                    bmp.StreamSource = fs;
                    bmp.EndInit();

                    var gray = new System.Windows.Media.Imaging.FormatConvertedBitmap(bmp, System.Windows.Media.PixelFormats.Gray8, null, 0);
                    if (gray.PixelWidth != 9 || gray.PixelHeight != 8)
                    {
                        return null;
                    }

                    var px = new byte[9 * 8];
                    gray.CopyPixels(px, 9, 0);
                    ulong hash = 0;
                    var bit = 0;
                    for (var y = 0; y < 8; y++)
                    {
                        for (var x = 0; x < 8; x++)
                        {
                            if (px[y * 9 + x] > px[y * 9 + x + 1])
                            {
                                hash |= 1UL << bit;
                            }

                            bit++;
                        }
                    }

                    return hash;
                }
            }
            catch
            {
                return null;
            }
        }

        private static int BitCount(ulong v)
        {
            var c = 0;
            while (v != 0)
            {
                v &= v - 1;
                c++;
            }

            return c;
        }

        /// <summary>"Steam" -> "steam" etc. (the names shown on screenshots back to setting keys).</summary>
        public static string KeyForSourceName(string name)
        {
            foreach (var key in GallerySettings.AllSourceKeys)
            {
                var s = CreateSource(key);
                if (s != null && s.Name == name)
                {
                    return key;
                }
            }

            return null;
        }

        public static string NameForKey(string key)
        {
            var s = CreateSource(key);
            return s == null ? key : s.Name;
        }

        private static IShotSource CreateSource(string key)
        {
            switch (key)
            {
                case "steam": return new SteamSource();
                case "gog": return new GogSource();
                case "igdb": return new IgdbSource();
                case "rawg": return new RawgSource();
                case "local": return new LocalSource();
                default: return null;
            }
        }

        private void Save(Guid gameId, CacheEntry entry)
        {
            lock (sync)
            {
                memory[gameId] = entry;
            }

            try
            {
                File.WriteAllText(CachePath(gameId), Serialization.ToJson(entry, true));
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: could not save cache");
            }
        }

        public void ClearGame(Guid gameId)
        {
            lock (sync)
            {
                memory.Remove(gameId);
            }

            try
            {
                var path = CachePath(gameId);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                var dir = Path.Combine(imageDir, gameId.ToString());
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: could not clear cache for " + gameId);
            }
        }

        /// <summary>Forget the remembered results (in memory) so new settings take effect. Files stay.</summary>
        public void ForgetMemory()
        {
            lock (sync)
            {
                memory.Clear();
            }
        }

        /// <summary>Deletes every cached list and downloaded image (manual IDs and settings stay).</summary>
        public void ClearAll()
        {
            ForgetMemory();
            try
            {
                foreach (var f in Directory.GetFiles(cacheDir, "*.json"))
                {
                    File.Delete(f);
                }

                foreach (var d in Directory.GetDirectories(imageDir))
                {
                    Directory.Delete(d, true);
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: could not clear the cache");
            }

            Task.Run(() => CountCacheSize());
        }

        /// <summary>(games with cached screenshots, bytes used on disk)</summary>
        public Tuple<int, long> GetCacheStats()
        {
            var games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long bytes = 0;
            foreach (var f in Directory.GetFiles(cacheDir, "*.json"))
            {
                games.Add(Path.GetFileNameWithoutExtension(f));
                bytes += new FileInfo(f).Length;
            }

            foreach (var d in Directory.GetDirectories(imageDir))
            {
                games.Add(Path.GetFileName(d));
                foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories))
                {
                    bytes += new FileInfo(f).Length;
                }
            }

            return Tuple.Create(games.Count, bytes);
        }

        /// <summary>Removes cache, images and manual IDs for games that are no longer in the library.</summary>
        public int RemoveOrphans(HashSet<Guid> libraryIds)
        {
            var removed = new HashSet<Guid>();
            try
            {
                foreach (var f in Directory.GetFiles(cacheDir, "*.json"))
                {
                    Guid id;
                    if (Guid.TryParse(Path.GetFileNameWithoutExtension(f), out id) && !libraryIds.Contains(id))
                    {
                        removed.Add(id);
                    }
                }

                foreach (var d in Directory.GetDirectories(imageDir))
                {
                    Guid id;
                    if (Guid.TryParse(Path.GetFileName(d), out id) && !libraryIds.Contains(id))
                    {
                        removed.Add(id);
                    }
                }

                List<Guid> overrideIds;
                lock (sync)
                {
                    overrideIds = overrides.Games.Keys.Where(id => !libraryIds.Contains(id)).ToList();
                }

                foreach (var id in overrideIds)
                {
                    removed.Add(id);
                }

                foreach (var id in removed)
                {
                    ForgetGame(id);
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: orphan cleanup failed");
            }

            return removed.Count;
        }

        /// <summary>Everything we know about a game, gone (used when it's removed from the library).</summary>
        public void ForgetGame(Guid gameId)
        {
            ClearGame(gameId);
            bool hadOverride;
            lock (sync)
            {
                hadOverride = overrides.Games.ContainsKey(gameId);
            }

            if (hadOverride)
            {
                UpdateOverride(gameId, o =>
                {
                    o.SteamAppId = null;
                    o.GogId = null;
                    o.SearchName = null;
                    o.Excluded = false;
                });
            }
        }

        private string CachePath(Guid gameId)
        {
            return Path.Combine(cacheDir, gameId + ".json");
        }

        // ------------------------------------------------------------ images

        /// <summary>Returns a local file path for the image, downloading it first if it's a URL. Null if it fails.</summary>
        /// <summary>
        /// Returns a local file for the image, downloading it first if it's a URL. Null if that fails.
        ///  - Thumb:   shrunk to 400 px wide and re-saved as JPEG (thumbnail strip, duplicate checks)
        ///  - Display: shrunk to 1600 px wide and re-saved as JPEG (the panel; looks the same at that size)
        ///  - Full:    the original file, only used by the full-size viewer
        /// Local-folder images are used where they are, never copied.
        /// </summary>
        public Task<string> GetLocalImageAsync(Guid gameId, string url, ImageKind kind)
        {
            if (string.IsNullOrEmpty(url))
            {
                return Task.FromResult<string>(null);
            }

            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(File.Exists(url) ? url : null);
            }

            var path = ImagePath(gameId, url, kind);
            if (File.Exists(path))
            {
                Touch(path);
                return Task.FromResult(path);
            }

            lock (sync)
            {
                Task<string> t;
                if (downloads.TryGetValue(path, out t))
                {
                    return t;
                }

                // Downloads aren't tied to one viewer: a finished image is still worth keeping.
                t = Task.Run(() => DownloadAsync(url, path, kind));
                downloads[path] = t;
                t.ContinueWith(done =>
                {
                    lock (sync)
                    {
                        downloads.Remove(path);
                    }
                });
                return t;
            }
        }

        private string ImagePath(Guid gameId, string url, ImageKind kind)
        {
            string suffix;
            switch (kind)
            {
                case ImageKind.Thumb:
                    suffix = "_t.jpg";
                    break;
                case ImageKind.Display:
                    suffix = "_d.jpg";
                    break;
                default:
                    var ext = ".jpg";
                    try
                    {
                        var e = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
                        if (e == ".png" || e == ".jpeg" || e == ".gif" || e == ".bmp" || e == ".webp")
                        {
                            ext = e;
                        }
                    }
                    catch
                    {
                    }

                    suffix = "_f" + ext;
                    break;
            }

            return Path.Combine(imageDir, gameId.ToString(), Net.Hash(url) + suffix);
        }

        private async Task<string> DownloadAsync(string url, string path, ImageKind kind)
        {
            await downloadGate.WaitAsync().ConfigureAwait(false);
            var temp = path + ".src";
            try
            {
                // A display copy can be made from the full-size file if we already have it.
                string source = null;
                if (kind != ImageKind.Full)
                {
                    var full = Path.Combine(Path.GetDirectoryName(path), Path.GetFileName(path).Substring(0, 40));
                    foreach (var ext in new[] { "_f.jpg", "_f.jpeg", "_f.png", "_f.bmp", "_f.gif", "_f.webp" })
                    {
                        if (File.Exists(full + ext))
                        {
                            source = full + ext;
                            break;
                        }
                    }
                }

                if (source == null)
                {
                    if (!await Net.DownloadFileAsync(url, temp, CancellationToken.None).ConfigureAwait(false))
                    {
                        return null;
                    }

                    source = temp;
                }

                if (kind == ImageKind.Full)
                {
                    File.Move(temp, path);
                }
                else
                {
                    var maxWidth = kind == ImageKind.Thumb ? 400 : 1600;
                    var quality = kind == ImageKind.Thumb ? 85 : 90;
                    if (!Shrink(source, path, maxWidth, quality))
                    {
                        File.Copy(source, path, true); // couldn't re-save it (odd format): keep the original
                    }
                }

                AddToCacheSize(new FileInfo(path).Length);
                return path;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: download failed " + url);
                return null;
            }
            finally
            {
                try
                {
                    if (File.Exists(temp))
                    {
                        File.Delete(temp);
                    }
                }
                catch
                {
                }

                downloadGate.Release();
            }
        }

        /// <summary>
        /// Re-saves an image as a JPEG no wider than maxWidth. Returns false if it couldn't, or if the result
        /// wouldn't be smaller than the original (then the original is kept as it is - no quality lost for nothing).
        /// </summary>
        private static bool Shrink(string src, string dst, int maxWidth, int quality)
        {
            var part = dst + ".part";
            try
            {
                BitmapSource frame;
                using (var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    frame = BitmapFrame.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                }

                BitmapSource output = frame;
                if (frame.PixelWidth > maxWidth)
                {
                    var scale = (double)maxWidth / frame.PixelWidth;
                    output = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
                }

                // JPEG has no transparency: put see-through images on black, like the viewer shows them.
                if (output.Format != PixelFormats.Bgr24 && output.Format != PixelFormats.Bgr32 && output.Format != PixelFormats.Gray8)
                {
                    output = new FormatConvertedBitmap(output, PixelFormats.Bgr24, null, 0);
                }

                var encoder = new JpegBitmapEncoder { QualityLevel = quality };
                encoder.Frames.Add(BitmapFrame.Create(output));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                using (var outFs = File.Create(part))
                {
                    encoder.Save(outFs);
                }

                if (frame.PixelWidth <= maxWidth && new FileInfo(part).Length >= new FileInfo(src).Length)
                {
                    File.Delete(part);
                    return false;
                }

                if (File.Exists(dst))
                {
                    File.Delete(dst);
                }

                File.Move(part, dst);
                return true;
            }
            catch
            {
                try
                {
                    if (File.Exists(part))
                    {
                        File.Delete(part);
                    }
                }
                catch
                {
                }

                return false;
            }
        }

        // ------------------------------------------------------------ disk space limit

        private long cacheBytes = -1;   // -1 = not counted yet
        private int trimming;           // 1 while a trim is running

        private static void Touch(string path)
        {
            // "Last used" for the size limit (Windows often doesn't keep last-access times).
            try
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            }
            catch
            {
            }
        }

        private void AddToCacheSize(long bytes)
        {
            if (Interlocked.Read(ref cacheBytes) >= 0)
            {
                Interlocked.Add(ref cacheBytes, bytes);
            }

            TrimIfNeeded();
        }

        /// <summary>Counts the image folder once (in the background) so the limit can be enforced.</summary>
        public void CountCacheSize()
        {
            long total = 0;
            try
            {
                foreach (var f in Directory.GetFiles(imageDir, "*", SearchOption.AllDirectories))
                {
                    total += new FileInfo(f).Length;
                }
            }
            catch
            {
            }

            Interlocked.Exchange(ref cacheBytes, total);
            TrimIfNeeded();
        }

        /// <summary>When the images go over the limit, delete the least recently used ones down to 90% of it.</summary>
        private void TrimIfNeeded()
        {
            var limitMb = Settings.MaxCacheMB;
            if (limitMb <= 0)
            {
                return;
            }

            var limit = limitMb * 1024L * 1024L;
            if (Interlocked.Read(ref cacheBytes) <= limit)
            {
                return;
            }

            if (Interlocked.Exchange(ref trimming, 1) == 1)
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    var files = Directory.GetFiles(imageDir, "*", SearchOption.AllDirectories)
                        .Select(f => new FileInfo(f))
                        .OrderBy(f => f.LastWriteTimeUtc)
                        .ToList();
                    var total = files.Sum(f => f.Length);
                    var target = (long)(limit * 0.9);
                    foreach (var f in files)
                    {
                        if (total <= target)
                        {
                            break;
                        }

                        try
                        {
                            var len = f.Length;
                            f.Delete();
                            total -= len;
                        }
                        catch
                        {
                        }
                    }

                    Interlocked.Exchange(ref cacheBytes, total);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "ScreenshotGallery: trimming the cache failed");
                }
                finally
                {
                    Interlocked.Exchange(ref trimming, 0);
                }
            });
        }

        /// <summary>1.0/1.1 saved full-size originals for everything; drop those so they come back as smaller copies.</summary>
        public void RemoveOldFormatImages()
        {
            try
            {
                foreach (var f in Directory.GetFiles(imageDir, "*", SearchOption.AllDirectories))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (!name.EndsWith("_t") && !name.EndsWith("_d") && !name.EndsWith("_f"))
                    {
                        File.Delete(f);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: couldn't remove old-format images");
            }
        }

        // ------------------------------------------------------------ overrides

        /// <summary>What the last lookup of this game did, source by source (null if it hasn't been looked up since start).</summary>
        public List<string> GetLastLog(Guid gameId)
        {
            lock (sync)
            {
                List<string> log;
                return lastLogs.TryGetValue(gameId, out log) ? new List<string>(log) : null;
            }
        }

        public GameOverride GetOverride(Guid gameId)
        {
            lock (sync)
            {
                GameOverride o;
                return overrides.Games.TryGetValue(gameId, out o) ? o : null;
            }
        }

        public void UpdateOverride(Guid gameId, Action<GameOverride> change)
        {
            lock (sync)
            {
                GameOverride o;
                if (!overrides.Games.TryGetValue(gameId, out o))
                {
                    o = new GameOverride();
                }

                change(o);
                if (o.IsEmpty)
                {
                    overrides.Games.Remove(gameId);
                }
                else
                {
                    overrides.Games[gameId] = o;
                }

                try
                {
                    File.WriteAllText(overridesPath, Serialization.ToJson(overrides, true));
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "ScreenshotGallery: could not save overrides");
                }
            }
        }

        private void LoadOverrides()
        {
            overrides = null;
            if (File.Exists(overridesPath))
            {
                try
                {
                    overrides = Serialization.FromJsonFile<OverrideStore>(overridesPath);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "ScreenshotGallery: unreadable overrides file");
                }
            }

            if (overrides == null)
            {
                overrides = new OverrideStore();
            }

            if (overrides.Games == null)
            {
                overrides.Games = new Dictionary<Guid, GameOverride>();
            }
        }
    }
}
