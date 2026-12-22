using CompMs.Common;
using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Properties;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Interfaces;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.Algorithm.Annotation.LipidRt;
using CompMs.MsdialCore.Algorithm.MassCalibration;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Algorithm.Alignment;
using CompMs.MsdialLcMsApi.Algorithm.Annotation;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcMsApi.Export;
using CompMs.MsdialLcMsApi.Process;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole.Process;

public sealed class LcmsProcess
{
    /// <summary>
    /// Writes one file's .mdpeak and .mdmsp. Both take the deconvolution results of
    /// <see cref="RepresentativeDeconvolutionReader.LoadPerFileResults"/>, so a multi-energy AIF file exports
    /// each peak at the energy of its representative annotation, or else at the energy whose spectrum has
    /// the most product ions, and never from an unsuffixed .dcl an earlier run left under the same name.
    /// </summary>
    internal static void ExportPeakFile(
        AnalysisFileBean file,
        ChromatogramPeakFeatureCollection peaks,
        string outputFolder,
        AnalysisCSVExporterFactory peakExporterFactory,
        IDataProviderFactory<AnalysisFileBean> providerFactory,
        IAnalysisMetadataAccessor peakAccessor,
        IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?> refer,
        ParameterBase parameter) {
        var msdecResults = RepresentativeDeconvolutionReader.LoadPerFileResults(file, peaks.Items);

        var peak_outputfile = Path.Combine(outputFolder, file.AnalysisFileName + ".mdpeak");
        using (var stream = File.Open(peak_outputfile, FileMode.Create, FileAccess.Write)) {
            peakExporterFactory.CreateExporter(providerFactory, peakAccessor, _ => msdecResults).Export(stream, file, peaks, new ExportStyle());
        }

        var peak_outputmspfile = Path.Combine(outputFolder, file.AnalysisFileName + ".mdmsp");
        using var mspstream = File.Open(peak_outputmspfile, FileMode.Create, FileAccess.Write);
        IAnalysisExporter<ChromatogramPeakFeatureCollection> peak_MspExporter = new AnalysisMspExporter(refer, parameter, _ => new LoadedMSDecResults(msdecResults));
        peak_MspExporter.Export(mspstream, file, peaks, new ExportStyle());
    }

    // Indexes the results as MSDecLoader does, by IChromatogramPeak.ID (MasterPeakID).
    private sealed class LoadedMSDecResults : IMsScanPropertyLoader<ChromatogramPeakFeature>
    {
        private readonly IReadOnlyList<MSDecResult> _results;

        public LoadedMSDecResults(IReadOnlyList<MSDecResult> results) {
            _results = results;
        }

        public IMSScanProperty Load(ChromatogramPeakFeature source) => _results[source.MasterPeakID];
    }

    /// <summary>
    /// What an LC-MS run takes from its method file, read and checked before the run reads any
    /// raw data or annotation library.
    /// </summary>
    internal sealed class Method
    {
        public MsdialLcmsParameter Parameter { get; set; } = null!;

        /// <summary>The text method file, or null when the method was a binary parameter file.</summary>
        public string? TextMethodFile { get; set; }
        public bool IsAlignmentLightMode { get; set; }
        public bool ExportDetailedAlignmentProvenance { get; set; }
        public bool ExportAnnotationCandidates { get; set; }
        public bool AutomaticRtCorrectionPreviewOnly { get; set; }
        public bool Ms2MassAccuracyPreviewOnly { get; set; }
        public bool AnnotationMassAccuracyPreviewOnly { get; set; }
        public double AnnotationSearchPpm { get; set; }
        public AutomaticRtCorrectionInputs AutomaticRtCorrectionInputs { get; set; } = null!;
        public List<MoleculeMsReference> RtCorrectionStandards { get; set; } = null!;
        public List<MspAnnotatorSetting> MspAnnotatorSettings { get; set; } = null!;
    }

    /// <summary>
    /// Read the method file as a run reads it, and apply, in the run's order, every check by which
    /// the run is refused before it reads raw data or an annotation library. Null when the run is
    /// refused; the reason is written on the error output and returned in <paramref name="refusal"/>.
    /// </summary>
    /// <remarks>
    /// THE RUN AND THE VALIDATE COMMAND BOTH START HERE, so they cannot disagree about which method
    /// files are refused. Besides the method file this reads only the small files the run checks
    /// before the raw data: the automatic RT correction anchor library (UserOnly and Hybrid), the RT
    /// correction library (when Execute RT correction is True) and the MSP annotator settings table.
    ///
    /// Lines that contradict each other (the blank filtering keys, a preview outside LC-MS) throw
    /// <see cref="FormatException"/> from the reader, as they always have; the key record is filled
    /// first. Nothing is written here: the caller writes <paramref name="record"/> (see
    /// <see cref="MethodFileKeyRecord"/>).
    /// </remarks>
    internal static Method? ReadMethod(string methodFile, MethodFileKeyRecord? record, out string? refusal)
    {
        refusal = null;
        var param = ConfigParser.ReadForLcmsParameter(methodFile, out var unusableKeys, out var textMethodFile, record);
        var isAlignmentLightMode = ConfigParser.ReadAlignmentLightMode(textMethodFile);
        var exportDetailedAlignmentProvenance = ConfigParser.ReadDetailedAlignmentProvenance(textMethodFile);
        var exportAnnotationCandidates = ConfigParser.ReadAnnotationCandidateExport(textMethodFile);
        var automaticAlignmentRtCorrection = param.AlignmentBaseParam.AutomaticRtCorrection;
        if (RefuseUnreadableAutomaticRtCorrectionKeys(unusableKeys, automaticAlignmentRtCorrection.Execute) is { } unreadable) {
            return Refuse(unreadable, out refusal);
        }
        if (AutomaticAlignmentRtCorrectionWorkflow.ExclusiveWithLegacyRtCorrection(param) is string exclusive) {
            return Refuse(exclusive, out refusal);
        }
        if (automaticAlignmentRtCorrection.Execute && !param.TogetherWithAlignment) {
            return Refuse("Automatic alignment RT correction requires Together with alignment: True.", out refusal);
        }
        var automaticRtCorrectionPreviewOnly = ConfigParser.ReadAutomaticRtCorrectionPreviewOnly(textMethodFile, out var unusablePreviewValue);
        if (unusablePreviewValue is not null) {
            // Read as False, as an unusable value of any other setting is, this would turn the
            // preview someone asked for into the production run they meant to review first.
            return Refuse($"'Automatic RT correction preview only: {unusablePreviewValue}' is neither True nor False; the run is refused rather than run in full.", out refusal);
        }
        if (automaticRtCorrectionPreviewOnly && !automaticAlignmentRtCorrection.Execute) {
            return Refuse("Automatic RT correction preview only requires Execute automatic RT correction for alignment: True.", out refusal);
        }
        var ms2MassAccuracyPreviewOnly = ConfigParser.ReadMs2MassAccuracyPreviewOnly(textMethodFile, out var unusableMs2PreviewValue);
        if (unusableMs2PreviewValue is not null) {
            return Refuse($"'MS2 mass accuracy preview only: {unusableMs2PreviewValue}' is neither True nor False; the run is refused rather than run in full.", out refusal);
        }
        var annotationMassAccuracyPreviewOnly = ConfigParser.ReadAnnotationMassAccuracyPreviewOnly(textMethodFile, out var unusableAnnotationPreviewValue);
        if (unusableAnnotationPreviewValue is not null) {
            return Refuse($"'Annotation mass accuracy preview only: {unusableAnnotationPreviewValue}' is neither True nor False; the run is refused rather than run in full.", out refusal);
        }
        var annotationSearchPpm = ConfigParser.ReadAnnotationMassAccuracySearchWindow(textMethodFile, out var unusableSearchWindow);
        if (annotationMassAccuracyPreviewOnly && unusableSearchWindow is not null) {
            return Refuse($"'Annotation mass accuracy search window (ppm): {unusableSearchWindow}' is not a positive number; the run is refused rather than run with another window.", out refusal);
        }
        if (textMethodFile is not null) {
            var massRecalibration = ConfigParser.ReadMassRecalibration(textMethodFile, out var unusableRecalibrationValue);
            if (unusableRecalibrationValue is not null) {
                // Either reading would run another analysis than the one asked for: one whose m/z are recalibrated, or not.
                return Refuse($"'Mass recalibration: {unusableRecalibrationValue}' is neither True nor False; the run is refused rather than run with or without recalibration on a guess.", out refusal);
            }
            var recalibrationSearchPpm = ConfigParser.ReadMassRecalibrationSearchWindow(textMethodFile, out var unusableRecalibrationWindow);
            if (massRecalibration && unusableRecalibrationWindow is not null) {
                return Refuse($"'Mass recalibration search window (ppm): {unusableRecalibrationWindow}' is not a positive number; the run is refused rather than run with another window.", out refusal);
            }
            var recalibrationMinimumPpm = ConfigParser.ReadMassRecalibrationMinimumCorrection(textMethodFile, out var unusableRecalibrationMinimum);
            if (massRecalibration && unusableRecalibrationMinimum is not null) {
                return Refuse($"'Mass recalibration minimum correction (ppm): {unusableRecalibrationMinimum}' is not a number of ppm, zero or more; the run is refused rather than run with another minimum.", out refusal);
            }
            // Recorded in the project's parameter, as the GUI records its own, so a saved project says how it was run and
            // its parameter text reads back as these keys.
            param.MassRecalibrationParam = new MassRecalibrationParameter
            {
                IsEnabled = massRecalibration,
                SearchPpm = recalibrationSearchPpm,
                MinimumCorrectionPpm = recalibrationMinimumPpm,
            };
        }
        var previews = new[] {
            (automaticRtCorrectionPreviewOnly, "Automatic RT correction preview only"),
            (ms2MassAccuracyPreviewOnly, "MS2 mass accuracy preview only"),
            (annotationMassAccuracyPreviewOnly, "Annotation mass accuracy preview only"),
        }.Where(preview => preview.Item1).Select(preview => $"'{preview.Item2}'").ToList();
        if (previews.Count > 1) {
            return Refuse($"{string.Join(" and ", previews)} are {(previews.Count == 2 ? "both" : "all")} True; run them one at a time.", out refusal);
        }
        // The settings and the anchor library are checked before anything heavy is read, as the
        // RT correction library below is; the library is handed to the correction once the peaks
        // are picked.
        var rtCorrectionReporter = new RefusalRecordingReporter(ConsoleRtCorrectionReporter.Instance);
        var automaticRtCorrectionInputs = AutomaticAlignmentRtCorrectionWorkflow.PrepareInputs(param, rtCorrectionReporter);
        if (automaticRtCorrectionInputs is null) {
            refusal = rtCorrectionReporter.LastError ?? "The automatic alignment RT correction settings cannot be used.";
            return null;
        }
        // The RT correction library is checked here, before the analysis files, the annotation
        // libraries and the raw data are read: it is small and easy to get wrong, and a mistake
        // in it should stop the run in seconds. Prepare uses what this loaded.
        List<MoleculeMsReference> rtCorrectionStandards = [];
        if (param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExcuteRtCorrection) {
            try {
                rtCorrectionStandards = RetentionTimeCorrectionProcess.LoadStandards(param);
            }
            catch (Exception ex) {
                return Refuse($"RT correction library could not be used: {ex.Message}", out refusal);
            }
        }
        else if (!param.CompoundListForRtCorrectionPath.IsEmptyOrNull()) {
            // Not read and not checked: the library has no effect without RT correction. A path
            // left in place usually means the switch was meant to be on, so it is said out loud.
            Console.WriteLine($"Warning: 'Compounds library file path for RT correction' is set ({param.CompoundListForRtCorrectionPath}) but 'Execute RT correction' is False, so the library is not used.");
        }
        // The MSP annotator table is read here for the same reason: a value it refuses should stop
        // the run before the analysis files and the raw data are read. The libraries it names are
        // read later, with the others. The RT correction and MS2 mass accuracy previews search no
        // library, so they do not read the table; the annotation mass accuracy preview does.
        List<MspAnnotatorSetting> mspAnnotatorSettings = [];
        if (!automaticRtCorrectionPreviewOnly && !ms2MassAccuracyPreviewOnly) {
            try {
                mspAnnotatorSettings = ConfigParser.ReadMspAnnotatorSettings(textMethodFile, param);
            }
            catch (FormatException ex) {
                return Refuse($"MSP annotator settings cannot be used: {ex.Message}", out refusal);
            }
        }
        return new Method
        {
            Parameter = param,
            TextMethodFile = textMethodFile,
            IsAlignmentLightMode = isAlignmentLightMode,
            ExportDetailedAlignmentProvenance = exportDetailedAlignmentProvenance,
            ExportAnnotationCandidates = exportAnnotationCandidates,
            AutomaticRtCorrectionPreviewOnly = automaticRtCorrectionPreviewOnly,
            Ms2MassAccuracyPreviewOnly = ms2MassAccuracyPreviewOnly,
            AnnotationMassAccuracyPreviewOnly = annotationMassAccuracyPreviewOnly,
            AnnotationSearchPpm = annotationSearchPpm,
            AutomaticRtCorrectionInputs = automaticRtCorrectionInputs,
            RtCorrectionStandards = rtCorrectionStandards,
            MspAnnotatorSettings = mspAnnotatorSettings,
        };

        static Method? Refuse(string reason, out string? refusal) {
            Console.Error.WriteLine(reason);
            refusal = reason;
            return null;
        }
    }

    /// <summary>Why the run refuses the annotation mass accuracy preview when it has read no MSP or LBM library.</summary>
    internal const string AnnotationPreviewNeedsALibrary = "The annotation mass accuracy preview needs an MSP or LBM library with MS/MS spectra, and none was read.";

    /// <summary>
    /// Why the run would be refused at a check it makes only after it has listed the analysis
    /// files, as far as the method file and the existence of the files it names decide it; null
    /// when none of these checks refuses it.
    /// </summary>
    /// <remarks>
    /// FOR THE VALIDATE COMMAND. The run makes these checks where it always has, so its order of
    /// work is unchanged; this answers, from <paramref name="method"/> alone, what they will say.
    /// They are, in the run's order:
    /// - With Execute RT correction True, an RT correction peak selection file that does not exist
    ///   (<see cref="RetentionTimeCorrectionProcess.MissingPeakSelectionFile"/>): the run stops on
    ///   it after it has detected the anchors in every raw file.
    /// - The MS2 mass accuracy and automatic RT correction previews stop before any library is read
    ///   and before the recalibration is set up, so nothing below applies to them.
    /// - The annotation mass accuracy preview, and otherwise mass recalibration read from a text
    ///   method file (a binary parameter file turns it off), search only the MSP and LBM libraries
    ///   (<see cref="CalibrationLibraries"/>, <see cref="CalibrationLibrary.FromDataBases"/>). When
    ///   none of the files the run reads for them exists
    ///   (<see cref="CommonProcess.NamesAnExistingMspOrLbmFile"/>), the run reads none and refuses.
    ///   An existing library that holds no spectrum is refused too; that depends on its content,
    ///   which is not read here.
    /// </remarks>
    internal static string? RefusalAfterTheAnalysisFiles(Method method) {
        var param = method.Parameter;
        if (RetentionTimeCorrectionProcess.MissingPeakSelectionFile(param) is { } missingSelection) {
            return missingSelection;
        }
        if (method.Ms2MassAccuracyPreviewOnly || method.AutomaticRtCorrectionPreviewOnly) {
            return null;
        }
        const string noLibraryFile = "The method file names no MSP or LBM library that exists.";
        if (method.AnnotationMassAccuracyPreviewOnly) {
            return CommonProcess.NamesAnExistingMspOrLbmFile(param, method.MspAnnotatorSettings)
                ? null
                : $"{AnnotationPreviewNeedsALibrary} {noLibraryFile}";
        }
        if (method.TextMethodFile is null || !param.MassRecalibrationParam.IsEnabled) {
            return null;
        }
        if (param.MassRecalibrationParam.Problem() is { } problem) {
            return problem;
        }
        return CommonProcess.NamesAnExistingMspOrLbmFile(param, method.MspAnnotatorSettings)
            ? null
            : $"{MassRecalibrationProcess.NoLibraryRefusal} {noLibraryFile}";
    }

    /// <summary>
    /// Passes every line to the Console reporter, and keeps the last error, which is why
    /// PrepareInputs refused the settings.
    /// </summary>
    private sealed class RefusalRecordingReporter : IAutomaticRtCorrectionReporter
    {
        private readonly IAutomaticRtCorrectionReporter _inner;

        public RefusalRecordingReporter(IAutomaticRtCorrectionReporter inner) {
            _inner = inner;
        }

        public string? LastError { get; private set; }

        public void Info(string line) => _inner.Info(line);

        public void Error(string line) {
            LastError = line;
            _inner.Error(line);
        }
    }

    /// <param name="stage">
    /// <see cref="LcmsStage.Full"/>, or <see cref="LcmsStage.Pick"/> to stop once the peaks are picked and save the
    /// project the other stages continue (<see cref="Resume"/>).
    /// </param>
    public int Run(string inputFolder, string outputFolder, string methodFile, bool isProjectSaved, float targetMz, AcquisitionType? acquisitionType = null, LcmsStage stage = LcmsStage.Full)
    {
        if (stage is not (LcmsStage.Full or LcmsStage.Pick)) {
            throw new ArgumentOutOfRangeException(nameof(stage), stage, "A later stage continues a project; use Resume.");
        }
        var keyRecord = MethodFileKeyRecord.ForRun();
        if (ReadMethod(methodFile, keyRecord, out _) is not { } method) {
            return -1;
        }
        if (RefuseStage(stage, method) is { } stageRefusal) {
            Console.Error.WriteLine(stageRefusal);
            return -1;
        }
        var param = method.Parameter;
        var textMethodFile = method.TextMethodFile;
        var automaticAlignmentRtCorrection = param.AlignmentBaseParam.AutomaticRtCorrection;
        var automaticRtCorrectionPreviewOnly = method.AutomaticRtCorrectionPreviewOnly;
        var ms2MassAccuracyPreviewOnly = method.Ms2MassAccuracyPreviewOnly;
        var annotationMassAccuracyPreviewOnly = method.AnnotationMassAccuracyPreviewOnly;
        var annotationSearchPpm = method.AnnotationSearchPpm;
        var automaticRtCorrectionInputs = method.AutomaticRtCorrectionInputs;
        var rtCorrectionStandards = method.RtCorrectionStandards;
        var isCorrectlyImported = CommonProcess.SetProjectProperty(param, inputFolder, out List<AnalysisFileBean> analysisFiles, out AlignmentFileBean alignmentFile, out var orderProblems, acquisitionType);
        if (!isCorrectlyImported) {
            return -1;
        }
        keyRecord.Write();
        if (RefuseBlankInterpolationOnReplacedOrders(automaticAlignmentRtCorrection, analysisFiles, orderProblems) is { } replacedOrders) {
            Console.Error.WriteLine(replacedOrders);
            return -1;
        }
        if (!param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExcuteRtCorrection) {
            IgnoreEarlierRtCorrectionResults(analysisFiles);
        }

        try {
            RetentionTimeCorrectionProcess.Prepare(analysisFiles, param, rtCorrectionStandards, outputFolder);
        }
        catch (Exception ex) {
            Console.Error.WriteLine($"RT correction failed: {ex}");
            return -1;
        }

        // An earlier run's audit of the automatic correction must not stay in this run's output
        // folder looking like this run's, whether this run corrects or fails on the way. It is
        // removed only now that this run has its files, so a run that stops at the import leaves
        // it alone; and a file someone has open is said before anything is removed.
        if (!RemoveEarlierAudit(outputFolder)) {
            return -1;
        }

        if (ms2MassAccuracyPreviewOnly) {
            var ms2PreviewStorage = new MsdialLcmsDataStorage() {
                AnalysisFiles = analysisFiles,
                AlignmentFiles = [alignmentFile],
                IsotopeTextDB = [],
                IupacDatabase = CompMs.Common.Parser.IupacResourceParser.GetIUPACDatabase(),
                MsdialLcmsParameter = param
            };
            Console.WriteLine("MS2 mass accuracy preview: peak picking, then each feature's ion in its product-ion scan against its MS1 m/z; no deconvolution, annotation or alignment, no m/z is corrected, and nothing is saved beside the raw data.");
            return PreviewMs2MassAccuracy(ms2PreviewStorage, outputFolder);
        }

        if (automaticRtCorrectionPreviewOnly) {
            // The anchors come from the picked peaks and the raw data alone, so the preview neither
            // reads nor searches the annotation libraries.
            var previewStorage = new MsdialLcmsDataStorage() {
                AnalysisFiles = analysisFiles,
                AlignmentFiles = [alignmentFile],
                IsotopeTextDB = [],
                IupacDatabase = CompMs.Common.Parser.IupacResourceParser.GetIUPACDatabase(),
                MsdialLcmsParameter = param
            };
            Console.WriteLine("Automatic alignment RT correction preview: peak picking without deconvolution or annotation, then anchor selection; nothing is aligned, and nothing is saved beside the raw data.");
            return PreviewAutomaticRtCorrection(previewStorage, outputFolder, automaticRtCorrectionInputs);
        }

        // Picking searches no library, except to recalibrate, so a stage that only picks does not wait for them.
        var annotationLibraries = stage == LcmsStage.Pick && !(param.MassRecalibrationParam.IsEnabled && textMethodFile is not null)
            ? null
            : ReadLibraries(method, targetMz);

        if (annotationMassAccuracyPreviewOnly) {
            var libraries = CalibrationLibraries(param, annotationLibraries!.MspDBs, annotationLibraries.LbmDB, annotationLibraries.LbmAnnotatorPriority);
            if (libraries.Count == 0) {
                Console.Error.WriteLine(AnnotationPreviewNeedsALibrary);
                return -1;
            }
            var annotationPreviewStorage = new MsdialLcmsDataStorage() {
                AnalysisFiles = analysisFiles,
                AlignmentFiles = [alignmentFile],
                IsotopeTextDB = annotationLibraries.IsotopeTextDB,
                IupacDatabase = annotationLibraries.IupacDB,
                MsdialLcmsParameter = param
            };
            Console.WriteLine($"Annotation mass accuracy preview: peak picking and deconvolution, then each feature annotated once more against {string.Join(", ", libraries.Select(library => library.Id))} with ±{annotationSearchPpm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} ppm m/z windows and without the precursor m/z in the score, and its m/z measured against what it matched; nothing is aligned, no m/z is corrected, no annotation is kept, and nothing is saved beside the raw data.");
            return PreviewAnnotationMassAccuracy(annotationPreviewStorage, libraries, outputFolder, annotationSearchPpm);
        }

        MsdialLcmsDataStorage container;
        if (annotationLibraries is null) {
            CommonProcess.SetTarget(param, targetMz);
            container = new MsdialLcmsDataStorage() {
                AnalysisFiles = analysisFiles,
                AlignmentFiles = [alignmentFile],
                IsotopeTextDB = [],
                IupacDatabase = CompMs.Common.Parser.IupacResourceParser.GetIUPACDatabase(),
                MsdialLcmsParameter = param,
                DataBaseMapper = new DataBaseMapper(),
                DataBases = DataBaseStorage.CreateEmpty(),
            };
        }
        else {
            container = CreateStorage(method, analysisFiles, [alignmentFile], annotationLibraries);
        }

        if (textMethodFile is null && param.MassRecalibrationParam.IsEnabled) {
            Console.Error.WriteLine("Mass recalibration: binary import does not supply the annotation libraries needed for calibration. Use a text method file to configure both.");
            param.MassRecalibrationParam.IsEnabled = false;
        }
        // Built from the run's own MSP and LBM annotators, as the GUI builds it from the project's.
        var recalibrationProcess = MassRecalibrationProcess.FromParameter(param.MassRecalibrationParam, container.DataBases, param.TargetOmics, out var recalibrationRefusal);
        if (recalibrationRefusal is not null) {
            Console.Error.WriteLine(recalibrationRefusal);
            return -1;
        }
        if (recalibrationProcess is not null) {
            Console.WriteLine($"Mass recalibration: {recalibrationProcess.Describe()}");
            // Each acquired library is judged here, once for the run, before any file is read, so that the audit written
            // after the run, which judges none, holds every library's verdict.
            foreach (var library in recalibrationProcess.DescribeLibraries()) {
                Console.WriteLine($"Mass recalibration: {library}");
            }
        }

        Console.WriteLine("Start processing..");
        var projectParameter = new ProjectParameter(DateTime.Now, outputFolder, Path.ChangeExtension(param.ProjectParam.ProjectFileName, ".mdproject"));
        return ExecuteAsync(container, projectParameter, stage, outputFolder, isProjectSaved, method, recalibrationProcess).Result;
    }

    /// <summary>
    /// Continues the project <paramref name="projectFile"/>, which --stage pick made, with <paramref name="stage"/>.
    /// </summary>
    /// <remarks>
    /// The project is saved where it is; <paramref name="outputFolder"/> receives the exports. Annotate
    /// always saves it, as the next stage needs it. Align saves it only when <paramref name="isProjectSaved"/> asks for
    /// it, as a full run does, so that alignments can be tried without collecting in the project.
    ///
    /// ANNOTATE READS THE LIBRARIES AGAIN AND ALIGN DOES NOT. The match results of the annotated peaks refer to
    /// the libraries they were found in, which the project holds, and a library file may have been changed since.
    /// <see cref="LcmsStageProject"/> says what else comes from where.
    /// </remarks>
    public int Resume(string projectFile, string outputFolder, string methodFile, bool isProjectSaved, LcmsStage stage)
    {
        if (stage is not (LcmsStage.Annotate or LcmsStage.Align)) {
            throw new ArgumentOutOfRangeException(nameof(stage), stage, "Only annotate and align continue a project; use Run.");
        }
        var keyRecord = MethodFileKeyRecord.ForRun();
        if (ReadMethod(methodFile, keyRecord, out _) is not { } method) {
            return -1;
        }
        var param = method.Parameter;
        if (method.TextMethodFile is null) {
            // As when the peaks were picked: a binary parameter file cannot switch the recalibration on.
            param.MassRecalibrationParam.IsEnabled = false;
        }
        var refusal = RefuseStage(stage, method);
        var project = refusal is null ? LcmsStageProject.Load(projectFile, param, out refusal) : null;
        refusal ??= project!.Refuse(stage, param);
        if (project is null || refusal is not null) {
            Console.Error.WriteLine(refusal);
            return -1;
        }
        keyRecord.Write();

        var pickedBy = project.Dataset.MsdialLcmsParameter.ProjectParam.MsdialVersionNumber;
        if (pickedBy != MsdialBuildIdentity.FullIdentity) {
            Console.WriteLine($"Warning: the project was last saved by MS-DIAL {pickedBy}, and this is {MsdialBuildIdentity.FullIdentity}. Pick the peaks again if the versions must not be mixed.");
        }
        project.CarryInto(param);
        var files = project.Dataset.AnalysisFiles;
        if (!param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExcuteRtCorrection) {
            IgnoreEarlierRtCorrectionResults(files);
        }

        MsdialLcmsDataStorage container;
        if (stage == LcmsStage.Annotate) {
            var libraries = ReadLibraries(method, targetMz: -1f);
            if (!project.ReturnToPicked()) {
                return -1;
            }
            container = CreateStorage(method, files, [], libraries);
        }
        else {
            if (!RemoveEarlierAudit(outputFolder)) {
                return -1;
            }
            var alignmentFile = AlignmentResultParser.GetAlignmentFileBean(Path.GetDirectoryName(files[0].AnalysisFilePath)!);
            container = project.Dataset;
            container.MsdialLcmsParameter = param;
            // The names are unique to the minute only: an alignment repeated within it replaces the earlier one's files.
            container.AlignmentFiles.RemoveAll(file => file.FilePath == alignmentFile.FilePath);
            alignmentFile.FileID = container.AlignmentFiles.Select(file => file.FileID).DefaultIfEmpty(-1).Max() + 1;
            container.AlignmentFiles.Add(alignmentFile);
        }

        Console.WriteLine("Start processing..");
        return ExecuteAsync(container, project.ProjectParameter, stage, outputFolder, isProjectSaved, method, recalibrationProcess: null).Result;
    }

    /// <summary>Why the method file cannot be used for <paramref name="stage"/>; null when it can.</summary>
    private static string? RefuseStage(LcmsStage stage, Method method) {
        if (stage == LcmsStage.Full) {
            return null;
        }
        if (method.AutomaticRtCorrectionPreviewOnly || method.Ms2MassAccuracyPreviewOnly || method.AnnotationMassAccuracyPreviewOnly) {
            return $"--stage {LcmsStageProject.Name(stage)} cannot run while a 'preview only' key is True: a preview keeps nothing that another stage could continue.";
        }
        if (stage == LcmsStage.Align && !method.Parameter.TogetherWithAlignment) {
            return "--stage align cannot run with 'Together with alignment: False'.";
        }
        return null;
    }

    /// <summary>The annotation libraries of a run, as read from the files its method file names.</summary>
    private sealed class Libraries
    {
        public IupacDatabase IupacDB { get; set; } = null!;
        public List<MspDataBaseAnnotatorSetting> MspDBs { get; set; } = null!;
        public List<TextDataBaseAnnotatorSetting> TextDBs { get; set; } = null!;
        public List<MoleculeMsReference> IsotopeTextDB { get; set; } = null!;
        public MoleculeDataBase? LbmDB { get; set; }
        public int LbmAnnotatorPriority { get; set; }
    }

    private static Libraries ReadLibraries(Method method, float targetMz) {
        var param = method.Parameter;
        var textAnnotatorSettings = ConfigParser.ReadTextAnnotatorSettings(method.TextMethodFile, param);
        var lbmAnnotatorPriority = ConfigParser.ReadLbmAnnotatorPriority(method.TextMethodFile);
        CommonProcess.ParseLibraries(param, targetMz, method.MspAnnotatorSettings, textAnnotatorSettings, out IupacDatabase iupacDB,
            out var mspDBs, out var textDBs,
            out List<MoleculeMsReference> isotopeTextDB, out List<MoleculeMsReference> compoundsInTargetMode,
            out var lbmDB);
        return new Libraries
        {
            IupacDB = iupacDB,
            MspDBs = mspDBs,
            TextDBs = textDBs,
            IsotopeTextDB = isotopeTextDB,
            LbmDB = lbmDB,
            LbmAnnotatorPriority = lbmAnnotatorPriority,
        };
    }

    private static MsdialLcmsDataStorage CreateStorage(Method method, List<AnalysisFileBean> analysisFiles, List<AlignmentFileBean> alignmentFiles, Libraries libraries) {
        var container = new MsdialLcmsDataStorage() {
            AnalysisFiles = analysisFiles,
            AlignmentFiles = alignmentFiles,
            IsotopeTextDB = libraries.IsotopeTextDB,
            IupacDatabase = libraries.IupacDB,
            MsdialLcmsParameter = method.Parameter
        };

        // Created before the libraries: the generated lipid annotator looks up the molecule
        // library's match through it, and SetDataBaseMapper fills it once they are all added.
        var dataBaseMapper = new DataBaseMapper();
        DataBaseStorage dbStorage;
        using (StageTiming.Measure(null, "console database storage")) {
            dbStorage = CreateDataBaseStorage(method.Parameter, libraries.MspDBs, libraries.LbmDB, libraries.LbmAnnotatorPriority, libraries.TextDBs, ConfigParser.ReadGeneratedLipidAnnotatorSetting(method.TextMethodFile), dataBaseMapper);
        }
        container.DataBaseMapper = dataBaseMapper;
        container.DataBases = dbStorage;
        container.DataBases.SetDataBaseMapper(container.DataBaseMapper);
        return container;
    }

    /// <summary>
    /// The libraries and annotators of an LC-MS run.
    /// </summary>
    /// <remarks>
    /// THE MSP AND LBM ANNOTATORS TAKE THE PROJECT'S COLLISION TYPE, as the GUI's
    /// LcmsLoadAnnotatorVisitor builds them. They used to be built without it, which is CID: an
    /// EAD run then scored its LBM matches with the CID matched-peak scores and judged them with
    /// the CID lipid rules, and since the generated lipid library expands exactly those matches,
    /// the run's lipid names differed from the GUI's on the same data. A project the Console saves
    /// is rebuilt through that visitor when the GUI opens it, so the two must agree.
    /// LcmsProcessAnnotationParityTests checks that they do.
    /// </remarks>
    internal static DataBaseStorage CreateDataBaseStorage(
        MsdialLcmsParameter param,
        IReadOnlyList<MspDataBaseAnnotatorSetting> mspDBs,
        MoleculeDataBase? lbmDB,
        int lbmAnnotatorPriority,
        IReadOnlyList<TextDataBaseAnnotatorSetting> textDBs,
        GeneratedLipidAnnotatorSetting generatedLipidSetting,
        DataBaseMapper dataBaseMapper) {

        // Stage rows (MSDIAL_STAGE_TIMING) label each library by its kind and its ordinal among the libraries read, as
        // CommonProcess.ParseLibraries does, never by its id, which is made from the file name of each of several MSPs.
        var dbStorage = DataBaseStorage.CreateEmpty();
        for (var i = 0; i < mspDBs.Count; i++) {
            var mspDB = mspDBs[i];
            if (mspDB.DataBase is not { Database.Count: > 0 }) {
                continue;
            }
            var label = StageTiming.IsEnabled ? StageTiming.LibraryLabel("msp", i + 1) : null;
            using var timing = StageTiming.Measure(label, "annotator build");
            var annotatorPairs = new List<IAnnotatorParameterPair<MoleculeDataBase>>();
            foreach (var setting in mspDB.AnnotatorSettings) {
                var targetOmics = setting.TargetOmics ?? param.TargetOmics;
                var annotator = new LcmsMspAnnotator(mspDB.DataBase, setting.SearchParameter, targetOmics, param.CollistionType, setting.AnnotatorId, setting.Priority, setting.AllowsSuggestions) {
                    StageTimingLabel = label,
                };
                annotatorPairs.Add(new MetabolomicsAnnotatorParameterPair(annotator.Save(), new AnnotationQueryFactory(annotator, param.PeakPickBaseParam, setting.SearchParameter, ignoreIsotopicPeak: true)));
            }
            if (annotatorPairs.Count > 0) {
                dbStorage.AddMoleculeDataBase(mspDB.DataBase, annotatorPairs);
            }
        }
        if (lbmDB is { Database.Count: > 0 }) {
            var label = StageTiming.IsEnabled ? StageTiming.LibraryLabel("lbm", 1) : null;
            using var timing = StageTiming.Measure(label, "annotator build");
            var lbmAnnotator = new LcmsMspAnnotator(lbmDB, param.LbmSearchParam, TargetOmics.Lipidomics, param.CollistionType, CommonProcess.LbmAnnotatorId(param.LbmFilePath), lbmAnnotatorPriority) {
                StageTimingLabel = label,
            };
            dbStorage.AddMoleculeDataBase(lbmDB, [
                new MetabolomicsAnnotatorParameterPair(lbmAnnotator.Save(), new AnnotationQueryFactory(lbmAnnotator, param.PeakPickBaseParam, param.LbmSearchParam, ignoreIsotopicPeak: true)),
            ]);
        }
        for (var i = 0; i < textDBs.Count; i++) {
            var textDB = textDBs[i];
            if (textDB.DataBase is not { Database.Count: > 0 }) {
                continue;
            }
            using var timing = StageTiming.Measure(StageTiming.IsEnabled ? StageTiming.LibraryLabel("text", i + 1) : null, "annotator build");
            var annotatorPairs = new List<IAnnotatorParameterPair<MoleculeDataBase>>();
            foreach (var setting in textDB.AnnotatorSettings) {
                var annotator = new LcmsTextDBAnnotator(textDB.DataBase, setting.SearchParameter, setting.AnnotatorId, setting.Priority);
                annotatorPairs.Add(new MetabolomicsAnnotatorParameterPair(annotator.Save(), new AnnotationQueryFactory(annotator, param.PeakPickBaseParam, setting.SearchParameter, ignoreIsotopicPeak: false)));
            }
            if (annotatorPairs.Count > 0) {
                dbStorage.AddMoleculeDataBase(textDB.DataBase, annotatorPairs);
            }
        }
        using (StageTiming.Measure(null, "generated lipid build")) {
            GeneratedLipidLibrary.AddTo(dbStorage, param, generatedLipidSetting, dataBaseMapper);
        }
        return dbStorage;
    }

    /// <summary>
    /// Picks every file's peaks, chooses the automatic alignment RT correction's anchors and
    /// writes its audit, and stops: the run a person reviews before the run that aligns.
    /// </summary>
    /// <remarks>
    /// The peaks are picked as the full run picks them (PeakPickProcess, the same code and
    /// settings), so the automatic anchors are the ones the full run will choose. Nothing reads
    /// the deconvolution or the annotation, so neither is run, and nothing is saved beside the
    /// raw data: each file's peaks go to a scratch folder inside the output folder, one file at a
    /// time so that the peak lists of a large batch are not all held in memory, and the folder
    /// is removed once the audit is written. Each file's raw data is read once, for its peaks,
    /// its MS1 scan times and its user anchors.
    /// </remarks>
    private static int PreviewAutomaticRtCorrection(
        IMsdialDataStorage<MsdialLcmsParameter> storage,
        string outputFolder,
        AutomaticRtCorrectionInputs inputs) {
        var files = storage.AnalysisFiles;
        var parameter = storage.Parameter;
        var correction = parameter.AlignmentBaseParam.AutomaticRtCorrection;
        var anchors = correction.AnchorMode == AutomaticRtCorrectionAnchorMode.Automatic
            ? new List<MoleculeMsReference>()
            : AutomaticRtCorrectionAnchorLibrary.Anchors(inputs.AnchorLibrary);
        var providerFactory = new StandardDataProviderFactory(5, false);
        var picker = new PeakPickProcess(storage);
        var readings = new ConcurrentDictionary<int, AutomaticRtCorrectionRawFileReading>();
        // A name of its own, so two previews into one output folder never share or delete each
        // other's peaks.
        var scratch = Path.Combine(outputFolder, "automatic_alignment_rt_correction_preview_peaks_" + Guid.NewGuid().ToString("N"));
        string PeaksOf(AnalysisFileBean file) => Path.Combine(scratch, file.AnalysisFileId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".pai");
        var completed = 0;
        try {
            Directory.CreateDirectory(scratch);
            try {
                // Files in parallel as ProcessRunner takes them, Math.Max(1, ...) for the reason
                // ExecuteAsync gives.
                Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parameter.NumThreads / 2) }, file => {
                    var provider = providerFactory.Create(file);
                    MsdialPeakSerializer.SaveChromatogramPeakFeatures(PeaksOf(file), picker.Pick(file, provider, null, default).Items.ToList());
                    readings[file.AnalysisFileId] = AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile(file, provider, parameter, anchors);
                    Console.WriteLine($"Automatic alignment RT correction preview: {Interlocked.Increment(ref completed)}/{files.Count} files read ({file.AnalysisFileName}).");
                });
            }
            catch (AggregateException ex) {
                Console.Error.WriteLine($"Automatic alignment RT correction preview failed: {ex.InnerException?.Message ?? ex.Message}");
                return -1;
            }

            var result = AutomaticAlignmentRtCorrectionWorkflow.Build(
                storage.AnalysisFiles,
                storage.Parameter,
                inputs,
                outputFolder,
                file => MsdialPeakSerializer.LoadChromatogramPeakFeatures(PeaksOf(file)),
                (file, given) => given.SequenceEqual(anchors)
                    ? readings[file.AnalysisFileId]
                    : throw new InvalidOperationException("The preview read other anchors than the correction asked for."),
                "Preview",
                ConsoleRtCorrectionReporter.Instance);
            if (result is null) {
                return -1;
            }
            var reference = result.Files.Single(file => file.FileId == result.Correction.ReferenceFileId);
            var used = result.Anchors.Where(anchor => anchor.FileId == reference.FileId && anchor.Used).ToList();
            Console.WriteLine($"Automatic alignment RT correction preview: {used.Count} anchor(s) in reference file {reference.FileName} "
                + $"({used.Count(anchor => anchor.Source == AutomaticRtCorrectionAnchorSource.User)} user, {used.Count(anchor => anchor.Source == AutomaticRtCorrectionAnchorSource.Automatic)} automatic). "
                + "Review the audit, then run again without 'Automatic RT correction preview only'.");
            return 0;
        }
        finally {
            RemoveScratch(scratch);
        }
    }

    /// <summary>
    /// Why the run must stop because a setting of the automatic alignment RT correction could
    /// not be read; null when none must.
    /// </summary>
    /// <remarks>
    /// A value the reader cannot read leaves the setting at its built-in default, and for most
    /// settings the key report saying so is enough. Here it is not: "Automatic RT correction
    /// anchor mode: User-Only" ran on automatic anchors the person never reviewed, with their
    /// approved True and False rows ignored, and "Execute automatic RT correction for alignment:
    /// yes" aligned with no correction at all, each after a line on stdout. So an unreadable
    /// Execute stops every run, as an unreadable preview switch does, and once the correction
    /// runs, an unreadable value of any of its settings stops it too. The preview switch has its
    /// own refusal, with its own reason.
    /// </remarks>
    internal static string? RefuseUnreadableAutomaticRtCorrectionKeys(IReadOnlyList<string> unusableKeys, bool execute) {
        var refused = unusableKeys
            .Where(ConfigParser.IsAutomaticRtCorrectionKey)
            .Where(key => !string.Equals(key.Trim(), "Automatic RT correction preview only", StringComparison.OrdinalIgnoreCase))
            .Where(key => execute || string.Equals(key.Trim(), "Execute automatic RT correction for alignment", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (refused.Count == 0) {
            return null;
        }
        return $"The value of {string.Join(", ", refused.Select(key => $"'{key}'"))} could not be read; the automatic alignment RT correction is refused rather than run on the built-in default. "
            + "The method file report above names the value.";
    }

    /// <summary>
    /// Why the run must stop because the Blanks would be interpolated on analytical orders the
    /// analysis CSV did not give; null when it need not.
    /// </summary>
    /// <remarks>
    /// The analysis file reader replaces an analytical_order it cannot read (2.5, 0, an empty
    /// cell) with the row position, and a batch_order with 1, and says so. A Blank's RT model is
    /// interpolated from the injections next to it by those numbers, so with a Blank in the
    /// batch and interpolation on, a replaced number decides which files the Blank takes its
    /// map from: the run is refused instead. Without a Blank, or with interpolation off, the
    /// warnings are enough.
    /// </remarks>
    internal static string? RefuseBlankInterpolationOnReplacedOrders(
        AutomaticAlignmentRetentionTimeCorrectionParameter correction,
        IReadOnlyList<AnalysisFileBean> files,
        IReadOnlyList<string> orderProblems) {
        if (orderProblems.Count == 0
            || !correction.Execute
            || !correction.InterpolateBlankByAnalyticalOrder
            || !files.Any(file => file.AnalysisFileType == AnalysisFileType.Blank)) {
            return null;
        }
        return $"Automatic alignment RT correction interpolates each Blank's RT map from the injections next to it by analytical order, and the analysis file list gave {orderProblems.Count} file(s) an order the run had to replace: "
            + string.Join("; ", orderProblems)
            + ". Give every file a whole-number analytical_order from 1 (and batch_order), or set 'Automatic RT correction interpolate blanks by analytical order: False'.";
    }

    /// <summary>
    /// Keeps a legacy RT correction result (.rtc) that lies beside the raw data under this run's
    /// name from being read by a run that does not run the legacy correction.
    /// </summary>
    /// <remarks>
    /// A file's raw data is read on the RTs of its .rtc whenever one is found at the path its
    /// RetentionTimeCorrectionBean names, whether or not this run corrected anything: peak
    /// picking, the automatic correction's anchors and both alignment paths then work on an
    /// earlier run's legacy-corrected axis, and the automatic correction is fitted on top of it.
    /// The run stamp in that name is unique to the minute, so such a file is an earlier run's
    /// from the same minute. It is left where it is, said, and not read.
    /// </remarks>
    internal static void IgnoreEarlierRtCorrectionResults(IReadOnlyList<AnalysisFileBean> files) {
        foreach (var file in files) {
            var path = file.RetentionTimeCorrectionBean?.RetentionTimeCorrectionResultFilePath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) {
                Console.WriteLine($"Warning: {path} holds an earlier run's legacy RT correction result under this run's name; this run does not run the legacy RT correction, so it is not read.");
                file.RetentionTimeCorrectionBean = new RetentionTimeCorrectionBean();
            }
        }
    }

    // Best effort: a virus scanner or the indexer can hold a file just written for a moment, and
    // a folder left behind must not turn the preview's result into a failure.
    private static void RemoveScratch(string scratch) {
        for (var attempt = 1; Directory.Exists(scratch); attempt++) {
            try {
                Directory.Delete(scratch, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                if (attempt >= 5) {
                    Console.WriteLine($"Warning: the preview's scratch folder {scratch} could not be removed ({ex.Message}); it may be deleted by hand.");
                    return;
                }
                Thread.Sleep(200 * attempt);
            }
        }
    }

    /// <summary>
    /// Picks every file's peaks and measures its product-ion scans' m/z against the MS1 survey, from
    /// the ion each feature leaves unfragmented in the product-ion scan chosen for it, and stops: the
    /// MS2 mass accuracy report, read before deciding whether a file's MS/MS needs recalibration.
    /// </summary>
    /// <remarks>
    /// The peaks are picked as the full run picks them (PeakPickProcess), so the pairs are those of
    /// the features the full run would deconvolute. Nothing is corrected, deconvoluted, annotated or
    /// aligned, and nothing is saved beside the raw data: the candidate pairs of each file and the
    /// summary go to <see cref="Ms2MassAccuracyReport.FolderName"/> in the output folder, whose
    /// files of an earlier preview are removed first so that none of them is taken for this run's.
    /// </remarks>
    private static int PreviewMs2MassAccuracy(IMsdialDataStorage<MsdialLcmsParameter> storage, string outputFolder) {
        var files = storage.AnalysisFiles;
        var parameter = storage.Parameter;
        var folder = Path.Combine(outputFolder, Ms2MassAccuracyReport.FolderName);
        try {
            Directory.CreateDirectory(folder);
            var earlier = Directory.GetFiles(folder, "*" + Ms2MassAccuracyReport.PairsFileSuffix)
                .Concat(Directory.GetFiles(folder, Ms2MassAccuracyReport.SummaryFileName))
                .Concat(Directory.GetFiles(folder, Ms2MassAccuracyReport.ModelsFileName))
                .ToList();
            foreach (var path in earlier) {
                File.Delete(path);
            }
            if (earlier.Count > 0) {
                Console.WriteLine($"Removed {earlier.Count} MS2 mass accuracy file(s) of an earlier preview from {folder}.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Console.Error.WriteLine($"The MS2 mass accuracy files of an earlier preview in {folder} cannot be replaced: {ex.Message} Close them and run again.");
            return -1;
        }

        var providerFactory = new StandardDataProviderFactory(5, false);
        var picker = new PeakPickProcess(storage);
        var collector = new PrecursorCalibrantCollector(parameter.CentroidMs1Tolerance);
        var rows = new ConcurrentDictionary<int, List<MassAccuracyRow>>();
        var models = new ConcurrentDictionary<int, MassCalibrationDecision>();
        var completed = 0;
        try {
            // Files in parallel as ProcessRunner takes them, Math.Max(1, ...) for the reason
            // ExecuteAsync gives.
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parameter.NumThreads / 2) }, file => {
                var provider = providerFactory.Create(file);
                var peaks = picker.Pick(file, provider, null, default).Items;
                var pairs = collector.Collect(provider.LoadMsSpectrums(), peaks);
                using (var writer = new StreamWriter(Path.Combine(folder, Ms2MassAccuracyReport.PairsFileName(file.AnalysisFileName)))) {
                    Ms2MassAccuracyReport.WritePairs(writer, pairs);
                }
                var summary = Ms2MassAccuracyReport.Summarize(file.AnalysisFileName, pairs, collector.SearchPpm);
                rows[file.AnalysisFileId] = summary;
                var model = Ms2MassAccuracyReport.DecideModel(pairs, collector.SearchPpm);
                models[file.AnalysisFileId] = model;
                Console.WriteLine($"MS2 mass accuracy preview: {Interlocked.Increment(ref completed)}/{files.Count} files read ({file.AnalysisFileName}): {Ms2MassAccuracyReport.Describe(summary)} Error model: {MassCalibrationReport.Describe(model)}");
            });
        }
        catch (AggregateException ex) {
            Console.Error.WriteLine($"MS2 mass accuracy preview failed: {ex.InnerException?.Message ?? ex.Message}");
            return -1;
        }

        var summaryPath = Path.Combine(folder, Ms2MassAccuracyReport.SummaryFileName);
        using (var writer = new StreamWriter(summaryPath)) {
            Ms2MassAccuracyReport.WriteSummaryHeader(writer);
            foreach (var file in files) {
                Ms2MassAccuracyReport.WriteSummaryRows(writer, rows[file.AnalysisFileId]);
            }
        }
        var modelsPath = Path.Combine(folder, Ms2MassAccuracyReport.ModelsFileName);
        using (var writer = new StreamWriter(modelsPath)) {
            MassCalibrationReport.WriteHeader(writer);
            foreach (var file in files) {
                MassCalibrationReport.WriteRow(writer, file.AnalysisFileName, Ms2MassAccuracyReport.ModelPoints, models[file.AnalysisFileId]);
            }
        }
        Console.WriteLine($"MS2 mass accuracy preview: {summaryPath} and {modelsPath}. No m/z was corrected; the offsets are the product-ion scans' error against the MS1 survey, positive when the product-ion m/z is higher, and a model marked Apply is one a recalibration would apply.");
        return 0;
    }

    /// <summary>
    /// The libraries the annotation mass accuracy preview searches: each MSP annotator, as the full run would build it,
    /// and the LBM, each with its database's records, from which an acquired library is judged as in the full run. The
    /// text libraries are left out: without a spectrum, a match could be chosen only by its m/z. The annotators take the
    /// project's collision type, as CreateDataBaseStorage's do, so that an EAD run's calibrants are matched with the EAD
    /// scores and lipid rules and not the CID ones.
    /// </summary>
    internal static List<CalibrationLibrary> CalibrationLibraries(MsdialLcmsParameter param, IEnumerable<MspDataBaseAnnotatorSetting> mspDBs, MoleculeDataBase? lbmDB, int lbmAnnotatorPriority) {
        var libraries = new List<CalibrationLibrary>();
        foreach (var mspDB in mspDBs.Where(db => db.DataBase is { Database.Count: > 0 })) {
            foreach (var setting in mspDB.AnnotatorSettings) {
                var targetOmics = setting.TargetOmics ?? param.TargetOmics;
                var annotator = new LcmsMspAnnotator(mspDB.DataBase, setting.SearchParameter, targetOmics, param.CollistionType, setting.AnnotatorId, setting.Priority, setting.AllowsSuggestions);
                libraries.Add(new CalibrationLibrary(annotator, setting.SearchParameter, targetOmics, mspDB.DataBase.DataBaseSource, mspDB.DataBase.Database));
            }
        }
        if (lbmDB is { Database.Count: > 0 }) {
            var annotator = new LcmsMspAnnotator(lbmDB, param.LbmSearchParam, TargetOmics.Lipidomics, param.CollistionType, CommonProcess.LbmAnnotatorId(param.LbmFilePath), lbmAnnotatorPriority);
            libraries.Add(new CalibrationLibrary(annotator, param.LbmSearchParam, TargetOmics.Lipidomics, DataBaseSource.Lbm, lbmDB.Database));
        }
        return libraries;
    }

    /// <summary>
    /// Picks and deconvolutes every file's features, annotates each once more with wide m/z windows, and measures its
    /// MS1 m/z and its product ions against the theoretical m/z of what it matched, and stops: the annotation mass
    /// accuracy report, read before deciding whether a file's MS1 or MS2 needs recalibration.
    /// </summary>
    /// <remarks>
    /// The peaks are picked and deconvoluted as the full run does it (PeakPickProcess, SpectrumDeconvolutionProcess),
    /// so the spectra are those the full run would annotate; for AIF, those of the lowest collision energy. Nothing is
    /// corrected, aligned or kept, and nothing is saved beside the raw data: the calibrants of each file, the summary and
    /// the verdict on each acquired library, which is reached once before any file is read, go to
    /// <see cref="AnnotationMassAccuracyReport.FolderName"/> in the output folder, whose files of an earlier preview are
    /// removed first.
    /// </remarks>
    private static int PreviewAnnotationMassAccuracy(IMsdialDataStorage<MsdialLcmsParameter> storage, IReadOnlyList<CalibrationLibrary> libraries, string outputFolder, double searchPpm) {
        var files = storage.AnalysisFiles;
        var parameter = storage.Parameter;
        var folder = Path.Combine(outputFolder, AnnotationMassAccuracyReport.FolderName);
        try {
            Directory.CreateDirectory(folder);
            var earlier = Directory.GetFiles(folder, "*" + AnnotationMassAccuracyReport.CalibrantsFileSuffix)
                .Concat(Directory.GetFiles(folder, AnnotationMassAccuracyReport.SummaryFileName))
                .Concat(Directory.GetFiles(folder, AnnotationMassAccuracyReport.ModelsFileName))
                .Concat(Directory.GetFiles(folder, AnnotationMassAccuracyReport.AcquiredLibrariesFileName))
                .ToList();
            foreach (var path in earlier) {
                File.Delete(path);
            }
            if (earlier.Count > 0) {
                Console.WriteLine($"Removed {earlier.Count} annotation mass accuracy file(s) of an earlier preview from {folder}.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Console.Error.WriteLine($"The annotation mass accuracy files of an earlier preview in {folder} cannot be replaced: {ex.Message} Close them and run again.");
            return -1;
        }

        var providerFactory = new StandardDataProviderFactory(5, false);
        var picker = new PeakPickProcess(storage);
        var deconvoluter = new SpectrumDeconvolutionProcess(storage);
        var collector = new AnnotationCalibrantCollector(libraries, searchPpm);
        // Each acquired library is judged here, once for the run, before any file is read.
        var acquiredLibraries = collector.JudgeAcquiredLibraries();
        foreach (var library in acquiredLibraries) {
            Console.WriteLine($"Annotation mass accuracy preview: acquired library {library.Describe()}");
        }
        var rows = new ConcurrentDictionary<int, List<MassAccuracyRow>>();
        var models = new ConcurrentDictionary<int, List<(string Points, MassCalibrationDecision Decision)>>();
        var completed = 0;
        try {
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parameter.NumThreads / 2) }, file => {
                var provider = providerFactory.Create(file);
                var peaks = picker.Pick(file, provider, null, default).Items;
                var summaryDto = ChromFeatureSummarizer.GetChromFeaturesSummary(provider, peaks);
                var deconvolutions = deconvoluter.Deconvolute(provider, peaks, file, summaryDto, null, default);
                var spectra = deconvolutions.Argmin(collection => collection.CollisionEnergy).MSDecResults;
                var calibrants = collector.Collect(peaks, spectra, provider.LoadMsSpectrums());
                using (var writer = new StreamWriter(Path.Combine(folder, AnnotationMassAccuracyReport.CalibrantsFileName(file.AnalysisFileName)))) {
                    AnnotationMassAccuracyReport.WriteCalibrants(writer, calibrants);
                }
                var summary = AnnotationMassAccuracyReport.Summarize(file.AnalysisFileName, calibrants, searchPpm);
                rows[file.AnalysisFileId] = summary;
                var decisions = AnnotationMassAccuracyReport.DecideModels(calibrants, searchPpm);
                models[file.AnalysisFileId] = decisions;
                Console.WriteLine($"Annotation mass accuracy preview: {Interlocked.Increment(ref completed)}/{files.Count} files read ({file.AnalysisFileName}): {AnnotationMassAccuracyReport.Describe(summary)} Error models: {AnnotationMassAccuracyReport.DescribeModels(decisions)}");
            });
        }
        catch (AggregateException ex) {
            Console.Error.WriteLine($"Annotation mass accuracy preview failed: {ex.InnerException?.Message ?? ex.Message}");
            return -1;
        }

        var summaryPath = Path.Combine(folder, AnnotationMassAccuracyReport.SummaryFileName);
        using (var writer = new StreamWriter(summaryPath)) {
            MassAccuracySummary.WriteHeader(writer);
            foreach (var file in files) {
                MassAccuracySummary.WriteRows(writer, rows[file.AnalysisFileId]);
            }
        }
        var modelsPath = Path.Combine(folder, AnnotationMassAccuracyReport.ModelsFileName);
        using (var writer = new StreamWriter(modelsPath)) {
            MassCalibrationReport.WriteHeader(writer);
            foreach (var file in files) {
                foreach (var (points, decision) in models[file.AnalysisFileId]) {
                    MassCalibrationReport.WriteRow(writer, file.AnalysisFileName, points, decision);
                }
            }
        }
        var librariesPath = Path.Combine(folder, AnnotationMassAccuracyReport.AcquiredLibrariesFileName);
        using (var writer = new StreamWriter(librariesPath)) {
            AnnotationMassAccuracyReport.WriteAcquiredLibraries(writer, acquiredLibraries);
        }
        Console.WriteLine($"Annotation mass accuracy preview: {summaryPath}, {modelsPath} and {librariesPath}. No m/z was corrected and no annotation was kept; the offsets are the observed m/z's error against the m/z of what each feature matched (computed from its formula and adduct, or the library's own precursor m/z for a record without them), positive when the observed m/z is higher, and a model marked Apply is one a recalibration would apply.");
        return 0;
    }

    // Removes an earlier run's recalibration audit (its models and calibrants) from the output folder; false, with the
    // reason, when one of them cannot be removed, in which case the run is refused before anything is processed.
    private static bool RemoveEarlierRecalibrationAudit(string outputFolder) {
        try {
            var removed = MassRecalibrationAudit.RemoveEarlier(outputFolder);
            if (removed > 0) {
                Console.WriteLine($"Removed {removed} mass recalibration file(s) of an earlier run from {Path.Combine(outputFolder, MassRecalibrationAudit.FolderName)}.");
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Console.Error.WriteLine($"The mass recalibration files of an earlier run in {Path.Combine(outputFolder, MassRecalibrationAudit.FolderName)} cannot be replaced: {ex.Message} Close them and run again.");
            return false;
        }
    }

    /// <summary>
    /// Writes what the recalibration found for each file (<see cref="MassRecalibrationAudit"/>) to the output folder, and
    /// says how many files were recalibrated.
    /// </summary>
    private static void WriteRecalibrationAudit(string outputFolder, IReadOnlyList<AnalysisFileBean> files, MassRecalibrationProcess recalibration) {
        var modelsPath = MassRecalibrationAudit.Write(outputFolder, recalibration);
        Console.WriteLine($"Mass recalibration: {MassRecalibrationAudit.Summarize(files, recalibration)}; the models and their reasons are in {modelsPath}.");
    }

    // Removes an earlier run's automatic RT correction audit from the output folder; false, with
    // the file named, when one is open elsewhere (an audit under review in a spreadsheet), in
    // which case nothing is removed.
    private static bool RemoveEarlierAudit(string outputFolder) {
        var names = new[] {
            AutomaticAlignmentRetentionTimeCorrectionResult.SummaryFileName,
            AutomaticAlignmentRetentionTimeCorrectionResult.AnchorsFileName,
            AutomaticAlignmentRetentionTimeCorrectionResult.ExclusionsFileName,
        };
        foreach (var path in names.Select(name => Path.Combine(outputFolder, name)).Where(File.Exists)) {
            try {
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                Console.Error.WriteLine($"The earlier automatic RT correction audit {path} cannot be replaced: {ex.Message} Close it and run again.");
                return false;
            }
        }
        try {
            var removed = AutomaticAlignmentRetentionTimeCorrectionResult.RemoveAudit(outputFolder);
            if (removed > 0) {
                Console.WriteLine($"Removed {removed} automatic alignment RT correction audit file(s) of an earlier run from the output folder.");
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Console.Error.WriteLine($"The earlier automatic RT correction audit in {outputFolder} cannot be replaced: {ex.Message}");
            return false;
        }
    }

    // The Console's voice for the shared automatic alignment RT correction: what it says goes to
    // the standard output, why it refuses or fails to the standard error, as it always did.
    private sealed class ConsoleRtCorrectionReporter : IAutomaticRtCorrectionReporter
    {
        public static ConsoleRtCorrectionReporter Instance { get; } = new ConsoleRtCorrectionReporter();

        public void Info(string line) => Console.WriteLine(line);

        public void Error(string line) => Console.Error.WriteLine(line);
    }

    private async Task<int> ExecuteAsync(
        IMsdialDataStorage<MsdialLcmsParameter> storage,
        ProjectParameter projectParameter,
        LcmsStage stage,
        string outputFolder,
        bool isProjectSaved,
        Method method,
        MassRecalibrationProcess? recalibrationProcess) {
        var isAlignmentLightMode = method.IsAlignmentLightMode;
        var exportDetailedAlignmentProvenance = method.ExportDetailedAlignmentProvenance;
        var exportAnnotationCandidates = method.ExportAnnotationCandidates;
        var automaticRtCorrectionInputs = method.AutomaticRtCorrectionInputs;
        var projectDataStorage = new ProjectDataStorage(projectParameter);
        projectDataStorage.AddStorage(storage);

        var files = storage.AnalysisFiles;
        if (stage != LcmsStage.Full) {
            // Before hours of picking, not after them: a full run finds a missing output folder at its first export.
            Directory.CreateDirectory(outputFolder);
        }
        if (stage is LcmsStage.Full or LcmsStage.Pick) {
            // An earlier run's recalibration audit must not stay in this run's output folder looking like this run's,
            // whether this run recalibrates or not. A later stage leaves it: it describes the peaks it continues.
            if (!RemoveEarlierRecalibrationAudit(outputFolder)) {
                return -1;
            }
            LcmsStageProject.DropPickedPeaks(files);
        }

        var evaluator = FacadeMatchResultEvaluator.FromDataBases(storage.DataBases);
        var annotationProcess = GeneratedLipidLibrary.CreateAnnotationProcess(storage.DataBases, storage.DataBaseMapper, evaluator);
        var providerFactory = new StandardDataProviderFactory(5, false);
        // In Automatic mode the automatic alignment RT correction reads nothing from a file's raw
        // data but its MS1 scan times, so they are kept as each file is processed instead of every
        // file being read again before the alignment. The anchor modes still read each file for
        // its user anchors, and so does --stage align, whose files were processed by another run.
        var automaticRtCorrection = storage.Parameter.AlignmentBaseParam.AutomaticRtCorrection;
        var ms1ScanTimes = stage == LcmsStage.Full
            && storage.Parameter.TogetherWithAlignment
            && automaticRtCorrection.Execute
            && automaticRtCorrection.AnchorMode == AutomaticRtCorrectionAnchorMode.Automatic
            ? new AutomaticRtCorrectionMs1ScanTimes()
            : null;
        // LcmsThreadBudget.FileWorkers is at least 1, as the GUI's worker count is (LcmsMethodModel.cs uses the same
        // budget; its four siblings use Math.Max(1, UsableNumThreads / 2)). Without the floor "number of threads: 1" --
        // a value ConfigParser accepts -- gives 1/2 = 0 workers, ProcessRunner builds an empty Task array,
        // and RunAllAsync returns having peak-picked nothing. The export stage then either crashes
        // on a missing .pai or, when the raw data already carries .pai files from an earlier run,
        // SILENTLY EXPORTS THE PREVIOUS RUN'S PEAKS AND PEAK IDS under this run's parameters,
        // library list and version string. That is the join-breaking case: the artifacts describe a
        // run that never happened.
        var processBase = storage.Parameter.ProcessBaseParam;
        var fileWorkers = LcmsThreadBudget.FileWorkers(processBase);
        var threadsPerFile = LcmsThreadBudget.ThreadsPerFile(processBase, fileWorkers, files.Count);
        if (stage != LcmsStage.Align) Console.WriteLine($"File processing: {Math.Min(fileWorkers, Math.Max(1, files.Count))} of {files.Count} files at once, {threadsPerFile} threads each ({(processBase.NumThreads > 1 && processBase.ThreadsPerFile > 0 ? "Threads per file" : "automatic")}).");
        var process = new FileProcess(providerFactory, storage, annotationProcess, evaluator, threadsPerFile, recalibrationProcess) {
            Ms1ScanTimes = ms1ScanTimes,
        };
        var runner = new ProcessRunner(process, fileWorkers);
        var option = stage switch {
            LcmsStage.Pick => ProcessOption.PeakSpotting,
            LcmsStage.Annotate => ProcessOption.Identification,
            // Leaves the files as they are.
            LcmsStage.Align => ProcessOption.Alignment,
            _ => ProcessOption.All,
        };
        await runner.RunAllAsync(files, option, Enumerable.Repeat(default(IProgress<int>?), files.Count), null, default).ConfigureAwait(false);
        if (recalibrationProcess is not null) {
            WriteRecalibrationAudit(outputFolder, files, recalibrationProcess);
        }

        if (stage is LcmsStage.Full or LcmsStage.Annotate) {
            var peak_accessor = new LcmsAnalysisMetadataAccessor(storage.DataBaseMapper, storage.Parameter, ExportspectraType.deconvoluted);
            var peakExporterFactory = new AnalysisCSVExporterFactory("\t");
            var sem = new SemaphoreSlim(CommonProcess.PeakExportWorkers(Environment.ProcessorCount));
            var tasks = new Task[files.Count];
            for (int i = 0; i < files.Count; i++) {
                var file = files[i];
                tasks[i] = Task.Run(async () => {
                    await sem.WaitAsync();
                    try {
                        using var timing = StageTiming.Measure(file.AnalysisFileName, "console peak export");
                        var peak_container = await file.LoadChromatogramPeakFeatureCollectionAsync().ConfigureAwait(false);
                        ExportPeakFile(file, peak_container, outputFolder, peakExporterFactory, providerFactory, peak_accessor, storage.DataBaseMapper, storage.Parameter);
                    }
                    finally {
                        sem.Release();
                    }
                });
            }
            await Task.WhenAll(tasks);
        }

        if (stage is LcmsStage.Pick or LcmsStage.Annotate) {
            return SaveStage(projectDataStorage, storage, stage, outputFolder);
        }

        AutomaticAlignmentRetentionTimeCorrectionResult? automaticRtCorrectionResult = null;
        if (storage.Parameter.TogetherWithAlignment && storage.Parameter.AlignmentBaseParam.AutomaticRtCorrection.Execute) {
            using (StageTiming.Measure(null, "console automatic rt correction")) {
                automaticRtCorrectionResult = AutomaticAlignmentRtCorrectionWorkflow.Build(
                    storage.AnalysisFiles,
                    storage.Parameter,
                    automaticRtCorrectionInputs,
                    outputFolder,
                    file => MsdialPeakSerializer.LoadChromatogramPeakFeatures(file.PeakAreaBeanInformationFilePath),
                    (file, anchors) => {
                        using (StageTiming.Measure(file.AnalysisFileName, "console rt correction read")) {
                            return ms1ScanTimes?.TryRead(file, storage.Parameter, anchors)
                                ?? AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile(file, providerFactory.Create(file), storage.Parameter, anchors);
                        }
                    },
                    "Run",
                    ConsoleRtCorrectionReporter.Instance);
            }
            if (automaticRtCorrectionResult is null) {
                return -1;
            }
            // The aligned RTs are on the correction reference's axis, so the alignment's master
            // file must be that file. The method file's value, if any, was recorded as
            // overridden; this says which file replaced it.
            var declared = storage.Parameter.AlignmentReferenceFileID;
            var correctionReference = automaticRtCorrectionResult.Correction.ReferenceFileId;
            Console.WriteLine(declared == correctionReference
                ? $"Alignment reference file ID: {correctionReference}, the automatic alignment RT correction's reference."
                : $"Alignment reference file ID: {correctionReference}, the automatic alignment RT correction's reference, in place of {declared}; the alignment must use the reference of the corrected RT axis.");
            storage.Parameter.AlignmentReferenceFileID = correctionReference;
        }
        // The aligned RTs are then on the reference file's axis, and every export says so.
        var rtAxis = automaticRtCorrectionResult is null ? null : AlignmentRtAxis.FromCorrection(automaticRtCorrectionResult.Correction, files);
        var rtAxisNote = rtAxis?.ExportNote();

        // The identity of the build, without the host application's name: this field is the
        // VERSION, and mzTab-M already wraps it as "MS-DIAL, <this>" -- "MS-DIAL, Msdial console
        // 5.5.241113" said the application twice and the version once, staleness included.
        storage.Parameter.ProjectParam.MsdialVersionNumber = MsdialBuildIdentity.FullIdentity;
        if (storage.Parameter.TogetherWithAlignment) {
            // The last: --stage align adds its own to those the project has.
            var alignmentFile = storage.AlignmentFiles.Last();
            // The light-mode peak matrix spill grows with spots x files; it is kept beside the alignment
            // deconvolution file that light mode writes, not in %TEMP% on the system drive.
            using var alignmentLightPeakStore = isAlignmentLightMode ? AlignmentLightPeakStore.CreateTemp(alignmentFile.SpectraFilePath) : null;
            AlignmentResultContainer result;
            IReadOnlyList<MSDecResult> align_decResults;
            IDisposable? alignmentLightMsdecResults = null;
            LipidRtUnitRun? lipidRtRun;
            IReadOnlyList<RemovedIsotopeSpot>? removedIsotopeSpots;
            if (isAlignmentLightMode) {
                Console.WriteLine("Alignment light mode: streaming peak matrix, file-backed alignment deconvolution access, GUI chromatogram serialization, GUI alignment object serialization, and ion-abundance correlation links are disabled; text exports remain enabled.");
                Console.WriteLine("Alignment started.");
                var lightRunner = new LcmsAlignmentLightRunner(
                    storage,
                    evaluator,
                    providerFactory,
                    CreateConsoleProgressReporter("Alignment"),
                    automaticRtCorrectionResult?.Correction);
                LcmsAlignmentLightResult lightResult;
                using (StageTiming.Measure(null, "console alignment"))
                using (ConsoleLineFilter.SuppressExact("Reading data...")) {
                    lightResult = lightRunner.Run(files, alignmentFile, alignmentLightPeakStore!);
                }
                result = lightResult.Container;
                align_decResults = lightResult.MsdecResults;
                alignmentLightMsdecResults = lightResult.MsdecResults as IDisposable;
                lipidRtRun = lightResult.LipidRtRun;
                removedIsotopeSpots = lightResult.RemovedIsotopeSpots;
                Console.WriteLine("Alignment finished.");
            }
            else {
                var serializer = ChromatogramSerializerFactory.CreateSpotSerializer("CSS1");
                if (automaticRtCorrectionResult is not null) {
                    Console.WriteLine("Automatic alignment RT correction: GUI EICs retain original sample RT; extraction and gap filling use corrected alignment RT windows mapped back to raw data.");
                }
                var factory = new LcmsAlignmentProcessFactory(storage, evaluator) {
                    AlignmentRtCorrection = automaticRtCorrectionResult?.Correction,
                    // While one file is gap-filled, the next files' raw spectra are decoded on background threads, at
                    // most half the usable threads less one ahead and within half the available memory. Only when
                    // a decode runs changes; the outputs do not.
                    SpectraPrefetch = AlignmentSpectraPrefetch.ForHost(storage.Parameter.ProcessBaseParam, interactiveHost: false),
                };
                if (AlignmentSpectraPrefetch.DepthOverride() is int prefetchOverride) {
                    Console.WriteLine($"Alignment spectra prefetch depth: {prefetchOverride} ({AlignmentSpectraPrefetch.EnvironmentVariable}).");
                }
                factory.Progress = CreateConsoleProgressReporter("Alignment");
                var aligner = factory.CreatePeakAligner();
                Console.WriteLine("Alignment started.");
                using (StageTiming.Measure(null, "console alignment"))
                using (ConsoleLineFilter.SuppressExact("Reading data...")) {
                    result = aligner.Alignment(files, alignmentFile, serializer);
                }
                Console.WriteLine("Alignment finished.");
                lipidRtRun = aligner.LipidRtRun;
                removedIsotopeSpots = aligner.RemovedIsotopeSpots;
                using (StageTiming.Measure(null, "console alignment save")) {
                    result.Save(alignmentFile);
                }
                if (automaticRtCorrectionResult is not null) {
                    using (StageTiming.Measure(null, "console rt correction map export")) {
                        WriteRtCorrectionMap(alignmentFile, automaticRtCorrectionResult.Correction, files);
                    }
                }
                using (StageTiming.Measure(null, "console representative deconvolutions")) {
                    align_decResults = LoadRepresentativeDeconvolutions(storage, result.AlignmentSpotProperties).ToList();
                    MsdecResultsWriter.Write(alignmentFile.SpectraFilePath, align_decResults);
                }
            }
            WriteLipidRtReview(lipidRtRun, outputFolder, alignmentFile.FileName);
            if (removedIsotopeSpots is not null) {
                // Spots whose representative peak is an isotope (M + n) and that are not reference-matched are left out
                // of the alignment result; this list says which, with the ion each was taken as an isotope of.
                var removedIsotopeFile = RemovedIsotopeSpotWriter.PathFor(outputFolder, alignmentFile.FileName);
                RemovedIsotopeSpotWriter.Write(removedIsotopeFile, removedIsotopeSpots);
                Console.WriteLine($"Alignment spots removed as isotopes: {removedIsotopeSpots.Count}, listed in {removedIsotopeFile}");
            }

            var align_outputfile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdalign");
            var align_accessor = new LcmsMetadataAccessor(storage.DataBaseMapper, storage.Parameter, false);
            IQuantValueAccessor CreateQuantAccessor(string exportType) => alignmentLightPeakStore != null
                ? new AlignmentLightQuantValueAccessor(exportType, storage.Parameter, alignmentLightPeakStore)
                : new LegacyQuantValueAccessor(exportType, storage.Parameter);
            IQuantValueAccessor align_quantAccessor = CreateQuantAccessor("Height");
            var align_stats = new[] { StatsValue.Average, StatsValue.Stdev };
            var align_exporter = new AlignmentCSVExporter { RetentionTimeAxisNote = rtAxisNote };
            using var stream = File.Open(align_outputfile, FileMode.Create, FileAccess.Write);
            using (StageTiming.Measure(null, "console mdalign export")) {
                align_exporter.Export(stream, result.AlignmentSpotProperties, align_decResults, files, new MulticlassFileMetaAccessor(0), align_accessor, align_quantAccessor, align_stats);
            }
            CollectAlignmentLightExportGarbage(isAlignmentLightMode);

            var peakIdOutputFile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdpeakid.tsv");
            using (StageTiming.Measure(null, "console peak id matrix export"))
            using (var peakIdStream = File.Open(peakIdOutputFile, FileMode.Create, FileAccess.Write)) {
                var peakIdExporter = new AlignmentPeakIdMatrixExporter();
                if (alignmentLightPeakStore is null) {
                    peakIdExporter.Export(peakIdStream, result.AlignmentSpotProperties, files);
                }
                else {
                    peakIdExporter.Export(peakIdStream, result.AlignmentSpotProperties, files, alignmentLightPeakStore);
                }
            }
            Console.WriteLine($"Alignment peak ID matrix: {peakIdOutputFile}");

            if (exportAnnotationCandidates) {
                var candidateOutputFile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdcandidate.tsv");
                using (StageTiming.Measure(null, "console candidate export"))
                using (var candidateStream = File.Open(candidateOutputFile, FileMode.Create, FileAccess.Write)) {
                    new AlignmentCandidateExporter(storage.DataBaseMapper, storage.DataBases, storage.Parameter.MachineCategory)
                        .Export(candidateStream, result.AlignmentSpotProperties);
                }
                Console.WriteLine($"Annotation candidates: {candidateOutputFile}");
            }

            if (exportDetailedAlignmentProvenance) {
                var provenanceOutputFile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdprovenance.tsv");
                using (StageTiming.Measure(null, "console provenance export"))
                using (var provenanceStream = File.Open(provenanceOutputFile, FileMode.Create, FileAccess.Write)) {
                    var provenanceExporter = new AlignmentProvenanceExporter(rtAxis is null ? null : rtAxis.ToOriginal);
                    if (alignmentLightPeakStore is null) {
                        provenanceExporter.Export(provenanceStream, result.AlignmentSpotProperties);
                    }
                    else {
                        provenanceExporter.Export(provenanceStream, result.AlignmentSpotProperties, alignmentLightPeakStore);
                    }
                }
                Console.WriteLine($"Detailed alignment provenance: {provenanceOutputFile}");
            }

            // The parameter file offers a family of matrix-export flags and is portable
            // into the GUI, where each means what it says. The Console read exactly one
            // of them, and used it to gate an unrelated artifact: a run that asked for a
            // height matrix got a long-format quality-assurance table and no matrix, with
            // nothing said about either. The flags are honoured here.
            var matrixFolder = String.IsNullOrWhiteSpace(storage.Parameter.ExportFolderPath)
                ? outputFolder
                : storage.Parameter.ExportFolderPath;
            var requestedMatrices = new List<(bool Requested, string ExportType, string Suffix)> {
                (storage.Parameter.IsHeightMatrixExport, "Height", "_Height.txt"),
                (storage.Parameter.IsNormalizedMatrixExport, "Normalized height", "_NormalizedHeight.txt"),
                (storage.Parameter.IsPeakAreaMatrixExport, "Area", "_Area.txt"),
                (storage.Parameter.IsRetentionTimeMatrixExport, "RT", "_RT.txt"),
                (storage.Parameter.IsMassMatrixExport, "MZ", "_MZ.txt"),
                (storage.Parameter.IsSnMatrixExport, "SN", "_SN.txt"),
            };
            if (requestedMatrices.Any(item => item.Requested)) {
                using var timing = StageTiming.Measure(null, "console matrix export");
                Directory.CreateDirectory(matrixFolder);
                var matrixStats = new[] { StatsValue.Average, StatsValue.Stdev };
                foreach (var (_, exportType, suffix) in requestedMatrices.Where(item => item.Requested)) {
                    var matrixFile = Path.Combine(matrixFolder, alignmentFile.FileName + suffix);
                    using (var matrixStream = File.Open(matrixFile, FileMode.Create, FileAccess.Write)) {
                        ExportAlignmentMatrix(
                            matrixStream, result.AlignmentSpotProperties, align_decResults, files,
                            align_accessor, exportType, storage.Parameter, alignmentLightPeakStore, matrixStats, rtAxisNote);
                    }
                    Console.WriteLine($"{exportType} matrix: {matrixFile}");
                }
            }

            if (storage.Parameter.IsHeightMatrixExport) {
                using var timing = StageTiming.Measure(null, "console qa export");
                var qaOutputFolder = matrixFolder;
                Directory.CreateDirectory(qaOutputFolder);
                var qaOutputFile = Path.Combine(qaOutputFolder, alignmentFile.FileName + ".qa.tsv");
                using var qaStream = File.Open(qaOutputFile, FileMode.Create, FileAccess.Write);
                new AlignmentLongCSVExporter().ExportValueWithFileMetadata(
                    qaStream,
                    result.AlignmentSpotProperties,
                    files,
                    new MulticlassFileMetaAccessor(0),
                    ("Height", CreateQuantAccessor("Height")),
                    ("RT", CreateQuantAccessor("RT")),
                    ("MZ", CreateQuantAccessor("MZ")),
                    ("SN", CreateQuantAccessor("SN")),
                    ("MSMS", CreateQuantAccessor("MSMS")),
                    ("Reference matched", CreateQuantAccessor("Reference matched")),
                    (CompMs.MsdialCore.Utility.DataAccess.QaInSilicoMatchedColumn, CreateQuantAccessor(CompMs.MsdialCore.Utility.DataAccess.QaInSilicoMatchedColumn)));
                // Written beside the height matrix rather than instead of it: it is the
                // same peak heights in long form, with the per-file columns the QA step
                // reads. It follows the height request because no parameter names it.
                // "Reference matched" leaves out a peak whose accepted annotation is an
                // in-silico match, which "In-silico matched" marks instead (the author's
                // decision of 2026-10-28: an in-silico match is never an identification).
                Console.WriteLine($"LC-MS quality-assurance matrix: {qaOutputFile}");
            }

            var align_outputmspfile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdmsp");
            using var streammsp = File.Open(align_outputmspfile, FileMode.Create, FileAccess.Write);
            IAlignmentSpectraExporter align_mspexporter = new AlignmentMspExporter(storage.DataBaseMapper, storage.Parameter);
            using (StageTiming.Measure(null, "console mdmsp export")) {
                align_mspexporter.BatchExport(streammsp, result.AlignmentSpotProperties, align_decResults);
            }
            CollectAlignmentLightExportGarbage(isAlignmentLightMode);

            if (storage.Parameter.IsExportedAsMzTabM) {
                var mztabm_filename = alignmentFile.FileName + ".mzTab";
                var mztabm_outputfile = Path.Combine(outputFolder, mztabm_filename);
                var spots = result.AlignmentSpotProperties; // TODO: cancellation
                var msdecs = align_decResults;
                var accessor = align_accessor;
                var mztabM_exporter = new MztabFormatExporter(storage.DataBases, alignmentLightPeakStore) { RetentionTimeAxisNote = rtAxisNote };

                using var tabmstream = File.Open(mztabm_outputfile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                using (StageTiming.Measure(null, "console mztab export")) {
                    mztabM_exporter.MztabFormatExporterCore(
                        tabmstream,
                        spots,
                        msdecs,
                        files,
                        accessor,
                        align_quantAccessor,
                        align_stats,
                        mztabm_filename
                    );
                }
            }
            CollectAlignmentLightExportGarbage(isAlignmentLightMode);
            alignmentLightMsdecResults?.Dispose();
        }

        if (isProjectSaved && isAlignmentLightMode) {
            Console.WriteLine("Alignment light mode: project saving (-p) is skipped because GUI-compatible alignment objects are intentionally not serialized.");
        }
        else if (isProjectSaved) {
            using var timing = StageTiming.Measure(null, "console project save");
            storage.Parameter.ProjectParam.FinalSavedDate = DateTime.Now;
            if (stage == LcmsStage.Align) {
                storage.Parameter.ProcessOption = ProcessOption.All;
                return LcmsStageProject.Save(projectDataStorage) ? 0 : -1;
            }
            if (!await CommonProcess.SaveProjectAsync(projectDataStorage).ConfigureAwait(false)) {
                return -1;
            }
        }

        return 0;
    }

    // Saves the project of a finished pick or annotate stage, whatever -p says, and says how to go on.
    private static int SaveStage(ProjectDataStorage project, IMsdialDataStorage<MsdialLcmsParameter> storage, LcmsStage stage, string outputFolder) {
        if (stage == LcmsStage.Pick) {
            LcmsStageProject.KeepPickedPeaks(storage.AnalysisFiles);
            LcmsStageProject.MarkPicked(storage);
        }
        else {
            storage.Parameter.ProcessOption = ProcessOption.PeakSpotting | ProcessOption.Identification;
        }
        storage.Parameter.ProjectParam.MsdialVersionNumber = MsdialBuildIdentity.FullIdentity;
        storage.Parameter.ProjectParam.FinalSavedDate = DateTime.Now;
        using (StageTiming.Measure(null, "console project save")) {
            if (!LcmsStageProject.Save(project)) {
                return -1;
            }
        }
        var next = LcmsStageProject.Name(stage == LcmsStage.Pick ? LcmsStage.Annotate : LcmsStage.Align);
        Console.WriteLine($"Stage {LcmsStageProject.Name(stage)} finished. Continue with: lcms --stage {next} --resume \"{project.ProjectParameter.FilePath}\" -o \"{outputFolder}\" -m <method file>");
        return 0;
    }

    /// <summary>
    /// Says what the lipid RT check did on the alignment, and writes its review list as
    /// "&lt;alignment stem&gt;_lipidrt_review.tsv" next to the alignment exports.
    /// </summary>
    /// <remarks>
    /// The review list is written whenever the check ran, also with no rows, so that an empty
    /// file means "ran and found nothing to review" and a missing one means "did not run". The
    /// RT pass tags themselves are in the alignment's tag file and in the Comment column of the
    /// exports, and the verdicts in the mzTab-M opt_global_lipid_rt_* columns.
    /// </remarks>
    internal static string? WriteLipidRtReview(LipidRtUnitRun? run, string outputFolder, string alignmentStem) {
        if (run is null) {
            return null;
        }
        if (run.Result is null) {
            if (run.Error is not null || run.Tags.Withdrawn > 0) {
                Console.WriteLine($"Lipid RT check (alignment): {run.Describe()}");
            }
            return null;
        }
        Console.WriteLine($"Lipid RT check (alignment): {run.Describe()}");
        var items = LipidRtReviewList.Build(run.Result);
        var reviewFile = Path.Combine(outputFolder, alignmentStem + "_lipidrt_review.tsv");
        using (var writer = new StreamWriter(reviewFile, append: false, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false))) {
            LipidRtReviewList.Write(writer, items);
        }
        Console.WriteLine($"Lipid RT check review list: {reviewFile} ({items.Count} rows)");
        return reviewFile;
    }

    private static IEnumerable<AlignmentSpotProperty> FlattenSpots(IEnumerable<AlignmentSpotProperty> spots) {
        foreach (var spot in spots) {
            yield return spot;
            foreach (var driftSpot in spot.AlignmentDriftSpotFeatures.OrEmptyIfNull()) {
                yield return driftSpot;
            }
        }
    }

    private static IProgress<int> CreateConsoleProgressReporter(string label) {
        var sync = new object();
        var lastReported = -1;
        var nextBucket = 0;
        return new Progress<int>(value => {
            var percent = Math.Max(0, Math.Min(100, value));
            lock (sync) {
                if (percent == lastReported) {
                    return;
                }
                if (percent < 100 && percent < nextBucket) {
                    return;
                }
                Console.WriteLine($"{label} progress: {percent}%");
                lastReported = percent;
                nextBucket = percent < 100 ? Math.Min(100, ((percent / 10) + 1) * 10) : 101;
            }
        });
    }

    private static void CollectAlignmentLightExportGarbage(bool isAlignmentLightMode) {
        if (!isAlignmentLightMode) {
            return;
        }
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    internal static void ExportAlignmentMatrix(
        Stream stream,
        IReadOnlyList<AlignmentSpotProperty> spots,
        IReadOnlyList<MSDecResult> msdecResults,
        IReadOnlyList<AnalysisFileBean> files,
        IMetadataAccessor metadataAccessor,
        string exportType,
        ParameterBase parameter,
        AlignmentLightPeakStore? alignmentLightPeakStore,
        IReadOnlyList<StatsValue> stats,
        string? rtAxisNote = null) {
        IQuantValueAccessor quantAccessor = alignmentLightPeakStore is null
            ? new LegacyQuantValueAccessor(exportType, parameter)
            : new AlignmentLightQuantValueAccessor(exportType, parameter, alignmentLightPeakStore);
        new AlignmentCSVExporter { RetentionTimeAxisNote = rtAxisNote }.Export(
            stream, spots, msdecResults, files,
            new MulticlassFileMetaAccessor(0), metadataAccessor, quantAccessor, stats);
    }

    // The maps the alignment used, beside the alignment result, so that the GUI moves each peak's
    // RTs between the measured and the aligned axis as the alignment did. A failure to write it
    // does not fail the run: the GUI then falls back on each peak's stored bounds, and says so.
    private static void WriteRtCorrectionMap(AlignmentFileBean alignmentFile, AlignmentRetentionTimeCorrectionCollection correction, IReadOnlyList<AnalysisFileBean> files) {
        var path = AlignmentRetentionTimeCorrectionMapFile.PathFor(alignmentFile);
        try {
            AlignmentRetentionTimeCorrectionMapFile.Write(path, correction, files);
            Console.WriteLine($"Automatic alignment RT correction map: {path}");
        }
        catch (Exception ex) {
            Console.WriteLine($"Warning: the automatic alignment RT correction map {path} could not be written ({ex.Message}); the GUI will move RTs between the axes through each peak's stored bounds.");
        }
    }

    private static IEnumerable<MSDecResult> LoadRepresentativeDeconvolutions(IMsdialDataStorage<MsdialLcmsParameter> storage, IReadOnlyList<AlignmentSpotProperty>? spots) {
        using var reader = new RepresentativeDeconvolutionReader(storage.AnalysisFiles);
        foreach (var spot in spots.OrEmptyIfNull()) {
            yield return reader.Read(spot.AlignedPeakProperties[spot.RepresentativeFileID]);
        }
    }
}
