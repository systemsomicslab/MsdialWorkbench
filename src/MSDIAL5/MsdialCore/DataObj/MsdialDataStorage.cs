using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.Extension;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.Enum;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using MessagePack;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.DataObj
{
    public interface IMsdialDataStorage<out T> where T : ParameterBase {
        List<AnalysisFileBean> AnalysisFiles { get; set; }
        List<AlignmentFileBean> AlignmentFiles { get; set; }
        List<MoleculeMsReference> MspDB { get; set; }
        List<MoleculeMsReference> TextDB { get; set; }
        List<MoleculeMsReference> IsotopeTextDB { get; set; }
        IupacDatabase IupacDatabase { get; set; }
        T Parameter { get; }
        DataBaseMapper DataBaseMapper { get; set; }
        DataBaseStorage DataBases { get; set; }

        Task SaveAsync(IStreamManager streamManager, string projectTitle, string prefix);
        Task SaveParameterAsync(Stream stream);
        T LoadParameter(Stream stream);

        void FixDatasetFolder(string projectFolder);
        AnnotationQueryFactoryStorage CreateAnnotationQueryFactoryStorage();
    }

    public abstract class MsdialDataStorageBase
    {
        [Key(0)]
        public List<AnalysisFileBean> AnalysisFiles { get; set; } = new List<AnalysisFileBean>();
        [Key(1)]
        public List<AlignmentFileBean> AlignmentFiles { get; set; } = new List<AlignmentFileBean>();
        [Key(2)]
        public List<MoleculeMsReference> MspDB { get; set; } = new List<MoleculeMsReference>();
        [Key(3)]
        public List<MoleculeMsReference> TextDB { get; set; } = new List<MoleculeMsReference>();
        [Key(4)]
        public List<MoleculeMsReference> IsotopeTextDB { get; set; } = new List<MoleculeMsReference>();
        [Key(5)]
        public IupacDatabase IupacDatabase { get; set; }
        [Key(7)]
        public DataBaseMapper DataBaseMapper { get; set; }
        [Key(8)]
        public DataBaseStorage DataBases { get; set; }

        public async Task SaveAsync(IStreamManager streamManager, string projectTitle, string prefix = "") {
            var mspKey = MsdialSerializer.Combine(prefix, MsdialSerializer.GetNewMspFileName(projectTitle));
            var dataBasesKey = MsdialSerializer.Combine(prefix, MsdialSerializer.GetDataBasesFileName(projectTitle));
            var target = LibraryFiles.At(streamManager, mspKey, dataBasesKey);
            var (mspDB, dataBases) = (MspDB, DataBases);
            // The loaded libraries are hundreds of MB and change only when a library is chosen again;
            // compressing them again on every save made saving slow.
            if (target is null || !(_librariesOnDisk?.Hold(target, mspDB, dataBases) ?? false)) {
                _librariesOnDisk = null;
                string? mspWritten, dataBasesWritten;
                using (var stream = await streamManager.Create(mspKey).ConfigureAwait(false)) {
                    mspWritten = (stream as FileStream)?.Name;
                    SaveMspDB(stream);
                }
                using (var stream = await streamManager.Create(dataBasesKey).ConfigureAwait(false)) {
                    dataBasesWritten = (stream as FileStream)?.Name;
                    await Task.Run(() => SaveDataBases(stream)).ConfigureAwait(false);
                }
                if (target is not null && mspWritten is not null && dataBasesWritten is not null) {
                    // The files written are moved in place only when the save completes, keeping their write times:
                    // until files with these very times are found there, the libraries are written again.
                    _librariesOnDisk = target.With(mspDB, dataBases, File.GetLastWriteTimeUtc(mspWritten), File.GetLastWriteTimeUtc(dataBasesWritten));
                }
            }

            using (var stream = await streamManager.Create(MsdialSerializer.Combine(prefix, projectTitle)).ConfigureAwait(false)) {
                var mspList = MspDB;
                MspDB = [];
                foreach (var file in AnalysisFiles) file.RetentionTimeCorrectionBean.ClearCache();
                List<List<ChromatogramPeak>>[] tmp = new List<List<ChromatogramPeak>>[AnalysisFiles.Count];
                for (int i = 0; i < AnalysisFiles.Count; i++) {
                    var f = AnalysisFiles[i];
                    tmp[i] = f.RetentionTimeCorrectionBean.StandardList.Select(s => s.Chromatogram).ToList();
                    foreach (var s in f.RetentionTimeCorrectionBean.StandardList) {
                        s.Chromatogram = null;
                    }
                }

                SaveMsdialDataStorageCore(stream);
                MspDB = mspList;
                for (int i = 0; i < AnalysisFiles.Count; i++) {
                    var f = AnalysisFiles[i];
                    for (int j = 0; j < f.RetentionTimeCorrectionBean.StandardList.Count; j++) {
                        f.RetentionTimeCorrectionBean.StandardList[j].Chromatogram = tmp[i][j];
                    }
                }
            }
        }

        // The library files on disk and the libraries they hold, when they hold the ones loaded now.
        // Not serialized: MessagePack leaves private fields out.
        private LibraryFiles? _librariesOnDisk;

        private void RememberLoadedLibraries(IStreamManager streamManager, string mspKey, string dataBasesKey) {
            var files = LibraryFiles.At(streamManager, mspKey, dataBasesKey);
            if (files is null || !File.Exists(files.MspFile) || !File.Exists(files.DataBasesFile)) {
                _librariesOnDisk = null;
                return;
            }
            _librariesOnDisk = files.With(MspDB, DataBases, File.GetLastWriteTimeUtc(files.MspFile), File.GetLastWriteTimeUtc(files.DataBasesFile));
        }

        private sealed class LibraryFiles
        {
            private readonly object? _mspDB, _dataBases;
            private readonly DateTime _mspWrittenUtc, _dataBasesWrittenUtc;

            private LibraryFiles(string mspFile, string dataBasesFile, object? mspDB, object? dataBases, DateTime mspWrittenUtc, DateTime dataBasesWrittenUtc) {
                MspFile = mspFile;
                DataBasesFile = dataBasesFile;
                _mspDB = mspDB;
                _dataBases = dataBases;
                _mspWrittenUtc = mspWrittenUtc;
                _dataBasesWrittenUtc = dataBasesWrittenUtc;
            }

            public string MspFile { get; }
            public string DataBasesFile { get; }

            /// <summary>The files a save to this stream manager writes, or null when it does not write them to a folder.</summary>
            public static LibraryFiles? At(IStreamManager streamManager, string mspKey, string dataBasesKey) {
                if (streamManager is not DirectoryTreeStreamManager directory) {
                    return null;
                }
                try {
                    return new LibraryFiles(
                        Path.GetFullPath(Path.Combine(directory.RootDirectory, mspKey)),
                        Path.GetFullPath(Path.Combine(directory.RootDirectory, dataBasesKey)),
                        null, null, DateTime.MinValue, DateTime.MinValue);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) {
                    return null;
                }
            }

            public LibraryFiles With(object? mspDB, object? dataBases, DateTime mspWrittenUtc, DateTime dataBasesWrittenUtc) {
                return new LibraryFiles(MspFile, DataBasesFile, mspDB, dataBases, mspWrittenUtc, dataBasesWrittenUtc);
            }

            /// <summary>True when the files at <paramref name="target"/> are these, still there, and hold these libraries.</summary>
            public bool Hold(LibraryFiles target, object? mspDB, object? dataBases) {
                return ReferenceEquals(_mspDB, mspDB)
                    && ReferenceEquals(_dataBases, dataBases)
                    && string.Equals(MspFile, target.MspFile, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(DataBasesFile, target.DataBasesFile, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(MspFile) && File.GetLastWriteTimeUtc(MspFile) == _mspWrittenUtc
                    && File.Exists(DataBasesFile) && File.GetLastWriteTimeUtc(DataBasesFile) == _dataBasesWrittenUtc;
            }
        }

        protected virtual void SaveMspDB(Stream stream) {
            LargeListMessagePack.Serialize(stream, MspDB, CompactLibraryResolver.Instance);
        }

        protected virtual void SaveDataBases(Stream stream) {
            DataBases?.Save(stream);
        }

        protected virtual void SaveMsdialDataStorageCore(Stream stream) {
            MessagePackDefaultHandler.SaveToStream(this, stream);
        }

        public void FixDatasetFolder(string projectFolder) {
            var storage = this as IMsdialDataStorage<ParameterBase>;

            if (storage is null) return;
            foreach (var file in storage.AnalysisFiles) {
                if (file.RetentionTimeCorrectionBean.RetentionTimeCorrectionResultFilePath.IsEmptyOrNull()) {
                    var filedir = Path.GetDirectoryName(file.DeconvolutionFilePath);
                    var filename = Path.GetFileNameWithoutExtension(file.DeconvolutionFilePath);
                    var filepath = Path.Combine(filedir, filename + "." + MsdialDataStorageFormat.rtc);
                    file.RetentionTimeCorrectionBean.RetentionTimeCorrectionResultFilePath = filepath;
                }
            }

            if (storage.Parameter.ProjectFolderPath == projectFolder) {
                return;
            }

            var previousFolder = storage.Parameter.ProjectFolderPath;
            storage.Parameter.ProjectFileName = Path.GetFileName(storage.Parameter.ProjectFileName);
            storage.Parameter.ProjectFolderPath = projectFolder;
            storage.Parameter.TextDBFilePath = ReplaceFolderPath(storage.Parameter.TextDBFilePath, previousFolder, projectFolder);
            storage.Parameter.IsotopeTextDBFilePath = ReplaceFolderPath(storage.Parameter.IsotopeTextDBFilePath, previousFolder, projectFolder);

            foreach (var info in storage.Parameter.RefSpecMatchBaseParam.FileIdRiInfoDictionary.Values) {
                info.DictionaryFilePath = RelocateRiDictionaryPath(info.DictionaryFilePath, previousFolder, projectFolder);
            }

            foreach (var file in storage.AnalysisFiles) {
                file.AnalysisFilePath = ReplaceFolderPath(file.AnalysisFilePath, previousFolder, projectFolder);
                file.DeconvolutionFilePath = ReplaceFolderPath(file.DeconvolutionFilePath, previousFolder, projectFolder);
                file.PeakAreaBeanInformationFilePath = ReplaceFolderPath(file.PeakAreaBeanInformationFilePath, previousFolder, projectFolder);
                file.ProteinAssembledResultFilePath = ReplaceFolderPath(file.ProteinAssembledResultFilePath, previousFolder, projectFolder);
                file.RiDictionaryFilePath = RelocateRiDictionaryPath(file.RiDictionaryFilePath, previousFolder, projectFolder);
                file.DeconvolutionFilePathList = file.DeconvolutionFilePathList.Select(decfile => ReplaceFolderPath(decfile, previousFolder, projectFolder)).ToList();
                file.RetentionTimeCorrectionBean.RetentionTimeCorrectionResultFilePath = ReplaceFolderPath(file.RetentionTimeCorrectionBean.RetentionTimeCorrectionResultFilePath, previousFolder, projectFolder);
            }

            foreach (var file in storage.AlignmentFiles) {
                file.FilePath = ReplaceFolderPath(file.FilePath, previousFolder, projectFolder);
                file.EicFilePath = ReplaceFolderPath(file.EicFilePath, previousFolder, projectFolder);
                file.SpectraFilePath = ReplaceFolderPath(file.SpectraFilePath, previousFolder, projectFolder);
                file.ProteinAssembledResultFilePath = ReplaceFolderPath(file.ProteinAssembledResultFilePath, previousFolder, projectFolder);
            }
        }

       

        /// <summary>
        /// Moves a stored path from the folder the dataset was saved in to the folder it is opened from.
        /// A path inside the saved folder, or relative to it, moves with the project. A rooted path outside it (an RI
        /// dictionary or a library kept elsewhere, or a path of a project saved on another machine, such as a Linux
        /// path on Windows) is not part of the project folder: it is kept while that file exists, and otherwise becomes
        /// the file of the same name in the new folder when one is there. A path found in neither place is kept as
        /// stored, so that whatever reads it later names the file it looked for.
        /// </summary>
        internal static string ReplaceFolderPath(string path, string oldFolder, string newFolder) {
            if (string.IsNullOrEmpty(path))
                return path;
            if (IsInFolder(path, oldFolder))
                return Path.Combine(newFolder, path.Substring(oldFolder.Length).TrimStart('\\', '/'));
            if (!IsRootedOnAnyPlatform(path))
                return Path.Combine(newFolder, path);
            if (File.Exists(path))
                return path;
            var besideProject = Path.Combine(newFolder, FileNameOnAnyPlatform(path));
            return File.Exists(besideProject) ? besideProject : path;
        }

        /// <summary>
        /// Moves the path of an RI dictionary as <see cref="ReplaceFolderPath"/> does, but when the folder the dataset is
        /// opened from has no such file and the folder it was saved in still has it, the saved folder's file is kept.
        /// The dataset itself is read from the saved folder in the same case (ProjectDataStorage.LoadDataStorage), and an
        /// RI dictionary is only read, never written, so the original file can be used as it is. The project carries the
        /// dictionary's contents, but they are read again from this path when the identification settings are applied.
        /// </summary>
        internal static string RelocateRiDictionaryPath(string path, string oldFolder, string newFolder) {
            try {
                var moved = ReplaceFolderPath(path, oldFolder, newFolder);
                if (string.IsNullOrEmpty(moved) || File.Exists(moved))
                    return moved;
                var original = IsRootedOnAnyPlatform(path) || string.IsNullOrEmpty(oldFolder) ? path : Path.Combine(oldFolder, path);
                return File.Exists(original) ? original : moved;
            }
            catch (ArgumentException) {
                // A stored path that cannot be combined with the folders on this platform is left as it is.
                return path;
            }
        }

        private static bool IsInFolder(string path, string folder) {
            if (string.IsNullOrEmpty(folder))
                return true;
            if (!path.StartsWith(folder, StringComparison.Ordinal))
                return false;
            if (path.Length == folder.Length || folder.EndsWith("\\") || folder.EndsWith("/"))
                return true;
            var next = path[folder.Length];
            return next == '\\' || next == '/';
        }

        // A project saved on Windows stores drive-letter and UNC paths, one saved on Linux or macOS stores paths that
        // start with '/'; each is rooted wherever the project is opened.
        private static bool IsRootedOnAnyPlatform(string path) {
            if (Path.IsPathRooted(path) || path.StartsWith("/") || path.StartsWith("\\\\"))
                return true;
            return path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/');
        }

        private static string FileNameOnAnyPlatform(string path) {
            return path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);
        }

        protected class MsdialSerializer : IMsdialSerializer {
            public virtual Task SaveAsync(IMsdialDataStorage<ParameterBase> dataStorage, IStreamManager streamManager, string projectTitle, string prefix) {
                return dataStorage.SaveAsync(streamManager, projectTitle, prefix);
            }

            public virtual async Task<IMsdialDataStorage<ParameterBase>> LoadAsync(IStreamManager streamManager, string projectTitle, string projectFolderPath, string prefix = "") {
                var storage = await LoadMsdialDataStorageCoreAsync(streamManager, Combine(prefix, projectTitle)).ConfigureAwait(false);
                var mapper =  new DataBaseMapper();
                await LoadDataBasesAsync(streamManager, Combine(prefix, GetDataBasesFileName(projectTitle)), mapper, storage, projectFolderPath).ConfigureAwait(false);
                LoadDataBaseMapper(mapper, storage);
                storage.DataBaseMapper = mapper;
                storage.MspDB = await LoadMspDBAsync(streamManager, Combine(prefix, GetNewMspFileName(projectTitle))).ConfigureAwait(false);
                if (storage is MsdialDataStorageBase loaded) {
                    loaded.RememberLoadedLibraries(streamManager, Combine(prefix, GetNewMspFileName(projectTitle)), Combine(prefix, GetDataBasesFileName(projectTitle)));
                }
                foreach (var file in storage.AnalysisFiles) {
                    if (file.AcquisitionType == Common.Enum.AcquisitionType.None) {
#pragma warning disable CS0618 // Type or member is obsolete
                        // ProjectBaseParameter.AcquisitionType is obsolete, but is used to load previous projects.
                        file.AcquisitionType = storage.Parameter.ProjectParam.AcquisitionType;
#pragma warning restore CS0618 // Type or member is obsolete
                    }
                }
                return storage;
            }

            protected virtual async Task<IMsdialDataStorage<ParameterBase>> LoadMsdialDataStorageCoreAsync(IStreamManager streamManager, string path) {
                using (var stream = await streamManager.Get(path).ConfigureAwait(false)) {
                    return MessagePackDefaultHandler.LoadFromStream<MsdialDataStorage>(stream);
                }
            }

            protected static async Task<List<MoleculeMsReference>> LoadMspDBAsync(IStreamManager streamManager, string path) {
                using (var stream = await streamManager.Get(path).ConfigureAwait(false)) {
                    return LargeListMessagePack.Deserialize<MoleculeMsReference>(stream, CompactLibraryResolver.Instance);
                }
            }

            private void LoadDataBaseMapper(DataBaseMapper mapper, IMsdialDataStorage<ParameterBase> storage) {
                storage.DataBases.SetDataBaseMapper(mapper);
            }

            protected virtual async Task LoadDataBasesAsync(IStreamManager streamManager, string path, DataBaseMapper mapper, IMsdialDataStorage<ParameterBase> storage, string projectFolderPath) {
                using (var stream = await streamManager.Get(path).ConfigureAwait(false)) {
                    storage.DataBases = DataBaseStorage.Load(stream, new StandardLoadAnnotatorVisitor(storage.Parameter), new StandardAnnotationQueryFactoryGenerationVisitor(storage.Parameter.PeakPickBaseParam, storage.Parameter.RefSpecMatchBaseParam), projectFolderPath);
                }
            }

            internal static string GetNewMspFileName(string path) {
                var fileName = Path.GetFileNameWithoutExtension(path);
                var folder = Path.GetDirectoryName(path);
                return Path.Combine(folder, fileName + "_Loaded.msp2");
            }

            internal static string GetNewZippedDatabaseFileName(string path) {
                return GetNewMspFileName(path) + ".zip";
            }

            internal static string GetDataBasesFileName(string path) {
                return GetNewMspFileName(path) + ".dbs";
            }

           
            internal static string Combine(string path1, string path2) {
                if (string.IsNullOrEmpty(path1)) {
                    return path2;
                }
                if (string.IsNullOrEmpty(path2)) {
                    return path1;
                }
                return Path.Combine(path1, path2);
            }
        }
    }

    [MessagePackObject]
    public class MsdialDataStorage : MsdialDataStorageBase, IMsdialDataStorage<ParameterBase> {
        [Key(6)]
        public ParameterBase ParameterBase { get; set; }

        ParameterBase IMsdialDataStorage<ParameterBase>.Parameter => ParameterBase;

        public static IMsdialSerializer Serializer { get; } = new MsdialSerializer();

        protected override void SaveMsdialDataStorageCore(Stream stream) {
            MessagePackDefaultHandler.SaveToStream(this, stream);
        }

        public Task SaveParameterAsync(Stream stream) {
            MessagePackDefaultHandler.SaveToStream(ParameterBase, stream);
            return Task.CompletedTask;
        }

        public ParameterBase LoadParameter(Stream stream) {
            return MessagePackDefaultHandler.LoadFromStream<ParameterBase>(stream);
        }

        public AnnotationQueryFactoryStorage CreateAnnotationQueryFactoryStorage() {
            return DataBases.CreateQueryFactories();
        }
    }
}
