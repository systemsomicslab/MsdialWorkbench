using CompMs.Common.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CompMs.MsdialCore.Algorithm.Alignment;

/// <summary>
/// The settings of the alignment's raw-spectra prefetch (<see cref="PeakAligner.SpectraPrefetch"/>): while the
/// alignment fills the gaps of one analysis file, the next files' spectra are decoded on background threads.
/// </summary>
/// <remarks>
/// <para>
/// The prefetch changes only when a file is decoded, not what is decoded or what is done with it: a file's decode reads
/// only its raw data, its <c>RetentionTimeCorrectionBean.PredictedRt</c> and its <c>MassRecalibration</c>, which are
/// fixed before the alignment, and the files are still gap-filled, spilled and reported one after another in order.
/// </para>
/// <para>
/// The depth is half the usable threads less the file in hand, whatever the threads of the file processing,
/// max(0, max(1, <see cref="ProcessBaseParameter.UsableNumThreads"/> / 2) - 1): so at the GUI default of 2 threads it is
/// 0 and nothing changes. The environment variable <see cref="EnvironmentVariable"/> replaces it, for benches. The
/// bounds of <see cref="OrderedPrefetcher{T}"/> apply on top, and formats whose readers share state between files
/// (<see cref="IsSharedStateFormat"/>) are never decoded ahead.
/// </para>
/// </remarks>
public static class AlignmentSpectraPrefetch
{
    /// <summary>A whole number of files that replaces the depth computed from the thread count, for benches.</summary>
    public const string EnvironmentVariable = "MSDIAL_ALIGNMENT_PREFETCH";

    // A RawPeakElement is two doubles. The per-spectrum figure covers the RawSpectrum object, its precursor, its id
    // string and the array header, roughly.
    private const long PeakBytes = 16;
    private const long SpectrumOverheadBytes = 256;

    /// <summary>The depth for a run of <paramref name="usableNumThreads"/> threads: half of them, at least one, less the file in hand.</summary>
    public static int DefaultDepth(int usableNumThreads) {
        return Math.Max(0, Math.Max(1, usableNumThreads / 2) - 1);
    }

    /// <summary>The depth set by <see cref="EnvironmentVariable"/>, or null when it is not set to a whole number of 0 or more.</summary>
    public static int? DepthOverride() {
        string? value;
        try {
            value = Environment.GetEnvironmentVariable(EnvironmentVariable);
        }
        catch (Exception) {
            return null;
        }
        return ParseDepth(value);
    }

    internal static int? ParseDepth(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return null;
        }
        return int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var depth) ? depth : null;
    }

    /// <summary>
    /// The settings a host uses for a run with <paramref name="parameter"/>: the depth from the thread count or from
    /// <see cref="EnvironmentVariable"/>, and this machine's memory query (none off Windows, which keeps the depth at 1).
    /// </summary>
    /// <param name="interactiveHost">True for the GUI, whose depth stays at 1 without ample memory.</param>
    public static PrefetchSettings ForHost(ProcessBaseParameter parameter, bool interactiveHost) {
        if (parameter is null) {
            throw new ArgumentNullException(nameof(parameter));
        }
        var depth = DepthOverride() ?? DefaultDepth(parameter.UsableNumThreads);
        return new PrefetchSettings(depth, PhysicalMemory.AvailableBytesQuery(), interactiveHost);
    }

    /// <summary>
    /// The memory a decoded file holds, estimated from its spectra and their peak counts (the decode allocates on another
    /// thread, so the collector's counters cannot tell it).
    /// </summary>
    public static long EstimateDecodedBytes(IReadOnlyList<RawSpectrum>? spectra) {
        if (spectra is null) {
            return 0;
        }
        long bytes = 0;
        for (var i = 0; i < spectra.Count; i++) {
            bytes += SpectrumOverheadBytes + PeakBytes * (spectra[i]?.Spectrum?.Length ?? 0);
        }
        return bytes;
    }

    /// <summary>
    /// Whether the reader of the raw data file at <paramref name="path"/> keeps state shared between files, so two of
    /// them must not be decoded at once: .wiff2 (its reader keeps the file in static fields) and .cdf (netCDF is a native
    /// library called without a lock).
    /// </summary>
    public static bool IsSharedStateFormat(string? path) {
        if (string.IsNullOrEmpty(path)) {
            return false;
        }
        string extension;
        try {
            extension = Path.GetExtension(path);
        }
        catch (ArgumentException) {
            return false;
        }
        return string.Equals(extension, ".wiff2", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".cdf", StringComparison.OrdinalIgnoreCase);
    }
}
