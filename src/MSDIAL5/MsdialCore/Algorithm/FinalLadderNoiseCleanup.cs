using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm;

/// <summary>
/// Removes the detected peaks that <see cref="LadderNoiseCleanup"/> takes for noise. Each is judged on the chromatogram
/// of its own final m/z, extracted and smoothed as the detection did.
/// </summary>
internal static class FinalLadderNoiseCleanup
{
    /// <param name="features">The peaks of one file in order of m/z.</param>
    /// <param name="numThreads">Peaks judged at once. The result does not depend on it.</param>
    /// <param name="removed">Receives the removed peaks with what was measured on them.</param>
    internal static List<ChromatogramPeakFeature> Filter(List<ChromatogramPeakFeature> features,
        IDataProvider provider, AcquisitionType type, ParameterBase parameter, int numThreads, ICollection<RemovedPeak> removed = null) {
        if (features.Exists(f => f.DriftChromFeatures != null || f.PeakFeature.ChromXsTop.Type != ChromXType.RT)) {
            return features;
        }
        var options = parameter.PeakPickBaseParam.GetLadderNoiseCleanupOptions();
        var candidates = Enumerable.Range(0, features.Count).Where(i => {
            var peak = features[i].PeakFeature;
            return LadderNoiseCleanup.CanBeNoise(peak.PeakHeightLeft, peak.PeakHeightTop, peak.PeakHeightRight, options);
        }).ToArray();
        if (candidates.Length == 0) {
            return features;
        }

        var spectra = new RawSpectra(provider.LoadMs1Spectrums(), parameter.IonMode, type);
        var range = new ChromatogramRange(parameter.RetentionTimeBegin, parameter.RetentionTimeEnd, ChromXType.RT, ChromXUnit.Min);
        // Every trace of the file has the same scans. RawSpectrum.Index can be sparse; it is not a position in the trace.
        var positions = new Dictionary<int, int>();
        using (var trace = spectra.GetMS1ExtractedChromatogram(new MzRange(features[candidates[0]].PeakFeature.Mass, parameter.CentroidMs1Tolerance), range)) {
            for (int i = 0; i < trace.Length; i++) {
                if (positions.ContainsKey(trace.Id(i))) return features;
                positions.Add(trace.Id(i), i);
            }
        }
        int PositionOf(int id) => positions.TryGetValue(id, out var position) ? position : -1;

        // The traces come from one sweep over the spectra, several times faster than one search per peak, and are judged
        // as they come.
        var evidence = new LadderNoiseEvidence[features.Count];
        var traces = spectra.GetMS1ExtractedChromatograms(candidates.Select(i => features[i].PeakFeature.Mass), parameter.CentroidMs1Tolerance, range)
            .Zip(candidates, (trace, i) => (Trace: trace, Index: i));
        Parallel.ForEach(Partitioner.Create(traces, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, numThreads) }, item => {
            var (raw, i) = item;
            var feature = features[i];
            using var _ = raw;
            using var smoothed = raw.ChromatogramSmoothing(parameter.SmoothingMethod, parameter.SmoothingLevel);
            evidence[i] = LadderNoiseCleanup.Examine(new PeakDetectionResult {
                ScanNumAtLeftPeakEdge = PositionOf(feature.MS1RawSpectrumIdLeft),
                ScanNumAtPeakTop = PositionOf(feature.MS1RawSpectrumIdTop),
                ScanNumAtRightPeakEdge = PositionOf(feature.MS1RawSpectrumIdRight),
            }, smoothed, options);
        });

        var noise = LadderNoiseCleanup.SelectNoise(
            features.Select(f => f.PeakFeature.Mass).ToArray(),
            features.Select((f, i) => evidence[i]?.Top ?? PositionOf(f.MS1RawSpectrumIdTop)).ToArray(),
            evidence, parameter.CentroidMs1Tolerance);
        var retained = new List<ChromatogramPeakFeature>(features.Count);
        for (int i = 0; i < features.Count; i++) {
            if (noise[i]) {
                removed?.Add(RemovedPeak.OnLadder(features[i], evidence[i]));
            }
            else {
                retained.Add(features[i]);
            }
        }
        return retained;
    }
}
