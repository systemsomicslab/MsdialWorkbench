using CompMs.Common;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.ViewModel.Service;
using CompMs.Common.Enum;
using CompMs.CommonMVVM;
using CompMs.Graphics.UI.Message;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialIntegrate.Parser;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System;
using System.IO;
using System.Reactive.Disposables;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.App.Msdial.Model.Core
{
    internal sealed class DatasetModel : DisposableModelBase, IDatasetModel
    {
        private readonly AlignmentFileBeanModelCollection _alignmentFileBeanModelCollection;
        private readonly AnalysisFileBeanModelCollection _analysisFileBeanModelCollection;
        private readonly IMessageBroker _broker;
        private readonly FilePropertiesModel _projectBaseParameter;
        private readonly SerialDisposable _methodDisposable;

        public DatasetModel(IMsdialDataStorage<ParameterBase> storage, IMessageBroker broker) : this(storage, new AnalysisFileBeanModelCollection(storage.AnalysisFiles), broker) {

        }

        public DatasetModel(IMsdialDataStorage<ParameterBase> storage, AnalysisFileBeanModelCollection files, IMessageBroker broker) {
            Storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _broker = broker;
            _projectBaseParameter = new FilePropertiesModel(storage.Parameter.ProjectParam).AddTo(Disposables);
            StudyContext = new StudyContextModel(storage.Parameter.ProjectParam);
            _analysisFileBeanModelCollection = files.AddTo(Disposables);
            _alignmentFileBeanModelCollection = new AlignmentFileBeanModelCollection(storage.AlignmentFiles, storage.AnalysisFiles).AddTo(Disposables);
            AnalysisFilePropertyResetModel = new AnalysisFilePropertyResetModel(files, _projectBaseParameter);
            FileClassSetModel = new FileClassSetModel(_projectBaseParameter);
            AnalysisFilePropertyResetModel.Updated += (s, e) => _settingsChanged = true;
            DataChangeObservable.OfElements(FileClassSetModel.FileClassProperties).Subscribe(_ => _settingsChanged = true).AddTo(Disposables);

            allProcessMethodSettingModel = new MethodSettingModel(ProcessOption.All, files, _alignmentFileBeanModelCollection, storage, HandlerAsync, _projectBaseParameter, StudyContext, broker);
            identificationProcessMethodSettingModel = new MethodSettingModel(ProcessOption.IdentificationPlusAlignment, files, _alignmentFileBeanModelCollection, storage, HandlerAsync, _projectBaseParameter, StudyContext, broker);
            alignmentProcessMethodSettingModel = new MethodSettingModel(ProcessOption.Alignment, files, _alignmentFileBeanModelCollection, storage, HandlerAsync, _projectBaseParameter, StudyContext, broker);
            _methodDisposable = new SerialDisposable().AddTo(Disposables);
            RememberSavedSettings();
        }

        public IMethodModel? Method {
            get => method;
            private set {
                if (SetProperty(ref method, value)) {
                    _methodDisposable.Disposable = method;
                }
            }
        }
        private IMethodModel? method;

        public IMsdialDataStorage<ParameterBase> Storage { get; }

        public MethodSettingModel AllProcessMethodSettingModel {
            get => allProcessMethodSettingModel;
            private set => SetProperty(ref allProcessMethodSettingModel, value);
        }
        private MethodSettingModel allProcessMethodSettingModel;

        public MethodSettingModel IdentificationProcessMethodSettingModel {
            get => identificationProcessMethodSettingModel;
            private set => SetProperty(ref identificationProcessMethodSettingModel, value);
        }
        private MethodSettingModel identificationProcessMethodSettingModel;

        public MethodSettingModel AlignmentProcessMethodSettingModel {
            get => alignmentProcessMethodSettingModel;
            private set => SetProperty(ref alignmentProcessMethodSettingModel, value);
        }
        private MethodSettingModel alignmentProcessMethodSettingModel;

        private Task HandlerAsync(MethodSettingModel setting, IMethodModel model, CancellationToken token) {
            Method = model;
            AllProcessMethodSettingModel = new MethodSettingModel(ProcessOption.All, _analysisFileBeanModelCollection, _alignmentFileBeanModelCollection, Storage, HandlerAsync, _projectBaseParameter, StudyContext, _broker);
            IdentificationProcessMethodSettingModel = new MethodSettingModel(ProcessOption.IdentificationPlusAlignment, _analysisFileBeanModelCollection, _alignmentFileBeanModelCollection, Storage, HandlerAsync, _projectBaseParameter, StudyContext, _broker);
            AlignmentProcessMethodSettingModel = new MethodSettingModel(ProcessOption.Alignment, _analysisFileBeanModelCollection, _alignmentFileBeanModelCollection, Storage, HandlerAsync, _projectBaseParameter, StudyContext, _broker);
            _analysisFileBeanModelCollection.ReleaseMSDecLoaders();
            return Method.RunAsync(setting.Option, token);
        }

        public AnalysisFilePropertyResetModel AnalysisFilePropertyResetModel { get; }
        public FileClassSetModel FileClassSetModel { get; }
        public StudyContextModel StudyContext { get; }

        private volatile bool _settingsChanged;
        private byte[]? _savedParameter;
        private DataBaseStorage? _savedDataBases;

        public bool HasUnsavedChanges => _settingsChanged || SettingsChangedSinceSaved() || (Method?.HasUnsavedChanges ?? false);

        // Settings are changed through many dialogs, so they are compared as saved instead of watched.
        private void RememberSavedSettings() {
            _savedParameter = SerializeParameter();
            _savedDataBases = Storage.DataBases;
        }

        private bool SettingsChangedSinceSaved() {
            if (!ReferenceEquals(_savedDataBases, Storage.DataBases)) {
                return true;
            }
            var parameter = SerializeParameter();
            return _savedParameter is null || parameter is null || !System.Linq.Enumerable.SequenceEqual(parameter, _savedParameter);
        }

        private byte[]? SerializeParameter() {
            try {
                using var stream = new MemoryStream();
                Storage.SaveParameterAsync(stream).GetAwaiter().GetResult();
                return stream.ToArray();
            }
            catch (Exception e) {
                System.Diagnostics.Debug.WriteLine(e);
                return null;
            }
        }

        public async Task SaveAsync() {
            _settingsChanged = false;
            // TODO: implement process when project save failed.
            // The full identity, not the displayed version: this is provenance, and a project has
            // to be able to say which build made it after two builds on one day.
            Storage.Parameter.ProjectParam.MsdialVersionNumber = MsdialBuildIdentity.FullIdentity;
            Storage.Parameter.ProjectParam.FinalSavedDate = DateTime.Now;
            var savedParameter = SerializeParameter();
            var savedDataBases = Storage.DataBases;
            using (var streamManager = new DirectoryTreeStreamManager(Storage.Parameter.ProjectFolderPath)) {
                await Task.WhenAll(new[]
                {
                    Storage?.SaveAsync(streamManager, Storage.Parameter.ProjectFileName, string.Empty) ?? Task.CompletedTask,
                    Method?.SaveAsync() ?? Task.CompletedTask,
                }).ConfigureAwait(false);
                ((IStreamManager)streamManager).Complete();
            }
            (_savedParameter, _savedDataBases) = (savedParameter, savedDataBases);
        }

        public async Task SaveAsAsync() {
            string fileName = string.Empty;
            var request = new SaveFileNameRequest(file => fileName = file)
            {
                Filter = "Dataset file(*.mddata)|*.mddata",
                Title = "Save project dialog",
            };
            _broker.Publish(request);
            // TODO: Move these dialogs to the view.

            if (request.Result != true) {
                return;
            }
            if (Path.GetDirectoryName(fileName) != Storage.Parameter.ProjectFolderPath) {
                MessageBox.Show("Save folder should be the same folder as analysis files.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var message = new ShortMessageWindow()
            {
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Text = "Saving the project as...",
            };
            message.Show();
            Storage.Parameter.ProjectFileName = Path.GetFileName(fileName);
            Storage.FixDatasetFolder(Path.GetDirectoryName(fileName));
            await SaveAsync(); // Shouldn't use ConfigureAwait(true) 
            message.Close();
        }

        public async Task LoadAsync() {
            var factory = new MethodSettingModelFactory(_analysisFileBeanModelCollection, _alignmentFileBeanModelCollection, Storage, _projectBaseParameter, StudyContext, ProcessOption.All, _broker);
            Method = await OpenMethodAsync(factory.BuildMethod(), _analysisFileBeanModelCollection, _broker).ConfigureAwait(false);
            // Opening a method may fill in settings it needs; that is not a change the user made.
            RememberSavedSettings();
        }

        /// <summary>
        /// Opens a method just built for the dataset, after asking once whether to go on when the raw data of some samples are missing.
        /// A method whose opening is declined (<see cref="OperationCanceledException"/>) or fails is disposed.
        /// </summary>
        internal static async Task<IMethodModel> OpenMethodAsync(IMethodModel method, AnalysisFileBeanModelCollection files, IMessageBroker broker) {
            try {
                // Asked once, before the first sample opens; processing reads every sample, so excluded ones count too.
                var missing = files.RefreshRawDataAvailability();
                if (missing.Count > 0 && !RawDataGuard.ConfirmOpen(broker, method.BrowsingWithoutRawData, missing, files.Count)) {
                    throw new OperationCanceledException("Opening was declined because raw data files are missing.");
                }
                await method.LoadAsync(default).ConfigureAwait(false);
            }
            catch {
                method.Dispose();
                throw;
            }
            return method;
        }

        public static async Task<DatasetModel> LoadAsync(string datasetFile, IMessageBroker broker) {
            // TODO: Move these dialogs to the view.
            var message = new ShortMessageWindow()
            {
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Text = "Loading project...",
            };
            message.Show();

            var storage = await LoadProjectFromPathAsync(datasetFile);
            if (storage is null) {
                MessageBox.Show("Msdial cannot open the project: \n" + datasetFile, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                throw new Exception($"Msdial cannot open the project: {datasetFile}");
            }
            var result = new DatasetModel(storage, broker);
            var factory = new MethodSettingModelFactory(result._analysisFileBeanModelCollection, result._alignmentFileBeanModelCollection, storage, result._projectBaseParameter, result.StudyContext, ProcessOption.All, broker);
            result.Method = factory.BuildMethod();
            message.Close();

            return result;
        }

        public async Task SaveParameterAsAsync() {
            await Task.Yield();
            var saveFileRequest = new SaveFileNameRequest(file =>
            {
                var shortMessageRequest = new ProcessMessageRequest("Saving the parameter as...",
                    async () =>
                    {
                        using (var stream = File.Open(file, FileMode.Create)) {
                            await Storage.SaveParameterAsync(stream).ConfigureAwait(false);
                        }
                    });

                _broker.Publish(shortMessageRequest);
            })
            {
                Filter = "Msdial parameter file(*.mdparameter)|*.mdparameter",
                Title = "Save parameter dialog",
            };
            _broker.Publish(saveFileRequest);
        }

        private static async Task<IMsdialDataStorage<ParameterBase>> LoadProjectFromPathAsync(string projectfile) {
            var projectFolder = Path.GetDirectoryName(projectfile);
            var projectFileName = Path.GetFileName(projectfile);
            var serializer = new MsdialIntegrateSerializer();
            using (IStreamManager streamManager = new DirectoryTreeStreamManager(projectFolder)) {
                var storage = await serializer.LoadAsync(streamManager, projectFileName, projectFolder, string.Empty);
                streamManager.Complete();
                storage.FixDatasetFolder(projectFolder);
               
                return storage;
            }
        }

        

        AnalysisFileBeanModelCollection IDatasetModel.AnalysisFiles => _analysisFileBeanModelCollection;
    }
}
