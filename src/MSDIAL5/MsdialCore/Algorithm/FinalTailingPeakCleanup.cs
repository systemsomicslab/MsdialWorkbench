using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm;

internal static class FinalTailingPeakCleanup
{
    // Input is mass-sorted by finalization. Always search the original list, never the survivors.
    internal static List<ChromatogramPeakFeature> Filter(List<ChromatogramPeakFeature> features,
        IDataProvider provider, AcquisitionType type, ParameterBase parameter, ICollection<RemovedPeak> removed = null) {
        if (features.Count < 2 || features.Exists(f => f.DriftChromFeatures != null || f.PeakFeature.ChromXsTop.Type != ChromXType.RT)) {
            return features;
        }

        var tolerance = parameter.CentroidMs1Tolerance;
        var options = parameter.PeakPickBaseParam.GetTailingPeakCleanupOptions();
        // Which earlier peaks are looked at also sets how much of the chromatogram is read as evidence. That is the range
        // of the strongest preset for every setting up to it, so the presets differ in their limits only.
        var strongest = TailingPeakCleanupOptions.ForStrength(TailingPeakCleanupStrength.Strong);
        var maxDistance = Math.Max(strongest.MaxDistance, options.MaxDistance);
        var maxHeightRatio = Math.Max(strongest.MaxHeightPercent, options.MaxHeightPercent) / 100d;
        RawSpectra spectra = null;
        (double[] Times, double Interval) sampling = default;
        var retained = new List<ChromatogramPeakFeature>(features.Count);
        var parents = new List<ChromatogramPeakFeature>();
        int first = 0;
        foreach (var candidate in features) {
            var peak = candidate.PeakFeature;
            while (first < features.Count && peak.Mass - features[first].PeakFeature.Mass > tolerance) first++;
            parents.Clear();
            for (int j = first; j < features.Count; j++) {
                var parent = features[j].PeakFeature;
                if (parent.Mass - peak.Mass > tolerance) break;
                // The measured base width bounds the half-height width.
                var distance = peak.ChromXsTop.Value - parent.ChromXsTop.Value;
                if (distance > 0d && distance <= maxDistance * (parent.ChromXsRight.Value - parent.ChromXsLeft.Value)
                    && peak.PeakHeightTop > 0d && peak.PeakHeightTop <= maxHeightRatio * parent.PeakHeightTop
                    && peak.ChromXsTop.Unit == parent.ChromXsTop.Unit) {
                    parents.Add(features[j]);
                }
            }
            if (parents.Count != 0) {
                if (spectra == null) {
                    var scans = provider.LoadMs1Spectrums();
                    spectra = new RawSpectra(scans, parameter.IonMode, type);
                    var polarity = parameter.IonMode == IonMode.Positive ? ScanPolarity.Positive : ScanPolarity.Negative;
                    var times = scans.Where(s => s.ScanPolarity == polarity).Select(s => s.ScanStartTime).ToArray();
                    Array.Sort(times);
                    if (times.Length < 3) return features;
                    sampling = (times, (times[times.Length - 1] - times[0]) / (times.Length - 1));
                }
                if (FindArtifact(candidate, parents, spectra, sampling, parameter, options) is { } artifact) {
                    removed?.Add(artifact);
                    continue;
                }
            }
            retained.Add(candidate);
        }
        return retained;
    }

    private static ChromatogramRange EvidenceRange(ChromatogramPeakFeature candidate,
        List<ChromatogramPeakFeature> parents, (double[] Times, double Interval) sampling, ParameterBase parameter) {
        var peak = candidate.PeakFeature;
        // Time-based smoothing derives its kernel from the mean interval of the extracted trace.
        if (parameter.SmoothingMethod == SmoothingMethod.TimeBasedLinearWeightedMovingAverage) {
            return new ChromatogramRange(parameter.RetentionTimeBegin, parameter.RetentionTimeEnd, ChromXType.RT, peak.ChromXsTop.Unit);
        }
        double begin = peak.ChromXsLeft.Value, end = peak.ChromXsRight.Value, width = 0d;
        foreach (var parent in parents) {
            var p = parent.PeakFeature;
            begin = Math.Min(begin, p.ChromXsLeft.Value);
            end = Math.Max(end, p.ChromXsRight.Value);
            width = Math.Max(width, p.ChromXsRight.Value - p.ChromXsLeft.Value);
        }
        // Reserve the noise flanks first, then pad by both elapsed time and actual MS1 scans.
        begin -= width;
        end += width;
        var times = sampling.Times;
        int support = 2 * Math.Max(0, parameter.SmoothingLevel) + 1;
        double margin = sampling.Interval * support;
        int left = Array.BinarySearch(times, begin), right = Array.BinarySearch(times, end);
        if (left < 0) left = ~left;
        if (right < 0) right = ~right - 1;
        begin = Math.Min(begin - margin, times[Math.Max(0, left - support)]);
        end = Math.Max(end + margin, times[Math.Min(times.Length - 1, right + support)]);
        return new ChromatogramRange(begin, end, ChromXType.RT, peak.ChromXsTop.Unit);
    }

    // The removed peak's record, or null when the peak stays.
    private static RemovedPeak FindArtifact(ChromatogramPeakFeature candidate, List<ChromatogramPeakFeature> parents,
        RawSpectra spectra, (double[] Times, double Interval) sampling, ParameterBase parameter, TailingPeakCleanupOptions options) {
        var peak = candidate.PeakFeature;
        var range = EvidenceRange(candidate, parents, sampling, parameter);
        using var raw = spectra.GetMS1ExtractedChromatogram(new MzRange(peak.Mass, parameter.CentroidMs1Tolerance), range);
        // RawSpectrum.Index can be sparse (interleaved MS2); it is not a local EIC offset.
        var offsets = new Dictionary<int, int>(raw.Length);
        for (int i = 0; i < raw.Length; i++) {
            if (offsets.ContainsKey(raw.Id(i))) return null;
            offsets.Add(raw.Id(i), i);
        }
        var target = Map(candidate, offsets);
        if (target == null) return null;
        using var smoothed = raw.ChromatogramSmoothing(parameter.SmoothingMethod, parameter.SmoothingLevel);
        var paired = new List<PeakDetectionResult>(parents.Count + 1);
        var features = new Dictionary<PeakDetectionResult, ChromatogramPeakFeature>(parents.Count);
        foreach (var parent in parents) {
            var mapped = Map(parent, offsets);
            if (mapped != null && ValidateParent(mapped, smoothed, parameter.SmoothingLevel)
                && mapped.ScanNumAtPeakTop < target.ScanNumAtPeakTop) {
                paired.Add(mapped);
                features[mapped] = parent;
            }
        }
        if (paired.Count == 0) return null;
        paired.Add(target);
        // Only the candidate is judged at its own final mass. Never transfer a parent's verdict.
        var evidence = new Dictionary<PeakDetectionResult, TailingPeakEvidence>();
        TailingPeakCleanup.RemoveArtifacts(paired, smoothed, options, raw, evidence);
        return evidence.TryGetValue(target, out var found) ? RemovedPeak.OnTail(candidate, features[found.LargerPeak], found) : null;
    }

    private static bool ValidateParent(PeakDetectionResult mapped, Chromatogram trace, int level) {
        int left = mapped.ScanNumAtLeftPeakEdge, right = mapped.ScanNumAtRightPeakEdge;
        int top = mapped.ScanNumAtPeakTop, radius = Math.Max(1, level);
        int lo = Math.Max(left + 1, top - radius), hi = Math.Min(right - 1, top + radius);
        for (int i = lo; i <= hi; i++) {
            if (trace.Intensity(i) > trace.Intensity(top)) top = i;
        }
        // A nearby mass may contribute only a slope or plateau on this EIC.
        double apex = trace.Intensity(top);
        double epsilon = Math.Abs(apex) * 1e-12;
        for (int i = Math.Min(lo, top - 1); i <= Math.Max(hi, top + 1); i++) {
            if (i != top && trace.Intensity(i) >= apex - epsilon) return false;
        }
        double baseline = Math.Min(trace.Intensity(left), trace.Intensity(right));
        if (!(apex > Math.Max(trace.Intensity(left), trace.Intensity(right)))) return false;
        double half = baseline + (apex - baseline) * .5d;
        int l = top, r = top;
        while (l > left && trace.Intensity(l) > half) l--;
        while (r < right && trace.Intensity(r) > half) r++;
        if (!(trace.Intensity(l) <= half && trace.Intensity(r) <= half)) return false;
        mapped.ScanNumAtPeakTop = top;
        return true;
    }

    private static PeakDetectionResult Map(ChromatogramPeakFeature feature, Dictionary<int, int> offsets) {
        if (!offsets.TryGetValue(feature.MS1RawSpectrumIdLeft, out int left)
            || !offsets.TryGetValue(feature.MS1RawSpectrumIdTop, out int top)
            || !offsets.TryGetValue(feature.MS1RawSpectrumIdRight, out int right)
            || left >= top || top >= right) return null;
        return new PeakDetectionResult {
            ScanNumAtLeftPeakEdge = left,
            ScanNumAtPeakTop = top,
            ScanNumAtRightPeakEdge = right,
        };
    }
}
