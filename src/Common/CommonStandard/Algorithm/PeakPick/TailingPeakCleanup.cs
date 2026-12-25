using CompMs.Common.Components;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.Common.Algorithm.PeakPick;

public enum TailingPeakCleanupStrength { Conservative = 0, Balanced = 1, Strong = 2 }

/// <summary>
/// The limits a spike on the tail of a larger peak must meet to be removed, in the units the settings screen and the
/// method file show. Every limit must be met. <see cref="ForStrength"/> gives the three presets.
/// </summary>
public sealed class TailingPeakCleanupOptions
{
    /// <summary>Widest value the settings accept for the height, prominence and decline, in %.</summary>
    public const double PercentUpperBound = 100d;
    /// <summary>Widest value the settings accept for the width, in %.</summary>
    public const double WidthPercentUpperBound = 1000d;
    /// <summary>Widest value the settings accept for the distance, in half-height widths of the larger peak.</summary>
    public const double DistanceUpperBound = 100d;
    /// <summary>Widest value the settings accept for the raw signal support.</summary>
    public const double RawSupportUpperBound = 1000d;
    /// <summary>The raw signal support of every preset.</summary>
    public const double DefaultMinRawSupport = 3d;

    public TailingPeakCleanupOptions(double maxHeightPercent, double maxProminencePercent, double maxWidthPercent,
        double maxDistance, double minDeclinePercent, double minRawSupport = DefaultMinRawSupport) {
        MaxHeightPercent = Within(maxHeightPercent, PercentUpperBound, nameof(maxHeightPercent));
        MaxProminencePercent = Within(maxProminencePercent, PercentUpperBound, nameof(maxProminencePercent));
        MaxWidthPercent = Within(maxWidthPercent, WidthPercentUpperBound, nameof(maxWidthPercent));
        MaxDistance = Within(maxDistance, DistanceUpperBound, nameof(maxDistance));
        MinDeclinePercent = Within(minDeclinePercent, PercentUpperBound, nameof(minDeclinePercent));
        MinRawSupport = Within(minRawSupport, RawSupportUpperBound, nameof(minRawSupport));
    }

    /// <summary>Highest spike, in % of the height of the larger peak.</summary>
    public double MaxHeightPercent { get; }
    /// <summary>Highest rise of the spike above the valley before it, in % of the spike's own height.</summary>
    public double MaxProminencePercent { get; }
    /// <summary>Widest spike, at half of its rise, in % of the half-height width of the larger peak.</summary>
    public double MaxWidthPercent { get; }
    /// <summary>Farthest spike from the top of the larger peak, in half-height widths of the larger peak.</summary>
    public double MaxDistance { get; }
    /// <summary>Smallest fall of the tail before the spike, in % of the spike's height. A plateau is not a tail.</summary>
    public double MinDeclinePercent { get; }
    /// <summary>A spike whose raw signal rises above the valley by this many times the noise of the tail is kept.</summary>
    public double MinRawSupport { get; }

    // A percentage divided by 100 is the double nearest to the ratio, so the presets compare with the same numbers
    // as when they were written as ratios (.2, .08, ...).
    internal double MaxHeightRatio => MaxHeightPercent / 100d;
    internal double MaxProminenceRatio => MaxProminencePercent / 100d;
    internal double MaxWidthRatio => MaxWidthPercent / 100d;
    internal double MinDeclineRatio => MinDeclinePercent / 100d;

    public static TailingPeakCleanupOptions ForStrength(TailingPeakCleanupStrength strength) => strength switch {
        TailingPeakCleanupStrength.Conservative => new(20, 20, 50, 6, 10),
        TailingPeakCleanupStrength.Balanced => new(30, 40, 100, 8, 8),
        TailingPeakCleanupStrength.Strong => new(50, 60, 150, 10, 4),
        _ => throw new ArgumentOutOfRangeException(nameof(strength)),
    };

    /// <summary>The preset with exactly these limits, or null when they were changed.</summary>
    public TailingPeakCleanupStrength? FindPreset() {
        foreach (var strength in new[] { TailingPeakCleanupStrength.Conservative, TailingPeakCleanupStrength.Balanced, TailingPeakCleanupStrength.Strong }) {
            var preset = ForStrength(strength);
            if (preset.MaxHeightPercent == MaxHeightPercent && preset.MaxProminencePercent == MaxProminencePercent
                && preset.MaxWidthPercent == MaxWidthPercent && preset.MaxDistance == MaxDistance
                && preset.MinDeclinePercent == MinDeclinePercent && preset.MinRawSupport == MinRawSupport) {
                return strength;
            }
        }
        return null;
    }

    private static double Within(double value, double upperBound, string name) =>
        value >= 0d && value <= upperBound ? value
            : throw new ArgumentOutOfRangeException(name, value, $"The value must be from 0 to {upperBound}.");
}

/// <summary>
/// What the tail cleanup measured on a peak it removed, in the units of <see cref="TailingPeakCleanupOptions"/>.
/// </summary>
public sealed class TailingPeakEvidence
{
    /// <summary>The larger peak whose tail the spike is on, one of the peaks given to the cleanup.</summary>
    public PeakDetectionResult LargerPeak { get; internal set; }
    public double HeightPercent { get; internal set; }
    public double ProminencePercent { get; internal set; }
    public double WidthPercent { get; internal set; }
    public double Distance { get; internal set; }
    public double DeclinePercent { get; internal set; }
    /// <summary>Null when the peak was judged without the raw signal.</summary>
    public double? RawSupport { get; internal set; }
}

/// <summary>
/// Post-detection rejection of small, narrow protrusions on an unresolved descending tail.
/// The caller opts in; retained peaks keep their original edges, areas and identifiers.
/// </summary>
public static class TailingPeakCleanup
{
    public static List<PeakDetectionResult> RemoveArtifacts(List<PeakDetectionResult> peaks, Chromatogram smoothed) =>
        RemoveArtifacts(peaks, smoothed, TailingPeakCleanupStrength.Conservative);

    public static List<PeakDetectionResult> RemoveArtifacts(List<PeakDetectionResult> peaks, Chromatogram smoothed,
        TailingPeakCleanupStrength strength, Chromatogram raw = null) =>
        RemoveArtifacts(peaks, smoothed, TailingPeakCleanupOptions.ForStrength(strength), raw);

    public static List<PeakDetectionResult> RemoveArtifacts(List<PeakDetectionResult> peaks, Chromatogram smoothed,
        TailingPeakCleanupOptions options, Chromatogram raw = null) =>
        RemoveArtifacts(peaks, smoothed, options, raw, evidence: null);

    /// <param name="evidence">Receives, for each removed peak, what was measured on it; null when nobody asks.</param>
    public static List<PeakDetectionResult> RemoveArtifacts(List<PeakDetectionResult> peaks, Chromatogram smoothed,
        TailingPeakCleanupOptions options, Chromatogram raw, IDictionary<PeakDetectionResult, TailingPeakEvidence> evidence) {
        if (peaks is null) throw new ArgumentNullException(nameof(peaks));
        if (smoothed is null) throw new ArgumentNullException(nameof(smoothed));
        if (options is null) throw new ArgumentNullException(nameof(options));
        if (peaks.Count < 2) return peaks;
        if (raw != null && raw.Length != smoothed.Length) return peaks;
        for (int k = 0; k < smoothed.Length; k++) {
            if (raw != null && (raw.Time(k) != smoothed.Time(k) || raw.Id(k) != smoothed.Id(k)
                || !IsFinite(raw.Intensity(k)) || raw.Intensity(k) < 0d)) return peaks;
            if (!IsFinite(smoothed.Time(k)) || !IsFinite(smoothed.Intensity(k)) || smoothed.Intensity(k) < 0d
                || (k > 0 && smoothed.Time(k) <= smoothed.Time(k - 1))) return peaks;
        }

        var ordered = peaks.OrderBy(p => p.ScanNumAtPeakTop).ToArray();
        var removed = new HashSet<PeakDetectionResult>();
        var activeParents = new List<Parent>();
        for (int i = 0; i < ordered.Length; i++) {
            var candidate = ordered[i];
            if (!IsValid(candidate, smoothed)) continue;
            var time = smoothed.Time(candidate.ScanNumAtPeakTop);
            activeParents.RemoveAll(parent => parent.LastTime < time);
            for (int j = activeParents.Count - 1; j >= 0; j--) {
                if (IsTailProtrusion(activeParents[j], candidate, smoothed, raw, options, out var measured)) {
                    removed.Add(candidate);
                    if (evidence != null) evidence[candidate] = measured;
                    break;
                }
            }
            // Every original detection supplies evidence, even if this profile rejects it.
            var parent = MeasureParent(candidate, smoothed, options);
            if (parent.Width > 0d) activeParents.Add(parent);
        }
        return removed.Count == 0 ? peaks : peaks.Where(p => !removed.Contains(p)).ToList();
    }

    private static bool IsTailProtrusion(Parent parent, PeakDetectionResult candidate, Chromatogram trace,
        Chromatogram raw, TailingPeakCleanupOptions options, out TailingPeakEvidence evidence) {
        evidence = null;
        var parentTop = parent.Top;
        var top = candidate.ScanNumAtPeakTop;
        if (parentTop >= top) return false;
        var height = trace.Intensity(top) - parent.Baseline;
        if (!(height > 0d && height <= parent.Height * options.MaxHeightRatio)) return false;

        // No baseline return, nor a well-resolved intervening peak, between the two apices.
        double valley = trace.Intensity(top);
        int baselineRun = 0;
        for (int k = parentTop; k < top; k++) {
            var intensity = trace.Intensity(k);
            if (intensity > trace.Intensity(parentTop)) return false;
            baselineRun = intensity <= parent.Baseline ? baselineRun + 1 : 0;
            if (baselineRun >= 3) return false;
            valley = Math.Min(valley, intensity);
        }
        var prominence = trace.Intensity(top) - valley;
        if (!(prominence > 0d && prominence <= height * options.MaxProminenceRatio)) return false;

        // Measure the bump above its local tail, not the potentially very long detected base width.
        var halfBump = valley + prominence * 0.5d;
        int left = top, right = top;
        while (left > parentTop && trace.Intensity(left) > halfBump) left--;
        while (right < candidate.ScanNumAtRightPeakEdge && trace.Intensity(right) > halfBump) right++;
        if (trace.Intensity(right) > halfBump) return false;
        var bumpWidth = trace.Time(right) - trace.Time(left);
        if (!(bumpWidth > 0d && bumpWidth <= parent.Width * options.MaxWidthRatio)) return false;

        // A high plateau or a rising background is not evidence of a descending tail.
        int start = left;
        while (start > parent.HalfRight && trace.Time(left) - trace.Time(start) < parent.Width) start--;
        var count = (left - start) / 3;
        if (count < 1) return false;
        double early = 0d, late = 0d;
        for (int k = 0; k < count; k++) {
            early += trace.Intensity(start + k);
            late += trace.Intensity(left - count + k);
        }
        if (!((early - late) / count >= height * options.MinDeclineRatio)) return false;
        double? support = null;
        if (raw != null) {
            support = MeasureRawSupport(parent, trace, raw, left, top, right, valley);
            if (!(support < options.MinRawSupport)) return false;
        }
        evidence = new TailingPeakEvidence {
            LargerPeak = parent.Peak,
            HeightPercent = 100d * height / parent.Height,
            ProminencePercent = 100d * prominence / height,
            WidthPercent = 100d * bumpWidth / parent.Width,
            Distance = (trace.Time(top) - trace.Time(parentTop)) / parent.Width,
            DeclinePercent = 100d * ((early - late) / count) / height,
            RawSupport = support,
        };
        return true;
    }

    // Null when the tail has too few points, or no noise, to compare with.
    private static double? MeasureRawSupport(Parent parent, Chromatogram trace, Chromatogram raw,
        int left, int top, int right, double valley) {
        // One parent FWHM on either flank; exclude the bump and any post-baseline region.
        var residuals = new List<double>();
        for (int i = left - 1; i >= parent.HalfRight && trace.Time(left) - trace.Time(i) <= parent.Width; i--) {
            if (trace.Intensity(i) > parent.Baseline) residuals.Add(raw.Intensity(i) - trace.Intensity(i));
        }
        int baselineRun = 0;
        for (int i = right + 1; i < trace.Length && trace.Time(i) - trace.Time(right) <= parent.Width; i++) {
            if (trace.Intensity(i) <= parent.Baseline) {
                if (++baselineRun >= 3) break;
                continue;
            }
            baselineRun = 0;
            residuals.Add(raw.Intensity(i) - trace.Intensity(i));
        }
        if (residuals.Count < 12) return null;
        var center = Median(residuals);
        for (int i = 0; i < residuals.Count; i++) residuals[i] = Math.Abs(residuals[i] - center);
        var sigma = 1.4826d * Median(residuals);
        if (!(sigma > 0d && IsFinite(sigma))) return null;
        var apex = Median(new List<double> { raw.Intensity(top - 1), raw.Intensity(top), raw.Intensity(top + 1) });
        return (apex - valley) / sigma;
    }

    private static double Median(List<double> values) {
        values.Sort();
        int mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : values[mid - 1] * .5d + values[mid] * .5d;
    }

    private static bool IsValid(PeakDetectionResult peak, Chromatogram trace) {
        var left = peak.ScanNumAtLeftPeakEdge;
        var top = peak.ScanNumAtPeakTop;
        var right = peak.ScanNumAtRightPeakEdge;
        if (left < 0 || left >= top || top >= right || right >= trace.Length) return false;
        return true;
    }

    private static Parent MeasureParent(PeakDetectionResult peak, Chromatogram trace, TailingPeakCleanupOptions options) {
        var baseline = Math.Min(trace.Intensity(peak.ScanNumAtLeftPeakEdge), trace.Intensity(peak.ScanNumAtRightPeakEdge));
        var height = trace.Intensity(peak.ScanNumAtPeakTop) - baseline;
        var halfHeight = baseline + height * 0.5d;
        int left = peak.ScanNumAtPeakTop, right = left;
        while (left > peak.ScanNumAtLeftPeakEdge && trace.Intensity(left) > halfHeight) left--;
        while (right < peak.ScanNumAtRightPeakEdge && trace.Intensity(right) > halfHeight) right++;
        var width = trace.Time(right) - trace.Time(left);
        return new Parent { Peak = peak, Top = peak.ScanNumAtPeakTop, Baseline = baseline, Height = height, Width = width,
            HalfRight = right, LastTime = trace.Time(peak.ScanNumAtPeakTop) + width * options.MaxDistance };
    }

    private struct Parent
    {
        public PeakDetectionResult Peak;
        public int Top, HalfRight;
        public double Baseline, Height, Width, LastTime;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
