using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Parser
{
    /// <summary>
    /// Where <see cref="DirectoryTreeStreamManager"/> writes a file until <see cref="IStreamManager.Complete"/> moves it
    /// to its place.
    /// </summary>
    public enum TemporaryFilePlacement
    {
        /// <summary>
        /// A file from <see cref="Path.GetTempFileName"/>, in the system's temporary folder. The default. When the target
        /// is on another volume, the move at <see cref="IStreamManager.Complete"/> is a copy and a delete.
        /// </summary>
        SystemTemporaryFolder,

        /// <summary>
        /// A hidden file in the target's own folder, so that the move at <see cref="IStreamManager.Complete"/> is a
        /// rename on the same volume. The folder is created when it is missing. Files that were not moved, because the
        /// save failed before <see cref="IStreamManager.Complete"/> or during it, are deleted when the manager is disposed.
        /// </summary>
        BesideTarget,
    }

    public sealed class DirectoryTreeStreamManager : IStreamManager
    {
        // With the random part 28 characters: 3 more than the Console's "<title>.mddata" (25), 6 fewer than its
        // "<title>_Loaded.msp2.dbs" (34). Every save writes both to one folder, so the longest path stays the library's.
        private const string BesideTargetPrefix = ".msdial-";
        private const string BesideTargetSuffix = ".tmp";
        private const int BesideTargetAttempts = 3;
        private const string PreviousFileSuffix = ".old";

        private readonly Dictionary<string, string> _pathToTempFile;
        private readonly TemporaryFilePlacement _placement;
        // Managers made by Join share the root manager's files; only the root deletes leftovers when disposed.
        private readonly bool _ownsTempFiles;
        private bool _disposedValue;

        public DirectoryTreeStreamManager(string rootDirectory = "") : this(rootDirectory, TemporaryFilePlacement.SystemTemporaryFolder) {

        }

        /// <param name="rootDirectory">The folder the keys are relative to.</param>
        /// <param name="placement">Where the files are written until <see cref="IStreamManager.Complete"/> moves them.</param>
        public DirectoryTreeStreamManager(string rootDirectory, TemporaryFilePlacement placement) {
            RootDirectory = rootDirectory;
            _placement = placement;
            _pathToTempFile = new Dictionary<string, string>();
            _ownsTempFiles = true;
        }

        private DirectoryTreeStreamManager(string rootDirectory, Dictionary<string, string> pathToTempFile, TemporaryFilePlacement placement) {
            RootDirectory = rootDirectory;
            _pathToTempFile = pathToTempFile;
            _placement = placement;
            _ownsTempFiles = false;
        }

        public string RootDirectory { get; }

        /// <summary>Where this manager writes a file until <see cref="IStreamManager.Complete"/> moves it.</summary>
        public TemporaryFilePlacement Placement => _placement;

        public Task<Stream> Create(string key) {
            if (_placement == TemporaryFilePlacement.BesideTarget) {
                return Task.FromResult(CreateBesideTarget(Path.Combine(RootDirectory, key)));
            }
            var tmpFile = Path.GetTempFileName();
            var file = Path.Combine(RootDirectory, key);
            _pathToTempFile.Add(file, tmpFile);

            var stream = File.Open(tmpFile, FileMode.Create, FileAccess.ReadWrite);
            return Task.FromResult<Stream>(stream);
        }

        private Stream CreateBesideTarget(string file) {
            var directory = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(directory)) {
                Directory.CreateDirectory(directory);
            }
            for (var attempt = 1; ; attempt++) {
                var tmpFile = Path.Combine(directory ?? string.Empty, BesideTargetPrefix + Guid.NewGuid().ToString("N").Substring(0, 16) + BesideTargetSuffix);
                // Recorded first, as the default placement does: a key created twice throws here, before any file exists.
                _pathToTempFile.Add(file, tmpFile);
                FileStream stream;
                try {
                    // CreateNew: never overwrite a file that is already there.
                    stream = new FileStream(tmpFile, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) when (attempt < BesideTargetAttempts && File.Exists(tmpFile)) {
                    // Another file has this name: take another one.
                    _pathToTempFile.Remove(file);
                    continue;
                }
                catch {
                    _pathToTempFile.Remove(file);
                    throw;
                }
                SetHidden(tmpFile, hidden: true);
                return stream;
            }
        }

        public Task<Stream> Get(string key) {
            var file = Path.Combine(RootDirectory, key);
            if (_pathToTempFile.TryGetValue(file, out var tmpFile)) {
                file = tmpFile;
            }
            if (!File.Exists(file)) {
                // FileName is set so that a caller can name the missing file; the message alone left it null.
                throw new FileNotFoundException($"Could not find file '{file}'.", file);
            }
            var stream = File.Open(file, FileMode.Open, FileAccess.Read);
            return Task.FromResult<Stream>(stream);
        }

        public void Release(Stream stream) {
            stream?.Close();
        }

        IStreamManager IStreamManager.Join(string relativePath) {
            return new DirectoryTreeStreamManager(Path.Combine(RootDirectory, relativePath), _pathToTempFile, _placement);
        }

        void IStreamManager.Complete() {
            MoveFiles();
        }

        public void MoveFiles() {
            foreach (var kvp in _pathToTempFile) {
                string file = kvp.Key;
                var directory = Path.GetDirectoryName(file);
                if (!Directory.Exists(directory)) {
                    Directory.CreateDirectory(directory);
                }

                string tmpFile = kvp.Value;
                if (File.Exists(tmpFile)) {
                    if (_placement == TemporaryFilePlacement.BesideTarget) {
                        // The saved file must not stay hidden. Before the target is touched, because this can fail too.
                        SetHidden(tmpFile, hidden: false);
                    }
                    MoveIntoPlace(tmpFile, file);
                }
            }
            _pathToTempFile.Clear();
        }

        /// <summary>
        /// Moves a finished temporary file to its target. A target that already exists is renamed aside in its own folder
        /// and deleted only when the new file is in its place; when the move fails, it is renamed back.
        /// </summary>
        private static void MoveIntoPlace(string tmpFile, string file) {
            if (!File.Exists(file)) {
                File.Move(tmpFile, file);
                return;
            }
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && (File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) {
                // Windows renames a read-only file but does not delete it: refuse it here, as deleting it first did.
                throw new UnauthorizedAccessException($"Access to the path '{file}' is denied.");
            }

            var previous = GetPreviousFilePath(file);
            File.Move(file, previous);
            try {
                File.Move(tmpFile, file);
            }
            catch (Exception ex) {
                try {
                    if (File.Exists(file)) {
                        // What a move from another volume, which is a copy, left when it stopped.
                        File.Delete(file);
                    }
                    File.Move(previous, file);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                    throw new IOException($"Could not replace '{file}'. The file it held before is kept as '{previous}'.", ex);
                }
                throw;
            }

            try {
                File.Delete(previous);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                // In use by another program: the new file is in its place, so the save is complete.
            }
        }

        private static string GetPreviousFilePath(string file) {
            // 16 characters, as many as "_Loaded.msp2.dbs", which every dataset adds to its title in the same folder: the
            // path is never longer than one the save writes anyway. Not hidden, so that it is found if the process is killed.
            string previous;
            do {
                previous = Path.Combine(Path.GetDirectoryName(file), BesideTargetPrefix + Guid.NewGuid().ToString("N").Substring(0, 4) + PreviousFileSuffix);
            } while (File.Exists(previous));
            return previous;
        }

        /// <summary>
        /// Deletes the files written beside their targets that <see cref="MoveFiles"/> did not move, because the save
        /// failed before <see cref="IStreamManager.Complete"/> or during it. A target is never touched.
        /// </summary>
        private void DeleteTemporaryFiles() {
            foreach (var tmpFile in _pathToTempFile.Values) {
                try {
                    if (File.Exists(tmpFile)) {
                        File.Delete(tmpFile);
                    }
                }
                catch (IOException) {
                    // Still open or in use: nothing more can be done here.
                }
                catch (UnauthorizedAccessException) {
                }
            }
            _pathToTempFile.Clear();
        }

        private static void SetHidden(string path, bool hidden) {
            // A leading dot hides the file on Linux and macOS; Windows needs the attribute.
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                return;
            }
            if (hidden) {
                try {
                    File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
                }
                catch (Exception) {
                    // Hiding is cosmetic: the file is renamed or deleted in any case, and the stream is already open.
                }
            }
            else {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.Hidden) != 0) {
                    File.SetAttributes(path, attributes & ~FileAttributes.Hidden);
                }
            }
        }

        private void Dispose(bool disposing) {
            if (!_disposedValue) {
                if (disposing) {
                    if (_ownsTempFiles && _placement == TemporaryFilePlacement.BesideTarget) {
                        DeleteTemporaryFiles();
                    }
                }
                _disposedValue = true;
            }
        }

        ~DirectoryTreeStreamManager()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: false);
        }

        void IDisposable.Dispose() {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
