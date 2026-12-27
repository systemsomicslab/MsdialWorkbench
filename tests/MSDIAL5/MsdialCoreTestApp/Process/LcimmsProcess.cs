using CompMs.Common;
using CompMs.App.MsdialConsole.Parser;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialLcImMsApi.Algorithm;
using CompMs.MsdialLcImMsApi.Algorithm.Alignment;
using CompMs.MsdialLcImMsApi.Algorithm.Annotation;
using CompMs.MsdialLcImMsApi.DataObj;
using CompMs.MsdialLcImMsApi.Export;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcImMsApi.Process;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System.Linq;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialIntegrate.Parser;
using CompMs.App.MsdialConsole.Properties;

namespace CompMs.App.MsdialConsole.Process;

public sealed class LcimmsProcess {
    public int Run(string inputFolder, string outputFolder, string methodFile, bool isProjectSaved, float targetMz, AcquisitionType? acquisitionType = null) {
        var keyRecord = MethodFileKeyRecord.ForRun();
        var param = ConfigParser.ReadForLcImMsParameter(methodFile, keyRecord);
        var isCorrectlyImported = CommonProcess.SetProjectProperty(param, inputFolder, out List<AnalysisFileBean> analysisFiles, out AlignmentFileBean alignmentFile, acquisitionType);
        if (!isCorrectlyImported) {
            return -1;
        }
        keyRecord.Write();

        CommonProcess.ParseLibraries(param, targetMz, out IupacDatabase iupacDB,
            out var mspDB, out var txtDB, out List<MoleculeMsReference> isotopeTextDB, out List<MoleculeMsReference> compoundsInTargetMode, out var lbmDB);

        var container = new MsdialLcImMsDataStorage() {
            AnalysisFiles = analysisFiles,
            AlignmentFiles = [alignmentFile],
            TextDB = txtDB is null ? [] : [.. txtDB.Database],
            IsotopeTextDB = isotopeTextDB,
            IupacDatabase = iupacDB,
            MsdialLcImMsParameter = param
        };

        var dbStorage = DataBaseStorage.CreateEmpty();
        if (mspDB is { Database.Count: > 0 }) {
            var annotator = new LcimmsMspAnnotator(mspDB, param.MspSearchParam, param.TargetOmics, param.MspFilePath, 1);
            dbStorage.AddMoleculeDataBase(mspDB, [
                new MetabolomicsAnnotatorParameterPair(annotator.Save(), new AnnotationQueryFactory(annotator, param.PeakPickBaseParam, param.MspSearchParam, ignoreIsotopicPeak: true)),
            ]);
        }
        if (lbmDB is { Database.Count: > 0 }) {
            var lbmAnnotator = new LcimmsMspAnnotator(lbmDB, param.LbmSearchParam, param.TargetOmics, CommonProcess.LbmAnnotatorId(param.LbmFilePath), 1);
            dbStorage.AddMoleculeDataBase(lbmDB, [
                new MetabolomicsAnnotatorParameterPair(lbmAnnotator.Save(), new AnnotationQueryFactory(lbmAnnotator, param.PeakPickBaseParam, param.LbmSearchParam, ignoreIsotopicPeak: true)),
            ]);
        }
        if (txtDB is { Database.Count: > 0 }) {
            var textannotator = new LcimmsTextDBAnnotator(txtDB, param.TextDbSearchParam, param.TextDBFilePath, 2, param.TargetOmics);
            dbStorage.AddMoleculeDataBase(txtDB, [
                new MetabolomicsAnnotatorParameterPair(textannotator.Save(), new AnnotationQueryFactory(textannotator, param.PeakPickBaseParam, param.TextDbSearchParam, ignoreIsotopicPeak: false)),
            ]);
        }
        container.DataBaseMapper = new DataBaseMapper();
        container.DataBases = dbStorage;
        container.DataBases.SetDataBaseMapper(container.DataBaseMapper);

        Console.WriteLine("Start processing..");
        return ExecuteAsync(container, outputFolder, isProjectSaved).Result;
    }

    // As the GUI: the deconvolution results are numbered over the LC peaks and their drift peaks together, so the process for a
    // flat list of peaks would compare an LC peak with the MS/MS of another ion, and would leave the drift peaks without a name.
    internal static IAnnotationProcess CreateAnnotationProcess(IMsdialDataStorage<MsdialLcImMsParameter> storage, IMatchResultEvaluator<MsScanMatchResult> evaluator) {
        return new LcimmsStandardAnnotationProcess(storage.CreateAnnotationQueryFactoryStorage().MoleculeQueryFactories, evaluator, storage.DataBaseMapper);
    }

    private async Task<int> ExecuteAsync(IMsdialDataStorage<MsdialLcImMsParameter> storage, string outputFolder, bool isProjectSaved) {
        var projectDataStorage = new ProjectDataStorage(new ProjectParameter(DateTime.Now, outputFolder, Path.ChangeExtension(storage.Parameter.ProjectParam.ProjectFileName, ".mdproject")));
        projectDataStorage.AddStorage(storage);

        var files = storage.AnalysisFiles;
        var evaluator = new MsScanMatchResultEvaluator(storage.Parameter.MspSearchParam);
        var annotationProcess = CreateAnnotationProcess(storage, evaluator);
        var providerFactory = new StandardDataProviderFactory(5, false);
        var accProviderFactory = new LcimmsAccumulateDataProviderFactory();
        var process = new FileProcess(providerFactory, accProviderFactory, annotationProcess, evaluator, storage, isGuiProcess: false);
        // Math.Max(1, ...) as the GUI does (LcmsMethodModel.cs and its four siblings all use
        // Math.Max(1, UsableNumThreads / 2)). Without it "number of threads: 1" -- a value
        // ConfigParser accepts -- gives 1/2 = 0 workers, ProcessRunner builds an empty Task array,
        // and RunAllAsync returns having peak-picked nothing. The export stage then either crashes
        // on a missing .pai or, when the raw data already carries .pai files from an earlier run,
        // SILENTLY EXPORTS THE PREVIOUS RUN'S PEAKS AND PEAK IDS under this run's parameters,
        // library list and version string. That is the join-breaking case: the artifacts describe a
        // run that never happened.
        var runner = new ProcessRunner(process, Math.Max(1, storage.Parameter.NumThreads / 2));
        await runner.RunAllAsync(files, ProcessOption.All, Enumerable.Repeat(default(IProgress<int>?), files.Count), null, default).ConfigureAwait(false);

        IAnalysisExporter<ChromatogramPeakFeatureCollection> peak_MspExporter = new AnalysisMspExporter(storage.DataBaseMapper, storage.Parameter);
        var peak_accessor = new LcimmsAnalysisMetadataAccessor(storage.DataBaseMapper, storage.Parameter, ExportspectraType.deconvoluted);
        var peakExporterFactory = new AnalysisCSVExporterFactory("\t");
        var sem = new SemaphoreSlim(CommonProcess.PeakExportWorkers(Environment.ProcessorCount));
        var tasks = new Task[files.Count];
        for (int i = 0; i < files.Count; i++) {
            var file = files[i];
            tasks[i] = Task.Run(async () => {
                await sem.WaitAsync();
                try {
                    var peak_container = await ChromatogramPeakFeatureCollection.LoadAsync(file.PeakAreaBeanInformationFilePath).ConfigureAwait(false);

                    ExportPeakFile(file, peak_container, outputFolder, peakExporterFactory, providerFactory, peak_accessor, peak_MspExporter);
                }
                finally {
                    sem.Release();
                }
            });
        }
        await Task.WhenAll(tasks);
        // The identity of the build, without the host application's name: this field is the
        // VERSION, and mzTab-M already wraps it as "MS-DIAL, <this>" -- "MS-DIAL, Msdial console
        // 5.5.241113" said the application twice and the version once, staleness included.
        storage.Parameter.ProjectParam.MsdialVersionNumber = MsdialBuildIdentity.FullIdentity;
        if (storage.Parameter.TogetherWithAlignment) {
            var serializer = ChromatogramSerializerFactory.CreateSpotSerializer("CSS1");
            var alignmentFile = storage.AlignmentFiles.First();
            var factory = new LcimmsAlignmentProcessFactory(storage, evaluator, providerFactory, accProviderFactory);
            var aligner = factory.CreatePeakAligner();
            aligner.ProviderFactory = providerFactory;
            var result = aligner.Alignment(files, alignmentFile, serializer);
            result.Save(alignmentFile);
            if (aligner.RemovedIsotopeSpots is { } removedIsotopeSpots) {
                var removedIsotopeFile = RemovedIsotopeSpotWriter.PathFor(outputFolder, alignmentFile.FileName);
                RemovedIsotopeSpotWriter.Write(removedIsotopeFile, removedIsotopeSpots);
                Console.WriteLine($"Alignment spots removed as isotopes: {removedIsotopeSpots.Count}, listed in {removedIsotopeFile}");
            }
            var align_decResults = LoadRepresentativeDeconvolutions(files, result.AlignmentSpotProperties).ToList();
            MsdecResultsWriter.Write(alignmentFile.SpectraFilePath, align_decResults);

            var align_accessor = new LcimmsMetadataAccessor(storage.DataBaseMapper, storage.Parameter, false);
            var align_quantAccessor = new LegacyQuantValueAccessor("Height", storage.Parameter);
            var align_stats = new[] { StatsValue.Average, StatsValue.Stdev };
            var align_exporter = new AlignmentCSVExporter();
            var align_outputfile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdalign");
            using var stream = File.Open(align_outputfile, FileMode.Create, FileAccess.Write);
            align_exporter.Export(stream, result.AlignmentSpotProperties, align_decResults, files, new MulticlassFileMetaAccessor(0), align_accessor, align_quantAccessor, align_stats);

            IAlignmentSpectraExporter align_mspexporter = new AlignmentMspExporter(storage.DataBaseMapper, storage.Parameter);
            var align_outputmspfile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdmsp");
            using var streammsp = File.Open(align_outputmspfile, FileMode.Create, FileAccess.Write);
            ExportAlignmentSpectra(streammsp, result.AlignmentSpotProperties, align_decResults, align_mspexporter);

            if (storage.Parameter.IsExportedAsMzTabM) {
                var mztabm_filename = alignmentFile.FileName + ".mzTab";
                var mztabm_outputfile = Path.Combine(outputFolder, mztabm_filename);
                var spots = result.AlignmentSpotProperties; // TODO: cancellation
                var msdecs = align_decResults;
                var accessor = align_accessor;
                var mztabM_exporter = new MztabFormatExporter(storage.DataBases);

                using var tabmstream = File.Open(mztabm_outputfile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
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

        if (isProjectSaved) {
            storage.Parameter.ProjectParam.FinalSavedDate = DateTime.Now;
            if (!await CommonProcess.SaveProjectAsync(projectDataStorage).ConfigureAwait(false)) {
                return -1;
            }
        }

        return 0;
    }

    internal static void ExportPeakFile(AnalysisFileBean file, ChromatogramPeakFeatureCollection peaks, string outputFolder,
        AnalysisCSVExporterFactory tableFactory, IDataProviderFactory<AnalysisFileBean> providerFactory, IAnalysisMetadataAccessor accessor,
        IAnalysisExporter<ChromatogramPeakFeatureCollection> mspExporter) {
        // Export drift features when present, just as the LC-IM GUI does. RT parents carry default, empty MS/MS results.
        peaks = peaks.Flatten();
        using (var stream = File.Open(Path.Combine(outputFolder, file.AnalysisFileName + ".mdpeak"), FileMode.Create, FileAccess.Write)) {
            tableFactory.CreateExporterWithIndex(providerFactory, accessor, feature => feature.MasterPeakID).Export(stream, file, peaks, new ExportStyle());
        }
        using var mspStream = File.Open(Path.Combine(outputFolder, file.AnalysisFileName + ".mdmsp"), FileMode.Create, FileAccess.Write);
        mspExporter.Export(mspStream, file, peaks, new ExportStyle());
    }

    internal static void ExportAlignmentSpectra(Stream stream, IReadOnlyList<AlignmentSpotProperty> spots,
        IReadOnlyList<MSDecResult> results, IAlignmentSpectraExporter exporter) {
        var flattened = spots.SelectMany(spot => spot.IsMultiLayeredData() ? spot.AlignmentDriftSpotFeatures : [spot]).ToList();
        exporter.BatchExport(stream, flattened, results);
    }

    /// <summary>
    /// One deconvolution result per alignment spot, indexed by MasterAlignmentID: each RT spot followed by its
    /// drift spots, the order LcimmsAlignmentRefiner numbers them in and the GUI's
    /// AlignmentFileBeanModel.LoadMSDecResultsFromEachFiles reads them in. AlignmentCSVExporter and
    /// MztabFormatExporter index this list by the drift spots' MasterAlignmentID too, so a list of the RT
    /// spots alone overflowed on the first drift spot.
    /// </summary>
    internal static IEnumerable<MSDecResult> LoadRepresentativeDeconvolutions(IReadOnlyList<AnalysisFileBean> files, IReadOnlyList<AlignmentSpotProperty>? spots) {
        using var reader = new RepresentativeDeconvolutionReader(files);
        foreach (var spot in spots.OrEmptyIfNull()) {
            yield return reader.Read(spot.AlignedPeakProperties[spot.RepresentativeFileID]);
            foreach (var driftSpot in spot.AlignmentDriftSpotFeatures.OrEmptyIfNull()) {
                yield return reader.Read(driftSpot.AlignedPeakProperties[driftSpot.RepresentativeFileID]);
            }
        }
    }
}
