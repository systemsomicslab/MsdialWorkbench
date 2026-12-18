using CompMs.Common;
using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Properties;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Utility;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialGcMsApi.Algorithm;
using CompMs.MsdialGcMsApi.Algorithm.Alignment;
using CompMs.MsdialGcMsApi.DataObj;
using CompMs.MsdialGcMsApi.Export;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialGcMsApi.Parser;
using CompMs.MsdialGcMsApi.Process;
using CompMs.MsdialIntegrate.Parser;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole.Process;

public sealed class GcmsProcess
{
    /// <summary>
    /// Why a GC-MS run is refused because the MSP library its method file names does not exist;
    /// null when it names none or the file exists. The run and the validate command both ask.
    /// </summary>
    internal static string? MissingMspLibrary(MsdialGcmsParameter param) {
        if (!param.MspFilePath.IsEmptyOrNull() && !File.Exists(param.MspFilePath)) {
            return $"The GC-MS MSP reference library was not found. Parsed path: '{param.MspFilePath}'. "
                + "Check the 'Msp file path' entry in the method file.";
        }
        return null;
    }

    /// <summary>
    /// Why a GC-MS run is refused because the RI dictionary map its method file names does not
    /// exist; null when it names none or the file exists. Whether the map fits the analysis files
    /// is checked by the run alone, once it has read them.
    /// </summary>
    internal static string? MissingRiDictionaryMap(MsdialGcmsParameter param) {
        if (param.RiDictionaryFilePath != string.Empty && !File.Exists(param.RiDictionaryFilePath)) {
            return string.Format("File '{0}' does not exist.", param.RiDictionaryFilePath);
        }
        return null;
    }

    public int Run(string inputFolder, string outputFolder, string methodFile, bool isProjectStore)
    {
        var keyRecord = MethodFileKeyRecord.ForRun();
        MsdialGcmsParameter param;
        try {
            param = ConfigParser.ReadForGcms(methodFile, keyRecord);
        }
        finally {
            // As before the reader stopped writing it: on reading, even when the file is refused.
            keyRecord.Write();
        }
        var isCorrectlyImported = CommonProcess.SetProjectProperty(param, inputFolder, out List<AnalysisFileBean> analysisFiles, out AlignmentFileBean alignmentFile);
        if (!isCorrectlyImported) {
            return -1;
        }

        if (MissingMspLibrary(param) is { } missingMsp) {
            throw new FileNotFoundException(missingMsp, param.MspFilePath);
        }

        if (param.RiDictionaryFilePath != string.Empty)
        {
            if (MissingRiDictionaryMap(param) is { } missingMap) {
                throw new FileNotFoundException(missingMap);
            }

            if (!CheckRiDicionaryFiles(analysisFiles, param.RiDictionaryFilePath, out var errorMessage)) {
                throw new FileNotFoundException(errorMessage, param.RiDictionaryFilePath);
            }

            //probably, at least in fiehn lab, this has to be automatically set from GCMS raw data.
            var isIncorrectFormat = false;
            var isIncorrectFiehnFormat = false;

            param.FileIdRiInfoDictionary = [];
            foreach (var file in analysisFiles) {
                param.FileIdRiInfoDictionary[file.AnalysisFileId] = new RiDictionaryInfo() {
                    DictionaryFilePath = file.RiDictionaryFilePath,
                    RiDictionary = RetentionIndexHandler.GetRiDictionary(file.RiDictionaryFilePath)
                };

                var dictionary = param.FileIdRiInfoDictionary[file.AnalysisFileId].RiDictionary;
                if (dictionary is null || dictionary.Count == 0) isIncorrectFormat = true;

                if (param.RiCompoundType == RiCompoundType.Fames) {
                    if (!IsFamesContanesMatch(dictionary)) isIncorrectFiehnFormat = true;
                }
            }
            if (isIncorrectFormat) {
                Console.WriteLine(_riDictionaryErrorMessage);
                return -1;
            }
            if (isIncorrectFiehnFormat) {
                Console.WriteLine(_famesIndexErrorMessage);
                return -1;
            }
        }

        Console.WriteLine(
            $"GC-MS retention matching: {param.RetentionType}; RI compound type: {param.RiCompoundType}; "
            + $"RI dictionaries: {param.FileIdRiInfoDictionary?.Count ?? 0}");

        CommonProcess.ParseLibraries(param, -1, out IupacDatabase iupacDB,
            out var mspDB, out var txtDB,
            out List<MoleculeMsReference> isotopeTextDB, out List<MoleculeMsReference> compoundsInTargetMode,
            out var lbmDB);

        if (!param.MspFilePath.IsEmptyOrNull() && (mspDB is null || mspDB.Database.Count == 0)) {
            throw new InvalidDataException(
                $"The GC-MS MSP reference library contained no readable records: '{param.MspFilePath}'. "
                + "Check that the file is a valid MSP library.");
        }
        if (mspDB is { Database.Count: > 0 }) {
            Console.WriteLine($"GC-MS MSP reference library: {param.MspFilePath} ({mspDB.Database.Count} records)");
        }
        else {
            Console.WriteLine("GC-MS reference matching is disabled because 'Msp file path' is empty.");
        }

        
        var container = new MsdialGcmsDataStorage()
        {
            AnalysisFiles = analysisFiles,
            AlignmentFiles = [alignmentFile],
            TextDB = txtDB is null ? [] : [.. txtDB.Database],
            IsotopeTextDB = isotopeTextDB,
            IupacDatabase = iupacDB,
            MsdialGcmsParameter = param
        };

        var dbStorage = DataBaseStorage.CreateEmpty();
        if (mspDB is { Database.Count: > 0 })
        {
            var annotator = new MassAnnotator(mspDB, param.MspSearchParam, param.TargetOmics, SourceType.MspDB, "MspDB", 1);
            dbStorage.AddMoleculeDataBase(mspDB, [
                new MetabolomicsAnnotatorParameterPair(annotator.Save(), new AnnotationQueryFactory(annotator, param.PeakPickBaseParam, param.MspSearchParam, ignoreIsotopicPeak: true)),
            ]);
        }
        if (txtDB is { Database.Count: > 0 })
        {
            var textannotator = new MassAnnotator(txtDB, param.TextDbSearchParam, param.TargetOmics, SourceType.TextDB, "TextDB", 2);
            dbStorage.AddMoleculeDataBase(txtDB, [
                new MetabolomicsAnnotatorParameterPair(textannotator.Save(), new AnnotationQueryFactory(textannotator, param.PeakPickBaseParam, param.TextDbSearchParam, ignoreIsotopicPeak: false)),
            ]);
        }
        container.DataBaseMapper = new DataBaseMapper();
        container.DataBases = dbStorage;
        container.DataBases.SetDataBaseMapper(container.DataBaseMapper);

        Console.WriteLine("Start processing..");
        return ExecuteAsync(container, outputFolder, isProjectStore).Result;
    }

    private bool IsFamesContanesMatch(Dictionary<int, float>? riDictionary)
    {
        if (riDictionary is null) {
            return false;
        }
        var fiehnFamesDictionary = RetentionIndexHandler.GetFiehnFamesDictionary();

        if (fiehnFamesDictionary.Count != riDictionary.Count) return false;
        foreach (var fFame in fiehnFamesDictionary) {
            var fiehnCnumber = fFame.Key;
            var flg = false;
            foreach (var dict in riDictionary) {
                if (fiehnCnumber == dict.Key) {
                    flg = true;
                    break;
                }
            }
            if (flg == false) return false;
        }
        return true;
    }


    private bool CheckRiDicionaryFiles(List<AnalysisFileBean> analysisFiles, string riDictionaryFile, out string errorMessage)
    {
        errorMessage = string.Empty;
        var mappingDirectory = Path.GetDirectoryName(Path.GetFullPath(riDictionaryFile)) ?? Environment.CurrentDirectory;
        using (var sr = new StreamReader(riDictionaryFile, Encoding.UTF8, detectEncodingFromByteOrderMarks: true)) {
            while (sr.Peek() > -1) {
                var line = sr.ReadLine();
                if (string.IsNullOrEmpty(line)) continue;
                var lineArray = line.Split('\t');
                if (lineArray.Length < 2) continue;

                var analysisFilePath = ResolveMappingPath(lineArray[0], mappingDirectory);
                var riFilePath = ResolveMappingPath(lineArray[1], mappingDirectory);

                foreach (var file in analysisFiles) {
                    if (IsSamePath(file.AnalysisFilePath, analysisFilePath)) {
                        file.RiDictionaryFilePath = riFilePath;
                        break;
                    }
                }
            }
        }

        //check if ri file exist correctly
        foreach (var file in analysisFiles) {
            if (file.RiDictionaryFilePath.IsEmptyOrNull()) {
                errorMessage += file.AnalysisFilePath + "\r\n";
            }
        }
        if (errorMessage != string.Empty) {
            errorMessage += "\r\n" + "The RI dictionary file of the above files is not set correctly. Set your RI dictionary file for all imported files.";
            return false;
        }
        else {
            return true;
        }
    }

    private static string ResolveMappingPath(string path, string mappingDirectory)
    {
        var normalized = path.Trim().Trim('"', '\'');
        return Path.GetFullPath(Path.IsPathRooted(normalized)
            ? normalized
            : Path.Combine(mappingDirectory, normalized));
    }

    private static bool IsSamePath(string first, string second)
    {
        var comparison = Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), comparison);
    }

    private async Task<int> ExecuteAsync(MsdialGcmsDataStorage storage, string outputFolder, bool isProjectSaved) {
        var projectDataStorage = new ProjectDataStorage(new ProjectParameter(DateTime.Now, storage.MsdialGcmsParameter.ProjectParam.ProjectFolderPath, Path.ChangeExtension(storage.MsdialGcmsParameter.ProjectParam.ProjectFileName, ".mdproject")));
        projectDataStorage.AddStorage(storage);

        var files = storage.AnalysisFiles;
        var metaAccessor = new GcmsAnalysisMetadataAccessor(storage.DataBaseMapper, new DelegateMsScanPropertyLoader<SpectrumFeature>(s => s.AnnotatedMSDecResult.MSDecResult));
        var providerFactory = new StandardDataProviderFactory(isGuiProcess: false);
        // Math.Max(1, UsableNumThreads / 2), as the GUI does (LcmsMethodModel.cs and its four siblings,
        // GcmsMethodModel.cs among them). Without Math.Max "number of threads: 1" -- a value
        // ConfigParser accepts -- gives 1/2 = 0 workers, which ProcessRunner refuses. Its remarks say
        // why: zero workers peak-picked nothing and then exported the previous run's .pai peaks and
        // peak IDs under this run's parameters, library list and version string.
        var numParallel = Math.Max(1, storage.MsdialGcmsParameter.ProcessBaseParam.UsableNumThreads / 2);
        var process = new FileProcess(providerFactory, storage, new CalculateMatchScore(storage.DataBases.MetabolomicsDataBases.FirstOrDefault(), storage.MsdialGcmsParameter.MspSearchParam, storage.MsdialGcmsParameter.RetentionType, storage.MsdialGcmsParameter.RiCompoundType), numParallel, files.Count);
        var runner = new ProcessRunner(process, numParallel);
        await runner.RunAllAsync(files, ProcessOption.All, Enumerable.Repeat(default(IProgress<int>?), files.Count), null, default).ConfigureAwait(false);

        var tasks = new Task[files.Count];
        // At least one: the semaphore is awaited, and a count of 0 (one logical CPU) would never
        // let an export start.
        using var sem = new SemaphoreSlim(CommonProcess.PeakExportWorkers(Environment.ProcessorCount));
        var exporterFactory = new AnalysisCSVExporterFactory("\t");
        var scanExporter = exporterFactory.CreateExporter(metaAccessor);
        for (int i = 0; i < files.Count; i++) {
            var file = files[i];
            tasks[i] = Task.Run(async () => {
                await sem.WaitAsync();
                try {
                    using var timing = StageTiming.Measure(file.AnalysisFileName, "console mdscan export");
                    var sfs = file.LoadSpectrumFeatures();
                    using var stream = File.Open(Path.Combine(outputFolder, file.AnalysisFileName + ".mdscan"), FileMode.Create, FileAccess.Write, FileShare.Read);
                    scanExporter.Export(stream, file, sfs.Items, new ExportStyle());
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
        storage.MsdialGcmsParameter.ProjectParam.MsdialVersionNumber = MsdialBuildIdentity.FullIdentity;

        if (storage.MsdialGcmsParameter.TogetherWithAlignment)
        {
            ChromatogramSerializer<ChromatogramSpotInfo>? serializer;
            switch (storage.MsdialGcmsParameter.AlignmentIndexType) {
                case AlignmentIndexType.RI:
                    serializer = ChromatogramSerializerFactory.CreateSpotSerializer("CSS1", ChromXType.RI);
                    if (serializer is not null) {
                        serializer = new RIChromatogramSerializerDecorator(serializer, storage.MsdialGcmsParameter.GetRIHandlers());
                    }
                    break;
                case AlignmentIndexType.RT:
                default:
                    serializer = ChromatogramSerializerFactory.CreateSpotSerializer("CSS1", ChromXType.RT);
                    break;
            }
            var alignmentFile = storage.AlignmentFiles.First();
            var factory = new GcmsAlignmentProcessFactory(storage);
            var aligner = factory.CreatePeakAligner();
            aligner.ProviderFactory = providerFactory;
            AlignmentResultContainer result;
            using (StageTiming.Measure(null, "console alignment")) {
                result = aligner.Alignment(files, alignmentFile, serializer);
            }
            using (StageTiming.Measure(null, "console alignment save")) {
                result.Save(alignmentFile);
            }
            List<MSDecResult> decResults;
            using (StageTiming.Measure(null, "console representative deconvolutions")) {
                decResults = LoadRepresentativeDeconvolutions(storage, result.AlignmentSpotProperties);
                MsdecResultsWriter.Write(alignmentFile.SpectraFilePath, decResults);
            }

            var accessor = new GcmsAlignmentMetadataAccessor(storage.DataBaseMapper, storage.MsdialGcmsParameter, false);
            var quantAccessor = new LegacyQuantValueAccessor("Height", storage.MsdialGcmsParameter);
            var stats = new[] { StatsValue.Average, StatsValue.Stdev };
            var spotExporter = new AlignmentCSVExporter("\t");
            using var stream = File.Open(Path.Combine(outputFolder, alignmentFile.FileName + ".mdalign"), FileMode.Create, FileAccess.Write, FileShare.Read);
            using (StageTiming.Measure(null, "console mdalign export")) {
                spotExporter.Export(stream, result.AlignmentSpotProperties, decResults, files, new MulticlassFileMetaAccessor(0), accessor, quantAccessor, stats);
            }

            using (StageTiming.Measure(null, "console matrix export")) {
                ExportAlignmentMatrices(storage.MsdialGcmsParameter, outputFolder, alignmentFile.FileName, result.AlignmentSpotProperties, decResults, files, accessor, stats);
            }

            if (storage.MsdialGcmsParameter.IsExportedAsMzTabM) {
                var mztabm_filename = alignmentFile.FileName + ".mzTab";
                var mztabm_outputfile = Path.Combine(outputFolder, mztabm_filename);
                var spots = result.AlignmentSpotProperties; // TODO: cancellation
                var msdecs = decResults;
                var mztabM_exporter = new MztabFormatExporter(storage.DataBases);

                using var tabmstream = File.Open(mztabm_outputfile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                using (StageTiming.Measure(null, "console mztab export")) {
                    mztabM_exporter.MztabFormatExporterCore(
                        tabmstream,
                        spots,
                        msdecs,
                        files,
                        accessor,
                        quantAccessor,
                        stats,
                        mztabm_filename
                    );
                }
            }
        }

        if (isProjectSaved)
        {
            using var timing = StageTiming.Measure(null, "console project save");
            storage.MsdialGcmsParameter.ProjectParam.FinalSavedDate = DateTime.Now;
            if (!await CommonProcess.SaveProjectAsync(projectDataStorage).ConfigureAwait(false)) {
                return -1;
            }
        }

        return 0;
    }

    /// <summary>
    /// The alignment matrices the method file asks for (see ConfigParser.GcmsAlignmentExportLine), one file per
    /// value, laid out as the .mdalign: the spot metadata, then one column per file, then the class averages and
    /// standard deviations. They go to "Export folder path", or to the output folder when that is blank.
    /// </summary>
    /// <returns>The files written, in the order written.</returns>
    internal static List<string> ExportAlignmentMatrices(
        ParameterBase parameter,
        string outputFolder,
        string alignmentName,
        IReadOnlyList<AlignmentSpotProperty> spots,
        IReadOnlyList<MSDecResult> decResults,
        IReadOnlyList<AnalysisFileBean> files,
        IMetadataAccessor accessor,
        IReadOnlyList<StatsValue> stats) {
        var requested = new List<(bool Requested, string ExportType, string Label, string Suffix)> {
            (parameter.IsHeightMatrixExport, "Height", "Height", "_Height.txt"),
            (parameter.IsPeakAreaMatrixExport, "Area", "Area", "_Area.txt"),
            (parameter.IsPeakIdMatrixExport, "ID", "Peak ID", "_PeakID.txt"),
            (parameter.IsRetentionTimeMatrixExport, "RT", "RT", "_RT.txt"),
            (parameter.IsMassMatrixExport, "MZ", "Mass", "_MZ.txt"),
            (parameter.IsSnMatrixExport, "SN", "S/N", "_SN.txt"),
        };
        var written = new List<string>();
        if (!requested.Any(item => item.Requested)) {
            return written;
        }
        var folder = string.IsNullOrWhiteSpace(parameter.ExportFolderPath) ? outputFolder : parameter.ExportFolderPath;
        Directory.CreateDirectory(folder);
        foreach (var (_, exportType, label, suffix) in requested.Where(item => item.Requested)) {
            var path = Path.Combine(folder, alignmentName + suffix);
            using (var matrixStream = File.Open(path, FileMode.Create, FileAccess.Write, FileShare.Read)) {
                new AlignmentCSVExporter("\t").Export(
                    matrixStream, spots, decResults, files, new MulticlassFileMetaAccessor(0), accessor,
                    new LegacyQuantValueAccessor(exportType, parameter), stats);
            }
            Console.WriteLine($"{label} matrix: {path}");
            written.Add(path);
        }
        return written;
    }

    private static List<MSDecResult> LoadRepresentativeDeconvolutions(IMsdialDataStorage<MsdialGcmsParameter> storage, IReadOnlyList<AlignmentSpotProperty> spots) {
        var files = storage.AnalysisFiles;

        var pointerss = new List<(int version, List<long> pointers, bool isAnnotationInfo)>();
        foreach (var file in files) {
            MsdecResultsReader.GetSeekPointers(file.DeconvolutionFilePath, out var version, out var pointers, out var isAnnotationInfo);
            pointerss.Add((version, pointers, isAnnotationInfo));
        }

        var streams = new List<FileStream>();
        var decs = new List<MSDecResult>();
        try {
            streams = files.Select(file => File.Open(file.DeconvolutionFilePath, FileMode.Open, FileAccess.Read, FileShare.Read)).ToList();
            foreach (var spot in spots.OrEmptyIfNull()) {
                var repID = spot.RepresentativeFileID;
                var peakID = spot.AlignedPeakProperties[repID].MasterPeakID;
                var decResult = MsdecResultsReader.ReadMSDecResult(
                    streams[repID], pointerss[repID].pointers[peakID],
                    pointerss[repID].version, pointerss[repID].isAnnotationInfo);
                decs.Add(decResult);
            }
        }
        finally {
            streams.ForEach(stream => stream.Close());
        }
        return decs;
    }

#region // error code
    private static readonly string _riDictionaryErrorMessage = """
Invalid RI information. Please check that your file follows the following format.
Carbon number\tRT(min)
10\t4.72
11\t5.63
12\t6.81
13\t8.08
14\t9.12
15\t10.33
16\t11.91
18\t14.01
20\t16.15
22\t18.28
24\t20.33
26\t22.17

This information is required for RI calculation.
""";

    private static readonly string _famesIndexErrorMessage = "If you use the FAMEs RI, you have to decide the retention times as minute for C8, C9, C10, C12, C14, C16, C18, C20, C22, C24, C26, C28, C30."; 
#endregion
}
