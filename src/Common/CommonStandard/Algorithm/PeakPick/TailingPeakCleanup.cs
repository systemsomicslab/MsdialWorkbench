using CompMs.Common.Components;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.Common.Algorithm.PeakPick;

/// <summary>
/// Conservative post-detection rejection of small, narrow protrusions on an unresolved descending tail.
/// The caller opts in; retained peaks keep their original edges, areas and identifiers.
/// </summary>
public static class TailingPeakCleanup
{
    public static List<PeakDetectionResult> RemoveArtifacts(List<PeakDetectionResult> peaks, Chromatogram smoothed) {
        if (peaks is null) throw new ArgumentNullException(nameof(peaks));
        if (smoothed is null) throw new ArgumentNullException(nameof(smoothed));
        if (peaks.Count < 2) return peaks;
        for (int k = 0; k < smoothed.Length; k++) {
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
                if (IsTailProtrusion(activeParents[j], candidate, smoothed)) {
                    removed.Add(candidate);
                    break;
                }
            }
            if (!removed.Contains(candidate)) {
                var parent = MeasureParent(candidate, smoothed);
                if (parent.Width > 0d) activeParents.Add(parent);
            }
        }
        return removed.Count == 0 ? peaks : peaks.Where(p => !removed.Contains(p)).ToList();
    }

    private static bool IsTailProtrusion(Parent parent, PeakDetectionResult candidate, Chromatogram trace) {
        var parentTop = parent.Top;
        var top = candidate.ScanNumAtPeakTop;
        if (parentTop >= top) return false;
        var height = trace.Intensity(top) - parent.Baseline;
        if (!(height > 0d && height <= parent.Height * 0.2d)) return false;

        // No baseline return, nor a well-resolved intervening peak, between the two apices.
        double valley = trace.Intensity(top);
        for (int k = parentTop; k < top; k++) {
            var intensity = trace.Intensity(k);
            if (intensity > trace.Intensity(parentTop)) return false;
            valley = Math.Min(valley, intensity);
        }
        var prominence = trace.Intensity(top) - valley;
        if (!(prominence > 0d && prominence <= height * 0.2d)) return false;

        // Measure the bump above its local tail, not the potentially very long detected base width.
        var halfBump = valley + prominence * 0.5d;
        int left = top, right = top;
        while (left > parentTop && trace.Intensity(left) > halfBump) left--;
        while (right < candidate.ScanNumAtRightPeakEdge && trace.Intensity(right) > halfBump) right++;
        if (trace.Intensity(right) > halfBump) return false;
        var bumpWidth = trace.Time(right) - trace.Time(left);
        if (!(bumpWidth > 0d && bumpWidth <= parent.Width * 0.5d)) return false;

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
        return (early - late) / count >= height * 0.1d;
    }

    private static bool IsValid(PeakDetectionResult peak, Chromatogram trace) {
        var left = peak.ScanNumAtLeftPeakEdge;
        var top = peak.ScanNumAtPeakTop;
        var right = peak.ScanNumAtRightPeakEdge;
        if (left < 0 || left >= top || top >= right || right >= trace.Length) return false;
        return true;
    }

    private static Parent MeasureParent(PeakDetectionResult peak, Chromatogram trace) {
        var baseline = Math.Min(trace.Intensity(peak.ScanNumAtLeftPeakEdge), trace.Intensity(peak.ScanNumAtRightPeakEdge));
        var height = trace.Intensity(peak.ScanNumAtPeakTop) - baseline;
        var halfHeight = baseline + height * 0.5d;
        int left = peak.ScanNumAtPeakTop, right = left;
        while (left > peak.ScanNumAtLeftPeakEdge && trace.Intensity(left) > halfHeight) left--;
        while (right < peak.ScanNumAtRightPeakEdge && trace.Intensity(right) > halfHeight) right++;
        var width = trace.Time(right) - trace.Time(left);
        return new Parent { Top = peak.ScanNumAtPeakTop, Baseline = baseline, Height = height, Width = width,
            HalfRight = right, LastTime = trace.Time(peak.ScanNumAtPeakTop) + width * 6d };
    }

    private struct Parent
    {
        public int Top, HalfRight;
        public double Baseline, Height, Width, LastTime;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
