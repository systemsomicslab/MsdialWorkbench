using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Extension;
using CompMs.Common.Utility;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm.Alignment;

/// <summary>
/// Measures how far the detected peaks of each alignment row rise above the valleys beside them, for
/// <see cref="LadderNoiseRowCleanup"/>.
/// </summary>
/// <remarks>
/// The edge of a detected peak can sit on its own shoulder, and then the rise above that edge is far less than the rise
/// above the valley behind it. The valleys are read from the raw data, which the alignment opens for every file anyway to
/// fill its gaps, so nothing has to be stored with the peaks and a project of any age can be aligned with the cleanup.
/// First every detected peak is added, then each file is measured once, and then the rows are asked for.
/// </remarks>
public sealed class LadderNoiseRowMeter
{
    private readonly ParameterBase _parameter;
    private readonly double _maxRisePercent;
    private readonly Dictionary<AlignmentSpotProperty, Row> _rows = new();
    private readonly Dictionary<int, List<Peak>> _peaks = new();

    public LadderNoiseRowMeter(ParameterBase parameter) {
        _parameter = parameter ?? throw new ArgumentNullException(nameof(parameter));
        _maxRisePercent = parameter.AlignmentBaseParam.GetLadderNoiseRowCleanupOptions().MaxRisePercent;
    }

    /// <summary>Adds a peak that was detected in its file; one that is gap-filled is left out.</summary>
    public void Add(AlignmentSpotProperty spot, AlignmentChromPeakFeature peak) {
        if (peak.PeakID < 0) return;
        if (!_rows.TryGetValue(spot, out var row)) {
            _rows.Add(spot, row = new Row());
        }
        row.RisePercent = Math.Max(row.RisePercent, LadderNoiseRowCleanup.RisePercent(peak));
        // The rise above a valley is at least that above the edge, so a peak that stands clear of its edges, and with it
        // every other peak of the row, needs no trace.
        if (row.RisePercent >= _maxRisePercent) return;
        if (!_peaks.TryGetValue(peak.FileID, out var peaks)) {
            _peaks.Add(peak.FileID, peaks = new List<Peak>());
        }
        peaks.Add(new Peak(row, peak));
    }

    /// <summary>Measures the peaks of one file on the smoothed chromatograms of their own m/z.</summary>
    /// <param name="spectra">The spectra that <paramref name="ms1Spectra"/> was made from, in order of their index.</param>
    /// <param name="numThreads">Peaks measured at once. The result does not depend on it.</param>
    public void Measure(int fileId, Ms1Spectra ms1Spectra, IReadOnlyList<RawSpectrum> spectra, int numThreads) {
        if (!_peaks.TryGetValue(fileId, out var peaks)) return;
        _peaks.Remove(fileId);
        var rises = new double[peaks.Count];
        Parallel.For(0, rises.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, numThreads) }, i => {
            if (peaks[i].Row.RisePercent < _maxRisePercent) {
                rises[i] = RiseAboveValleys(peaks[i], ms1Spectra, spectra) ?? 100d;
            }
        });
        for (int i = 0; i < rises.Length; i++) {
            peaks[i].Row.RisePercent = Math.Max(peaks[i].Row.RisePercent, rises[i]);
        }
    }

    /// <summary>
    /// The largest rise of the detected peaks of the row, in % of the height. It is exact only below the maximum rise,
    /// where the row can be removed. 100, so that the row stays, when a peak was not found in the raw data.
    /// </summary>
    public double RisePercent(AlignmentSpotProperty spot) => _rows.TryGetValue(spot, out var row) ? row.RisePercent : 100d;

    private double? RiseAboveValleys(Peak peak, Ms1Spectra ms1Spectra, IReadOnlyList<RawSpectrum> spectra) {
        // The scans say where the peak is; its retention times may have been corrected for the alignment.
        if (TimeOf(peak.Left, spectra) is not { } left || TimeOf(peak.Right, spectra) is not { } right || !(left < right)) return null;
        var margin = (right - left) * (LadderNoiseRowCleanup.ValleyLimitInWidths + 1d);
        using var trace = ms1Spectra.GetMs1ExtractedChromatogram(peak.Mass, _parameter.CentroidMs1Tolerance, new ChromatogramRange(left - margin, right + margin, ChromXType.RT, ChromXUnit.Min));
        using var smoothed = trace.ChromatogramSmoothing(_parameter.SmoothingMethod, _parameter.SmoothingLevel);
        return LadderNoiseRowCleanup.RiseAboveValleys(smoothed, peak.Left, peak.Top, peak.Right);
    }

    private static double? TimeOf(int scan, IReadOnlyList<RawSpectrum> spectra) {
        var i = spectra.LowerBound(scan, (spectrum, id) => spectrum.Index.CompareTo(id));
        return i < spectra.Count && spectra[i].Index == scan ? spectra[i].ScanStartTime : null;
    }

    private sealed class Row
    {
        public double RisePercent;
    }

    private readonly struct Peak
    {
        public Peak(Row row, AlignmentChromPeakFeature peak) {
            Row = row;
            (Mass, Left, Top, Right) = (peak.Mass, peak.MS1RawSpectrumIdLeft, peak.MS1RawSpectrumIdTop, peak.MS1RawSpectrumIdRight);
        }

        public Row Row { get; }
        public double Mass { get; }
        public int Left { get; }
        public int Top { get; }
        public int Right { get; }
    }
}
