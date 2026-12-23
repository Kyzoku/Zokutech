using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;

namespace PlayniteToolkit
{
    /// <summary>
    /// The source "file:https://...": a download that keeps its address and says no version anywhere. The server is asked
    /// whether the file changed; only then is it fetched and its version read, the way one would look at its properties.
    /// </summary>
    internal partial class AppUpdates
    {
        private class SeenFile
        {
            public string Stamp;     // when it was changed and its size, as the server says
            public string Version;   // null = the file has none inside
            public DateTime? Date;
        }

        private static readonly object seenLock = new object();

        private string SeenPath
        {
            get { return Path.Combine(Path.GetDirectoryName(stateFile), "file-versions.json"); }
        }

        /// <summary>The address in a "file:https://..." source, or null.</summary>
        private static string FileAddress(string source)
        {
            if (source == null || !source.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            Uri uri;
            var address = Regex.Replace(source.Substring(5).Trim(), "^http://", "https://", RegexOptions.IgnoreCase);
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme == "https" && uri.Host.Length > 0 ? address : null;
        }

        private Dictionary<string, SeenFile> LoadSeen()
        {
            try
            {
                return File.Exists(SeenPath) ? JsonConvert.DeserializeObject<Dictionary<string, SeenFile>>(Util.ReadText(SeenPath)) ?? new Dictionary<string, SeenFile>() : new Dictionary<string, SeenFile>();
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't read file-versions.json: " + ex.Message);
                return new Dictionary<string, SeenFile>(); // the files are only looked at again
            }
        }

        private Release FromFile(string source, CancellationToken cancel)
        {
            var address = FileAddress(source);
            if (address == null)
            {
                throw new InvalidOperationException("the file: source needs the full address of a download (file:https://...)");
            }

            DateTime? changed;
            var stamp = FileStamp(address, out changed);
            SeenFile seen;
            lock (seenLock)
            {
                LoadSeen().TryGetValue(address, out seen);
            }

            if (seen == null || seen.Stamp != stamp)
            {
                seen = LookInside(address, changed, cancel);
                seen.Stamp = stamp;
                lock (seenLock)
                {
                    var all = LoadSeen();
                    all[address] = seen;
                    Util.WriteText(SeenPath, JsonConvert.SerializeObject(all, Formatting.Indented));
                }
            }

            if (seen.Version == null && !changed.HasValue)
            {
                throw new InvalidOperationException("the file has no version inside and its site doesn't say when it was changed");
            }

            return new Release { Version = seen.Version, Date = seen.Date ?? Day0(changed), Built = seen.Version == null ? changed : null };
        }

        /// <summary>What tells one upload from the next. Nothing is downloaded.</summary>
        private static string FileStamp(string address, out DateTime? changed)
        {
            var request = GitHubRequest(address);
            request.AddRange(0, 0); // some sites don't answer a plain question about a file, but all can send one byte
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if ((response.ContentType ?? string.Empty).StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                {
                    request.Abort();
                    throw new InvalidOperationException("the file: address opens a web page instead of a file");
                }

                var when = response.Headers[HttpResponseHeader.LastModified];
                var range = response.Headers[HttpResponseHeader.ContentRange];
                var size = range != null && range.IndexOf('/') >= 0 ? range.Substring(range.IndexOf('/') + 1) : response.ContentLength.ToString();
                changed = string.IsNullOrEmpty(when) ? (DateTime?)null : response.LastModified;
                var tag = response.Headers[HttpResponseHeader.ETag];
                request.Abort();
                if (string.IsNullOrEmpty(when) && string.IsNullOrEmpty(tag) && (size == "*" || size == "-1"))
                {
                    throw new InvalidOperationException("its site doesn't say when the file was changed");
                }

                return (string.IsNullOrEmpty(when) ? tag : when) + " | " + size;
            }
        }

        private static SeenFile LookInside(string address, DateTime? changed, CancellationToken cancel)
        {
            var temp = Util.NewTempDir();
            try
            {
                var file = DownloadAddress(address, temp, cancel, (done, size) => { });
                if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    file = Directory.GetFiles(Unpack(file, temp, cancel), "*.exe", SearchOption.AllDirectories).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                }

                var seen = new SeenFile();
                if (file != null)
                {
                    var info = FileVersionInfo.GetVersionInfo(file);
                    // an installer that wasn't given a version often says 0.0.0.0 or 1.0.0.0
                    seen.Version = new[] { info.ProductVersion, info.FileVersion }.Select(v => Regex.Match(v ?? string.Empty, @"\d+(?:\.\d+)+").Value)
                        .FirstOrDefault(v => v.Length > 0 && !Regex.IsMatch(v, @"^[01](\.0)+$"));
                    seen.Date = PortableFiles.SignedDate(file);
                }

                return seen;
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        // ------------------------------------------------------------ is the installer signed

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct TrustFile
        {
            public int Size;
            public string Path;
            public IntPtr Handle;
            public IntPtr Subject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public int Size;
            public IntPtr Policy;
            public IntPtr Sip;
            public int Ui;
            public int Revocation;
            public int Choice;
            public IntPtr File;
            public int Action;
            public IntPtr State;
            public IntPtr Url;
            public int Flags;
            public int Context;
            public IntPtr Signature;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern int WinVerifyTrust(IntPtr window, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref TrustData data);

        /// <summary>True when Windows accepts the file's signature: it names its maker and wasn't changed since.</summary>
        private static bool IsSigned(string path)
        {
            var file = new TrustFile { Size = Marshal.SizeOf(typeof(TrustFile)), Path = path };
            var pointer = Marshal.AllocHGlobal(file.Size);
            try
            {
                Marshal.StructureToPtr(file, pointer, false);
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                var data = new TrustData { Size = Marshal.SizeOf(typeof(TrustData)), Ui = 2, Choice = 1, File = pointer, Action = 1 }; // no windows; a file; check
                var result = WinVerifyTrust(new IntPtr(-1), action, ref data);
                data.Action = 2; // done
                WinVerifyTrust(new IntPtr(-1), action, ref data);
                return result == 0;
            }
            finally
            {
                Marshal.DestroyStructure(pointer, typeof(TrustFile));
                Marshal.FreeHGlobal(pointer);
            }
        }

        private static string SignedBy(string path)
        {
            try
            {
                using (var maker = new System.Security.Cryptography.X509Certificates.X509Certificate2(System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path)))
                {
                    return maker.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
