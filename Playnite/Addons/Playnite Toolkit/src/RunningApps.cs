using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Playnite.SDK.Models;
using FileTime = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace PlayniteToolkit
{
    /// <summary>
    /// Closing and restarting portable apps that sit in the tray: they are asked to exit the way Windows does it at
    /// shutdown, and what comes back is the program that was running, not the wrapper or a launcher.
    /// </summary>
    internal partial class AppUpdates
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct OneProcess
        {
            public int Id;
            public FileTime Started;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmStartSession(out uint session, int flags, StringBuilder key);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmRegisterResources(uint session, uint files, string[] names, uint programs, [In] OneProcess[] processes, uint services, string[] serviceNames);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmShutdown(uint session, uint flags, IntPtr progress);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmEndSession(uint session);

        [DllImport("kernel32.dll")]
        private static extern bool GetProcessTimes(IntPtr process, out FileTime created, out FileTime ended, out FileTime kernel, out FileTime user);

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(IntPtr process, int kind, IntPtr buffer, int size, out int needed);

        private class WasRunning
        {
            public string File;
            public string Arguments;
            public long Started;
        }

        private readonly Dictionary<string, List<WasRunning>> closedApps = new Dictionary<string, List<WasRunning>>(StringComparer.OrdinalIgnoreCase); // by the app's folder

        private static T AskProcess<T>(int id, Func<IntPtr, T> ask)
        {
            var handle = OpenProcess(0x1000, false, id); // query limited information
            if (handle == IntPtr.Zero)
            {
                return default(T);
            }

            try
            {
                return ask(handle);
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        private static FileTime StartTime(int id)
        {
            return AskProcess(id, handle =>
            {
                FileTime created, ended, kernel, user;
                return GetProcessTimes(handle, out created, out ended, out kernel, out user) ? created : default(FileTime);
            });
        }

        /// <summary>The whole command line of a running program, or null.</summary>
        private static string CommandLine(int id)
        {
            return AskProcess(id, handle =>
            {
                int needed;
                NtQueryInformationProcess(handle, 60, IntPtr.Zero, 0, out needed);
                if (needed <= 0 || needed > 1 << 20)
                {
                    return null;
                }

                var buffer = Marshal.AllocHGlobal(needed);
                try
                {
                    // a UNICODE_STRING: its length in bytes, then a pointer to the text
                    return NtQueryInformationProcess(handle, 60, buffer, needed, out needed) != 0 ? null
                        : Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, IntPtr.Size), (ushort)Marshal.ReadInt16(buffer) / 2);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            });
        }

        /// <summary>What follows the program in a command line.</summary>
        internal static string ArgumentsOf(string line, string file)
        {
            line = (line ?? string.Empty).Trim();
            if (line.StartsWith("\"", StringComparison.Ordinal))
            {
                var end = line.IndexOf('"', 1);
                return end < 0 ? string.Empty : line.Substring(end + 1).Trim();
            }

            if (line.StartsWith(file, StringComparison.OrdinalIgnoreCase))
            {
                return line.Substring(file.Length).Trim();
            }

            var space = line.IndexOf(' ');
            return space < 0 ? string.Empty : line.Substring(space + 1).Trim();
        }

        /// <summary>Notes what runs from an app's folder, before it is closed.</summary>
        private void RememberRunning(string root, IEnumerable<Process> running)
        {
            var list = new List<WasRunning>();
            foreach (var process in running)
            {
                var file = ProcessFile(process.Id);
                if (file != null)
                {
                    var time = StartTime(process.Id);
                    list.Add(new WasRunning { File = file, Arguments = ArgumentsOf(CommandLine(process.Id), file), Started = ((long)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime });
                }
            }

            lock (closedApps)
            {
                closedApps[root] = list;
            }
        }

        /// <summary>
        /// The program to start again: the app's own if that ran (a launcher or wrapper beside it isn't), and of those the
        /// first that was started, because the others are its helpers. Null when it isn't known.
        /// </summary>
        private WasRunning WhatRan(Game game, string root, string folder)
        {
            List<WasRunning> list;
            lock (closedApps)
            {
                if (!closedApps.TryGetValue(root, out list))
                {
                    return null;
                }

                closedApps.Remove(root);
            }

            PortableSetup setup;
            LoadPortable().TryGetValue(game.Id, out setup);
            var here = list.Where(r => File.Exists(r.File)).OrderBy(r => r.Started).ToList();
            return here.FirstOrDefault(r => setup != null && setup.Shipped.Keys.Any(k => string.Equals(PortableFiles.Full(setup.Folder, k), r.File, StringComparison.OrdinalIgnoreCase)))
                ?? here.FirstOrDefault(r => string.Equals(Path.GetDirectoryName(r.File), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                ?? here.FirstOrDefault();
        }

        /// <summary>
        /// Asks programs to exit as Windows does when it shuts down. Tray apps that only hide when their window is closed
        /// save their settings and really exit. Never forces anything; takes up to half a minute.
        /// </summary>
        private static void AskToExit(IEnumerable<Process> running)
        {
            uint session;
            if (RmStartSession(out session, 0, new StringBuilder(64)) != 0)
            {
                return;
            }

            try
            {
                var processes = running.Select(p => new OneProcess { Id = p.Id, Started = StartTime(p.Id) }).ToArray();
                if (processes.Length > 0 && RmRegisterResources(session, 0, null, (uint)processes.Length, processes, 0, null) == 0)
                {
                    var result = RmShutdown(session, 0, IntPtr.Zero);
                    if (result != 0)
                    {
                        Util.Log("Portable update: Windows couldn't get it to exit by itself (" + result + ")");
                    }
                }
            }
            finally
            {
                RmEndSession(session);
            }
        }
    }
}
