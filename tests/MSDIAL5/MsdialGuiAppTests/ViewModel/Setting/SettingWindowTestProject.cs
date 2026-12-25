using CompMs.App.Msdial.Model.Core;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>
/// The settings window of a new project, taken from its first page to the pages of the method as a user does it: folder,
/// invented measurement files, kind of measurement. The same project then opens in the settings window of a re-analysis.
/// </summary>
internal sealed class SettingWindowTestProject : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
    private readonly string? _lipidLibrary;
    private readonly MessageBroker _broker = new();
    private readonly ProjectSettingModel _project;

    public SettingWindowTestProject(SeparationType separation, TargetOmics omics, Ionization ionization = Ionization.ESI, CollisionType collision = CollisionType.HCD) {
        // A lipidomics project asks for exactly one lipid library next to the program. It is read by the run, not here.
        var program = Path.GetDirectoryName(Assembly.GetAssembly(typeof(ProcessSettingViewModel))!.Location)!;
        if (omics == TargetOmics.Lipidomics && Directory.GetFiles(program, "*.lbm?").Length == 0) {
            _lipidLibrary = Path.Combine(program, $"{Path.GetFileName(_folder)}.lbm2");
            File.WriteAllText(_lipidLibrary, string.Empty);
        }

        var files = new[] { "sample.mzML", "second_sample.mzML" }.Select(name => Path.Combine(_folder, name)).ToArray();
        Array.ForEach(files, file => File.WriteAllText(file, string.Empty));

        _broker.Subscribe<ProcessMessageRequest>(request => request.AsyncAction().Wait());
        _project = new ProjectSettingModel(_ => Task.CompletedTask, _broker);
        Window = new ProcessSettingViewModel(_project);
        _project.ProjectParameterSettingModel.ProjectFolderPath = _folder;
        Next();
        _project.DatasetSettingModel!.DatasetFileSettingModel.SetFiles(files);
        Next();
        var measurement = Window.DatasetSettingViewModel.Value!.SettingViewModels.OfType<DatasetParameterSettingViewModel>().Single();
        measurement.Ionization.Value = ionization;
        measurement.SeparationChromatography.Value = separation.HasFlag(SeparationType.Chromatography);
        measurement.DirectInfution.Value = !separation.HasFlag(SeparationType.Chromatography);
        measurement.SeparationIonMobility.Value = separation.HasFlag(SeparationType.IonMobility);
        measurement.Imaging.Value = separation.HasFlag(SeparationType.Imaging);
        measurement.CollisionType.Value = collision;
        measurement.TargetOmics.Value = omics;
        Assert.AreEqual(separation, _project.DatasetSettingModel.DatasetParameterSettingModel.SeparationType);
        Next();
        Assert.AreSame(Method, Window.SelectedParentSettingViewModel.Value, "The window shows the first page of the method.");

        void Next() {
            Assert.IsTrue(Window.ContinueCommand.CanExecute());
            Window.ContinueCommand.Execute();
        }
    }

    /// <summary>The settings window of the new project.</summary>
    public ProcessSettingViewModel Window { get; }

    public MethodSettingViewModel Method => Window.MethodSettingViewModel.Value!;

    public DatasetModel Dataset => (DatasetModel)_project.DatasetSettingModel!.Result!;

    /// <summary>A file of this project, which a library page can be given.</summary>
    public string CreateFile(string name, string content) {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Reads the libraries of the window into the project, as the run does before it looks at the measurements.</summary>
    public void StoreLibraries() {
        var storage = Dataset.Storage;
        storage.DataBases = ((IdentifySettingModel)Dataset.AllProcessMethodSettingModel.IdentifySettingModel!).Create(storage.DataBaseMapper);
        storage.DataBases.SetDataBaseMapper(storage.DataBaseMapper);
    }

    /// <summary>The settings window of a re-analysis: the project as it is stored, on the page where the program opens it.</summary>
    public ProcessSettingViewModel OpenAgain(ProcessOption option) {
        var dataset = new DatasetModel(Dataset.Storage, _broker);
        var method = option switch
        {
            ProcessOption.All => dataset.AllProcessMethodSettingModel,
            ProcessOption.IdentificationPlusAlignment => dataset.IdentificationProcessMethodSettingModel,
            ProcessOption.Alignment => dataset.AlignmentProcessMethodSettingModel,
            _ => throw new ArgumentException(option.ToString()),
        };
        var window = new ProcessSettingViewModel(_project.Result!, dataset, method, _broker);
        switch (option) {
            case ProcessOption.All:
                window.MoveToDataCollectionSetting();
                break;
            case ProcessOption.IdentificationPlusAlignment:
                window.MoveToIdentificationSetting();
                break;
            default:
                window.MoveToAlignmentSetting();
                break;
        }
        return window;
    }

    public void Dispose() {
        Window.Dispose();
        Directory.Delete(_folder, recursive: true);
        if (_lipidLibrary is not null) {
            File.Delete(_lipidLibrary);
        }
    }
}
