using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace CompMs.App.MsdialConsole.Process
{
    /// <summary>
    /// The physical memory the system can give a process now without paging: Windows
    /// <c>GlobalMemoryStatusEx</c> (ullAvailPhys); Linux <c>MemAvailable</c> in /proc/meminfo, and on .NET 8 no more
    /// than the garbage collector's limit leaves (a container's limit). Null where neither can be read.
    /// </summary>
    internal static class AvailablePhysicalMemory
    {
        internal static long? TryRead() {
            try {
                long? available = null;
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                    available = ReadWindows();
                }
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) {
                    available = File.Exists(MemInfoPath) ? ParseMemAvailable(File.ReadLines(MemInfoPath)) : null;
#if NET
                    // /proc/meminfo shows the host's memory; in a container the limit is the garbage collector's.
                    if (available is long value) {
                        var info = GC.GetGCMemoryInfo();
                        if (info.TotalAvailableMemoryBytes > 0 && info.MemoryLoadBytes > 0) {
                            available = Math.Min(value, Math.Max(0, info.TotalAvailableMemoryBytes - info.MemoryLoadBytes));
                        }
                    }
#endif
                }
                return available;
            }
            catch (Exception) {
                // Unknown: the caller takes the path that needs no extra memory.
                return null;
            }
        }

        private const string MemInfoPath = "/proc/meminfo";

        /// <summary>The <c>MemAvailable</c> line of /proc/meminfo, in bytes; null when it is missing or malformed.</summary>
        internal static long? ParseMemAvailable(IEnumerable<string> lines) {
            foreach (var line in lines) {
                if (!line.StartsWith("MemAvailable:", StringComparison.Ordinal)) {
                    continue;
                }
                var parts = line.Substring("MemAvailable:".Length).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && parts[1] == "kB"
                    && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var kilobytes)
                    && kilobytes <= long.MaxValue / 1024) {
                    return kilobytes * 1024;
                }
                return null;
            }
            return null;
        }

        private static long? ReadWindows() {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
            if (!GlobalMemoryStatusEx(ref status)) {
                return null;
            }
            return status.AvailablePhysical > long.MaxValue ? long.MaxValue : (long)status.AvailablePhysical;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhysical;
            public ulong AvailablePhysical;
            public ulong TotalPageFile;
            public ulong AvailablePageFile;
            public ulong TotalVirtual;
            public ulong AvailableVirtual;
            public ulong AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
    }
}
