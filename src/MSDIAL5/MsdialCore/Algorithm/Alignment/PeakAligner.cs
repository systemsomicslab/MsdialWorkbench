using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Utility;
using CompMs.MsdialCore.Algorithm.Annotation.LipidRt;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using CompMs.RawDataHandler.Core;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialCore.Algorithm.Alignment;

public class PeakAligner {
    protected DataAccessor Accessor { get; }
    protected IPeakJoiner Joiner { get; }
    protected IGapFiller Filler { get; }
    protected IAlignmentRefiner Refiner { get; }
    protected ParameterBase Param { get; }
    public IDataProviderFactory<AnalysisFileBean> ProviderFactory { get; set; }
    private IProgress<int>? Progress { get; set; }

    /// <summary>
    /// What the lipid RT check did on the last alignment (hook B): its result for the review list, or why it did not
    /// run. Null when the check does not apply to this kind of project.
    /// </summary>
    public LipidRtUnitRun? LipidRtRun { get; private set; }

    /// <summary>
    /// The spots the last alignment removed because their representative peak is an isotope and they are not
    /// reference-matched. Null when this kind of project does not remove isotope spots, empty when isotope labels are tracked.
    /// </summary>
    public IReadOnlyList<RemovedIsotopeSpot>? RemovedIsotopeSpots => (Refiner as AlignmentRefiner)?.RemovedIsotopeSpots;

    /// <summary>The rows the last alignment removed as ladder noise. Null when that cleanup is off.</summary>
    public IReadOnlyList<RemovedLadderNoiseRow>? RemovedLadderNoiseRows => (Refiner as AlignmentRefiner)?.RemovedLadderNoiseRows;

    /// <summary>
    /// The annotators that search a library of predicted spectra, whose matches the lipid RT check does not evaluate
    /// (<see cref="LipidRtInputBuilder.PredictedLibraryAnnotators"/>). Null when the factory does not know them.
    /// </summary>
    public ISet<string>? PredictedLibraryAnnotators { get; set; }

    /// <summary>
    /// How many analysis files' raw spectra the collect step may decode ahead of the file it is gap-filling, and the
    /// memory rule that bounds it (<see cref="AlignmentSpectraPrefetch"/>). Off unless the factory sets it: only the
    /// LC-MS factory does, so GC-MS, IM-MS and DI-MS align as before.
    /// </summary>
    public PrefetchSettings SpectraPrefetch { get; set; } = PrefetchSettings.Off;

    /// <summary>
    /// Whether <see cref="CollectAlignmentPeaks"/> takes its spectra from <see cref="LoadSpectra"/>, so that they may be
    /// decoded ahead. An aligner that reads its data another way returns false.
    /// </summary>
    protected virtual bool SupportsSpectraPrefetch => true;

    private SpectraPrefetchRun? _prefetch;
    private LadderNoiseRowMeter? _ladderNoiseRowMeter;

    public PeakAligner(AlignmentProcessFactory factory, IProgress<int>? progress) {
        Accessor = factory.CreateDataAccessor();
        Joiner = factory.CreatePeakJoiner();
        Filler = factory.CreateGapFiller();
        Refiner = factory.CreateAlignmentRefiner();
        Param = factory.Parameter;
        Progress = progress;
    }

    public AlignmentResultContainer Alignment(
        IReadOnlyList<AnalysisFileBean> analysisFiles, AlignmentFileBean alignmentFile,
        ChromatogramSerializer<ChromatogramSpotInfo>? spotSerializer) {

        // The Console and the GUI check these settings before they start. This says why instead of failing on an index
        // once the files are aligned.
        if (IsotopeTracking.IsEnabled(Param) && Param.IsotopeTrackingProblem(analysisFiles.Count) is { } problem) {
            throw new InvalidOperationException(problem);
        }

        List<AlignmentSpotProperty> spots;
        using (StageTiming.Measure(null, "alignment join")) {
            spots = Joiner.Join(analysisFiles, Param.AlignmentReferenceFileID, Accessor);
            spots = FilterAlignments(spots, Param);
        }

        var chromPeakInfoSerializer = spotSerializer is null ? null : ChromatogramSerializerFactory.CreatePeakSerializer("CPSTMP");
        _ladderNoiseRowMeter = StartLadderNoiseRowMeter(spots);
        // One chromatogram spill per analysis file, read back to write the EIC file. They are created beside that file
        // (AlignmentTemporaryFile), not in %TEMP%, and inside the try so that a failure part way through creating them
        // deletes the ones already made.
        var files = new string[analysisFiles.Count];
        try {
            for (var i = 0; i < files.Length; i++) {
                files[i] = AlignmentTemporaryFile.CreateBeside(alignmentFile?.EicFilePath);
            }
            var id2idx = CollectPeakSpots(analysisFiles, spots, chromPeakInfoSerializer, files);
            // Gap filling can count a peak joined from its file as not detected: the GC-MS gap filler does so for a peak
            // with no signal at the spot's quant mass. The detection filters are applied again so that no spot is kept
            // that fails them. In the other modes gap filling never changes whether a cell is detected, and this pass
            // removes nothing. id2idx covers every collected spot by MasterAlignmentID, so the EIC file is still read
            // for exactly the spots that remain.
            spots = FilterAlignments(spots, Param);
            (var refined, var ids) = Refiner.Refine(spots);

            var container = PackingSpots(refined);

            if (IsotopeTracking.IsEnabled(Param)) {
                IsotopeTracking.SetIsotopeTrackingID(container, Param, null);
            }

            // Hook B of the lipid RT check, shared by the Console and the GUI. It runs after every step that changes the
            // spots' annotations (isotope tracking clears those of spots represented by a labelled file) and before the
            // result is saved and exported, so its verdicts and tags describe the annotations that are saved. Isotope
            // tracking replaces the spot collection, so it is read from the container here. LC-MS only in this version.
            if (Param.MachineCategory == MachineCategory.LCMS) {
                using (StageTiming.Measure(null, "alignment lipid rt check")) {
                    LipidRtRun = LipidRtCheckHooks.RunOnSpots(container.AlignmentSpotProperties, Param, PredictedLibraryAnnotators);
                }
            }

            if (chromPeakInfoSerializer != null)
                SerializeSpotInfo(
                    FlattenSpots(refined).ToList(),
                    ids.Select(id => id2idx[id]).ToArray(),
                    files,
                    alignmentFile,
                    spotSerializer,
                    chromPeakInfoSerializer);

            // Which build made this result, in the result, in the project's entry for it and in a log beside it, so a
            // paper can name the version after the project has been saved by newer builds. See AlignmentVersionLog.
            var alignedAt = DateTime.Now;
            AlignmentVersionLog.Stamp(container, alignmentFile, alignedAt);
            AlignmentVersionLog.Append(alignmentFile, Param.MachineCategory.ToString(), analysisFiles.Count, alignedAt);

            return container;
        }
        finally {
            StopLadderNoiseRowMeter();
            foreach (var f in files) {
                if (f is not null && File.Exists(f)) {
                    File.Delete(f);
                }
            }
        }
    }

    private static List<AlignmentSpotProperty> FilterAlignments(List<AlignmentSpotProperty> spots, ParameterBase param) {
        var result = spots.Where(spot => spot.AlignedPeakProperties.Any(peak => peak.MasterPeakID >= 0));

        var filter = new CompositeFilter();

        filter.Filters.Add(new PeakCountFilter(param.PeakCountFilter, param.FileID_AnalysisFileType.Count));

        if (param.QcAtLeastFilter)
            filter.Filters.Add(new QcFilter(param.FileID_AnalysisFileType));

        filter.Filters.Add(new DetectedNumberFilter(param.FileID_ClassName, param.NPercentDetectedInOneGroup));

        return filter.Filter(result).ToList();
    }

    private Dictionary<int, int> CollectPeakSpots(
        IReadOnlyList<AnalysisFileBean> analysisFiles,
        List<AlignmentSpotProperty> spots,
        ChromatogramSerializer<ChromatogramPeakInfo> chromPeakInfoSerializer,
        string[] tempFiles) {

        using var timing = StageTiming.Measure(null, "alignment collect");
        // from 40 to 80
        var counter = 0;
        ReportProgress reporter = ReportProgress.FromLength(Progress, 40.0, 40.0);
        var unlabeledFiles = IsotopeTracking.IsEnabled(Param) ? IsotopeTracking.GetUnlabeledFiles(Param) : null;
        foreach (var spot in spots) {
            SetRepresentativeFileIDs(spot, unlabeledFiles);
        }
        // The files are still gap-filled, spilled and reported one after another in order; with a prefetch the next
        // files' spectra are decoded meanwhile. Disposing the prefetch (also when a file fails) cancels and waits for
        // the decodes still running, before Alignment deletes the spills.
        using (var prefetch = StartSpectraPrefetch(analysisFiles)) {
            _prefetch = prefetch;
            try {
                var index = 0;
                foreach (var (analysisFile, file_) in analysisFiles.ZipInternal(tempFiles)) {
                    if (prefetch is not null) {
                        prefetch.Current = index;
                    }
                    var peaks = new List<AlignmentChromPeakFeature>(spots.Count);
                    foreach (var spot in spots) {
                        peaks.Add(spot.AlignedPeakProperties.FirstOrDefault(peak => peak.FileID == analysisFile.AnalysisFileId));
                    }
                    _ = CollectAlignmentPeaks(analysisFile, peaks, spots, file_, chromPeakInfoSerializer);
                    reporter.Report(++counter, analysisFiles.Count - 1);
                    index++;
                }
            }
            finally {
                _prefetch = null;
            }
        }
        foreach (var spot in spots) {
            SetRepresentativeProperties(spot);
        }
        var id2idx = FlattenSpots(spots)
            .Select((spot, idx) => Tuple.Create(spot, idx))
            .ToDictionary(pair => pair.Item1.MasterAlignmentID, pair => pair.Item2);

        return id2idx;
    }

    protected virtual string CollectAlignmentPeaks(
        AnalysisFileBean analysisFile, List<AlignmentChromPeakFeature> peaks,
        List<AlignmentSpotProperty> spots,
        string tempFile,
        ChromatogramSerializer<ChromatogramPeakInfo> serializer = null) {

        var spectra = AcquireSpectra(analysisFile);
        using var timing = StageTiming.Measure(analysisFile.AnalysisFileName, "alignment gap fill");
        var ms1Spectra = new Ms1Spectra(spectra, Param.IonMode, analysisFile.AcquisitionType);
        var rawSpectra = new RawSpectra(spectra, Param.IonMode, analysisFile.AcquisitionType);
        var peakInfos = peaks.ZipInternal(spots)
            .AsParallel()
            .AsOrdered()
            .WithDegreeOfParallelism(Param.NumThreads)
            .Select(peakAndSpot => {
                (var peak, var spot) = peakAndSpot;

                if (Filler.NeedsGapFill(spot, analysisFile)) {
                    Filler.GapFill(ms1Spectra, rawSpectra, spectra, spot, analysisFile.AnalysisFileId);
                }
                if (spot.RepresentativeFileID == analysisFile.AnalysisFileId) {
                    var index = spectra.LowerBound(peak.MS1RawSpectrumIdTop, (s, id) => s.Index.CompareTo(id));
                    if (index < 0 || spectra == null || index >= spectra.Count) {
                        spot.IsotopicPeaks = new List<IsotopicPeak>(0);
                    }
                    else {
                        spot.IsotopicPeaks = DataAccess.GetIsotopicPeaks(spectra[index].Spectrum, (float)peak.Mass, Param.CentroidMs1Tolerance, Param.PeakPickBaseParam.MaxIsotopesDetectedInMs1Spectrum);
                    }
                }

                // UNDONE: retrieve spectrum data
                return Accessor.AccumulateChromatogram(peak, spot, ms1Spectra, Param.PeakPickBaseParam.CentroidMs1Tolerance);
            });

        // Each chromatogram is written as soon as it is its turn. Kept until the file is done, those of every file would
        // reach the oldest generation of the garbage collector and stay there as garbage for most of the alignment.
        if (serializer is null) {
            peakInfos.ForAll(_ => { });
        }
        else {
            serializer.SerializeNToFile(tempFile, peakInfos, peaks.Count);
        }

        // Every detected peak is read as it is, so it makes no difference that the gaps are filled by now.
        _ladderNoiseRowMeter?.Measure(analysisFile.AnalysisFileId, ms1Spectra, spectra, Param.NumThreads);
        return tempFile;
    }

    /// <summary>
    /// Null when the cleanup of ladder noise is off. The refiner gets the same one, and with it what the collect step
    /// measures on each file.
    /// </summary>
    private LadderNoiseRowMeter? StartLadderNoiseRowMeter(IReadOnlyList<AlignmentSpotProperty> spots) {
        if (Refiner is not AlignmentRefiner refiner) return null;
        if (!LadderNoiseRowCleanup.IsEnabled(Param)) return null;
        var meter = new LadderNoiseRowMeter(Param);
        foreach (var spot in spots) {
            foreach (var peak in spot.AlignedPeakProperties) {
                meter.Add(spot, peak);
            }
        }
        return refiner.LadderNoiseRowMeter = meter;
    }

    // It holds every spot and the refiner outlives the alignment.
    private void StopLadderNoiseRowMeter() {
        _ladderNoiseRowMeter = null;
        if (Refiner is AlignmentRefiner refiner) refiner.LadderNoiseRowMeter = null;
    }

    /// <summary>
    /// Decodes the spectra the collect step reads for <paramref name="analysisFile"/>: through <see cref="ProviderFactory"/>
    /// when it is set (the GUI), otherwise with <see cref="RawDataAccess"/> and the file's mass recalibration (the Console).
    /// Null when the raw data cannot be read: the reader reports that by returning null, and the collect step then fails
    /// on it as it always has. It may run on a background thread, ahead of the file being gap-filled.
    /// </summary>
    /// <param name="token">Cancelled when a prefetched decode is no longer wanted; default for a decode in order.</param>
    protected virtual IReadOnlyList<RawSpectrum>? LoadSpectra(AnalysisFileBean analysisFile, CancellationToken token) {
        var provider = token.CanBeCanceled && ProviderFactory is StandardDataProviderFactory standard
            ? standard.Create(analysisFile, token)
            : ProviderFactory?.Create(analysisFile);
        IReadOnlyList<RawSpectrum>? spectra = provider?.LoadMs1Spectrums();
        if (spectra == null) {
            using (var rawDataAccess = new RawDataAccess(analysisFile.AnalysisFilePath, 0, false, false, true, analysisFile.RetentionTimeCorrectionBean.PredictedRt)) {
                var measured = rawDataAccess.GetMeasurement()?.SpectrumList;
                if (measured != null) {
                    analysisFile.MassRecalibration?.ApplyTo(measured);
                }
                spectra = measured;
            }
        }
        return spectra;
    }

    private IReadOnlyList<RawSpectrum>? AcquireSpectra(AnalysisFileBean analysisFile) {
        var prefetch = _prefetch;
        // Without a prefetch, or for a call the collect loop did not make for its current file (a subclass may call this
        // for another file, or twice), the file is decoded here and now, as it always was.
        if (prefetch is null || prefetch.Current <= prefetch.Taken || !ReferenceEquals(prefetch.Files[prefetch.Current], analysisFile)) {
            using (StageTiming.Measure(analysisFile.AnalysisFileName, "alignment load spectra")) {
                return LoadSpectra(analysisFile, CancellationToken.None);
            }
        }
        IReadOnlyList<RawSpectrum>? spectra;
        // The main thread's stall; the decode itself is timed as "alignment load spectra" on the thread that ran it.
        using (StageTiming.Measure(analysisFile.AnalysisFileName, "alignment load wait")) {
            prefetch.Taken = prefetch.Current;
            spectra = prefetch.Prefetcher.Take(prefetch.Current);
        }
        if (StageTiming.IsEnabled) {
            // The effective depth while this file is gap-filled: the files after it being decoded or decoded already.
            using (StageTiming.Measure(analysisFile.AnalysisFileName, "alignment prefetch depth=" + prefetch.Prefetcher.Ahead.ToString(System.Globalization.CultureInfo.InvariantCulture))) { }
        }
        return spectra;
    }

    private SpectraPrefetchRun? StartSpectraPrefetch(IReadOnlyList<AnalysisFileBean> analysisFiles) {
        var settings = SpectraPrefetch ?? PrefetchSettings.Off;
        if (!SupportsSpectraPrefetch
            || settings.DepthFor(analysisFiles.Count) <= 0
            || analysisFiles.Any(file => AlignmentSpectraPrefetch.IsSharedStateFormat(file.AnalysisFilePath))) {
            return null;
        }
        var prefetcher = new OrderedPrefetcher<IReadOnlyList<RawSpectrum>>(
            analysisFiles.Count,
            (index, token) => {
                var file = analysisFiles[index];
                using (StageTiming.Measure(file.AnalysisFileName, "alignment load spectra")) {
                    return LoadSpectra(file, token);
                }
            },
            AlignmentSpectraPrefetch.EstimateDecodedBytes,
            settings);
        return new SpectraPrefetchRun(analysisFiles, prefetcher);
    }

    private sealed class SpectraPrefetchRun : IDisposable
    {
        public SpectraPrefetchRun(IReadOnlyList<AnalysisFileBean> files, OrderedPrefetcher<IReadOnlyList<RawSpectrum>> prefetcher) {
            Files = files;
            Prefetcher = prefetcher;
        }

        public IReadOnlyList<AnalysisFileBean> Files { get; }
        public OrderedPrefetcher<IReadOnlyList<RawSpectrum>> Prefetcher { get; }
        public int Current { get; set; }
        public int Taken { get; set; } = -1;

        public void Dispose() {
            Prefetcher.Dispose();
        }
    }

    private AlignmentResultContainer PackingSpots(List<AlignmentSpotProperty> alignmentSpots) {
        if (alignmentSpots.IsEmptyOrNull()) {
            return new AlignmentResultContainer
            {
                Ionization = Param.Ionization,
                AlignmentResultFileID = -1,
                TotalAlignmentSpotCount = 0,
                AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty>(alignmentSpots),
            };
        }

        var minInt = (double)alignmentSpots.Min(spot => spot.HeightMin);
        var maxInt = (double)alignmentSpots.Max(spot => spot.HeightMax);

        maxInt = maxInt > 1 ? Math.Log(maxInt, 2) : 1;
        minInt = minInt > 1 ? Math.Log(minInt, 2) : 0;

        foreach (var spot in FlattenSpots(alignmentSpots)) {
            var relativeValue = (float)((Math.Log(spot.HeightMax, 2) - minInt) / (maxInt - minInt));
            spot.RelativeAmplitudeValue = Math.Min(1, Math.Max(0, relativeValue));
        }

        var spots = new ObservableCollection<AlignmentSpotProperty>(alignmentSpots);
        return new AlignmentResultContainer {
            Ionization = Param.Ionization,
            AlignmentResultFileID = -1,
            TotalAlignmentSpotCount = spots.Count,
            AlignmentSpotProperties = spots,
        };
    }

    private void SetRepresentativeProperties(AlignmentSpotProperty spot) {
        foreach (var child in spot.AlignmentDriftSpotFeatures)
            SetRepresentativeProperties(child);
        DataObjConverter.SetRepresentativeProperty(spot);
    }

    /// <param name="unlabeledFiles">The unlabelled files when isotope labels are tracked, otherwise null.</param>
    private void SetRepresentativeFileIDs(AlignmentSpotProperty spot, HashSet<int>? unlabeledFiles) {
        foreach (var child in spot.AlignmentDriftSpotFeatures)
            SetRepresentativeFileIDs(child, unlabeledFiles);
        DataObjConverter.SetRepresentativeFileID(spot);
        if (unlabeledFiles is null) return;
        // The annotation of a labelled sample says nothing about the unlabelled compound, so the unlabelled files represent
        // every row in which one of them has a peak, even when a labelled file has the better spectrum or annotation.
        var unlabeledPeaks = spot.AlignedPeakProperties.Where(peak => peak.PeakID >= 0 && unlabeledFiles.Contains(peak.FileID)).ToArray();
        if (DataObjConverter.GetRepresentativePeak(unlabeledPeaks) is { } peak) {
            spot.RepresentativeFileID = peak.FileID;
        }
    }

    private void SerializeSpotInfo(
        IReadOnlyCollection<AlignmentSpotProperty> spots,
        IReadOnlyList<int> ids,
        IEnumerable<string> files,
        AlignmentFileBean alignmentFile,
        ChromatogramSerializer<ChromatogramSpotInfo> spotSerializer,
        ChromatogramSerializer<ChromatogramPeakInfo> peakSerializer) {
        using var timing = StageTiming.Measure(null, "alignment eic serialize");
        var pss = files.Select(file => peakSerializer.DeserializeEachFromFile(file, ids)).ToList();
        var qss = pss.Sequence();

        Debug.WriteLine("Serialize start.");
        using (var fs = File.OpenWrite(alignmentFile.EicFilePath)) {
            spotSerializer.SerializeN(fs, spots.Zip(qss, (spot, qs) => new ChromatogramSpotInfo(qs, spot.TimesCenter)), spots.Count);
        }
        Debug.WriteLine("Serialize finish.");

        pss.ForEach(ps => ((IDisposable)ps).Dispose());
    }

    private IEnumerable<AlignmentSpotProperty> FlattenSpots(IEnumerable<AlignmentSpotProperty> spots) {
        return spots.SelectMany(spot => FlattenSpots(spot.AlignmentDriftSpotFeatures.OrEmptyIfNull()).Prepend(spot));
    }
}
