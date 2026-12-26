using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CompMs.App.Msdial.Model.MsResult;

// Exploratory GC spectra only. Batch processing retains DataAccess's existing numerical contract.
internal static class GcmsSpectrumMath
{
    public static RawPeakElement[] SortByMassIfNeeded(RawPeakElement[] peaks) {
        for (var i = 1; i < peaks.Length; i++) {
            if (peaks[i].Mz < peaks[i - 1].Mz) {
                var sorted = (RawPeakElement[])peaks.Clone();
                Array.Sort(sorted, static (left, right) => left.Mz.CompareTo(right.Mz));
                return sorted;
            }
        }
        return peaks;
    }

    private static List<SpectrumPeak> CombineNominal(IEnumerable<SpectrumPeak> peaks, CancellationToken token) {
        var ions = new Dictionary<long, double>();
        foreach (var peak in peaks) {
            token.ThrowIfCancellationRequested();
            var ion = (long)Math.Floor(peak.Mass + .5);
            ions.TryGetValue(ion, out var intensity);
            ions[ion] = intensity + peak.Intensity;
        }
        return BuildNominalResult(ions);
    }

    public static List<SpectrumPeak> Combine(IReadOnlyList<RawPeakElement[]> scans, AccuracyType accuracy, double tolerance, CancellationToken token = default) {
        if (accuracy == AccuracyType.IsNominal) {
            var ions = new Dictionary<long, double>();
            for (var s = 0; s < scans.Count; s++) {
                token.ThrowIfCancellationRequested();
                var peaks = scans[s];
                for (var i = 0; i < peaks.Length; i++) {
                    var ion = (long)Math.Floor(peaks[i].Mz + .5);
                    ions.TryGetValue(ion, out var intensity);
                    ions[ion] = intensity + peaks[i].Intensity;
                }
            }
            return BuildNominalResult(ions);
        }

        ValidateTolerance(tolerance);
        var total = 0;
        for (var s = 0; s < scans.Count; s++) {
            total += scans[s].Length;
        }
        var buffer = new (double Mass, double Intensity)[total];
        var offset = 0;
        for (var s = 0; s < scans.Count; s++) {
            token.ThrowIfCancellationRequested();
            var peaks = scans[s];
            for (var i = 0; i < peaks.Length; i++) {
                buffer[offset++] = (peaks[i].Mz, peaks[i].Intensity);
            }
        }
        return ClusterAccurate(buffer, tolerance, token);
    }

    private static List<SpectrumPeak> BuildNominalResult(Dictionary<long, double> ions) {
        var keys = new long[ions.Count];
        ions.Keys.CopyTo(keys, 0);
        Array.Sort(keys);
        var result = new List<SpectrumPeak>(keys.Length);
        for (var i = 0; i < keys.Length; i++) {
            result.Add(new SpectrumPeak(keys[i], ions[keys[i]]));
        }
        return result;
    }

    private static List<SpectrumPeak> ClusterAccurate((double Mass, double Intensity)[] buffer, double tolerance, CancellationToken token) {
        if (buffer.Length == 0) {
            return new List<SpectrumPeak>();
        }
        Array.Sort(buffer, static (left, right) => {
            var comparison = left.Mass.CompareTo(right.Mass);
            return comparison != 0 ? comparison : right.Intensity.CompareTo(left.Intensity);
        });
        var result = new List<SpectrumPeak>();
        SpectrumPeak? cluster = null;
        double anchor = 0, maximum = 0;
        // A cluster spans at most one tolerance from its first mass; adjacent matches cannot chain.
        for (var i = 0; i < buffer.Length; i++) {
            if ((i & 4095) == 0) {
                token.ThrowIfCancellationRequested();
            }
            var peak = buffer[i];
            if (cluster is null || peak.Mass > anchor + tolerance) {
                cluster = new SpectrumPeak(peak.Mass, peak.Intensity);
                result.Add(cluster);
                anchor = peak.Mass;
                maximum = peak.Intensity;
            }
            else {
                cluster.Intensity += peak.Intensity;
                if (peak.Intensity > maximum) {
                    cluster.Mass = peak.Mass;
                    maximum = peak.Intensity;
                }
            }
        }
        return result;
    }

    public static List<SpectrumPeak> Subtract(IReadOnlyList<SpectrumPeak> target, IReadOnlyList<SpectrumPeak> background,
        AccuracyType accuracy, double tolerance, CancellationToken token = default) {
        if (accuracy == AccuracyType.IsNominal) {
            var backgrounds = CombineNominal(background, token).ToDictionary(peak => peak.Mass, peak => peak.Intensity);
            return CombineNominal(target, token)
                .Select(peak => new SpectrumPeak(peak.Mass, peak.Intensity - (backgrounds.TryGetValue(peak.Mass, out var value) ? value : 0)))
                .Where(peak => peak.Intensity > 0).ToList();
        }

        ValidateTolerance(tolerance);
        var orderedTarget = target.OrderBy(peak => peak.Mass).ToList();
        var orderedBackground = background.OrderBy(peak => peak.Mass).ToArray();
        var (matched, _) = MatchAccuratePeaks(orderedTarget, orderedBackground, tolerance, token);
        var subtractedIntensities = new double[orderedTarget.Count];
        for (var i = 0; i < orderedTarget.Count; i++) {
            subtractedIntensities[i] = orderedTarget[i].Intensity;
        }
        foreach (var (targetIndex, backgroundIndex) in matched) {
            subtractedIntensities[targetIndex] -= orderedBackground[backgroundIndex].Intensity;
        }
        var result = new List<SpectrumPeak>(orderedTarget.Count);
        for (var i = 0; i < orderedTarget.Count; i++) {
            if (subtractedIntensities[i] > 0) {
                result.Add(new SpectrumPeak(orderedTarget[i].Mass, subtractedIntensities[i]));
            }
        }
        return result;
    }

    public static (List<SpectrumPeak> Background, List<SpectrumPeak> Subtracted) SubtractMaximum(
        IReadOnlyList<SpectrumPeak> target,
        IEnumerable<IReadOnlyList<SpectrumPeak>> backgrounds,
        AccuracyType accuracy,
        double tolerance,
        CancellationToken token = default) {
        var isNominal = accuracy == AccuracyType.IsNominal;
        if (!isNominal) {
            ValidateTolerance(tolerance);
        }
        var normalizedTarget = isNominal
            ? CombineNominal(target, token)
            : target.OrderBy(peak => peak.Mass).ToList();
        var targetCount = normalizedTarget.Count;
        var maximum = new double[targetCount];
        Dictionary<double, double>? nominalBackgroundMax = isNominal ? new Dictionary<double, double>() : null;
        List<(double Mass, double Intensity)>? unmatchedAccurateBackgrounds = !isNominal ? new List<(double Mass, double Intensity)>() : null;

        foreach (var background in backgrounds) {
            token.ThrowIfCancellationRequested();
            if (isNominal) {
                var byMass = CombineNominal(background, token);
                var lookup = new Dictionary<double, double>(byMass.Count);
                for (var b = 0; b < byMass.Count; b++) {
                    var peak = byMass[b];
                    lookup[peak.Mass] = peak.Intensity;
                    if (!nominalBackgroundMax!.TryGetValue(peak.Mass, out var currentMax) || peak.Intensity > currentMax) {
                        nominalBackgroundMax[peak.Mass] = peak.Intensity;
                    }
                }
                for (var i = 0; i < targetCount; i++) {
                    if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                    if (lookup.TryGetValue(normalizedTarget[i].Mass, out var intensity) && intensity > maximum[i]) {
                        maximum[i] = intensity;
                    }
                }
                continue;
            }

            var orderedBackground = background.OrderBy(peak => peak.Mass).ToArray();
            var (matched, matchedBackgrounds) = MatchAccuratePeaks(normalizedTarget, orderedBackground, tolerance, token);
            foreach (var (targetIndex, backgroundIndex) in matched) {
                maximum[targetIndex] = Math.Max(maximum[targetIndex], orderedBackground[backgroundIndex].Intensity);
            }
            for (var j = 0; j < orderedBackground.Length; j++) {
                if (!matchedBackgrounds[j] && orderedBackground[j].Intensity > 0) {
                    unmatchedAccurateBackgrounds!.Add((orderedBackground[j].Mass, orderedBackground[j].Intensity));
                }
            }
        }

        var backgroundResult = new List<SpectrumPeak>(targetCount);
        var subtractedResult = new List<SpectrumPeak>(targetCount);
        for (var i = 0; i < targetCount; i++) {
            token.ThrowIfCancellationRequested();
            if (!isNominal && maximum[i] > 0) {
                backgroundResult.Add(new SpectrumPeak(normalizedTarget[i].Mass, maximum[i]));
            }
            var remaining = normalizedTarget[i].Intensity - maximum[i];
            if (remaining > 0) {
                subtractedResult.Add(new SpectrumPeak(normalizedTarget[i].Mass, remaining));
            }
        }
        if (isNominal) {
            foreach (var pair in nominalBackgroundMax!.OrderBy(entry => entry.Key)) {
                if (pair.Value > 0) {
                    backgroundResult.Add(new SpectrumPeak(pair.Key, pair.Value));
                }
            }
        }
        else if (unmatchedAccurateBackgrounds!.Count > 0) {
            backgroundResult.AddRange(ClusterAccurateMax(unmatchedAccurateBackgrounds.ToArray(), tolerance, token));
            backgroundResult.Sort(static (left, right) => left.Mass.CompareTo(right.Mass));
        }
        return (backgroundResult, subtractedResult);
    }

    // Global closest-pair matching within inclusive Da bounds; ties prefer lower target then background index.
    private static (List<(int Target, int Background)> Matched, bool[] MatchedBackgrounds) MatchAccuratePeaks(
        IReadOnlyList<SpectrumPeak> orderedTarget,
        IReadOnlyList<SpectrumPeak> orderedBackground,
        double tolerance,
        CancellationToken token) {
        var targetCount = orderedTarget.Count;
        var matches = new List<(int Target, int Background, double Distance)>();
        var left = 0;
        for (var i = 0; i < targetCount; i++) {
            token.ThrowIfCancellationRequested();
            var mass = orderedTarget[i].Mass;
            while (left < orderedBackground.Count && orderedBackground[left].Mass < mass - tolerance) left++;
            for (var j = left; j < orderedBackground.Count && orderedBackground[j].Mass <= mass + tolerance; j++) {
                matches.Add((i, j, Math.Abs(orderedBackground[j].Mass - mass)));
            }
        }
        var matchedTargets = new bool[targetCount];
        var matchedBackgrounds = new bool[orderedBackground.Count];
        var matched = new List<(int Target, int Background)>();
        foreach (var (targetIndex, backgroundIndex, _) in matches
            .OrderBy(match => match.Distance)
            .ThenBy(match => match.Target)
            .ThenBy(match => match.Background)) {
            token.ThrowIfCancellationRequested();
            if (!matchedTargets[targetIndex] && !matchedBackgrounds[backgroundIndex]) {
                matchedTargets[targetIndex] = true;
                matchedBackgrounds[backgroundIndex] = true;
                matched.Add((targetIndex, backgroundIndex));
            }
        }
        return (matched, matchedBackgrounds);
    }

    private static List<SpectrumPeak> ClusterAccurateMax((double Mass, double Intensity)[] buffer, double tolerance, CancellationToken token) {
        if (buffer.Length == 0) {
            return new List<SpectrumPeak>();
        }
        Array.Sort(buffer, static (left, right) => {
            var comparison = left.Mass.CompareTo(right.Mass);
            return comparison != 0 ? comparison : right.Intensity.CompareTo(left.Intensity);
        });
        var result = new List<SpectrumPeak>();
        SpectrumPeak? cluster = null;
        double anchor = 0;
        for (var i = 0; i < buffer.Length; i++) {
            if ((i & 4095) == 0) {
                token.ThrowIfCancellationRequested();
            }
            var peak = buffer[i];
            if (cluster is null || peak.Mass > anchor + tolerance) {
                cluster = new SpectrumPeak(peak.Mass, peak.Intensity);
                result.Add(cluster);
                anchor = peak.Mass;
            }
            else if (peak.Intensity > cluster.Intensity) {
                cluster.Mass = peak.Mass;
                cluster.Intensity = peak.Intensity;
            }
        }
        return result;
    }

    private static void ValidateTolerance(double tolerance) {
        if (tolerance <= 0 || double.IsNaN(tolerance) || double.IsInfinity(tolerance)) {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "MS1 tolerance must be a finite positive value in Da.");
        }
    }
}
