using CompMs.Common.Algorithm.PeakPick;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.DataObj;

/// <summary>The cleanup that removed a detected peak.</summary>
public enum PeakCleanupKind
{
    /// <summary>A small spike on the tail of a larger peak ("Remove tailing peak artifacts").</summary>
    TailSpike,
    /// <summary>A shallow peak no larger than the ripples around it ("Remove ladder noise").</summary>
    LadderRipple,
    /// <summary>One of a long run of equally spaced peaks ("Remove regular ladders").</summary>
    RegularLadder,
}

/// <summary>
/// A detected peak that a peak cleanup removed, with what was measured on it. The values are copied when the peak is
/// removed, so that a person can look at every peak that is gone and at the limit to change to get it back.
/// </summary>
public sealed class RemovedPeak
{
    private RemovedPeak(PeakCleanupKind kind, ChromatogramPeakFeature peak) {
        Kind = kind;
        var feature = peak.PeakFeature;
        Mz = feature.Mass;
        RtLeft = feature.ChromXsLeft.Value;
        Rt = feature.ChromXsTop.Value;
        RtRight = feature.ChromXsRight.Value;
        Height = feature.PeakHeightTop;
    }

    public PeakCleanupKind Kind { get; }
    public double Mz { get; }
    public double RtLeft { get; }
    public double Rt { get; }
    public double RtRight { get; }
    public double Height { get; }

    /// <summary>Rise of the peak above its valley, in % of its height.</summary>
    public double ProminencePercent { get; private set; }

    /// <summary>The larger peak whose tail a tail spike is on.</summary>
    public double? LargerPeakRt { get; private set; }
    public double? LargerPeakHeight { get; private set; }
    /// <summary>What <see cref="TailingPeakCleanupOptions"/> limits, in its units.</summary>
    public double? HeightPercentOfLargerPeak { get; private set; }
    public double? WidthPercentOfLargerPeak { get; private set; }
    public double? DistanceInLargerPeakWidths { get; private set; }
    public double? DeclinePercent { get; private set; }
    public double? RawSupport { get; private set; }

    /// <summary>What <see cref="LadderNoiseCleanupOptions"/> limits, in its units, and the spacing of the most regular run.</summary>
    public double? RippleRatio { get; private set; }
    public int? Ripples { get; private set; }
    public double? LadderSpacing { get; private set; }
    public double? LadderSpacingVariationPercent { get; private set; }

    internal static RemovedPeak OnTail(ChromatogramPeakFeature peak, ChromatogramPeakFeature largerPeak, TailingPeakEvidence evidence) =>
        new(PeakCleanupKind.TailSpike, peak) {
            ProminencePercent = evidence.ProminencePercent,
            LargerPeakRt = largerPeak.PeakFeature.ChromXsTop.Value,
            LargerPeakHeight = largerPeak.PeakFeature.PeakHeightTop,
            HeightPercentOfLargerPeak = evidence.HeightPercent,
            WidthPercentOfLargerPeak = evidence.WidthPercent,
            DistanceInLargerPeakWidths = evidence.Distance,
            DeclinePercent = evidence.DeclinePercent,
            RawSupport = evidence.RawSupport,
        };

    internal static RemovedPeak OnLadder(ChromatogramPeakFeature peak, LadderNoiseEvidence evidence) =>
        new(evidence.Verdict == LadderNoiseVerdict.RegularLadder ? PeakCleanupKind.RegularLadder : PeakCleanupKind.LadderRipple, peak) {
            ProminencePercent = evidence.ProminencePercent,
            RippleRatio = evidence.RippleRatio,
            Ripples = evidence.Ripples,
            LadderSpacing = evidence.Spacing,
            LadderSpacingVariationPercent = evidence.SpacingVariationPercent,
        };
}

/// <summary>
/// Writes the detected peaks that a peak cleanup removed as a tab-separated table, one row per peak, so that a peak
/// missing from the result can be found with the reason. The limits are in the parameter report of the same run.
/// </summary>
public static class RemovedPeakWriter
{
    public const string FileSuffix = ".mdremovedpeaks.tsv";

    /// <summary>
    /// Where the table of a file is: beside the file's peaks, under their name, or in <paramref name="folder"/> when that
    /// is not null, under the file's name.
    /// </summary>
    public static string PathOf(AnalysisFileBean file, string? folder) => folder is null
        ? Path.ChangeExtension(file.PeakAreaBeanInformationFilePath, null) + FileSuffix
        : Path.Combine(folder, file.AnalysisFileName + FileSuffix);

    /// <summary>
    /// The tables of an earlier run that this one could not replace, such as one open in a spreadsheet program. Ask before
    /// the files are processed: afterwards such a table would describe other peaks than the file has.
    /// </summary>
    public static IReadOnlyList<string> FindNotReplaceable(IEnumerable<AnalysisFileBean> files, string? folder) =>
        files.Select(file => PathOf(file, folder)).Where(path => File.Exists(path) && !IsReplaceable(path)).ToArray();

    private static bool IsReplaceable(string path) {
        try {
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    public static void Write(string path, IEnumerable<RemovedPeak> peaks) {
        using var stream = File.Open(path, FileMode.Create, FileAccess.Write);
        Write(stream, peaks);
    }

    public static void Write(Stream stream, IEnumerable<RemovedPeak> peaks) {
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { NewLine = "\n" };
        writer.WriteLine(string.Join("\t", new[] {
            "Cleanup", "Rt(min)", "m/z", "Rt left(min)", "Rt right(min)", "Height", "Prominence (% of height)",
            "Larger peak Rt(min)", "Larger peak height", "Height (% of larger peak)", "Width (% of larger peak's width)",
            "Distance (larger peak widths)", "Decline before the spike (% of height)", "Raw signal support (x noise)",
            "Prominence (x ripples)", "Ripples in the window", "Ladder spacing(min)", "Ladder spacing variation (%)",
        }));
        foreach (var peak in peaks.OrderBy(peak => peak.Mz).ThenBy(peak => peak.Rt)) {
            writer.WriteLine(string.Join("\t", new[] {
                Label(peak.Kind), Format(peak.Rt, "F3"), Format(peak.Mz, "F5"), Format(peak.RtLeft, "F3"), Format(peak.RtRight, "F3"),
                Format(peak.Height, "F0"), Format(peak.ProminencePercent, "F1"),
                Format(peak.LargerPeakRt, "F3"), Format(peak.LargerPeakHeight, "F0"), Format(peak.HeightPercentOfLargerPeak, "F1"),
                Format(peak.WidthPercentOfLargerPeak, "F0"), Format(peak.DistanceInLargerPeakWidths, "F1"),
                Format(peak.DeclinePercent, "F1"), Format(peak.RawSupport, "F1"),
                Format(peak.RippleRatio, "F2"), Format(peak.Ripples, "F0"), Format(peak.LadderSpacing, "F3"), Format(peak.LadderSpacingVariationPercent, "F1"),
            }));
        }
    }

    internal static string Label(PeakCleanupKind kind) => kind switch {
        PeakCleanupKind.TailSpike => "tail spikes",
        PeakCleanupKind.LadderRipple => "ladder noise",
        PeakCleanupKind.RegularLadder => "regular ladders",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static string Format(double? value, string format) => value?.ToString(format, CultureInfo.InvariantCulture) ?? string.Empty;
}
