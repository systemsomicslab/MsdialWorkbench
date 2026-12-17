using CompMs.Common;
using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Properties;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialDimsCore;
using CompMs.MsdialDimsCore.Algorithm.Alignment;
using CompMs.MsdialDimsCore.Algorithm.Annotation;
using CompMs.MsdialDimsCore.DataObj;
using CompMs.MsdialDimsCore.Export;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialIntegrate.Parser;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole.Process;

public sealed class DimsProcess {
    public int Run(string inputFolder, string outputFolder, string methodFile, bool isProjectSaved, float targetMz, AcquisitionType? acquisitionType = null) {
        if (targetMz > 0) {
            throw new NotSupportedException("Target mode is not implemented for DI-MS. Omit -t for full-spectrum detection.");
        }
        var keyRecord = MethodFileKeyRecord.DeferredRun();
        var param = ConfigParser.ReadForDimsParameter(methodFile, out var textMethodFile, keyRecord);
        var isCorrectlyImported = CommonProcess.SetProjectProperty(param, inputFolder, out List<AnalysisFileBean> analysisFiles, out AlignmentFileBean alignmentFile, acquisitionType);
        if (!isCorrectlyImported) {
            return -1;
        }
        keyRecord.WriteDeferred();
        CommonProcess.ParseLibraries(param, targetMz, out IupacDatabase iupacDB,
            out var mspDB, out var txtDB, out List<MoleculeMsReference> isotopeTextDB, out List<MoleculeMsReference> compoundsInTargetMode, out var lbmDB);

        var container = new MsdialDimsDataStorage() {
            AnalysisFiles = analysisFiles,
            AlignmentFiles = [alignmentFile],
            TextDB = txtDB is null ? [] : [.. txtDB.Database],
            IsotopeTextDB = isotopeTextDB,
            IupacDatabase = iupacDB,
            MsdialDimsParameter = param
        };

        container.DataBaseMapper = new DataBaseMapper();
        container.DataBases = CreateDataBaseStorage(param, mspDB, lbmDB, txtDB);
        GeneratedLipidLibrary.AddTo(container.DataBases, param, ConfigParser.ReadGeneratedLipidAnnotatorSetting(textMethodFile), container.DataBaseMapper);
        container.DataBases.SetDataBaseMapper(container.DataBaseMapper);

        var providerFactory = new StandardDataProviderFactory();
        Console.WriteLine("Start processing..");
        return ExecuteAsync(container, providerFactory, outputFolder, isProjectSaved).Result;
    }

    internal static DataBaseStorage CreateDataBaseStorage(MsdialDimsParameter param, MoleculeDataBase? mspDB, MoleculeDataBase? lbmDB, MoleculeDataBase? txtDB) {
        var dbStorage = DataBaseStorage.CreateEmpty();
        if (mspDB is { Database.Count: > 0 }) {
            var mspAnnotator = new DimsMspAnnotator(mspDB, param.MspSearchParam, param.TargetOmics, "MspDB", 1);
            dbStorage.AddMoleculeDataBase(mspDB, [
                new MetabolomicsAnnotatorParameterPair(mspAnnotator.Save(), new AnnotationQueryWithoutIsotopeFactory(mspAnnotator, param.MspSearchParam)),
            ]);
        }
        if (lbmDB is { Database.Count: > 0}) {
            var annotator = new DimsMspAnnotator(lbmDB, param.LbmSearchParam, param.TargetOmics, "LbmDB", 1);
            dbStorage.AddMoleculeDataBase(lbmDB, [
                new MetabolomicsAnnotatorParameterPair(annotator.Save(), new AnnotationQueryWithoutIsotopeFactory(annotator, param.LbmSearchParam)),
            ]);
        }
        if (txtDB is { Database.Count: > 0 }) {
            var textAnnotator = new DimsTextDBAnnotator(txtDB, param.TextDbSearchParam, "TextDB", 2);
            dbStorage.AddMoleculeDataBase(txtDB, [
                new MetabolomicsAnnotatorParameterPair(textAnnotator.Save(), new AnnotationQueryWithoutIsotopeFactory(textAnnotator, param.TextDbSearchParam)),
            ]);
        }
        return dbStorage;
    }

    private async Task<int> ExecuteAsync(MsdialDimsDataStorage storage, IDataProviderFactory<AnalysisFileBean> providerFactory, string outputFolder, bool isProjectSaved) {
        var projectDataStorage = new ProjectDataStorage(new ProjectParameter(DateTime.Now, outputFolder, Path.ChangeExtension(storage.MsdialDimsParameter.ProjectParam.ProjectFileName, ".mdproject")));
        projectDataStorage.AddStorage(storage);

        var files = storage.AnalysisFiles;
        var mapper = storage.DataBaseMapper;
        var evaluator = FacadeMatchResultEvaluator.FromDataBases(storage.DataBases);

        var annotationProcess = GeneratedLipidLibrary.CreateAnnotationProcess(storage.DataBases, mapper, evaluator);
        var process = new ProcessFile(providerFactory, storage, annotationProcess, evaluator);
        // Math.Max(1, ...) as the GUI does (LcmsMethodModel.cs and its four siblings all use
        // Math.Max(1, UsableNumThreads / 2)). Without it "number of threads: 1" -- a value
        // ConfigParser accepts -- gives 1/2 = 0 workers, ProcessRunner builds an empty Task array,
        // and RunAllAsync returns having peak-picked nothing. The export stage then either crashes
        // on a missing .pai or, when the raw data already carries .pai files from an earlier run,
        // SILENTLY EXPORTS THE PREVIOUS RUN'S PEAKS AND PEAK IDS under this run's parameters,
        // library list and version string. That is the join-breaking case: the artifacts describe a
        // run that never happened.
        var runner = new ProcessRunner(process, Math.Max(1, storage.MsdialDimsParameter.NumThreads / 2));
        await runner.RunAllAsync(files, ProcessOption.All, Enumerable.Repeat(default(IProgress<int>?), files.Count), null, default).ConfigureAwait(false);

        IAnalysisExporter<ChromatogramPeakFeatureCollection> peak_MspExporter = new AnalysisMspExporter(storage.DataBaseMapper, storage.MsdialDimsParameter);
        var peak_accessor = new DimsAnalysisMetadataAccessor(storage.DataBaseMapper, storage.MsdialDimsParameter, ExportspectraType.deconvoluted);
        var peakExporterFactory = new AnalysisCSVExporterFactory("\t");
        var sem = new SemaphoreSlim(CommonProcess.PeakExportWorkers(Environment.ProcessorCount));
        var tasks = new Task[files.Count];
        foreach ((var file, var idx) in files.WithIndex()) {
            tasks[idx] = Task.Run(async () => {
                await sem.WaitAsync();
                try {
                    var peak_container = await ChromatogramPeakFeatureCollection.LoadAsync(file.PeakAreaBeanInformationFilePath).ConfigureAwait(false);

                    var peak_outputfile = Path.Combine(outputFolder, file.AnalysisFileName + ".mdpeak");
                    using var stream = File.Open(peak_outputfile, FileMode.Create, FileAccess.Write);
                    peakExporterFactory.CreateExporter(providerFactory, peak_accessor).Export(stream, file, peak_container, new ExportStyle());

                    var peak_outputmspfile = Path.Combine(outputFolder, file.AnalysisFileName + ".mdmsp");
                    using var mspstream = File.Open(peak_outputmspfile, FileMode.Create, FileAccess.Write);
                    peak_MspExporter.Export(mspstream, file, peak_container, new ExportStyle());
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
        storage.MsdialDimsParameter.ProjectParam.MsdialVersionNumber = MsdialBuildIdentity.FullIdentity;
        if (storage.MsdialDimsParameter.TogetherWithAlignment) {
            var serializer = ChromatogramSerializerFactory.CreateSpotSerializer("CSS1");
            var alignmentFile = storage.AlignmentFiles.First();
            var factory = new DimsAlignmentProcessFactory(storage, evaluator);
            var aligner = factory.CreatePeakAligner();
            aligner.ProviderFactory = providerFactory;
            var result = aligner.Alignment(files, alignmentFile, serializer);
            result.Save(alignmentFile);
            var align_decResults = LoadRepresentativeDeconvolutions(storage, result.AlignmentSpotProperties).ToList();
            MsdecResultsWriter.Write(alignmentFile.SpectraFilePath, align_decResults);

            var align_accessor = new DimsMetadataAccessor(storage.DataBaseMapper, storage.MsdialDimsParameter, false);
            var align_quantAccessor = new LegacyQuantValueAccessor("Height", storage.MsdialDimsParameter);
            var align_stats = new[] { StatsValue.Average, StatsValue.Stdev };
            var align_exporter = new AlignmentCSVExporter();
            var align_outputfile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdalign");
            using var stream = File.Open(align_outputfile, FileMode.Create, FileAccess.Write);
            align_exporter.Export(stream, result.AlignmentSpotProperties, align_decResults, files, new MulticlassFileMetaAccessor(0), align_accessor, align_quantAccessor, align_stats);

            IAlignmentSpectraExporter align_mspexporter = new AlignmentMspExporter(storage.DataBaseMapper, storage.MsdialDimsParameter);
            var align_outputmspfile = Path.Combine(outputFolder, alignmentFile.FileName + ".mdmsp");
            using var streammsp = File.Open(align_outputmspfile, FileMode.Create, FileAccess.Write);
            align_mspexporter.BatchExport(streammsp, result.AlignmentSpotProperties, align_decResults);

            if (storage.MsdialDimsParameter.IsExportedAsMzTabM) {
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
            storage.MsdialDimsParameter.ProjectParam.FinalSavedDate = DateTime.Now;
            if (!await CommonProcess.SaveProjectAsync(projectDataStorage).ConfigureAwait(false)) {
                return -1;
            }
        }

        return 0;
    }

    private static IEnumerable<MSDecResult> LoadRepresentativeDeconvolutions(IMsdialDataStorage<MsdialDimsParameter> storage, IReadOnlyList<AlignmentSpotProperty> spots) {
        var files = storage.AnalysisFiles;

        var pointerss = new List<(int version, List<long> pointers, bool isAnnotationInfo)>();
        foreach (var file in files) {
            MsdecResultsReader.GetSeekPointers(file.DeconvolutionFilePath, out var version, out var pointers, out var isAnnotationInfo);
            pointerss.Add((version, pointers, isAnnotationInfo));
        }

        var streams = new List<System.IO.FileStream>();
        try {
            streams = files.Select(file => System.IO.File.OpenRead(file.DeconvolutionFilePath)).ToList();
            foreach (var spot in spots.OrEmptyIfNull()) {
                var repID = spot.RepresentativeFileID;
                var peakID = spot.AlignedPeakProperties[repID].MasterPeakID;
                var decResult = MsdecResultsReader.ReadMSDecResult(
                    streams[repID], pointerss[repID].pointers[peakID],
                    pointerss[repID].version, pointerss[repID].isAnnotationInfo);
                yield return decResult;
            }
        }
        finally {
            streams.ForEach(stream => stream.Close());
        }
    }
}
