using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.MsResult
{
    internal sealed class AccumulatedMs1SpectrumResult
    {
        public AccumulatedMs1SpectrumResult(MSScanProperty rawTarget, MSScanProperty background, MSScanProperty subtracted, int targetScanCount, int backgroundScanCount, int excludedTargetScanCount = 0, IReadOnlyList<int>? targetScanNumbers = null) {
            RawTarget = rawTarget;
            Background = background;
            Subtracted = subtracted;
            TargetScanCount = targetScanCount;
            BackgroundScanCount = backgroundScanCount;
            ExcludedTargetScanCount = excludedTargetScanCount;
            TargetScanNumbers = targetScanNumbers ?? Array.Empty<int>();
        }

        public MSScanProperty RawTarget { get; }
        public MSScanProperty Background { get; }
        public MSScanProperty Subtracted { get; }
        public int TargetScanCount { get; }
        public int BackgroundScanCount { get; }
        public int ExcludedTargetScanCount { get; }
        public IReadOnlyList<int> TargetScanNumbers { get; }
    }

    internal sealed class AccumulateSpectraUsecase
    {
        private readonly IDataProvider _provider;
        private readonly PeakPickBaseParameter _parameter;
        private readonly IonMode _ionMode;
        private readonly AcquisitionType _acquisitionType;
        private readonly AccuracyType? _accuracyType;
        private readonly MSDataType _dataType;
        private readonly float _profileAmplitudeCutoff;
        private readonly float _profileRelativeAmplitudeCutoff;

        public AccumulateSpectraUsecase(
            IDataProvider provider, PeakPickBaseParameter parameter, IonMode ionMode, AcquisitionType acquisitionType,
            AccuracyType? accuracyType = null, MSDataType dataType = MSDataType.Centroid,
            float profileAmplitudeCutoff = 0f, float profileRelativeAmplitudeCutoff = 0f)
        {
            _provider = provider;
            _parameter = parameter;
            _ionMode = ionMode;
            _acquisitionType = acquisitionType;
            _accuracyType = accuracyType;
            _dataType = dataType;
            _profileAmplitudeCutoff = profileAmplitudeCutoff > 0f && !float.IsNaN(profileAmplitudeCutoff) && !float.IsInfinity(profileAmplitudeCutoff) ? profileAmplitudeCutoff : 0f;
            _profileRelativeAmplitudeCutoff = profileRelativeAmplitudeCutoff > 0f && !float.IsNaN(profileRelativeAmplitudeCutoff) && !float.IsInfinity(profileRelativeAmplitudeCutoff) ? profileRelativeAmplitudeCutoff : 0f;
        }

        public async Task<MSScanProperty> AccumulateMs1Async((double rtStart, double rtEnd) rtRange, IEnumerable<(double rtStart, double rtEnd)> subtracts, CancellationToken token = default) {
            var provider = _provider;
            var (rtStart, rtEnd) = rtRange;
            var spectra = await provider.LoadMs1SpectraWithRtRangeAsync(rtStart, rtEnd, token).ConfigureAwait(false);
            var peaks = AverageSpectraWithNullAsZero(spectra, _parameter.CentroidMs2Tolerance);

            var subsTask = subtracts.Select(r => provider.LoadMs1SpectraWithRtRangeAsync(r.rtStart, r.rtEnd, token)).ToArray();
            var subs = await Task.WhenAll(subsTask);
            var subPeaks = AverageSpectraWithNullAsZero(subs.SelectMany(s => s).ToArray(), _parameter.CentroidMs1Tolerance);
            var subtracted = DataAccess.GetSubtractSpectrum(peaks, subPeaks, _parameter.CentroidMs1Tolerance);

            var rt = new RetentionTime((rtStart + rtEnd) / 2, ChromXUnit.Min);
            var scan = new MSScanProperty
            {
                IonMode = _ionMode,
                ChromXs = new ChromXs(rt),
                Spectrum = subtracted,
            };
            return scan;
        }

        public async Task<AccumulatedMs1SpectrumResult> AccumulateMs1ResultAsync((double rtStart, double rtEnd) rtRange, IEnumerable<(double rtStart, double rtEnd)> subtracts, CancellationToken token = default,
            int? targetScanNumber = null, IReadOnlyCollection<int>? backgroundScanNumbers = null) => await Task.Run(async () => {
            var (rtStart, rtEnd) = rtRange;
            var allSpectra = await _provider.LoadMs1SpectrumsAsync(token).ConfigureAwait(false);
            // Keep the provider's half-open interval contract; point selections use scan identity.
            var spectra = SelectTargetSpectra(allSpectra, rtStart, rtEnd, targetScanNumber);
            var peaks = AverageMs1(spectra, token);
            var (backgroundSpectra, excludedCount) = SelectBackgroundSpectra(allSpectra, spectra, subtracts, backgroundScanNumbers);
            var subPeaks = AverageMs1(backgroundSpectra, token);
            var subtracted = SubtractMs1(peaks, subPeaks, token);

            token.ThrowIfCancellationRequested();
            var rt = SelectRepresentativeRt(spectra, (rtStart + rtEnd) / 2);
            var scanId = spectra.Length == 1 ? spectra[0].ScanNumber : 0;
            var backgroundRt = backgroundSpectra.Length == 0 ? rt : backgroundSpectra.Average(scan => scan.ScanStartTime);
            var backgroundId = backgroundSpectra.Length == 1 ? backgroundSpectra[0].ScanNumber : 0;
            var sorted = _accuracyType is not null;
            return new AccumulatedMs1SpectrumResult(
                CreateScan(peaks, rt, scanId, sorted),
                CreateScan(subPeaks, backgroundRt, backgroundId, sorted),
                CreateScan(subtracted, rt, scanId, sorted),
                spectra.Length, backgroundSpectra.Length, excludedCount,
                spectra.Select(scan => scan.ScanNumber).ToArray());
        }, token).ConfigureAwait(false);

        public async Task<(MSScanProperty Spectrum, int ScanCount, int ExcludedCount)> AccumulateMs1RangeExcludingAsync(
            (double rtStart, double rtEnd) range, int? singleScanNumber, IReadOnlyCollection<int> excludedScanNumbers, CancellationToken token = default) => await Task.Run(async () => {
            var allSpectra = await _provider.LoadMs1SpectrumsAsync(token).ConfigureAwait(false);
            var excluded = new HashSet<int>(excludedScanNumbers);
            var kept = new List<RawSpectrum>();
            var excludedCount = 0;
            for (var i = 0; i < allSpectra.Count; i++) {
                var scan = allSpectra[i];
                if (!IsTargetMs1(scan)) {
                    continue;
                }
                var matches = singleScanNumber is { } number
                    ? scan.ScanNumber == number
                    : range.rtStart <= scan.ScanStartTime && scan.ScanStartTime < range.rtEnd;
                if (!matches) {
                    continue;
                }
                if (excluded.Contains(scan.ScanNumber)) {
                    excludedCount++;
                }
                else {
                    kept.Add(scan);
                }
            }
            var peaks = AverageMs1(kept.ToArray(), token);
            token.ThrowIfCancellationRequested();
            var rt = kept.Count == 0 ? (range.rtStart + range.rtEnd) / 2 : kept.Average(scan => scan.ScanStartTime);
            var scanId = kept.Count == 1 ? kept[0].ScanNumber : 0;
            return (CreateScan(peaks, rt, scanId, _accuracyType is not null), kept.Count, excludedCount);
        }, token).ConfigureAwait(false);

        private static double SelectRepresentativeRt(RawSpectrum[] spectra, double fallbackRt) {
            if (spectra.Length == 0) {
                return fallbackRt;
            }
            if (spectra.Length == 1) {
                return spectra[0].ScanStartTime;
            }
            var bestRt = fallbackRt;
            var bestTic = 0d;
            for (var i = 0; i < spectra.Length; i++) {
                var spectrum = spectra[i].Spectrum;
                if (spectrum is null || spectrum.Length == 0) {
                    continue;
                }
                var tic = 0d;
                for (var p = 0; p < spectrum.Length; p++) {
                    tic += spectrum[p].Intensity;
                }
                if (tic > bestTic) {
                    bestTic = tic;
                    bestRt = spectra[i].ScanStartTime;
                }
            }
            return bestRt;
        }

        private RawSpectrum[] SelectTargetSpectra(IReadOnlyList<RawSpectrum> allSpectra, double rtStart, double rtEnd, int? targetScanNumber) {
            var selected = new List<RawSpectrum>();
            for (var i = 0; i < allSpectra.Count; i++) {
                var scan = allSpectra[i];
                if (!IsTargetMs1(scan)) {
                    continue;
                }
                if (targetScanNumber is { } number ? scan.ScanNumber == number : rtStart <= scan.ScanStartTime && scan.ScanStartTime < rtEnd) {
                    selected.Add(scan);
                }
            }
            return selected.ToArray();
        }

        private (RawSpectrum[] Background, int ExcludedCount) SelectBackgroundSpectra(
            IReadOnlyList<RawSpectrum> allSpectra, RawSpectrum[] targetSpectra,
            IEnumerable<(double rtStart, double rtEnd)> subtracts, IReadOnlyCollection<int>? backgroundScanNumbers) {
            var backgroundRanges = subtracts as (double rtStart, double rtEnd)[] ?? subtracts.ToArray();
            if (backgroundRanges.Length == 0 && (backgroundScanNumbers is null || backgroundScanNumbers.Count == 0)) {
                return (Array.Empty<RawSpectrum>(), 0);
            }
            var targetScanNumbers = new HashSet<int>();
            for (var i = 0; i < targetSpectra.Length; i++) {
                targetScanNumbers.Add(targetSpectra[i].ScanNumber);
            }
            var seen = new HashSet<int>();
            var background = new List<RawSpectrum>();
            var excluded = 0;
            for (var i = 0; i < allSpectra.Count; i++) {
                var scan = allSpectra[i];
                if (!IsTargetMs1(scan)) {
                    continue;
                }
                var matches = backgroundScanNumbers?.Contains(scan.ScanNumber) ?? false;
                if (!matches) {
                    for (var r = 0; r < backgroundRanges.Length; r++) {
                        if (backgroundRanges[r].rtStart <= scan.ScanStartTime && scan.ScanStartTime < backgroundRanges[r].rtEnd) {
                            matches = true;
                            break;
                        }
                    }
                }
                if (!matches || !seen.Add(scan.ScanNumber)) {
                    continue;
                }
                if (targetScanNumbers.Contains(scan.ScanNumber)) {
                    excluded++;
                }
                else {
                    background.Add(scan);
                }
            }
            return (background.ToArray(), excluded);
        }

        private ScanPolarity TargetScanPolarity => _ionMode switch {
            IonMode.Positive => ScanPolarity.Positive,
            IonMode.Negative => ScanPolarity.Negative,
            _ => throw new ArgumentException($"IonMode {_ionMode} is not supported."),
        };

        private bool IsTargetMs1(RawSpectrum scan) => scan.MsLevel == 1 && scan.ScanPolarity == TargetScanPolarity;

        private double AccurateTolerance =>
            _parameter.CentroidMs1Tolerance > 0f && !float.IsNaN(_parameter.CentroidMs1Tolerance) && !float.IsInfinity(_parameter.CentroidMs1Tolerance)
                ? _parameter.CentroidMs1Tolerance
                : 0.01d;

        private RawPeakElement[] CentroidMs1Raw(RawSpectrum spectrum) {
            var rawPeaks = spectrum.Spectrum;
            if (rawPeaks is null || rawPeaks.Length == 0) {
                return Array.Empty<RawPeakElement>();
            }
            rawPeaks = GcmsSpectrumMath.SortByMassIfNeeded(rawPeaks);
            if (_dataType != MSDataType.Profile) {
                return rawPeaks;
            }
            var hasRange = _parameter.MassRangeEnd > _parameter.MassRangeBegin;
            RawPeakElement[] inRange;
            if (hasRange) {
                var mzBegin = _parameter.MassRangeBegin;
                var mzEnd = _parameter.MassRangeEnd;
                var filtered = new List<RawPeakElement>(rawPeaks.Length);
                for (var i = 0; i < rawPeaks.Length; i++) {
                    var peak = rawPeaks[i];
                    if (peak.Mz >= mzBegin && peak.Mz <= mzEnd) {
                        filtered.Add(peak);
                    }
                }
                if (filtered.Count == 0) {
                    return Array.Empty<RawPeakElement>();
                }
                inRange = filtered.ToArray();
            }
            else {
                inRange = rawPeaks;
            }
            var amplitudeCutoff = _profileAmplitudeCutoff;
            if (_profileRelativeAmplitudeCutoff > 0f) {
                var top = 0d;
                for (var i = 0; i < inRange.Length; i++) {
                    if (inRange[i].Intensity > top) {
                        top = inRange[i].Intensity;
                    }
                }
                amplitudeCutoff = Math.Max(amplitudeCutoff, (float)(top * _profileRelativeAmplitudeCutoff));
            }
            // Centroid directly on RawPeakElement[] without DataAccess's fallback to raw profile points.
            return SpectralCentroiding.CentroidByLocalMaximumMethod(inRange, absThreshold: amplitudeCutoff);
        }

        private List<SpectrumPeak> CentroidMs1(RawSpectrum spectrum) {
            var peaks = CentroidMs1Raw(spectrum);
            var result = new List<SpectrumPeak>(peaks.Length);
            for (var i = 0; i < peaks.Length; i++) {
                result.Add(new SpectrumPeak(peaks[i].Mz, peaks[i].Intensity));
            }
            return result;
        }

        private List<SpectrumPeak> AverageMs1(RawSpectrum[] spectra, CancellationToken token) {
            if (spectra.Length == 0) {
                return new List<SpectrumPeak>();
            }
            if (_accuracyType is not { } accuracy) {
                return AverageSpectraWithNullAsZero(spectra, _parameter.CentroidMs1Tolerance);
            }
            if (accuracy == AccuracyType.IsAccurate && spectra.Length == 1) {
                return CentroidMs1(spectra[0]);
            }
            var centroided = new RawPeakElement[spectra.Length][];
            for (var i = 0; i < spectra.Length; i++) {
                token.ThrowIfCancellationRequested();
                centroided[i] = CentroidMs1Raw(spectra[i]);
            }
            var peaks = GcmsSpectrumMath.Combine(centroided, accuracy, AccurateTolerance, token);
            var scale = 1d / spectra.Length;
            for (var i = 0; i < peaks.Count; i++) {
                peaks[i].Intensity *= scale;
            }
            return peaks;
        }

        private static List<SpectrumPeak> AverageSpectraWithNullAsZero(IReadOnlyCollection<RawSpectrum> spectra, double tolerance) {
            if (spectra.Count == 0) {
                return new List<SpectrumPeak>();
            }
            var available = spectra.Where(spectrum => spectrum.Spectrum is not null).ToArray();
            if (available.Length == 0) {
                return new List<SpectrumPeak>();
            }
            var result = DataAccess.GetAverageSpectrum(available, tolerance);
            if (available.Length != spectra.Count) {
                var scale = (double)available.Length / spectra.Count;
                foreach (var peak in result) {
                    peak.Intensity *= scale;
                }
            }
            return result;
        }

        private List<SpectrumPeak> SubtractMs1(IReadOnlyList<SpectrumPeak> target, IReadOnlyList<SpectrumPeak> background, CancellationToken token = default) =>
            _accuracyType is { } accuracy
                ? GcmsSpectrumMath.Subtract(target, background, accuracy, AccurateTolerance, token)
                : DataAccess.GetSubtractSpectrum(target, background, _parameter.CentroidMs1Tolerance);

        private MSScanProperty CreateScan(IEnumerable<SpectrumPeak> peaks, double rt, int scanId, bool alreadySorted = false) => new MSScanProperty {
            IonMode = _ionMode,
            ChromXs = new ChromXs(new RetentionTime(rt, ChromXUnit.Min)),
            ScanID = scanId,
            Spectrum = alreadySorted ? (peaks as List<SpectrumPeak> ?? peaks.ToList()) : peaks.OrderBy(peak => peak.Mass).ToList(),
        };

        public MSScanProperty SubtractMs1Spectra(MSScanProperty target, MSScanProperty background, CancellationToken token = default) => CreateScan(
            SubtractMs1(
                target.Spectrum ?? (IReadOnlyList<SpectrumPeak>)Array.Empty<SpectrumPeak>(),
                background.Spectrum ?? (IReadOnlyList<SpectrumPeak>)Array.Empty<SpectrumPeak>(),
                token),
            target.ChromXs.RT.Value, target.ScanID, _accuracyType is not null);

        public (MSScanProperty Background, MSScanProperty Subtracted) SubtractMs1SpectraUsingMaximum(
            MSScanProperty target,
            IEnumerable<MSScanProperty> backgrounds,
            CancellationToken token = default) {
            var selected = backgrounds.ToArray();
            var accuracy = _accuracyType ?? AccuracyType.IsAccurate;
            var (background, subtracted) = GcmsSpectrumMath.SubtractMaximum(
                target.Spectrum ?? (IReadOnlyList<SpectrumPeak>)Array.Empty<SpectrumPeak>(),
                selected.Select(scan => scan.Spectrum ?? (IReadOnlyList<SpectrumPeak>)Array.Empty<SpectrumPeak>()),
                accuracy, AccurateTolerance, token);
            return (
                CreateScan(background, target.ChromXs.RT.Value, target.ScanID, alreadySorted: true),
                CreateScan(subtracted, target.ChromXs.RT.Value, target.ScanID, alreadySorted: true));
        }

        public async Task<MSScanProperty?> LoadMs1ScanAtRtAsync(double rt, CancellationToken token = default) => await Task.Run(async () => {
            var spectra = await _provider.LoadMs1SpectrumsAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (spectra.Count == 0) {
                return null;
            }

            RawSpectrum? raw = null;
            var nearest = double.PositiveInfinity;
            var minRt = double.PositiveInfinity;
            var maxRt = double.NegativeInfinity;
            for (var i = 0; i < spectra.Count; i++) {
                if ((i & 1023) == 0) {
                    token.ThrowIfCancellationRequested();
                }
                var scan = spectra[i];
                if (!IsTargetMs1(scan)) continue;
                var scanRt = scan.ScanStartTime;
                if (scanRt < minRt) minRt = scanRt;
                if (scanRt > maxRt) maxRt = scanRt;
                var distance = Math.Abs(scanRt - rt);
                if (distance < nearest || distance == nearest && scanRt < raw!.ScanStartTime) {
                    raw = scan;
                    nearest = distance;
                }
            }
            if (raw is null || rt < minRt || rt > maxRt) {
                return null;
            }

            return new MSScanProperty(raw.ScanNumber, 0d, new RetentionTime(raw.ScanStartTime, ChromXUnit.Min), _ionMode) {
                Spectrum = _accuracyType == AccuracyType.IsNominal ? AverageMs1([raw], token) : CentroidMs1(raw),
            };
        }, token).ConfigureAwait(false);

        public async Task<MSScanProperty> AccumulateMs2Async((double rtStart, double rtEnd) rtRange, IEnumerable<(double rtStart, double rtEnd)> subtracts, CancellationToken token = default) {
            var (rtStart, rtEnd) = rtRange;
            var spectra = await _provider.LoadMs2SpectraWithRtRangeAsync(rtStart, rtEnd, token).ConfigureAwait(false);
            var peaks = DataAccess.GetAverageSpectrum(spectra, _parameter.CentroidMs2Tolerance);

            var subsTask = subtracts.Select(r => _provider.LoadMs2SpectraWithRtRangeAsync(r.rtStart, r.rtEnd, token)).ToArray();
            var subs = await Task.WhenAll(subsTask);
            var subPeaks = DataAccess.GetAverageSpectrum(subs.SelectMany(s => s).ToArray(), _parameter.CentroidMs2Tolerance);
            var subtracted = DataAccess.GetSubtractSpectrum(peaks, subPeaks, _parameter.CentroidMs2Tolerance);

            var rt = new RetentionTime((rtStart + rtEnd) / 2, ChromXUnit.Min);
            var scan = new MSScanProperty
            {
                IonMode = _ionMode,
                ChromXs = new ChromXs(rt),
                Spectrum = subtracted,
            };
            return scan;
        }

        public async Task<MSScanProperty> AccumulateMs2Async(double mz, double mzTolerance, (double rtStart, double rtEnd) rtRange, IEnumerable<(double rtStart, double rtEnd)> subtracts, CancellationToken token = default) {
            var provider = _provider.FilterByMz(mz, mzTolerance, _acquisitionType).Cache();
            var (rtStart, rtEnd) = rtRange;
            var spectra = await provider.LoadMs2SpectraWithRtRangeAsync(rtStart, rtEnd, token).ConfigureAwait(false);
            var peaks = DataAccess.GetAverageSpectrum(spectra, _parameter.CentroidMs2Tolerance);

            var subsTask = subtracts.Select(r => provider.LoadMs2SpectraWithRtRangeAsync(r.rtStart, r.rtEnd, token)).ToArray();
            var subs = await Task.WhenAll(subsTask);
            var subPeaks = DataAccess.GetAverageSpectrum(subs.SelectMany(s => s).ToArray(), _parameter.CentroidMs2Tolerance);
            var subtracted = DataAccess.GetSubtractSpectrum(peaks, subPeaks, _parameter.CentroidMs2Tolerance);

            var rt = new RetentionTime((rtStart + rtEnd) / 2, ChromXUnit.Min);
            var scan = new MSScanProperty
            {
                PrecursorMz = mz,
                IonMode = _ionMode,
                ChromXs = new ChromXs(rt),
                Spectrum = subtracted,
            };
            return scan;
        }

        public async Task<MSScanProperty> AccumulateMs2Async(int experimentID, (double rtStart, double rtEnd) rtRange, IEnumerable<(double rtStart, double rtEnd)> subtracts, CancellationToken token = default) {
            var provider = _provider.SelectExperimentID(experimentID).Cache();
            var (rtStart, rtEnd) = rtRange;
            var spectra = await provider.LoadMs2SpectraWithRtRangeAsync(rtStart, rtEnd, token).ConfigureAwait(false);
            var peaks = DataAccess.GetAverageSpectrum(spectra, _parameter.CentroidMs2Tolerance);

            var subsTask = subtracts.Select(r => provider.LoadMs2SpectraWithRtRangeAsync(r.rtStart, r.rtEnd, token)).ToArray();
            var subs = await Task.WhenAll(subsTask);
            var subPeaks = DataAccess.GetAverageSpectrum(subs.SelectMany(s => s).ToArray(), _parameter.CentroidMs2Tolerance);
            var subtracted = DataAccess.GetSubtractSpectrum(peaks, subPeaks, _parameter.CentroidMs2Tolerance);

            var (hi, lo) = provider.GetMassRange();
            var rt = new RetentionTime((rtStart + rtEnd) / 2, ChromXUnit.Min);
            var scan = new MSScanProperty
            {
                PrecursorMz = (hi + lo) / 2,
                IonMode = _ionMode,
                ChromXs = new ChromXs(rt),
                Spectrum = subtracted,
            };
            return scan;
        }
    }
}
