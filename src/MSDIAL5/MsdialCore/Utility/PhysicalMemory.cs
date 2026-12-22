using System;
using System.Runtime.InteropServices;

namespace CompMs.MsdialCore.Utility;

/// <summary>
/// The physical memory available on this machine, for hosts that bound how much data they load at once.
/// </summary>
/// <remarks>
/// Windows only (GlobalMemoryStatusEx). Elsewhere <see cref="AvailableBytesQuery"/> is null, so a caller knows the host
/// has no query and falls back to its most cautious setting; nothing here throws.
/// </remarks>
public static class PhysicalMemory
{
    /// <summary>The query of the available physical memory in bytes on this host, or null when the host has none.</summary>
    public static Func<long?>? AvailableBytesQuery() {
        return IsWindows() ? AvailableBytes : null;
    }

    /// <summary>The available physical memory in bytes, or null when it cannot be read.</summary>
    public static long? AvailableBytes() {
        if (!IsWindows()) {
            return null;
        }
        try {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref status)) {
                return null;
            }
            return status.AvailablePhysical > long.MaxValue ? long.MaxValue : (long)status.AvailablePhysical;
        }
        catch (Exception) {
            return null;
        }
    }

    private static bool IsWindows() {
        try {
            return RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        }
        catch (Exception) {
            return false;
        }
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
