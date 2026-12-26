using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Model.MsResult;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Gcms;

internal sealed class GcmsTicFileSource(GcmsTicDataCache cache, AnalysisFileBean file, ChromatogramRange range, PeakPickBaseParameter parameter, IonMode ionMode)
{
    private readonly object _sync = new();
    private Dictionary<(string type, double mz, double tolerance, SmoothingMethod smoothing, int level), ValuePeak[]> _curves = [];
    private SmoothingMethod _appliedSmoothing;
    private int _appliedLevel;
    private long _prepareGeneration;

    public IWholeChromatogramLoader TicLoader => new PreparedLoader(this, "TIC");
    internal bool HasCachedSpectra => cache.IsCached(file);
    public IWholeChromatogramLoader BpcLoader => new PreparedLoader(this, "BPC");
    public IWholeChromatogramLoader<(double, double)> EicLoader => new PreparedEicLoader(this);

    public async Task<PreparedCurves> PrepareAsync(IReadOnlyList<PeakFeatureSearchValue> separateIons, double overlayMz, double overlayTolerance, CancellationToken token) {
        var smoothing = parameter.SmoothingMethod;
        var level = parameter.SmoothingLevel;
        long generation;
        var wanted = new HashSet<(string type, double mz, double tolerance, SmoothingMethod smoothing, int level)> {
            ("TIC", 0d, 0d, smoothing, level),
            ("BPC", 0d, 0d, smoothing, level),
        };
        foreach (var ion in separateIons.Where(ion => ion.Mass > 0 && ion.MassTolerance > 0)) {
            wanted.Add(("EIC", ion.Mass, ion.MassTolerance, smoothing, level));
        }
        if (overlayMz > 0 && overlayTolerance > 0) {
            wanted.Add(("EIC", overlayMz, overlayTolerance, smoothing, level));
        }
        Dictionary<(string type, double mz, double tolerance, SmoothingMethod smoothing, int level), ValuePeak[]> prepared;
        lock (_sync) {
            generation = ++_prepareGeneration;
            prepared = _curves.Where(pair => wanted.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
        }
        var missing = wanted.Where(key => !prepared.ContainsKey(key)).ToArray();
        if (missing.Length > 0) {
            var spectra = await cache.LoadAsync(file, null, token).ConfigureAwait(false);
            await Task.Run(() => ExtractMissing(spectra, missing, smoothing, level, prepared, token), token).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();
        lock (_sync) {
            token.ThrowIfCancellationRequested();
        }
        return new PreparedCurves(generation, prepared);
    }

    private void ExtractMissing(
        IReadOnlyList<RawSpectrum> spectra,
        (string type, double mz, double tolerance, SmoothingMethod smoothing, int level)[] missing,
        SmoothingMethod smoothing,
        int level,
        Dictionary<(string type, double mz, double tolerance, SmoothingMethod smoothing, int level), ValuePeak[]> prepared,
        CancellationToken token) {
        var polarity = ionMode switch {
            IonMode.Positive => ScanPolarity.Positive,
            IonMode.Negative => ScanPolarity.Negative,
            _ => throw new ArgumentException($"IonMode {ionMode} is not supported."),
        };
        var ms1Scans = new List<RawSpectrum>(spectra.Count);
        var prevRt = double.NegativeInfinity;
        var sorted = true;
        for (var i = 0; i < spectra.Count; i++) {
            var scan = spectra[i];
            if (scan.MsLevel != 1 || scan.ScanPolarity != polarity) {
                continue;
            }
            var rt = scan.ScanStartTime;
            if (rt < range.Begin || rt > range.End) {
                continue;
            }
            if (rt < prevRt) {
                sorted = false;
            }
            prevRt = rt;
            ms1Scans.Add(scan);
        }
        if (!sorted) {
            ms1Scans.Sort(static (left, right) => left.ScanStartTime.CompareTo(right.ScanStartTime));
        }

        var count = ms1Scans.Count;
        (string type, double mz, double tolerance, SmoothingMethod smoothing, int level)? ticKey = null;
        (string type, double mz, double tolerance, SmoothingMethod smoothing, int level)? bpcKey = null;
        var eicKeys = new List<(string type, double mz, double tolerance, SmoothingMethod smoothing, int level)>();
        foreach (var key in missing) {
            if (key.type == "TIC") ticKey = key;
            else if (key.type == "BPC") bpcKey = key;
            else eicKeys.Add(key);
        }

        if (ticKey is not null || bpcKey is not null) {
            var ticPeaks = ticKey is not null ? new ValuePeak[count] : null;
            var bpcPeaks = bpcKey is not null ? new ValuePeak[count] : null;
            for (var i = 0; i < count; i++) {
                if ((i & 511) == 0) token.ThrowIfCancellationRequested();
                var scan = ms1Scans[i];
                var elements = scan.Spectrum ?? Array.Empty<RawPeakElement>();
                var summed = 0d;
                var baseInt = 0d;
                var baseMz = 0d;
                for (var p = 0; p < elements.Length; p++) {
                    var intensity = elements[p].Intensity;
                    summed += intensity;
                    if (baseInt < intensity) {
                        baseInt = intensity;
                        baseMz = elements[p].Mz;
                    }
                }
                if (ticPeaks is not null) ticPeaks[i] = new ValuePeak(scan.Index, scan.ScanStartTime, baseMz, summed);
                if (bpcPeaks is not null) bpcPeaks[i] = new ValuePeak(scan.Index, scan.ScanStartTime, baseMz, baseInt);
            }
            if (ticKey is { } tk && ticPeaks is not null) prepared[tk] = Smooth(ticPeaks, smoothing, level, range.Type, range.Unit);
            if (bpcKey is { } bk && bpcPeaks is not null) prepared[bk] = Smooth(bpcPeaks, smoothing, level, range.Type, range.Unit);
        }

        if (eicKeys.Count > 0) {
            eicKeys.Sort(static (left, right) => (left.mz - left.tolerance).CompareTo(right.mz - right.tolerance));
            var eicArrays = new ValuePeak[eicKeys.Count][];
            for (var q = 0; q < eicKeys.Count; q++) {
                eicArrays[q] = new ValuePeak[count];
            }
            for (var i = 0; i < count; i++) {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var scan = ms1Scans[i];
                var elements = GcmsSpectrumMath.SortByMassIfNeeded(scan.Spectrum ?? Array.Empty<RawPeakElement>());
                var scanIndex = scan.Index;
                var rt = scan.ScanStartTime;
                var prevLo = 0;
                for (var q = 0; q < eicKeys.Count; q++) {
                    var key = eicKeys[q];
                    var inf = key.mz - key.tolerance;
                    var sup = key.mz + key.tolerance;
                    var start = LowerBoundMz(elements, prevLo, inf);
                    prevLo = start;
                    var summed = 0d;
                    var baseInt = 0d;
                    var baseMz = key.mz;
                    for (var p = start; p < elements.Length; p++) {
                        var mz = elements[p].Mz;
                        if (mz > sup) break;
                        var intensity = elements[p].Intensity;
                        summed += intensity;
                        if (baseInt < intensity) {
                            baseInt = intensity;
                            baseMz = mz;
                        }
                    }
                    eicArrays[q][i] = new ValuePeak(scanIndex, rt, baseMz, summed);
                }
            }
            for (var q = 0; q < eicKeys.Count; q++) {
                prepared[eicKeys[q]] = Smooth(eicArrays[q], smoothing, level, range.Type, range.Unit);
            }
        }
    }

    private static int LowerBoundMz(RawPeakElement[] elements, int lo, double target) {
        var hi = elements.Length;
        while (lo < hi) {
            var mid = lo + ((hi - lo) >> 1);
            if (elements[mid].Mz < target) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static ValuePeak[] Smooth(ValuePeak[] peaks, SmoothingMethod method, int level, ChromXType type, ChromXUnit unit) {
        if (peaks.Length == 0 || level <= 0) {
            return peaks;
        }
        using var chromatogram = new Chromatogram(peaks, type, unit);
        using var smoothed = chromatogram.ChromatogramSmoothing(method, level);
        var items = smoothed.AsPeakArray();
        var result = new ValuePeak[items.Count];
        for (var i = 0; i < items.Count; i++) {
            var peak = items[i];
            result[i] = new ValuePeak(peak.ID, peak.ChromXs.Value, peak.Mass, peak.Intensity);
        }
        return result;
    }

    public void CommitPrepared(PreparedCurves prepared) {
        if (prepared is null) {
            throw new ArgumentNullException(nameof(prepared));
        }
        lock (_sync) {
            if (prepared.Generation != _prepareGeneration) {
                return;
            }
            // Keep applied settings only; changing ions must not accumulate a history of chromatograms.
            _curves = prepared.Curves;
            var settings = prepared.Curves.Keys.First();
            _appliedSmoothing = settings.smoothing;
            _appliedLevel = settings.level;
        }
    }

    public sealed class PreparedCurves {
        private readonly Dictionary<(string type, double mz, double tolerance, SmoothingMethod smoothing, int level), ValuePeak[]> _curves;

        internal PreparedCurves(long generation,
            Dictionary<(string type, double mz, double tolerance, SmoothingMethod smoothing, int level), ValuePeak[]> curves) {
            Generation = generation;
            _curves = curves;
        }

        internal long Generation { get; }
        internal Dictionary<(string type, double mz, double tolerance, SmoothingMethod smoothing, int level), ValuePeak[]> Curves => _curves;
    }

    private DisplayChromatogram Load(string type, double mz = 0d, double tolerance = 0d) {
        ValuePeak[] points;
        lock (_sync) {
            if (!_curves.TryGetValue((type, mz, tolerance, _appliedSmoothing, _appliedLevel), out var cached)) {
                throw new InvalidOperationException("Prepare chromatogram curves before displaying them.");
            }
            points = (ValuePeak[])cached.Clone();
        }
        return type == "EIC"
            ? new DisplayExtractedIonChromatogram(new ExtractedIonChromatogram(points, range.Type, range.Unit, mz), tolerance, ionMode)
            : new DisplayChromatogram(new Chromatogram(points, range.Type, range.Unit));
    }

    private sealed class PreparedLoader(GcmsTicFileSource source, string type) : IWholeChromatogramLoader {
        public DisplayChromatogram LoadChromatogram() => source.Load(type);
    }

    private sealed class PreparedEicLoader(GcmsTicFileSource source) : IWholeChromatogramLoader<(double, double)> {
        public DisplayChromatogram LoadChromatogram((double, double) state) => source.Load("EIC", state.Item1, state.Item2);
    }
}
