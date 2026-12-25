using CompMs.App.Msdial.Model.MsResult;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Result;
using CompMs.CommonMVVM;
using CompMs.Graphics.Core.Base;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Chart
{
    internal enum ExperimentSpectrumState
    {
        NotAccumulated,
        Accumulating,
        Accumulated,
        Failed,
    }

    /// <summary>
    /// What one press of Accumulate produced, and for which ranges.
    /// </summary>
    internal sealed class ExperimentSpectrumResult
    {
        public ExperimentSpectrumResult(RangeSelection mainRange, IReadOnlyList<RangeSelection> subtractRanges, int ms1PeakCount, int ms2ScanCount, int ms2ExperimentCount, int ms2PeakCount) {
            MainRange = mainRange;
            SubtractRanges = subtractRanges;
            Ms1PeakCount = ms1PeakCount;
            Ms2ScanCount = ms2ScanCount;
            Ms2ExperimentCount = ms2ExperimentCount;
            Ms2PeakCount = ms2PeakCount;
        }

        public RangeSelection MainRange { get; }
        public IReadOnlyList<RangeSelection> SubtractRanges { get; }
        public bool IsSubtracted => SubtractRanges.Count > 0;
        public int Ms1PeakCount { get; }
        /// <summary>MS/MS scans in the whole file, not only in the ranges.</summary>
        public int Ms2ScanCount { get; }
        /// <summary>Experiments that kept at least one peak.</summary>
        public int Ms2ExperimentCount { get; }
        public int Ms2PeakCount { get; }
    }

    internal class ExperimentSpectrumModel : BindableBase {
        internal const double MassBin = 1e-3;
        internal const double Ms1IntensityThreshold = 5d;

        public const string NoMainRangeMessage = "Drag across the chromatogram, then press \"+\" to set the blue range to accumulate. Optionally add red background ranges with \"-\". Then press Accumulate.";
        public const string AccumulatingMessage = "Accumulating spectra...";
        public const string NotAccumulatedPlaceholder = "No spectrum yet. Set a blue range and press Accumulate.";

        private readonly IDataProvider provider;

        public ExperimentSpectrumModel(
            RangeSelectableChromatogramModel model,
            IFileBean analysisFile,
            IDataProvider provider,
            ChromatogramPeakFeature peak,
            IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?> refer,
            ParameterBase parameter) {

            RangeSelectableChromatogramModel = model;
            AnalysisFile = analysisFile;
            this.provider = provider;
            Ms2Spectrums = new ObservableCollection<SummarizedSpectrumModel>();
            Peak = peak;
            Refer = refer;
            Parameter = parameter;
        }

        public RangeSelectableChromatogramModel RangeSelectableChromatogramModel { get; }
        public IFileBean AnalysisFile { get; }
        public SummarizedSpectrumModel? Ms1Spectrum {
            get => ms1Spectrum;
            set => SetProperty(ref ms1Spectrum, value);
        }
        private SummarizedSpectrumModel? ms1Spectrum;

        public ObservableCollection<SummarizedSpectrumModel> Ms2Spectrums { get; }

        public ChromatogramPeakFeature Peak { get; }

        public IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?> Refer { get; }

        public ParameterBase Parameter { get; }

        public ExperimentSpectrumState State {
            get => _state;
            private set {
                if (SetProperty(ref _state, value)) {
                    OnPropertyChanged(nameof(Ms1Placeholder));
                    OnPropertyChanged(nameof(Ms2Placeholder));
                }
            }
        }
        private ExperimentSpectrumState _state = ExperimentSpectrumState.NotAccumulated;

        public ExperimentSpectrumResult? LastResult {
            get => _lastResult;
            private set {
                if (SetProperty(ref _lastResult, value)) {
                    OnPropertyChanged(nameof(Ms1Placeholder));
                    OnPropertyChanged(nameof(Ms2Placeholder));
                }
            }
        }
        private ExperimentSpectrumResult? _lastResult;

        public string? ErrorMessage {
            get => _errorMessage;
            private set => SetProperty(ref _errorMessage, value);
        }
        private string? _errorMessage;

        /// <summary>Text shown over the MS spectrum when there is nothing to draw; null when there is.</summary>
        public string? Ms1Placeholder {
            get {
                switch (State) {
                    case ExperimentSpectrumState.Accumulating:
                        return AccumulatingMessage;
                    case ExperimentSpectrumState.Failed:
                        return "Accumulation failed.";
                }
                if (LastResult is null) {
                    return NotAccumulatedPlaceholder;
                }
                if (LastResult.Ms1PeakCount == 0) {
                    return LastResult.IsSubtracted
                        ? "No MS1 peak is left in the blue range after subtracting the red range(s)."
                        : "No MS1 peak in the blue range.";
                }
                return null;
            }
        }

        /// <summary>Text shown over the MS/MS spectra when there is nothing to draw; null when there is.</summary>
        public string? Ms2Placeholder {
            get {
                switch (State) {
                    case ExperimentSpectrumState.Accumulating:
                        return AccumulatingMessage;
                    case ExperimentSpectrumState.Failed:
                        return "Accumulation failed.";
                }
                if (LastResult is null) {
                    return NotAccumulatedPlaceholder;
                }
                if (LastResult.Ms2ScanCount == 0) {
                    return "This file has no MS/MS scans.";
                }
                if (LastResult.Ms2ExperimentCount == 0) {
                    return LastResult.IsSubtracted
                        ? "No MS/MS peak is left in the blue range after subtracting the red range(s)."
                        : "No MS/MS scan in the blue range.";
                }
                return null;
            }
        }

        public bool CanSetExperimentSpectrum() {
            return RangeSelectableChromatogramModel is { MainRange: not null };
        }

        /// <summary>
        /// One line telling what Accumulate does now, or what is missing for it.
        /// </summary>
        public string GetStatusMessage() {
            switch (State) {
                case ExperimentSpectrumState.Accumulating:
                    return AccumulatingMessage;
                case ExperimentSpectrumState.Failed:
                    return $"Accumulation failed: {ErrorMessage}";
            }
            var rangeModel = RangeSelectableChromatogramModel;
            if (rangeModel.MainRange is null) {
                return NoMainRangeMessage;
            }
            var subtractCount = rangeModel.SubtractRanges.Count;
            var result = LastResult;
            if (result is not null
                && ReferenceEquals(result.MainRange, rangeModel.MainRange)
                && result.SubtractRanges.SequenceEqual(rangeModel.SubtractRanges)) {
                var how = result.IsSubtracted ? $"blue range minus {subtractCount} red range(s)" : "blue range, no background subtraction";
                return $"Accumulated ({how}): MS1 {result.Ms1PeakCount} peaks, MS/MS {result.Ms2PeakCount} peaks in {result.Ms2ExperimentCount} experiment(s).";
            }
            return subtractCount == 0
                ? "Ready: Accumulate averages the scans in the blue range (no background subtraction). Add red ranges with \"-\" to subtract background."
                : $"Ready: Accumulate averages the scans in the blue range and subtracts the average of the {subtractCount} red range(s).";
        }

        public async Task SetExperimentSpectrumAsync(CancellationToken token) {
            var rangeModel = RangeSelectableChromatogramModel;
            var mainRange = rangeModel?.MainRange;
            if (rangeModel is null || mainRange is null) {
                return;
            }
            var subtractRanges = rangeModel.SubtractRanges.ToArray();
            var mainRt = rangeModel.ConvertToRt(mainRange);
            var subtractRts = subtractRanges.Select(rangeModel.ConvertToRt).ToArray();

            State = ExperimentSpectrumState.Accumulating;
            ErrorMessage = null;
            try {
                var ms2Scans = await provider.LoadMsNSpectrumsAsync(level: 2, token).ConfigureAwait(false);
                var experiments = ms2Scans.Select(spec => spec.ExperimentID).Distinct().OrderBy(v => v).ToArray();
                var ms2 = new List<SummarizedSpectrumModel>(experiments.Length);
                foreach (var exp in experiments) {
                    token.ThrowIfCancellationRequested();
                    var peaks = Accumulate(ms2Scans, mainRt, subtractRts, exp, 0d);
                    if (peaks.Count > 0) {
                        ms2.Add(new SummarizedSpectrumModel(peaks, exp));
                    }
                }

                var ms1Scans = await provider.LoadMs1SpectrumsAsync(token).ConfigureAwait(false);
                var ms1Peaks = Accumulate(ms1Scans, mainRt, subtractRts, -1, Ms1IntensityThreshold);
                var ms1 = ms1Peaks.Count > 0 ? new SummarizedSpectrumModel(ms1Peaks, -1) : null;

                var result = new ExperimentSpectrumResult(mainRange, subtractRanges, ms1Peaks.Count, ms2Scans.Count, ms2.Count, ms2.Sum(s => s.Spectrums.Count));
                await OnUiAsync(() => {
                    Ms2Spectrums.Clear();
                    foreach (var spectrum in ms2) {
                        Ms2Spectrums.Add(spectrum);
                    }
                    Ms1Spectrum = ms1;
                    LastResult = result;
                    State = ExperimentSpectrumState.Accumulated;
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) {
                await OnUiAsync(() => State = LastResult is null ? ExperimentSpectrumState.NotAccumulated : ExperimentSpectrumState.Accumulated).ConfigureAwait(false);
            }
            catch (Exception ex) {
                await OnUiAsync(() => {
                    ErrorMessage = ex.Message;
                    State = ExperimentSpectrumState.Failed;
                }).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Averages the scans of one experiment in the main RT range and,
        /// when there are subtract ranges, subtracts the average of all scans in them.
        /// Peaks are sorted by m/z and only those above <paramref name="minimumIntensity"/> are kept.
        /// </summary>
        /// <param name="experimentId">-1 takes every scan.</param>
        internal static List<SpectrumPeak> Accumulate(IReadOnlyList<RawSpectrum> scans, (double Start, double End) main, IReadOnlyList<(double Start, double End)> subtracts, int experimentId, double minimumIntensity) {
            var mainPoints = FindScans(scans, new[] { main }, experimentId);
            var mainPeaks = DataAccess.GetAverageSpectrum(scans, mainPoints, MassBin);
            var subtractPeaks = subtracts.Count == 0
                ? new List<SpectrumPeak>(0)
                : DataAccess.GetAverageSpectrum(scans, FindScans(scans, subtracts, experimentId), MassBin);
            return DataAccess.GetSubtractSpectrum(mainPeaks, subtractPeaks, MassBin)
                .Where(peak => peak.Intensity > minimumIntensity)
                .OrderBy(peak => peak.Mass)
                .ToList();
        }

        private static List<int> FindScans(IReadOnlyList<RawSpectrum> scans, IEnumerable<(double Start, double End)> ranges, int experimentId) {
            var bounds = ranges.Select(r => (Min: Math.Min(r.Start, r.End), Max: Math.Max(r.Start, r.End))).ToArray();
            var points = new List<int>();
            for (int i = 0; i < scans.Count; i++) {
                var scan = scans[i];
                if (experimentId != -1 && scan.ExperimentID != experimentId) {
                    continue;
                }
                var rt = scan.ScanStartTime;
                if (bounds.Any(b => b.Min <= rt && rt <= b.Max)) {
                    points.Add(i);
                }
            }
            return points;
        }

        private static Task OnUiAsync(Action action) {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess()) {
                action();
                return Task.CompletedTask;
            }
            return dispatcher.InvokeAsync(action).Task;
        }

        public void SaveSpectrumAsNist(string mspFileName) {
            var comment = Peak.Comment ?? string.Empty;
            using (var fs = File.Open(mspFileName, FileMode.Create, FileAccess.Write, FileShare.None)) {
                foreach (var spectra in Ms2Spectrums) {
                    Peak.Comment = $"{comment}|ExperimentId={spectra.ExperimentId}";
                    SpectraExport.SaveSpectraTableAsNistFormat(fs, Peak, spectra.Spectrums, Refer, Parameter);
                }
            }
            Peak.Comment = comment;
        }
    }
}
