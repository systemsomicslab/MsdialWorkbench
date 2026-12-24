using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>The settings window of a new project from its first page to "Run", through the basic settings only.</summary>
[TestClass]
public class ProcessSettingViewModelTests
{
    [TestMethod]
    public void MeasurementParametersLeadToTheBasicSettingsAndTheseToRun() => OnMethodPages(TargetOmics.Metabolomics, wizard => {
        var method = wizard.MethodSettingViewModel.Value!;
        Assert.IsNotNull(method.BasicSetting);
        Assert.AreSame(method.BasicSetting, wizard.SelectedSettingViewModel.Value);
        Assert.IsTrue(wizard.CanRun.Value);
        Assert.IsTrue(wizard.ContinueCommand.CanExecute());

        ((PeakDetectionSettingViewModel)method.BasicSetting!.PeakDetection).MinimumAmplitude.Value = "4321";
        wizard.RunCommand.Execute();
        Assert.IsTrue(wizard.DialogResult.Value, "Run closes the window; the program then runs the method.");
        Assert.IsTrue(Task.Run(method.TryRunAsync).Result);
        Assert.AreEqual(4321, method.Model.Storage.Parameter.PeakPickBaseParam.MinimumAmplitude);
    });

    [TestMethod]
    public void NextGoesFromTheBasicSettingsThroughAllPages() => OnMethodPages(TargetOmics.Metabolomics, wizard => {
        foreach (var page in wizard.MethodSettingViewModel.Value!.SettingViewModels.Skip(1)) {
            wizard.ContinueCommand.Execute();
            Assert.AreSame(page, wizard.SelectedSettingViewModel.Value);
        }
    });

    [TestMethod]
    public void AProteomicsProjectGoesToTheFirstPageAsBefore() => OnMethodPages(TargetOmics.Proteomics, wizard => {
        Assert.IsNull(wizard.MethodSettingViewModel.Value!.BasicSetting);
        Assert.IsInstanceOfType(wizard.SelectedSettingViewModel.Value, typeof(DataCollectionSettingViewModel));
    });

    [TestMethod]
    public void AnErrorOnAPageThatIsNotShownIsNamedAndItsPageCanBeShown() => OnMethodPages(TargetOmics.Metabolomics, wizard => {
        string Named() => string.Join(", ", wizard.PagesToCorrect.Value.Select(page => page.Name));
        var method = wizard.MethodSettingViewModel.Value!;
        Assert.AreEqual(string.Empty, Named());

        var alignment = method.SettingViewModels.OfType<AlignmentParameterSettingViewModel>().Single();
        var detection = method.SettingViewModels.OfType<PeakDetectionSettingViewModel>().Single();
        alignment.PeakCountFilter.Value = "many";
        detection.SmoothingLevel.Value = "strong";
        Assert.IsFalse(method.BasicSetting!.ObserveHasErrors.Value, "Neither is on this page.");
        Assert.AreEqual("Peak detection, Alignment parameters", Named());

        wizard.ShowPageCommand.Execute(wizard.PagesToCorrect.Value.Last().Page);
        Assert.AreSame(alignment, wizard.SelectedSettingViewModel.Value);
        Assert.AreEqual("Peak detection", Named(), "The page that is shown marks its error itself.");

        alignment.PeakCountFilter.Value = "0";
        detection.SmoothingLevel.Value = "3";
        Assert.AreEqual(string.Empty, Named());

        var file = wizard.DatasetSettingViewModel.Value!.SettingViewModels.OfType<DatasetFileSettingViewModel>().Single().AnalysisFilePropertyCollection.First();
        file.AnalysisFileName.Value = string.Empty;
        Assert.AreEqual("Raw measurement files", Named());
        wizard.ShowPageCommand.Execute(wizard.PagesToCorrect.Value.Single().Page);
        Assert.AreEqual(string.Empty, Named(), "The run cannot be started here.");
    });

    [TestMethod]
    public void AnErrorOfARowIsMarkedThereAndItsPageIsNotNamed() => OnMethodPages(TargetOmics.Metabolomics, wizard => {
        string Named() => string.Join(", ", wizard.PagesToCorrect.Value.Select(page => page.Name));
        var method = wizard.MethodSettingViewModel.Value!;
        var detection = method.SettingViewModels.OfType<PeakDetectionSettingViewModel>().Single();
        method.BasicSetting!.DataCollection!.Ms1Tolerance.Value = "wide";
        detection.MinimumAmplitude.Value = "high";
        Assert.IsTrue(method.BasicSetting.ObserveHasErrors.Value);
        Assert.AreEqual(string.Empty, Named());

        wizard.ShowPageCommand.Execute(detection);
        Assert.AreEqual("Data collection", Named(), "The other pages do not show this box.");

        wizard.ShowPageCommand.Execute(method.BasicSetting);
        detection.SmoothingLevel.Value = "strong";
        detection.MinimumAmplitude.Value = "1000";
        Assert.AreEqual("Peak detection", Named(), "Now what is wrong is not on this page.");
    });

    /// <summary>Another kind of measurement is a new method: the page starts from the defaults of that kind.</summary>
    [TestMethod]
    public void AnotherMeasurementGivesAnotherPage() => OnMethodPages(TargetOmics.Metabolomics, wizard => {
        var before = wizard.MethodSettingViewModel.Value!.BasicSetting!;
        before.Instrument!.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;

        var measurement = wizard.DatasetSettingViewModel.Value!.SettingViewModels.OfType<DatasetParameterSettingViewModel>().Single();
        wizard.ShowPageCommand.Execute(measurement);
        measurement.SeparationChromatography.Value = false;
        measurement.DirectInfution.Value = true;
        Assert.IsFalse(before.IsEnabled.Value, "The settings of the old choice cannot be changed any more.");
        wizard.ContinueCommand.Execute();

        var after = wizard.MethodSettingViewModel.Value!.BasicSetting!;
        Assert.AreSame(after, wizard.SelectedSettingViewModel.Value);
        Assert.AreEqual("DI-MS (direct infusion), metabolites", after.KindOfData);
        Assert.AreSame(InstrumentTolerance.NotChosen, after.Instrument!.Instrument.Value);
        Assert.AreEqual(new MsdialLcmsParameter().CentroidMs1Tolerance.ToString(), after.DataCollection!.Ms1Tolerance.Value);
    });

    private static void OnMethodPages(TargetOmics omics, Action<ProcessSettingViewModel> check) {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
        try {
            var files = new[] { "sample.mzML", "second_sample.mzML" }.Select(name => Path.Combine(folder, name)).ToArray();
            Array.ForEach(files, file => File.WriteAllText(file, string.Empty));

            var project = new ProjectSettingModel(_ => Task.CompletedTask, new MessageBroker());
            using var wizard = new ProcessSettingViewModel(project);
            project.ProjectParameterSettingModel.ProjectFolderPath = folder;
            Assert.AreEqual(0, wizard.PagesToCorrect.Value.Length);
            wizard.ContinueCommand.Execute();
            project.DatasetSettingModel!.DatasetFileSettingModel.SetFiles(files);
            wizard.ContinueCommand.Execute();
            project.DatasetSettingModel.DatasetParameterSettingModel.TargetOmics = omics;
            Assert.IsNull(wizard.MethodSettingViewModel.Value);
            wizard.ContinueCommand.Execute();
            check(wizard);
        }
        finally {
            Directory.Delete(folder, recursive: true);
        }
    }
}
