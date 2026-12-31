using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.Algorithm.Annotation.LipidRt;
using CompMs.MsdialCore.Algorithm.MassCalibration;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Algorithm.Alignment;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialLcMsApi.Process;

public sealed class FileProcess : IFileProcessor {
    private readonly IDataProviderFactory<AnalysisFileBean> _factory;
    private readonly PeakPickProcess _peakPickProcess;
    private readonly SpectrumDeconvolutionProcess _spectrumDeconvolutionProcess;
    private readonly PeakAnnotationProcess _peakAnnotationProcess;
    private readonly MsdialLcmsParameter _parameter;
    // Read once, here, and only read afterwards, so the per-file parallel loop can share it.
    private readonly ISet<string> _predictedLibraryAnnotators;
    private readonly ConcurrentQueue<(string File, LipidRtUnitRun Run)> _lipidRtFailures = new ConcurrentQueue<(string, LipidRtUnitRun)>();
    private readonly ConcurrentQueue<PeakCleanupSummary> _peakCleanups = new ConcurrentQueue<PeakCleanupSummary>();
    private readonly MassRecalibrationProcess? _massRecalibration;

    /// <summary>
    /// Processes each file on <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter)"/>
    /// threads: "Threads per file" when set, otherwise 2 (1 for "Number of threads: 1"). A caller that knows how many
    /// files it processes at once passes <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter, int, int, int)"/>
    /// to the other constructor instead.
    /// </summary>
    /// <param name="massRecalibration">
    /// The first pass of a two-pass annotation, which recalibrates a file's m/z before its peaks are picked for good;
    /// null, the default, picks every file from its m/z as recorded, as before the recalibration existed.
    /// </param>
    public FileProcess(IDataProviderFactory<AnalysisFileBean> factory, IMsdialDataStorage<MsdialLcmsParameter> storage, IAnnotationProcess annotationProcess, IMatchResultEvaluator<MsScanMatchResult> evaluator, MassRecalibrationProcess? massRecalibration = null)
        : this(factory, storage, annotationProcess, evaluator, threadsPerFile: 0, massRecalibration) {
    }

    /// <param name="threadsPerFile">
    /// The threads each file's peak spotting, MS/MS deconvolution and annotation may use, from
    /// <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter, int, int, int)"/>;
    /// 0 decides as the other constructor does. The results do not depend on it.
    /// </param>
    /// <param name="massRecalibration">As for the other constructor.</param>
    public FileProcess(IDataProviderFactory<AnalysisFileBean> factory, IMsdialDataStorage<MsdialLcmsParameter> storage, IAnnotationProcess annotationProcess, IMatchResultEvaluator<MsScanMatchResult> evaluator, int threadsPerFile, MassRecalibrationProcess? massRecalibration = null) {
        if (threadsPerFile < 0) {
            throw new ArgumentOutOfRangeException(nameof(threadsPerFile), threadsPerFile, "The threads must be 0 (from the parameter) or more.");
        }

        if (storage is null) {
            throw new ArgumentNullException(nameof(storage));
        }

        if (annotationProcess is null) {
            throw new ArgumentNullException(nameof(annotationProcess));
        }

        if (evaluator is null) {
            throw new ArgumentNullException(nameof(evaluator));
        }

        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _parameter = storage.Parameter;
        _predictedLibraryAnnotators = LipidRtInputBuilder.PredictedLibraryAnnotators(storage.DataBases);
        _peakPickProcess = new PeakPickProcess(storage, threadsPerFile);
        _spectrumDeconvolutionProcess = new SpectrumDeconvolutionProcess(storage, threadsPerFile);
        _peakAnnotationProcess = new PeakAnnotationProcess(annotationProcess, storage, evaluator, threadsPerFile);
        _massRecalibration = massRecalibration;
    }

    /// <summary>
    /// The analysis files on which the lipid RT check (hook A) failed in this processor's runs, with what it reported. A
    /// failure does not stop the processing: the file is saved without the check's verdicts and tags. The Console prints
    /// it; a caller without a console, such as the GUI, reads it here to tell the person.
    /// </summary>
    public IReadOnlyList<(string File, LipidRtUnitRun Run)> LipidRtFailures => _lipidRtFailures.ToArray();

    /// <summary>
    /// Where each processed file's MS1 scan times are kept for the automatic alignment RT correction of the same run,
    /// which then need not read the file again (<see cref="AutomaticRtCorrectionMs1ScanTimes"/>); null, the default,
    /// keeps none. Set it before the files are processed.
    /// </summary>
    public AutomaticRtCorrectionMs1ScanTimes? Ms1ScanTimes { get; set; }

    /// <summary>
    /// The folder of the tables of the peaks that the peak cleanups removed, "[analysis file name].mdremovedpeaks.tsv";
    /// null, the default, writes each beside the file's peaks, under their name.
    /// </summary>
    public string? RemovedPeaksFolder { get; set; }

    /// <summary>
    /// What the peak cleanups removed from each file in this processor's runs, none without a cleanup. The Console prints
    /// it as the files finish; a caller without a console, such as the GUI, reads it here to tell the person.
    /// </summary>
    public IReadOnlyList<PeakCleanupSummary> PeakCleanups => _peakCleanups.ToArray();

    public async Task RunAsync(AnalysisFileBean analysisFile, ProcessOption option, IProgress<int>? progress, CancellationToken token = default) {
        if (!option.HasFlag(ProcessOption.PeakSpotting) && !option.HasFlag(ProcessOption.Identification)) {
            return;
        }

        using var timing = StageTiming.Measure(analysisFile.AnalysisFileName, "file total");
        if (option.HasFlag(ProcessOption.PeakSpotting)) {
            // Peaks are picked from the m/z as recorded: an earlier run's recalibration is not carried into this one,
            // and is made again below only if this run asks for it and its first pass decides so.
            analysisFile.MassRecalibration = null;
        }
        var provider = _factory.Create(analysisFile);
        var (chromPeakFeatures, mSDecResultCollections) = option.HasFlag(ProcessOption.PeakSpotting)
            ? FindPeakAndScans(analysisFile, provider, progress, token)
            : await LoadPeakAndScans(analysisFile, token).ConfigureAwait(false);

        if (option.HasFlag(ProcessOption.PeakSpotting) && _massRecalibration is not null) {
            token.ThrowIfCancellationRequested();
            Console.WriteLine("Mass recalibration started");
            MassRecalibrationOutcome outcome;
            using (StageTiming.Measure(analysisFile.AnalysisFileName, "mass recalibration")) {
                outcome = _massRecalibration.Decide(analysisFile, chromPeakFeatures.Items, mSDecResultCollections, provider.LoadMsSpectrums(), token);
            }
            Console.WriteLine($"Mass recalibration ({analysisFile.AnalysisFileName}): {outcome.Describe()}");
            if (outcome.Recalibration is not null) {
                // Recorded with the file, the recalibration is taken out of its spectra whenever they are read: by the
                // provider made now, by the alignment and gap filling, and by whoever views the file later. The peaks
                // are picked and deconvoluted again from the recalibrated m/z, as a file recorded with them would be.
                analysisFile.MassRecalibration = outcome.Recalibration;
                provider = _factory.Create(analysisFile);
                (chromPeakFeatures, mSDecResultCollections) = FindPeakAndScans(analysisFile, provider, progress, token);
            }
        }

        if (Ms1ScanTimes is { } ms1ScanTimes) {
            // From the provider whose spectra the peaks were picked from, once the recalibration is decided: what the
            // automatic alignment RT correction would otherwise read the whole file again for.
            using (StageTiming.Measure(analysisFile.AnalysisFileName, "rt correction scan times")) {
                ms1ScanTimes.Capture(analysisFile, provider, _parameter.IonMode);
            }
        }

        if (option.HasFlag(ProcessOption.Identification)) {
            // annotations
            token.ThrowIfCancellationRequested();
            Console.WriteLine("Annotation started");
            await _peakAnnotationProcess.AnnotateAsync(analysisFile, mSDecResultCollections, chromPeakFeatures.Items, provider, progress, token).ConfigureAwait(false);

            // Hook A of the lipid RT check: this file's peaks against each other, on this file's own RT axis, after the
            // annotation and before the save, so the Console and the GUI both get it.
            token.ThrowIfCancellationRequested();
            using (StageTiming.Measure(analysisFile.AnalysisFileName, "lipid rt check")) {
                RunLipidRtCheck(analysisFile, chromPeakFeatures.Items);
            }
        }

        // file save
        token.ThrowIfCancellationRequested();
        using (StageTiming.Measure(analysisFile.AnalysisFileName, "save")) {
            await SaveToFileAsync(analysisFile, chromPeakFeatures, mSDecResultCollections).ConfigureAwait(false);
            if (option.HasFlag(ProcessOption.PeakSpotting)) {
                if (SaveRemovedPeaks(analysisFile, chromPeakFeatures, RemovedPeaksFolder) is { } cleanup) {
                    _peakCleanups.Enqueue(cleanup);
                }
            }
        }
        progress?.Report(100);
    }

    /// <summary>
    /// Hook A of the lipid RT check on one file's annotated peaks, with the annotators of the project's libraries of
    /// predicted spectra, whose matches it does not evaluate. It reads only this file's peaks and the shared parameter and
    /// set, and writes only this file's peaks, so it is safe inside the per-file parallel loop.
    /// </summary>
    internal LipidRtUnitRun RunLipidRtCheck(AnalysisFileBean analysisFile, IReadOnlyList<ChromatogramPeakFeature> peaks) {
        var lipidRt = LipidRtCheckHooks.RunOnPeaks(peaks, _parameter, _predictedLibraryAnnotators);
        if (lipidRt.Ran || lipidRt.Error != null || lipidRt.Tags.Withdrawn > 0) {
            Console.WriteLine($"Lipid RT check ({analysisFile.AnalysisFileName}): {lipidRt.Describe()}");
        }
        if (lipidRt.Error != null) {
            _lipidRtFailures.Enqueue((analysisFile.AnalysisFileName, lipidRt));
        }
        return lipidRt;
    }

    private async Task<(ChromatogramPeakFeatureCollection, MSDecResultCollection[])> LoadPeakAndScans(AnalysisFileBean analysisFile, CancellationToken token) {
        using var timing = StageTiming.Measure(analysisFile.AnalysisFileName, "load results");
        var peakTask = analysisFile.LoadChromatogramPeakFeatureCollectionAsync(token);
        var resultsTask = Task.WhenAll(MSDecResultCollection.DeserializeAsync(analysisFile, token));

        var chromPeakFeatures = await peakTask.ConfigureAwait(false);
        chromPeakFeatures.ClearMatchResultProperties();
        var mSDecResultCollections = await resultsTask.ConfigureAwait(false);
        return (chromPeakFeatures, mSDecResultCollections);
    }

    private (ChromatogramPeakFeatureCollection, MSDecResultCollection[]) FindPeakAndScans(AnalysisFileBean analysisFile, IDataProvider provider, IProgress<int>? progress, CancellationToken token) {
        // feature detections
        token.ThrowIfCancellationRequested();
        IonModeCheck.ThrowIfMismatch(analysisFile.AnalysisFileName, provider.LoadMsSpectrums(), _parameter.IonMode);
        Console.WriteLine("Peak picking started");
        ChromatogramPeakFeatureCollection chromPeakFeatures;
        using (StageTiming.Measure(analysisFile.AnalysisFileName, "peak spotting")) {
            chromPeakFeatures = _peakPickProcess.Pick(analysisFile, provider, progress, token);
        }

        ChromatogramPeaksDataSummaryDto summaryDto;
        using (StageTiming.Measure(analysisFile.AnalysisFileName, "peak summary")) {
            summaryDto = ChromFeatureSummarizer.GetChromFeaturesSummary(provider, chromPeakFeatures.Items);
        }
        analysisFile.ChromPeakFeaturesSummary = summaryDto;

        // chrom deconvolutions
        token.ThrowIfCancellationRequested();
        Console.WriteLine("Deconvolution started");
        List<MSDecResultCollection> mSDecResultCollections;
        using (StageTiming.Measure(analysisFile.AnalysisFileName, "ms2 deconvolution")) {
            mSDecResultCollections = _spectrumDeconvolutionProcess.Deconvolute(provider, chromPeakFeatures.Items, analysisFile, summaryDto, progress, token);
        }
        return (chromPeakFeatures, mSDecResultCollections.ToArray());
    }

    /// <summary>
    /// Writes and reports the peaks that the cleanups removed from this file. Without a cleanup a table left by an earlier
    /// run of the file goes, since it would not describe these peaks. The peaks are saved by then, so a table that cannot
    /// be written or removed, such as one open in a spreadsheet program, is reported and does not end the run.
    /// </summary>
    internal static PeakCleanupSummary? SaveRemovedPeaks(AnalysisFileBean file, ChromatogramPeakFeatureCollection chromPeakFeatures, string? folder) {
        var path = RemovedPeakWriter.PathOf(file, folder);
        string? error = null;
        try {
            if (chromPeakFeatures.RemovedPeaks is { } peaks) {
                RemovedPeakWriter.Write(path, peaks);
            }
            else {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            error = ex.Message;
            Console.Error.WriteLine($"The list of removed peaks {path} could not be written and does not describe this run: {error}");
        }
        if (chromPeakFeatures.RemovedPeaks is not { } removed) {
            return null;
        }
        var summary = new PeakCleanupSummary(file.AnalysisFileName, chromPeakFeatures.Items.Count, removed, path, error);
        Console.WriteLine($"Peak cleanup ({file.AnalysisFileName}): {summary.Describe()}{(error is null ? $"; listed in {Path.GetFileName(path)}" : string.Empty)}");
        return summary;
    }

    internal static async Task SaveToFileAsync(AnalysisFileBean file, ChromatogramPeakFeatureCollection chromPeakFeatures, IReadOnlyList<MSDecResultCollection> mSDecResultCollections) {
        Task t1, t2;

        t1 = chromPeakFeatures.SerializeAsync(file);

        if (mSDecResultCollections.Count == 1) {
            t2 = mSDecResultCollections[0].SerializeAsync(file);
        }
        else {
            file.DeconvolutionFilePathList.Clear();
            t2 = Task.WhenAll(mSDecResultCollections.Select(mSDecResultCollection => mSDecResultCollection.SerializeWithCEAsync(file)));
        }

        await Task.WhenAll(t1, t2).ConfigureAwait(false);
        if (mSDecResultCollections.Count > 1) {
            // Written in completion order; readers that fall back to "the first" CE file
            // (MSDecLoader, the alignment's representative spectra) need one fixed order.
            file.DeconvolutionFilePathList = mSDecResultCollections
                .OrderBy(collection => collection.CollisionEnergy)
                .Select(collection => collection.GetDeconvolutionFilePathWithCE(file))
                .ToList();
        }
    }
}
