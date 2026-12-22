using CompMs.App.MsdialConsole.Parser;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Parser;
using CompMs.Common.Utility;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialIntegrate.Parser;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole.Process
{
    public sealed class MspDataBaseAnnotatorSetting
    {
        public MspDataBaseAnnotatorSetting(MoleculeDataBase dataBase, List<MspAnnotatorSetting> annotatorSettings) {
            DataBase = dataBase;
            AnnotatorSettings = annotatorSettings;
        }

        public MoleculeDataBase DataBase { get; }
        public List<MspAnnotatorSetting> AnnotatorSettings { get; }
    }

    public sealed class TextDataBaseAnnotatorSetting
    {
        public TextDataBaseAnnotatorSetting(MoleculeDataBase dataBase, List<TextAnnotatorSetting> annotatorSettings) {
            DataBase = dataBase;
            AnnotatorSettings = annotatorSettings;
        }

        public MoleculeDataBase DataBase { get; }
        public List<TextAnnotatorSetting> AnnotatorSettings { get; }
    }

    public static class CommonProcess {

        public static bool SetProjectProperty(ParameterBase param, string input, out List<AnalysisFileBean> analysisFiles, out AlignmentFileBean alignmentFile, AcquisitionType? acquisitionType = null) {
            return SetProjectProperty(param, input, out analysisFiles, out alignmentFile, out _, acquisitionType);
        }

        /// <summary>
        /// As the overload without <paramref name="orderProblems"/>, which lists the analysis CSV
        /// rows whose analytical_order or batch_order could not be read and were replaced
        /// (AnalysisFilesParser.ReadCsvContents); each was also said on the console.
        /// </summary>
        /// <param name="acquisitionType">
        /// The acquisition type of every file when <paramref name="input"/> is a raw-data folder or
        /// file (--acquisitiontype). Null for an analysis-files CSV, which gives each file's own.
        /// </param>
        public static bool SetProjectProperty(ParameterBase param, string input, out List<AnalysisFileBean> analysisFiles, out AlignmentFileBean alignmentFile, out IReadOnlyList<string> orderProblems, AcquisitionType? acquisitionType = null) {

            Console.WriteLine("Loading analysis files..");
            var problems = new List<string>();
            orderProblems = problems;
            var acquisitionProblems = new List<string>();
            // Null when the person at the console declined the mixed formats: reported as no files.
            analysisFiles = AnalysisFilesParser.ReadInput(input, problems, acquisitionProblems) ?? new List<AnalysisFileBean>();
            if (analysisFiles.IsEmptyOrNull()) {
                alignmentFile = new AlignmentFileBean();
                Console.WriteLine(CommonProcess.NoFileError());
                return false;
            }
            var alignmentFolder = Path.GetDirectoryName(analysisFiles[0].AnalysisFilePath);
            if (!Directory.Exists(alignmentFolder)) {
                alignmentFile = new AlignmentFileBean();
                Console.WriteLine(CommonProcess.NoFileError());
                return false;
            }
            alignmentFile = AlignmentResultParser.GetAlignmentFileBean(alignmentFolder);
            if (analysisFiles.IsEmptyOrNull()) {
                Console.WriteLine(CommonProcess.NoFileError());
                return false;
            }

            var dt = DateTime.Now;
            var projectFileName = $"Project-{dt:yyMMddhhmm}.mddata";
            var inputfolder = Directory.Exists(input) ? input : Path.GetDirectoryName(Path.GetFullPath(input))!;
            param.ProjectFolderPath = inputfolder;
            param.ProjectFileName = projectFileName;

            param.FileID_ClassName = analysisFiles.ToDictionary(file => file.AnalysisFileId, file => file.AnalysisFileClass);
            param.FileID_AnalysisFileType = analysisFiles.ToDictionary(file => file.AnalysisFileId, file => file.AnalysisFileType);

            if (!SetAcquisitionTypes(param, input, analysisFiles, acquisitionType, acquisitionProblems)) {
                return false;
            }
            if (param.GetType() == typeof(MsdialGcmsParameter)) {
                param.Ionization = Ionization.EI;
            }
            else {
                param.Ionization = Ionization.ESI;
            }
            return true;
        }

        /// <summary>
        /// Gives every analysis file its acquisition type, from the analysis-files CSV or from
        /// --acquisitiontype, and refuses the run when it cannot be known.
        /// </summary>
        /// <remarks>
        /// The acquisition type is said once, where the files are listed. An analysis-files CSV
        /// gives each file's in its acquisition_type column, which must be DDA, SWATH or AIF on every
        /// row; a raw-data folder or file takes one type for all from --acquisitiontype. A method
        /// file no longer sets it (ConfigParser.IsAcquisitionTypeKey). Before, a CSV input ignored
        /// the method file's line and made a blank or unreadable cell DDA, and a folder input fell
        /// back to DDA, so SWATH and AIF data could be processed as DDA with nothing said.
        ///
        /// GC-MS has no acquisition type to choose: the acquisition_type column is not read, and
        /// every file is read as DDA, as the GUI does, whatever the CSV says or leaves out.
        /// </remarks>
        internal static bool SetAcquisitionTypes(ParameterBase param, string input, List<AnalysisFileBean> analysisFiles, AcquisitionType? acquisitionType, IReadOnlyList<string> acquisitionProblems) {
            if (param is MsdialGcmsParameter) {
                foreach (var analysisFile in analysisFiles) {
                    analysisFile.AcquisitionType = AcquisitionType.DDA;
                }
                return true;
            }
            if (AnalysisFilesParser.isCsv(input)) {
                if (acquisitionType is not null) {
                    Console.WriteLine("Error: --acquisitiontype is for a raw-data folder or file. With an analysis-files CSV, give each file's acquisition type in its acquisition_type column.");
                    return false;
                }
                if (acquisitionProblems.Count > 0) {
                    foreach (var problem in acquisitionProblems) {
                        Console.WriteLine($"Error: {problem}.");
                    }
                    Console.WriteLine("Error: every file in the analysis-files CSV needs acquisition_type DDA, SWATH or AIF. The run is refused rather than processed as DDA.");
                    return false;
                }
                return true;
            }
            if (acquisitionType is not AcquisitionType type || type == AcquisitionType.None) {
                Console.WriteLine("Error: give the acquisition type of the raw data with --acquisitiontype DDA, SWATH or AIF. To give each file its own, list the files in an analysis-files CSV with an acquisition_type column.");
                return false;
            }
            foreach (var analysisFile in analysisFiles) {
                analysisFile.AcquisitionType = type;
            }
            return true;
        }

        /// <summary>
        /// Names the LBM annotator for the exported Comment column.
        /// </summary>
        /// <remarks>
        /// The annotator identifier is written into every exported row as
        /// "Annotation method: ...". Passing the library's file path there put an
        /// absolute local directory into an artifact meant for sharing, and told the
        /// reader nothing a directory-free name does not. The file stem is kept because
        /// a laboratory library is usually date-stamped and the reader needs to know
        /// which one annotated the row; the checksum that pins it exactly belongs in the
        /// run manifest, not in every cell.
        /// </remarks>
        public static string LbmAnnotatorId(string lbmFilePath) {
            var stem = string.IsNullOrWhiteSpace(lbmFilePath)
                ? string.Empty
                : System.IO.Path.GetFileNameWithoutExtension(lbmFilePath);
            return string.IsNullOrWhiteSpace(stem) ? "LbmDB" : "LbmDB: " + stem;
        }


        public static void ParseLibraries(ParameterBase param, float targetMz,
            out IupacDatabase iupacDB, out MoleculeDataBase? mspDB, out MoleculeDataBase? txtDB,
            out List<MoleculeMsReference> isotopeTextDB, out List<MoleculeMsReference> compoundsInTargetMode,
            out MoleculeDataBase? lbmDB) {

            mspDB = null;
            txtDB = null;
            lbmDB = null;
            iupacDB = IupacResourceParser.GetIUPACDatabase();
            isotopeTextDB = new List<MoleculeMsReference>();
            compoundsInTargetMode = new List<MoleculeMsReference>();

            if (ErrorHandler.IsFileExist(param.MspFilePath)) { 
                var mspList = LibraryHandler.ReadMsLibrary(param.MspFilePath, param, out var mspError);
                mspDB = new MoleculeDataBase(mspList, "MspDB", DataBaseSource.Msp, SourceType.MspDB, param.MspFilePath);
                if (mspError != string.Empty) {
                    Console.WriteLine(mspError);
                }
            }
            if (ErrorHandler.IsFileExist(param.LbmFilePath)) {
                var lbmList = LibraryHandler.ReadMsLibrary(param.LbmFilePath, param, out var lbmError);
                lbmDB = new MoleculeDataBase(lbmList, "LbmDB", DataBaseSource.Lbm, SourceType.MspDB, param.LbmFilePath);
                if (lbmError != string.Empty) {
                    Console.WriteLine(lbmError);
                }
            }

            if (ErrorHandler.IsFileExist(param.TextDBFilePath)) {
                var txtList = LibraryHandler.ReadMsLibrary(param.TextDBFilePath, param, out var txtError);
                txtDB = new MoleculeDataBase(txtList, "TextDB", DataBaseSource.Text, SourceType.TextDB, param.TextDBFilePath);
                if (txtError != string.Empty) {
                    Console.WriteLine(txtError);
                }
            }

            if (ErrorHandler.IsFileExist(param.IsotopeTextDBFilePath)) {
                isotopeTextDB = TextLibraryParser.TextLibraryReader(param.IsotopeTextDBFilePath, out string errorInIsitopeTextDB);
                if (errorInIsitopeTextDB != string.Empty) Console.WriteLine(errorInIsitopeTextDB);
            }

            if (ErrorHandler.IsFileExist(param.CompoundListInTargetModePath)) {
                compoundsInTargetMode = TextLibraryParser.CompoundListInTargetModeReader(param.CompoundListInTargetModePath, out string errorInTargetModeLib);
                if (errorInTargetModeLib != string.Empty) Console.WriteLine(errorInTargetModeLib);
            }

            if (targetMz > 0) {
                if (compoundsInTargetMode.IsEmptyOrNull()) {
                    compoundsInTargetMode = new List<MoleculeMsReference>();
                }
                var target = new MoleculeMsReference() { Name = "Target", PrecursorMz = targetMz, MassTolerance = param.MassSliceWidth };
                compoundsInTargetMode.Add(target);
                param.CompoundListInTargetMode = new List<MoleculeMsReference> { target };
            }
        }

        /// <summary>
        /// The MSP annotators whose libraries a run reads: the rows of the MSP annotator settings
        /// table that name a library or, when no row does, 'MSP file path' as one annotator, if that
        /// file exists.
        /// </summary>
        /// <remarks>
        /// ParseLibraries reads the files these name and skips, with a message, a row whose file does
        /// not exist; 'MSP file path' is then not read, even when it exists. The validate command asks
        /// the same question (<see cref="NamesAnExistingMspOrLbmFile"/>), so the two agree about which
        /// MSP files a run reads.
        /// </remarks>
        internal static List<MspAnnotatorSetting> EffectiveMspSettings(ParameterBase param, IReadOnlyList<MspAnnotatorSetting>? mspAnnotatorSettings) {
            var effective = mspAnnotatorSettings?
                .Where(setting => !setting.MspFilePath.IsEmptyOrNull())
                .ToList() ?? new List<MspAnnotatorSetting>();
            if (effective.Count == 0 && ErrorHandler.IsFileExist(param.MspFilePath)) {
                effective.Add(new MspAnnotatorSetting(param.MspFilePath, param.MspFilePath, 1, param.MspSearchParam));
            }
            return effective;
        }

        /// <summary>
        /// Whether any of the MSP or LBM files a run reads exists. Those are the only libraries the
        /// mass recalibration and the annotation mass accuracy preview search, so when none exists the
        /// run refuses both. The files' content is not read: an existing library without a spectrum is
        /// refused by the run as well, which this cannot see.
        /// </summary>
        internal static bool NamesAnExistingMspOrLbmFile(ParameterBase param, IReadOnlyList<MspAnnotatorSetting>? mspAnnotatorSettings) {
            return EffectiveMspSettings(param, mspAnnotatorSettings).Any(setting => ErrorHandler.IsFileExist(Path.GetFullPath(setting.MspFilePath)))
                || ErrorHandler.IsFileExist(param.LbmFilePath);
        }

        /// <remarks>
        /// The library files are read at once, each on its own thread, and the libraries are made from them in the
        /// order and with the console lines of reading them one after another (<see cref="LibraryFileReads"/>), so the
        /// run waits for its largest library instead of for the sum. The environment variable
        /// MSDIAL_LIBRARY_LOAD_SEQUENTIAL=1 reads them one after another, as before.
        /// </remarks>
        public static void ParseLibraries(ParameterBase param, float targetMz, IReadOnlyList<MspAnnotatorSetting> mspAnnotatorSettings, IReadOnlyList<TextAnnotatorSetting> textAnnotatorSettings,
            out IupacDatabase iupacDB, out List<MspDataBaseAnnotatorSetting> mspDBs, out List<TextDataBaseAnnotatorSetting> textDBs,
            out List<MoleculeMsReference> isotopeTextDB, out List<MoleculeMsReference> compoundsInTargetMode,
            out MoleculeDataBase? lbmDB) {

            // With the stage timing on, the whole load is the row "console library load", and each read writes its rows
            // under its kind and ordinal among the libraries read (msp#1, msp#2, lbm#1, text#1). A library is never named
            // there by its id or file name: the file names of private libraries must not reach the timing CSV.
            using (StageTiming.Measure(null, "console library load")) {
                ParseLibraries(param, targetMz, mspAnnotatorSettings, textAnnotatorSettings, !LibraryFileReads.SequentialRequested(), null,
                    out iupacDB, out mspDBs, out textDBs, out isotopeTextDB, out compoundsInTargetMode, out lbmDB);
            }
            var liveBytes = StageTiming.LiveManagedBytes(null, "console library live heap");
            if (liveBytes.HasValue) {
                Console.WriteLine($"Stage timing: managed heap after the library load, after a full collection: {liveBytes.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)} bytes.");
            }
        }

        /// <summary>
        /// As the public overload, reading the library files with <paramref name="read"/>, at once when
        /// <paramref name="readAtOnce"/> is true.
        /// </summary>
        internal static void ParseLibraries(ParameterBase param, float targetMz, IReadOnlyList<MspAnnotatorSetting> mspAnnotatorSettings, IReadOnlyList<TextAnnotatorSetting> textAnnotatorSettings,
            bool readAtOnce, LibraryFileReader? read,
            out IupacDatabase iupacDB, out List<MspDataBaseAnnotatorSetting> mspDBs, out List<TextDataBaseAnnotatorSetting> textDBs,
            out List<MoleculeMsReference> isotopeTextDB, out List<MoleculeMsReference> compoundsInTargetMode,
            out MoleculeDataBase? lbmDB) {

            mspDBs = new List<MspDataBaseAnnotatorSetting>();
            textDBs = new List<TextDataBaseAnnotatorSetting>();
            lbmDB = null;
            iupacDB = IupacResourceParser.GetIUPACDatabase();
            isotopeTextDB = new List<MoleculeMsReference>();
            compoundsInTargetMode = new List<MoleculeMsReference>();

            var effectiveMspSettings = EffectiveMspSettings(param, mspAnnotatorSettings);

            var mspFileGroups = effectiveMspSettings
                .GroupBy(setting => Path.GetFullPath(setting.MspFilePath), StringComparer.OrdinalIgnoreCase)
                .ToList();
            var mspFileExists = mspFileGroups.Select(group => ErrorHandler.IsFileExist(group.Key)).ToList();
            var lbmFileExists = ErrorHandler.IsFileExist(param.LbmFilePath);

            // The text DB settings are worked out before any file is read, so that every read can start at once. Should
            // that throw, it is thrown where it always was: after the MSP and LBM files.
            List<TextAnnotatorSetting>? effectiveTextSettings = null;
            List<IGrouping<string, TextAnnotatorSetting>>? textFileGroups = null;
            List<bool>? textFileExists = null;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? textSettingsFailure = null;
            try {
                effectiveTextSettings = textAnnotatorSettings?
                    .Where(setting => !setting.TextDbFilePath.IsEmptyOrNull())
                    .ToList() ?? new List<TextAnnotatorSetting>();
                if (effectiveTextSettings.Count == 0 && ErrorHandler.IsFileExist(param.TextDBFilePath)) {
                    effectiveTextSettings.Add(new TextAnnotatorSetting(param.TextDBFilePath, param.TextDBFilePath, 2, param.TextDbSearchParam));
                }

                textFileGroups = effectiveTextSettings
                    .GroupBy(setting => Path.GetFullPath(setting.TextDbFilePath), StringComparer.OrdinalIgnoreCase)
                    .ToList();
                textFileExists = textFileGroups.Select(group => ErrorHandler.IsFileExist(group.Key)).ToList();
            }
            catch (Exception ex) {
                textSettingsFailure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
                textFileGroups = null;
                textFileExists = null;
            }

            // Every file read, in the order in which the libraries are made below.
            var readPaths = new List<string>();
            readPaths.AddRange(mspFileGroups.Where((group, i) => mspFileExists[i]).Select(group => group.Key));
            if (lbmFileExists) {
                readPaths.Add(param.LbmFilePath);
            }
            if (textFileGroups is not null && textFileExists is not null) {
                readPaths.AddRange(textFileGroups.Where((group, i) => textFileExists[i]).Select(group => group.Key));
            }

            // Stage timing labels: the kind and the ordinal among the files of that kind read.
            var labelOf = new Dictionary<string, string>(StringComparer.Ordinal);
            var mspOrdinal = 0;
            for (var i = 0; i < mspFileGroups.Count; i++) {
                if (mspFileExists[i] && !labelOf.ContainsKey(mspFileGroups[i].Key)) {
                    labelOf[mspFileGroups[i].Key] = StageTiming.LibraryLabel("msp", ++mspOrdinal);
                }
            }
            if (lbmFileExists && !labelOf.ContainsKey(param.LbmFilePath)) {
                labelOf[param.LbmFilePath] = StageTiming.LibraryLabel("lbm", 1);
            }
            if (textFileGroups is not null && textFileExists is not null) {
                var textOrdinal = 0;
                for (var i = 0; i < textFileGroups.Count; i++) {
                    if (textFileExists[i] && !labelOf.ContainsKey(textFileGroups[i].Key)) {
                        labelOf[textFileGroups[i].Key] = StageTiming.LibraryLabel("text", ++textOrdinal);
                    }
                }
            }
            LibraryFileReader effectiveRead = read ?? ((string path, ParameterBase p, out string error) => LibraryHandler.ReadMsLibrary(path, p, out error, labelOf[path]));

            using (var reads = LibraryFileReads.Start(readPaths, param, effectiveRead, readAtOnce)) {
                var nextRead = 0;
                for (var i = 0; i < mspFileGroups.Count; i++) {
                    var group = mspFileGroups[i];
                    var mspFilePath = group.Key;
                    if (!mspFileExists[i]) {
                        Console.WriteLine($"MSP file was not found: {mspFilePath}");
                        continue;
                    }

                    var mspList = reads.Take(nextRead++, out var mspError);
                    var dbId = mspFileGroups.Count == 1 && effectiveMspSettings.Count == 1 && effectiveMspSettings[0].AnnotatorId == param.MspFilePath
                        ? "MspDB"
                        : GetSafeDataBaseId("MspDB", mspFilePath, i + 1);
                    // One file is one library, so the kind belongs to the group rather than to each
                    // annotator in it. Two annotators over the same file that disagree is a mistake in
                    // the settings file, and it is named rather than silently resolved.
                    var declaredKinds = group.Select(setting => setting.DataBaseSource).Distinct().ToList();
                    if (declaredKinds.Count > 1) {
                        Console.WriteLine(
                            $"Annotators over {Path.GetFileName(mspFilePath)} disagree about library_kind "
                            + $"({string.Join(", ", declaredKinds)}); using {declaredKinds[0]}.");
                    }
                    var mspDB = new MoleculeDataBase(mspList, dbId, declaredKinds[0], SourceType.MspDB, mspFilePath);
                    if (mspError != string.Empty) {
                        Console.WriteLine(mspError);
                    }
                    mspDBs.Add(new MspDataBaseAnnotatorSetting(mspDB, group.ToList()));
                }

                if (lbmFileExists) {
                    var lbmList = reads.Take(nextRead++, out var lbmError);
                    lbmDB = new MoleculeDataBase(lbmList, "LbmDB", DataBaseSource.Lbm, SourceType.MspDB, param.LbmFilePath);
                    if (lbmError != string.Empty) {
                        Console.WriteLine(lbmError);
                    }
                }

                textSettingsFailure?.Throw();
                for (var i = 0; i < textFileGroups!.Count; i++) {
                    var group = textFileGroups[i];
                    var textDbFilePath = group.Key;
                    if (!textFileExists![i]) {
                        Console.WriteLine($"Text DB file was not found: {textDbFilePath}");
                        continue;
                    }

                    var txtList = reads.Take(nextRead++, out var txtError);
                    var dbId = textFileGroups.Count == 1 && effectiveTextSettings!.Count == 1 && effectiveTextSettings[0].AnnotatorId == param.TextDBFilePath
                        ? "TextDB"
                        : GetSafeDataBaseId("TextDB", textDbFilePath, i + 1);
                    var txtDB = new MoleculeDataBase(txtList, dbId, DataBaseSource.Text, SourceType.TextDB, textDbFilePath);
                    if (txtError != string.Empty) {
                        Console.WriteLine(txtError);
                    }
                    textDBs.Add(new TextDataBaseAnnotatorSetting(txtDB, group.ToList()));
                }
            }

            if (ErrorHandler.IsFileExist(param.IsotopeTextDBFilePath)) {
                isotopeTextDB = TextLibraryParser.TextLibraryReader(param.IsotopeTextDBFilePath, out string errorInIsitopeTextDB);
                if (errorInIsitopeTextDB != string.Empty) Console.WriteLine(errorInIsitopeTextDB);
            }

            if (ErrorHandler.IsFileExist(param.CompoundListInTargetModePath)) {
                compoundsInTargetMode = TextLibraryParser.CompoundListInTargetModeReader(param.CompoundListInTargetModePath, out string errorInTargetModeLib);
                if (errorInTargetModeLib != string.Empty) Console.WriteLine(errorInTargetModeLib);
            }

            if (SetTarget(param, targetMz) is { } target) {
                if (compoundsInTargetMode.IsEmptyOrNull()) {
                    compoundsInTargetMode = new List<MoleculeMsReference>();
                }
                compoundsInTargetMode.Add(target);
            }
        }

        /// <summary>
        /// Makes <paramref name="targetMz"/>, the m/z of --target, the one m/z peaks are picked at; null when it is not a target.
        /// </summary>
        internal static MoleculeMsReference? SetTarget(ParameterBase param, float targetMz) {
            if (!(targetMz > 0)) {
                return null;
            }
            var target = new MoleculeMsReference() { Name = "Target", PrecursorMz = targetMz, MassTolerance = param.MassSliceWidth };
            param.CompoundListInTargetMode = new List<MoleculeMsReference> { target };
            return target;
        }

        private static string GetSafeDataBaseId(string prefix, string filePath, int index) {
            var name = Path.GetFileNameWithoutExtension(filePath);
            var safeName = new string(name.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());
            if (safeName.Length > 64) {
                safeName = safeName.Substring(0, 64);
            }
            if (safeName.IsEmptyOrNull()) {
                safeName = "library";
            }
            return $"{prefix}_{index}_{safeName}";
        }

        public static void SetLipidQueries(ParameterBase param) {
            var exeDir = AppDomain.CurrentDomain.BaseDirectory;
            var iniLipidPath = exeDir + "LipidQueries.INI";
            if (!File.Exists(iniLipidPath)) {
                using (var sw = new StreamWriter(iniLipidPath, false, Encoding.ASCII)) {
                    sw.WriteLine("Class\tAdduct\tIon mode\tIsSelected");
                    var queries = param.LipidQueryContainer.LbmQueries;
                    foreach (var query in queries) {
                        sw.WriteLine(query.LbmClass + "\t" + query.AdductType.AdductIonName + "\t" + query.IonMode.ToString() + "\t" + query.IsSelected.ToString());
                    }
                }
            }
            param.LipidQueryContainer.LbmQueries = LbmQueryParcer.GetLbmQueries(iniLipidPath, false);
        }

        /// <summary>
        /// Writes the project file with each of its datasets.
        /// </summary>
        /// <remarks>
        /// Each dataset file is written to a hidden temporary file in its own folder and renamed into place when the
        /// dataset is complete (<see cref="TemporaryFilePlacement.BesideTarget"/>): the default, the system temporary
        /// folder, made the end of every save a copy of the library file (gigabytes with large libraries) from that
        /// folder's volume to the project's, and left the temporary files behind when a save failed. The bytes written
        /// are the same.
        /// <para>
        /// The libraries (.dbs) are serialized ahead on a background thread while the entries are written and deflated,
        /// in their order, on the saving thread (<see cref="DataBaseSaveOptions.Pipelined(long)"/>), when the memory for
        /// it is available (<see cref="DataBaseSavePipelineGuard"/>); otherwise one after another as before. The bytes
        /// written are the same either way.
        /// </para>
        /// </remarks>
        /// <returns>False when a dataset could not be saved; the error output names it.</returns>
        public static Task<bool> SaveProjectAsync(ProjectDataStorage project) {
            return SaveProjectAsync(project, DataBaseSavePipelineGuard.Choose());
        }

        /// <param name="dataBaseSaveOptions">How each dataset writes its libraries.</param>
        internal static Task<bool> SaveProjectAsync(ProjectDataStorage project, DataBaseSaveOptions dataBaseSaveOptions) {
            return SaveProjectAsync(project, project.ProjectParameter.FilePath, dataBaseSaveOptions);
        }

        /// <param name="projectFile">Where the project file is written, for a caller that moves it into place itself.</param>
        internal static Task<bool> SaveProjectAsync(ProjectDataStorage project, string projectFile) {
            return SaveProjectAsync(project, projectFile, DataBaseSavePipelineGuard.Choose());
        }

        private static async Task<bool> SaveProjectAsync(ProjectDataStorage project, string projectFile, DataBaseSaveOptions dataBaseSaveOptions) {
            using var stream = File.Open(projectFile, FileMode.Create);
            using IStreamManager streamManager = new ZipStreamManager(stream, ZipArchiveMode.Create);
            var saved = true;
            await project.Save(streamManager, new MsdialIntegrateSerializer(dataBaseSaveOptions), file => new DirectoryTreeStreamManager(file, TemporaryFilePlacement.BesideTarget), parameter => {
                Console.Error.WriteLine($"Save {parameter.ProjectFileName} failed");
                saved = false;
            }).ConfigureAwait(false);
            streamManager.Complete();
            return saved;
        }

        /// <summary>
        /// How many files the processing commands export peak lists for at a time: half the
        /// logical CPUs, and never fewer than one.
        /// </summary>
        /// <remarks>
        /// The exports wait on a semaphore of this size. Without the floor, one logical CPU gives
        /// 1 / 2 = 0, no export can start, and the run waits forever. .NET reports one CPU in a
        /// container limited to one, or when DOTNET_PROCESSOR_COUNT is 1.
        /// </remarks>
        public static int PeakExportWorkers(int processorCount) {
            return Math.Max(1, processorCount / 2);
        }

        public static string NoFileError() {
            return "No input file existed.";
        }

        public static string NoLibraryFileError() {
            return "No library file";
        }
    }
}
