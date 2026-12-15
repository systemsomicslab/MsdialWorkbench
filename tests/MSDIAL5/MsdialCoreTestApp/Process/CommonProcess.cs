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

        public static bool SetProjectProperty(ParameterBase param, string input, out List<AnalysisFileBean> analysisFiles, out AlignmentFileBean alignmentFile) {
            return SetProjectProperty(param, input, out analysisFiles, out alignmentFile, out _);
        }

        /// <summary>
        /// As the overload without <paramref name="orderProblems"/>, which lists the analysis CSV
        /// rows whose analytical_order or batch_order could not be read and were replaced
        /// (AnalysisFilesParser.ReadCsvContents); each was also said on the console.
        /// </summary>
        public static bool SetProjectProperty(ParameterBase param, string input, out List<AnalysisFileBean> analysisFiles, out AlignmentFileBean alignmentFile, out IReadOnlyList<string> orderProblems) {

            Console.WriteLine("Loading analysis files..");
            var problems = new List<string>();
            orderProblems = problems;
            // Null when the person at the console declined the mixed formats: reported as no files.
            analysisFiles = AnalysisFilesParser.ReadInput(input, problems) ?? new List<AnalysisFileBean>();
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

#pragma warning disable CS0618 // Type or member is obsolete
            if (param.ProjectParam.AcquisitionType == AcquisitionType.None) {
                param.ProjectParam.AcquisitionType = AcquisitionType.DDA;
            }
            if (!AnalysisFilesParser.isCsv(input)) {
                foreach (var analysisFile in analysisFiles) {
                    analysisFile.AcquisitionType = param.ProjectParam.AcquisitionType;
                }
            }
#pragma warning restore CS0618 // Type or member is obsolete
            if (param.GetType() == typeof(MsdialGcmsParameter)) {
                param.Ionization = Ionization.EI;
            }
            else {
                param.Ionization = Ionization.ESI;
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

        public static void ParseLibraries(ParameterBase param, float targetMz, IReadOnlyList<MspAnnotatorSetting> mspAnnotatorSettings, IReadOnlyList<TextAnnotatorSetting> textAnnotatorSettings,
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
            for (var i = 0; i < mspFileGroups.Count; i++) {
                var group = mspFileGroups[i];
                var mspFilePath = group.Key;
                if (!ErrorHandler.IsFileExist(mspFilePath)) {
                    Console.WriteLine($"MSP file was not found: {mspFilePath}");
                    continue;
                }

                var mspList = LibraryHandler.ReadMsLibrary(mspFilePath, param, out var mspError);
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

            if (ErrorHandler.IsFileExist(param.LbmFilePath)) {
                var lbmList = LibraryHandler.ReadMsLibrary(param.LbmFilePath, param, out var lbmError);
                lbmDB = new MoleculeDataBase(lbmList, "LbmDB", DataBaseSource.Lbm, SourceType.MspDB, param.LbmFilePath);
                if (lbmError != string.Empty) {
                    Console.WriteLine(lbmError);
                }
            }

            var effectiveTextSettings = textAnnotatorSettings?
                .Where(setting => !setting.TextDbFilePath.IsEmptyOrNull())
                .ToList() ?? new List<TextAnnotatorSetting>();
            if (effectiveTextSettings.Count == 0 && ErrorHandler.IsFileExist(param.TextDBFilePath)) {
                effectiveTextSettings.Add(new TextAnnotatorSetting(param.TextDBFilePath, param.TextDBFilePath, 2, param.TextDbSearchParam));
            }

            var textFileGroups = effectiveTextSettings
                .GroupBy(setting => Path.GetFullPath(setting.TextDbFilePath), StringComparer.OrdinalIgnoreCase)
                .ToList();
            for (var i = 0; i < textFileGroups.Count; i++) {
                var group = textFileGroups[i];
                var textDbFilePath = group.Key;
                if (!ErrorHandler.IsFileExist(textDbFilePath)) {
                    Console.WriteLine($"Text DB file was not found: {textDbFilePath}");
                    continue;
                }

                var txtList = LibraryHandler.ReadMsLibrary(textDbFilePath, param, out var txtError);
                var dbId = textFileGroups.Count == 1 && effectiveTextSettings.Count == 1 && effectiveTextSettings[0].AnnotatorId == param.TextDBFilePath
                    ? "TextDB"
                    : GetSafeDataBaseId("TextDB", textDbFilePath, i + 1);
                var txtDB = new MoleculeDataBase(txtList, dbId, DataBaseSource.Text, SourceType.TextDB, textDbFilePath);
                if (txtError != string.Empty) {
                    Console.WriteLine(txtError);
                }
                textDBs.Add(new TextDataBaseAnnotatorSetting(txtDB, group.ToList()));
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
        internal static async Task<bool> SaveProjectAsync(ProjectDataStorage project, DataBaseSaveOptions dataBaseSaveOptions) {
            using var stream = File.Open(project.ProjectParameter.FilePath, FileMode.Create);
            using IStreamManager streamManager = new ZipStreamManager(stream, ZipArchiveMode.Create);
            var saved = true;
            await project.Save(streamManager, new MsdialIntegrateSerializer(dataBaseSaveOptions), file => new DirectoryTreeStreamManager(file, TemporaryFilePlacement.BesideTarget), parameter => {
                Console.Error.WriteLine($"Save {parameter.ProjectFileName} failed");
                saved = false;
            }).ConfigureAwait(false);
            streamManager.Complete();
            return saved;
        }

        public static string NoFileError() {
            return "No input file existed.";
        }

        public static string NoLibraryFileError() {
            return "No library file";
        }
    }
}
