using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace ScreenshotGallery
{
    internal static class Net
    {
        private static readonly HttpClient client;

        static Net()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }

            var handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(25);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Playnite ScreenshotGallery/1.0");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.8");
        }

        public static async Task<JToken> GetJsonAsync(string url, CancellationToken ct)
        {
            using (var resp = await client.GetAsync(url, ct).ConfigureAwait(false))
            {
                if (!Usable(resp))
                {
                    return null;
                }

                var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return null;
                }

                return JToken.Parse(text);
            }
        }

        public static async Task<JToken> PostJsonAsync(string url, string body, string contentType,
            System.Collections.Generic.Dictionary<string, string> headers, CancellationToken ct)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Post, url))
            {
                req.Content = new StringContent(body ?? string.Empty, Encoding.UTF8, contentType ?? "text/plain");
                if (headers != null)
                {
                    foreach (var h in headers)
                    {
                        req.Headers.TryAddWithoutValidation(h.Key, h.Value);
                    }
                }

                using (var resp = await client.SendAsync(req, ct).ConfigureAwait(false))
                {
                    if (!Usable(resp))
                    {
                        return null;
                    }

                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return string.IsNullOrWhiteSpace(text) ? null : JToken.Parse(text);
                }
            }
        }

        /// <summary>
        /// True = read the body. False = the site answered "nothing here" (404, bad request, bad key), which is a real answer.
        /// Throws for temporary trouble (rate limits, server errors), so the caller knows the site didn't really answer.
        /// </summary>
        private static bool Usable(HttpResponseMessage resp)
        {
            if (resp.IsSuccessStatusCode)
            {
                return true;
            }

            var code = (int)resp.StatusCode;
            if (code == 429 || code == 408 || code >= 500)
            {
                throw new HttpRequestException("Temporary error HTTP " + code + " from " + resp.RequestMessage.RequestUri.Host);
            }

            return false;
        }

        /// <summary>Downloads a URL to a file (via a temp file so a half download never looks finished).</summary>
        public static async Task<bool> DownloadFileAsync(string url, string path, CancellationToken ct)
        {
            var temp = path + ".part";
            try
            {
                using (var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                    {
                        return false;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var dst = File.Create(temp))
                    {
                        await src.CopyToAsync(dst, 81920, ct).ConfigureAwait(false);
                    }
                }

                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                File.Move(temp, path);
                return true;
            }
            catch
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

                if (ct.IsCancellationRequested)
                {
                    throw;
                }

                return false;
            }
        }

        public static string Encode(string s)
        {
            return Uri.EscapeDataString(s ?? string.Empty);
        }

        public static string Hash(string s)
        {
            using (var sha = SHA1.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(s ?? string.Empty));
                var sb = new StringBuilder();
                foreach (var b in bytes)
                {
                    sb.Append(b.ToString("x2"));
                }

                return sb.ToString();
            }
        }

        /// <summary>
        /// Makes names comparable: "The Witcher® 3: Wild Hunt" and "witcher 3 wild hunt" both become "witcher3wildhunt".
        /// </summary>
        public static string NormalizeName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            var s = name.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (var c in s)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(c);
                }
            }

            s = sb.ToString().ToLowerInvariant();
            s = s.Replace("&", " and ");
            s = Regex.Replace(s, @"[™®©]", string.Empty);
            s = Regex.Replace(s, @"^\s*the\s+", string.Empty);
            s = Regex.Replace(s, @"[^a-z0-9]", string.Empty);
            return s;
        }

        /// <summary>Name with common edition words stripped, for a second, looser comparison.</summary>
        public static string LooseName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            var s = Regex.Replace(name,
                @"\b(game of the year|goty|definitive|enhanced|complete|deluxe|ultimate|remastered|anniversary|director'?s cut|special|gold|premium|standard)\b( edition)?",
                string.Empty, RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bedition\b", string.Empty, RegexOptions.IgnoreCase);
            return NormalizeName(s);
        }

        public static bool NamesMatch(string a, string b)
        {
            var na = NormalizeName(a);
            var nb = NormalizeName(b);
            if (na.Length == 0 || nb.Length == 0)
            {
                return false;
            }

            if (na == nb)
            {
                return true;
            }

            var la = LooseName(a);
            var lb = LooseName(b);
            return la.Length > 0 && la == lb;
        }

        /// <summary>First plausible 4-digit year in a date string ("2015-05-18", "18 May, 2015", "2015.05.18").</summary>
        public static int? YearFrom(string text)
        {
            var y = FirstMatch(text, @"\b((?:19|20)\d{2})\b");
            int v;
            return y != null && int.TryParse(y, out v) ? v : (int?)null;
        }

        /// <summary>
        /// Same-name games from different years are different games (remakes, unrelated titles). Unknown years pass.
        /// One year of slack covers early-access/regional release differences.
        /// </summary>
        public static bool YearsAgree(int? gameYear, int? candidateYear)
        {
            return gameYear == null || candidateYear == null || Math.Abs(gameYear.Value - candidateYear.Value) <= 1;
        }

        public static string Str(JToken t, string key)
        {
            if (t == null || t.Type != JTokenType.Object)
            {
                return null;
            }

            var v = t[key];
            if (v == null || v.Type == JTokenType.Null)
            {
                return null;
            }

            return v.ToString();
        }

        public static string FirstMatch(string text, string pattern)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            var m = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        public static bool IsAllDigits(string s)
        {
            return !string.IsNullOrEmpty(s) && s.All(char.IsDigit);
        }
    }
}
