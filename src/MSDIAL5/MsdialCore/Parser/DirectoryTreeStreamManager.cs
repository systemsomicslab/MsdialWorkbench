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
        // Short, so that the temporary path is no longer than a dataset file's own path.
        private const string BesideTargetPrefix = ".msdial-";
        private const string BesideTargetSuffix = ".tmp";
        private const int BesideTargetAttempts = 3;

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
                    if (File.Exists(file)) {
                        File.Delete(file);
                    }
                    if (_placement == TemporaryFilePlacement.BesideTarget) {
                        // The saved file must not stay hidden.
                        SetHidden(tmpFile, hidden: false);
                    }
                    File.Move(tmpFile, file);
                }
            }
            _pathToTempFile.Clear();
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
