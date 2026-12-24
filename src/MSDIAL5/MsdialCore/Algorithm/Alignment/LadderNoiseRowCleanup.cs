using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Utility;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Algorithm.Alignment;

/// <summary>The settings of <see cref="LadderNoiseRowCleanup"/>, in the units the settings screen and the method file show.</summary>
public sealed class LadderNoiseRowCleanupOptions
{
    public const double DefaultMaxRisePercent = 40d, MaxRisePercentLowerBound = 5d, MaxRisePercentUpperBound = 80d;
    public const int DefaultMaxFiles = 1, MaxFilesLowerBound = 1, MaxFilesUpperBound = 100;
    public const int DefaultMinRows = 10, MinRowsLowerBound = 3, MinRowsUpperBound = 1000;

    public static LadderNoiseRowCleanupOptions Default { get; } = new LadderNoiseRowCleanupOptions();

    public LadderNoiseRowCleanupOptions(double maxRisePercent = DefaultMaxRisePercent, int maxFiles = DefaultMaxFiles, int minRows = DefaultMinRows) {
        MaxRisePercent = Within(maxRisePercent, MaxRisePercentLowerBound, MaxRisePercentUpperBound, nameof(maxRisePercent));
        MaxFiles = (int)Within(maxFiles, MaxFilesLowerBound, MaxFilesUpperBound, nameof(maxFiles));
        MinRows = (int)Within(minRows, MinRowsLowerBound, MinRowsUpperBound, nameof(minRows));
    }

    /// <summary>A row stays when one of its peaks rises above the higher valley beside it by this share of its height, in %.</summary>
    public double MaxRisePercent { get; }
    /// <summary>A row stays when its peak was detected in more files than this, or in more than a quarter of the files.</summary>
    public int MaxFiles { get; }
    /// <summary>A row stays when there are fewer shallow rows than this, itself included, at its m/z.</summary>
    public int MinRows { get; }

    private static double Within(double value, double lowerBound, double upperBound, string name) =>
        value >= lowerBound && value <= upperBound ? value
            : throw new ArgumentOutOfRangeException(name, value, $"The value must be from {lowerBound} to {upperBound}.");
}

/// <summary>An alignment row as <see cref="LadderNoiseRowCleanup"/> sees it.</summary>
public readonly struct LadderNoiseRow
{
    public LadderNoiseRow(double mz, int detectedFiles, double risePercent) {
        Mz = mz;
        DetectedFiles = detectedFiles;
        RisePercent = risePercent;
    }

    public double Mz { get; }
    /// <summary>The number of files whose peak list has a peak in the row; gap-filled ones do not count.</summary>
    public int DetectedFiles { get; }
    /// <summary>The largest rise of these peaks above the higher valley beside them, in % of the height.</summary>
    public double RisePercent { get; }
}

/// <summary>
/// Finds the alignment rows of a "ladder": many shallow rows at one m/z, each with a peak in one file only, or in a few.
/// </summary>
/// <remarks>
/// In one file a fluctuation of a persistent ion can look like a small compound. It does not come back at the same
/// retention time in the other files, and a compound does. <see cref="LadderNoiseRowMeter"/> measures the rises.
/// </remarks>
public static class LadderNoiseRowCleanup
{
    /// <summary>A row found in more than one of so many files is not taken for noise, however many files are allowed.</summary>
    public const int FilesPerDetection = 4;

    /// <summary>
    /// The valleys beside a peak are sought no farther behind its detected edges than so many times the distance between
    /// them. The signal falls sooner or later even on the tail of an intense ion, so with no limit a ripple on it would
    /// seem to rise from there.
    /// </summary>
    public const double ValleyLimitInWidths = 1d;

    public static bool IsEnabled(ParameterBase parameter) =>
        parameter.MachineCategory == MachineCategory.LCMS && parameter.AlignmentBaseParam.RemoveLadderNoise && parameter.CompoundListInTargetMode.IsEmptyOrNull();

    /// <summary>The peak's rise above the higher of its two edges, in % of its height.</summary>
    public static double RisePercent(AlignmentChromPeakFeature peak) =>
        peak.PeakHeightTop > 0d ? 100d * (peak.PeakHeightTop - Math.Max(peak.PeakHeightLeft, peak.PeakHeightRight)) / peak.PeakHeightTop : 0d;

    /// <summary>
    /// The peak's rise above the higher of the two valleys beside it, in % of its height on the trace. A valley is the
    /// lowest point on its side before the trace rises above the peak, within <see cref="ValleyLimitInWidths"/>. Null when
    /// the peak is not on the trace.
    /// </summary>
    /// <param name="smoothed">The smoothed chromatogram of the peak's m/z.</param>
    /// <param name="leftScan">The scan of the detected left edge, as <see cref="Chromatogram.Id"/> gives it.</param>
    public static double? RiseAboveValleys(Chromatogram smoothed, int leftScan, int topScan, int rightScan) {
        if (smoothed is null) throw new ArgumentNullException(nameof(smoothed));
        int left = -1, top = -1, right = -1;
        for (int i = 0; i < smoothed.Length; i++) {
            var scan = smoothed.Id(i);
            if (scan == leftScan) left = i;
            if (scan == topScan) top = i;
            if (scan == rightScan) right = i;
        }
        if (left < 0 || top < left || right < top || left == right) return null;
        double begin = smoothed.Time(left), end = smoothed.Time(right), limit = ValleyLimitInWidths * (end - begin);
        // The peak was detected on a slightly different trace, before its mass was refined.
        int from = Math.Max(0, top - 2), to = Math.Min(smoothed.Length - 1, top + 2);
        for (int i = from; i <= to; i++) {
            if (smoothed.Intensity(i) > smoothed.Intensity(top)) top = i;
        }
        var height = smoothed.Intensity(top);
        if (!(height > 0d)) return null;
        double leftValley = height, rightValley = height;
        for (int i = top - 1; i >= 0 && smoothed.Time(i) >= begin - limit && smoothed.Intensity(i) <= height; i--) {
            leftValley = Math.Min(leftValley, smoothed.Intensity(i));
        }
        for (int i = top + 1; i < smoothed.Length && smoothed.Time(i) <= end + limit && smoothed.Intensity(i) <= height; i++) {
            rightValley = Math.Min(rightValley, smoothed.Intensity(i));
        }
        return 100d * (height - Math.Max(leftValley, rightValley)) / height;
    }

    /// <summary>
    /// Whether the row was identified by a library compound at its retention time. Such a row stays: it is where the
    /// compound is expected.
    /// </summary>
    public static bool IsIdentifiedWithRetentionTime(AlignmentSpotProperty spot, IMatchResultEvaluator<MsScanMatchResult> evaluator) =>
        spot.IsReferenceMatched(evaluator) && spot.MatchResults.Representative.IsRtMatch;

    /// <summary>The number of shallow rows at the m/z of every row to remove, itself included; null for a row that stays.</summary>
    /// <param name="fileCount">The number of files aligned.</param>
    /// <param name="massTolerance">Rows within this m/z difference are at the same m/z.</param>
    public static int?[] Select(IReadOnlyList<LadderNoiseRow> rows, int fileCount, double massTolerance, LadderNoiseRowCleanupOptions options) {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        if (options is null) throw new ArgumentNullException(nameof(options));
        var removed = new int?[rows.Count];
        var maxFiles = Math.Min(options.MaxFiles, fileCount / FilesPerDetection);
        if (maxFiles == 0) return removed;
        bool IsShallow(LadderNoiseRow row) => row.RisePercent < options.MaxRisePercent;
        var masses = rows.Where(IsShallow).Select(row => row.Mz).ToArray();
        Array.Sort(masses);
        for (int i = 0; i < removed.Length; i++) {
            if (rows[i].DetectedFiles > maxFiles || !IsShallow(rows[i])) continue;
            var count = masses.UpperBound(rows[i].Mz + massTolerance) - masses.LowerBound(rows[i].Mz - massTolerance);
            if (count >= options.MinRows) removed[i] = count;
        }
        return removed;
    }

    /// <summary>Half the MS1 tolerance on each side, so that the rows of one ion are counted as it spreads, not its neighbours'.</summary>
    public static double MassTolerance(ParameterBase parameter) => parameter.CentroidMs1Tolerance / 2d;
}

/// <summary>An alignment row that <see cref="LadderNoiseRowCleanup"/> removed, with the reason.</summary>
public sealed class RemovedLadderNoiseRow
{
    public RemovedLadderNoiseRow(AlignmentSpotProperty spot, LadderNoiseRow row, int rowsAtMz, string representativeFileName) {
        if (spot is null) throw new ArgumentNullException(nameof(spot));
        Mz = spot.MassCenter;
        Time = spot.TimesCenter?.Value ?? double.NaN;
        Name = string.IsNullOrEmpty(spot.Name) ? "Unknown" : spot.Name;
        HeightMax = spot.HeightMax;
        RepresentativeFileName = representativeFileName ?? string.Empty;
        DetectedFiles = row.DetectedFiles;
        RisePercent = row.RisePercent;
        RowsAtMz = rowsAtMz;
    }

    public double Mz { get; }
    public double Time { get; }
    public string Name { get; }
    public double HeightMax { get; }
    public string RepresentativeFileName { get; }
    public int DetectedFiles { get; }
    public double RisePercent { get; }
    public int RowsAtMz { get; }
}

/// <summary>Writes the rows removed as ladder noise as a tab-separated table, one line per row in order of m/z.</summary>
public static class RemovedLadderNoiseRowWriter
{
    public const string FileSuffix = ".mdremovedrows.tsv";

    public static string PathFor(string folder, string alignmentFileName) => Path.Combine(folder, alignmentFileName + FileSuffix);

    public static void Write(string path, IReadOnlyList<RemovedLadderNoiseRow> rows) {
        using var stream = File.Open(path, FileMode.Create, FileAccess.Write);
        Write(stream, rows);
    }

    public static void Write(Stream stream, IReadOnlyList<RemovedLadderNoiseRow> rows) {
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { NewLine = "\n" };
        writer.WriteLine(string.Join("\t", "Average Rt(min)", "Average Mz", "Metabolite name", "Height maximum", "Representative file",
            "Files with the peak", "Rise above the higher valley (%)", "Shallow rows at the m/z"));
        foreach (var row in rows.OrderBy(row => row.Mz).ThenBy(row => row.Time)) {
            writer.WriteLine(string.Join("\t", Format(row.Time, "F3"), Format(row.Mz, "F5"), row.Name, Format(row.HeightMax, "F0"), row.RepresentativeFileName,
                row.DetectedFiles.ToString(CultureInfo.InvariantCulture), Format(row.RisePercent, "F1"), row.RowsAtMz.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static string Format(double value, string format) => double.IsNaN(value) ? string.Empty : value.ToString(format, CultureInfo.InvariantCulture);
}
