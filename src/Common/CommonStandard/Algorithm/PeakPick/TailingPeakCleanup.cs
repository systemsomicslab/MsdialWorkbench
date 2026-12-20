using CompMs.Common.Components;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.Common.Algorithm.PeakPick;

public enum TailingPeakCleanupStrength { Conservative = 0, Balanced = 1, Strong = 2 }

public sealed class TailingPeakCleanupOptions
{
    public double MaxHeightRatio { get; }
    public double MaxProminenceRatio { get; }
    public double MaxWidthRatio { get; }
    public double MaxDistanceInParentWidths { get; }
    public double MinDeclineRatio { get; }

    private TailingPeakCleanupOptions(double height, double prominence, double width, double distance, double decline) {
        MaxHeightRatio = height;
        MaxProminenceRatio = prominence;
        MaxWidthRatio = width;
        MaxDistanceInParentWidths = distance;
        MinDeclineRatio = decline;
    }

    public static TailingPeakCleanupOptions ForStrength(TailingPeakCleanupStrength strength) => strength switch {
        TailingPeakCleanupStrength.Conservative => new(.2, .2, .5, 6, .1),
        TailingPeakCleanupStrength.Balanced => new(.3, .4, 1, 8, .08),
        TailingPeakCleanupStrength.Strong => new(.5, .6, 1.5, 10, .04),
        _ => throw new ArgumentOutOfRangeException(nameof(strength)),
    };
}

/// <summary>
/// Conservative post-detection rejection of small, narrow protrusions on an unresolved descending tail.
/// The caller opts in; retained peaks keep their original edges, areas and identifiers.
/// </summary>
public static class TailingPeakCleanup
{
    public static List<PeakDetectionResult> RemoveArtifacts(List<PeakDetectionResult> peaks, Chromatogram smoothed) =>
        RemoveArtifacts(peaks, smoothed, TailingPeakCleanupStrength.Conservative);

    public static List<PeakDetectionResult> RemoveArtifacts(List<PeakDetectionResult> peaks, Chromatogram smoothed,
        TailingPeakCleanupStrength strength, Chromatogram raw = null) {
        if (peaks is null) throw new ArgumentNullException(nameof(peaks));
        if (smoothed is null) throw new ArgumentNullException(nameof(smoothed));
        var options = TailingPeakCleanupOptions.ForStrength(strength);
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
                if (IsTailProtrusion(activeParents[j], candidate, smoothed, raw, options)) {
                    removed.Add(candidate);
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
        Chromatogram raw, TailingPeakCleanupOptions options) {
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
        return (early - late) / count >= height * options.MinDeclineRatio
            && (raw == null || HasWeakSupport(parent, trace, raw, left, top, right, valley));
    }

    private static bool HasWeakSupport(Parent parent, Chromatogram trace, Chromatogram raw,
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
        if (residuals.Count < 12) return false;
        var center = Median(residuals);
        for (int i = 0; i < residuals.Count; i++) residuals[i] = Math.Abs(residuals[i] - center);
        var sigma = 1.4826d * Median(residuals);
        if (!(sigma > 0d && IsFinite(sigma))) return false;
        var apex = Median(new List<double> { raw.Intensity(top - 1), raw.Intensity(top), raw.Intensity(top + 1) });
        return (apex - valley) / sigma < 3d;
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
        return new Parent { Top = peak.ScanNumAtPeakTop, Baseline = baseline, Height = height, Width = width,
            HalfRight = right, LastTime = trace.Time(peak.ScanNumAtPeakTop) + width * options.MaxDistanceInParentWidths };
    }

    private struct Parent
    {
        public int Top, HalfRight;
        public double Baseline, Height, Width, LastTime;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
