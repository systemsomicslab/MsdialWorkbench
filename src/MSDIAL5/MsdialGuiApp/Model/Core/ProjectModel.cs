using CompMs.App.Msdial.Common;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.CommonMVVM;
using CompMs.Graphics.UI.Message;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialIntegrate.Parser;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace CompMs.App.Msdial.Model.Core
{
    internal sealed class ProjectModel : BindableBase, IProjectModel
    {
        public ProjectModel(ProjectDataStorage storage, IMessageBroker broker) {
            Storage = storage;
            _broker = broker;
            Datasets = new ObservableCollection<IDatasetModel>();
            datasetSettingModel = new DatasetSettingModel(false, Storage, SetNewDataset, broker);
        }

        public ProjectParameter Parameter => Storage.ProjectParameter;

        public ProjectDataStorage Storage { get; }

        public ObservableCollection<IDatasetModel> Datasets { get; }

        public DatasetSettingModel DatasetSettingModel {
            get => datasetSettingModel;
            private set => SetProperty(ref datasetSettingModel, value);
        }
        private DatasetSettingModel datasetSettingModel;

        public IDatasetModel? CurrentDataset {
            get => currentDataset;
            private set => SetProperty(ref currentDataset, value);
        }
        private IDatasetModel? currentDataset;

        IDatasetModel? IProjectModel.CurrentDataset {
            get => CurrentDataset;
            set => CurrentDataset = value;
        }

        private readonly object lockDatasetAdd = new object();
        private readonly IMessageBroker _broker;

        public void SetNewDataset(IDatasetModel dataset) {
            lock (lockDatasetAdd) {
                Storage.AddStorage(dataset.Storage);
                Datasets.Add(dataset);
            }
            CurrentDataset = dataset;
            DatasetSettingModel = new DatasetSettingModel(false, Storage, SetNewDataset, _broker);
        }

        /// <summary>True when a dataset of the project, the one on screen or another, has changes that are not saved.</summary>
        public bool HasUnsavedChanges => Datasets.Any(dataset => dataset.HasUnsavedChanges);

        public async Task SaveAsync() {
            // A dataset left for another keeps its results open, edits included: those are saved too, not only the one on screen.
            var saved = Datasets.Where(dataset => dataset == CurrentDataset || dataset.HasUnsavedChanges).ToList();
            if (CurrentDataset is not null && !saved.Contains(CurrentDataset)) {
                saved.Add(CurrentDataset);
            }
            foreach (var dataset in saved) {
                await dataset.SaveAsync();
            }
            using var fs = new TemporaryFileStream(Storage.ProjectParameter.FilePath);
            using (IStreamManager streamManager = ZipStreamManager.OpenCreate(fs)) {
                // The datasets saved above wrote their own files just now; they are not written twice.
                var serializer = new SkipDatasetSerializer(new MsdialIntegrateSerializer(), saved.Select(dataset => dataset.Storage).ToArray());
                await Storage.Save(
                    streamManager,
                    serializer,
                    path => new DirectoryTreeStreamManager(path),
                    parameter => Application.Current.Dispatcher.Invoke(() => MessageBox.Show($"Save {parameter.ProjectFilePath} failed.")));
                streamManager.Complete();
            }
            fs.Move();
        }

        public async Task SaveAsAsync() {
            if (!(CurrentDataset is null)) {
                await CurrentDataset.SaveAsAsync();
            }
            using var fs = new TemporaryFileStream(Storage.ProjectParameter.FilePath);
            using (IStreamManager streamManager = ZipStreamManager.OpenCreate(fs)) {
                var serializer = new MsdialIntegrateSerializer();
                await Storage.Save(
                    streamManager,
                    serializer,
                    path => new DirectoryTreeStreamManager(path),
                    parameter => Application.Current.Dispatcher.Invoke(() => MessageBox.Show($"Save {parameter.ProjectFilePath} failed.")));
                streamManager.Complete();

            }
            fs.Move();
        }

        public static async Task<ProjectModel> LoadAsync(string projectPath, IMessageBroker broker) {
            Mouse.OverrideCursor = Cursors.Wait;
            var message = new ShortMessageWindow()
            {
                // The main window can be closed while the datasets are read. Owned by it, this window closes with it, and MS-DIAL ends
                // instead of going on, with no window left, to ask about raw data, build the models or write the project file of a .mddata.
                Owner = Application.Current.MainWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Text = "Loading project...",
            };
            message.Show();

            try {
                // Both routes read the datasets off the UI thread and come back to it, through these awaits, to build the models.
                if (projectPath.EndsWith(".mddata", StringComparison.OrdinalIgnoreCase)) {
                    return await LoadMddatasetAsync(projectPath, broker);
                }
                return await LoadMdprojectAsync(projectPath, broker);
            }
            finally {
                // Also when opening is declined or fails: neither the window nor the wait cursor may outlive the attempt.
                message.Close();
                Mouse.OverrideCursor = null;
            }
        }

        private static async Task<ProjectModel> LoadMdprojectAsync(string projectPath, IMessageBroker broker) {
            var projectDir = Path.GetDirectoryName(projectPath);
            // Opening only reads the project file (ZipStreamManager.OpenGet reads the archive), so a project on read-only media
            // or open in another MS-DIAL can be opened too.
            using (var fs = File.Open(projectPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var streamManager = ZipStreamManager.OpenGet(fs)) {
                var deserializer = new MsdialIntegrateSerializer();

                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                // Reading the datasets is data work only, and a loaded library can be hundreds of MB: it runs off the UI thread,
                // which keeps pumping meanwhile (a minute without pumping is a ContextSwitchDeadlock under the debugger).
                // The picker and the messages are published on the broker, whose view takes them to the dispatcher,
                // and the models are built after the await, back on the UI thread.
                var projectDataStorage = await Task.Run(() => ReadDatasetsAsync(
                    streamManager,
                    deserializer,
                    path => new DirectoryTreeStreamManager(path),
                    projectDir,
                    (parameter, missingPath) => LocateDatasetFileAsync(broker, parameter, missingPath),
                    broker));
                System.Diagnostics.Debug.WriteLine($"Read the datasets of {projectPath} in {stopwatch.Elapsed.TotalSeconds:F1} s.");
                if (projectDataStorage == null) {
                    MessageBox.Show("Msdial cannot open the project: \n" + projectPath, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    throw new Exception($"Msdial cannot open the project: \n{projectPath}");
                }
                projectDataStorage.FixProjectFolder(projectDir);
                var model = new ProjectModel(projectDataStorage, broker);
                model.Datasets.Clear();
                foreach (var dataset in projectDataStorage.Storages.Select(storage => new DatasetModel(storage, broker))){
                    model.Datasets.Add(dataset);
                }
                model.CurrentDataset = model.Datasets.LastOrDefault();
                if (!(model.CurrentDataset is null)) {
                    await model.CurrentDataset.LoadAsync();
                }

                return model;
            }
        }

        /// <summary>
        /// Reads the datasets of a project, and says for each dataset that cannot be loaded why it failed.
        /// A project none of whose datasets could be loaded is not opened (<see cref="OperationCanceledException"/>):
        /// a dataset that fails is dropped from the project, so the project would be saved back without any.
        /// </summary>
        /// <param name="locateDatasetFile">
        /// Asked for a dataset a file of which was not found, with the path of that file, which the message has just named:
        /// the dataset file itself, or a file beside it that a copy of the dataset picked elsewhere has to have.
        /// </param>
        internal static async Task<ProjectDataStorage> ReadDatasetsAsync(
            IStreamManager streamManager,
            IMsdialSerializer deserializer,
            Func<string, IStreamManager> datasetStreamManagerFactory,
            string projectDir,
            Func<ProjectBaseParameter, string?, Task<string?>> locateDatasetFile,
            IMessageBroker broker) {

            var unloadedDatasets = 0;
            var missingFiles = new ConcurrentDictionary<ProjectBaseParameter, string>();
            var projectDataStorage = await ProjectDataStorage.LoadReportingFailuresAsync(
                streamManager,
                deserializer,
                datasetStreamManagerFactory,
                projectDir,
                // The picker follows the message about the same dataset.
                parameter => locateDatasetFile(parameter, missingFiles.TryGetValue(parameter, out var missing) ? missing : null),
                (parameter, error) =>
                {
                    if (error is FileNotFoundException notFound && notFound.FileName is not null) {
                        missingFiles[parameter] = notFound.FileName;
                    }
                    Interlocked.Increment(ref unloadedDatasets);
                    broker.Publish(new MessageRequest
                    {
                        Caption = "Dataset not loaded",
                        Content = MessageHelper.DatasetNotLoaded(parameter.ProjectFileName, error),
                        Severity = MessageSeverity.Error,
                    });
                }).ConfigureAwait(false);
            if (projectDataStorage is not null && projectDataStorage.Storages.Count == 0 && unloadedDatasets > 0) {
                // What stopped each of them has been said.
                throw new OperationCanceledException("No dataset of the project could be loaded.");
            }
            return projectDataStorage!;
        }

        /// <summary>
        /// Asks the view, through the broker, to pick the dataset file or a copy of it, and returns the file picked, or null when none was.
        /// It is asked from the thread that reads the datasets: the view shows the picker on the UI thread, and the answer is there once Publish returns.
        /// </summary>
        internal static Task<string?> LocateDatasetFileAsync(IMessageBroker broker, ProjectBaseParameter parameter, string? missingPath) {
            string? result = null;
            var request = new OpenFileRequest(path => result = path)
            {
                Filter = "Dataset file(.mddata)|*.mddata|All(*)|*",
                Title = MessageHelper.LocateDatasetFileTitle(parameter.ProjectFileName, missingPath),
                RestoreDirectory = true,
            };
            broker.Publish(request);
            return Task.FromResult(result);
        }

        private static async Task<ProjectModel> LoadMddatasetAsync(string  mddata, IMessageBroker broker) {
            var folder = Path.GetDirectoryName(mddata);
            var title = Path.GetFileName(mddata);
            var storage = new ProjectDataStorage(new ProjectParameter(DateTime.Now, folder, title + ".mdproject"));
            var deserializer = new MsdialIntegrateSerializer();

            using (IStreamManager manager = new DirectoryTreeStreamManager(folder)) {
                // As for a project file: the dataset and its loaded library are read off the UI thread, and the await comes back to it.
                var data = await Task.Run(() => deserializer.LoadAsync(manager, title, folder, string.Empty));
                manager.Complete();
                storage.AddStorage(data);
            }

            var model = new ProjectModel(storage, broker);
            model.Datasets.Clear();
            foreach (var dataset in storage.Storages.Select(data => new DatasetModel(data, broker))){
                model.Datasets.Add(dataset);
            }
            return await OpenThenWriteProjectFileAsync(model, WriteProjectFileAsync);
        }

        /// <summary>
        /// Opens the current dataset of a project made for a .mddata opened directly, and only then writes the project file beside the dataset:
        /// a dataset whose opening is declined (its raw data are missing) or fails leaves the folder as it was.
        /// </summary>
        internal static async Task<ProjectModel> OpenThenWriteProjectFileAsync(ProjectModel model, Func<ProjectDataStorage, Task> writeProjectFile) {
            model.CurrentDataset = model.Datasets.LastOrDefault();
            if (!(model.CurrentDataset is null)) {
                await model.CurrentDataset.LoadAsync();
            }
            try {
                await writeProjectFile(model.Storage);
            }
            catch {
                // The project is not opened, so the dataset just opened is closed again.
                foreach (var dataset in model.Datasets.OfType<IDisposable>()) {
                    dataset.Dispose();
                }
                throw;
            }
            return model;
        }

        /// <summary>Writes every dataset but those which have already been written.</summary>
        private sealed class SkipDatasetSerializer : IMsdialSerializer
        {
            private readonly IMsdialSerializer _serializer;
            private readonly IMsdialDataStorage<ParameterBase>[] _skipped;

            public SkipDatasetSerializer(IMsdialSerializer serializer, IMsdialDataStorage<ParameterBase>[] skipped) {
                _serializer = serializer;
                _skipped = skipped;
            }

            public Task SaveAsync(IMsdialDataStorage<ParameterBase> dataStorage, IStreamManager streamManager, string projectTitle, string prefix) {
                if (_skipped.Any(skipped => ReferenceEquals(dataStorage, skipped))) {
                    return Task.CompletedTask;
                }
                return _serializer.SaveAsync(dataStorage, streamManager, projectTitle, prefix);
            }

            public Task<IMsdialDataStorage<ParameterBase>> LoadAsync(IStreamManager streamManager, string projectTitle, string projectFolderPath, string prefix) {
                return _serializer.LoadAsync(streamManager, projectTitle, projectFolderPath, prefix);
            }
        }

        private static async Task WriteProjectFileAsync(ProjectDataStorage storage) {
            using (var fs = new TemporaryFileStream(storage.ProjectParameter.FilePath)) {
                using (IStreamManager streamManager = ZipStreamManager.OpenCreate(fs)) {
                    var serializer = new MsdialIgnoreSavingSerializer();
                    await storage.Save(
                        streamManager,
                        serializer,
                        path => null,
                        parameter => Application.Current.Dispatcher.Invoke(() => MessageBox.Show($"Save {parameter.ProjectFilePath} failed.")));
                    streamManager.Complete();
                }
                fs.Move();
            }
        }
    }
}
