using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.View.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>
/// The two steps of the ladder noise cleanup, whose switches are on two pages: what one does to the other, what a file or a
/// project loaded into them does, and what the pages say will run.
/// </summary>
[TestClass]
public class LadderNoiseStepsTests
{
    [TestMethod]
    public void TheFirstSwitchSetsBothAndTheSecondOneOnlyItself() {
        var (model, first, second) = Create();
        first.RemoveLadderNoise = true;
        Assert.IsTrue(second.RemoveLadderNoise);
        second.RemoveLadderNoise = false;
        Assert.IsTrue(first.RemoveLadderNoise, "The second step is switched off by itself.");
        first.RemoveLadderNoise = false;
        first.RemoveLadderNoise = true;
        Assert.IsTrue(second.RemoveLadderNoise);
        first.RemoveLadderNoise = false;
        Assert.IsFalse(second.RemoveLadderNoise);
        second.RemoveLadderNoise = true;
        Assert.IsFalse(first.RemoveLadderNoise, "The second step runs without the first.");
        Assert.IsFalse(model.Storage.Parameter.AlignmentBaseParam.RemoveLadderNoise, "Editing is buffered.");
    }

    [DataTestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void AProjectOpensWithTheTwoAsTheyWereSaved(bool savedFirst, bool savedSecond) {
        var (_, first, second) = Create(savedFirst, savedSecond);
        Assert.AreEqual((savedFirst, savedSecond), (first.RemoveLadderNoise, second.RemoveLadderNoise));
        Assert.AreEqual(2, second.LadderNoiseMaxFiles, "The number of a saved project stays when the default changes.");
    }

    [DataTestMethod]
    [DataRow(false, "Remove ladder noise: True", true, false)]
    [DataRow(true, "Remove ladder noise: False", false, true)]
    [DataRow(false, "Remove ladder noise at alignment: True", false, true)]
    [DataRow(false, "Remove ladder noise: True\nRemove ladder noise at alignment: False", true, false)]
    [DataRow(false, "Remove ladder noise at alignment: False\nRemove ladder noise: True", true, false)]
    [DataRow(false, "Remove ladder noise: True\nRemove ladder noise at alignment: True", true, true)]
    public void AMethodFileSetsWhatItHasAsInTheConsole(bool before, string lines, bool expectedFirst, bool expectedSecond) {
        var (model, first, second) = Create(before, before);
        WithFile(".txt", path => {
            File.WriteAllText(path, lines + "\n");
            model.LoadParameterFile(path);
        });
        Assert.AreEqual((expectedFirst, expectedSecond), (first.RemoveLadderNoise, second.RemoveLadderNoise));

        first.RemoveLadderNoise = !first.RemoveLadderNoise;
        Assert.AreEqual(first.RemoveLadderNoise, second.RemoveLadderNoise, "The switch sets both again after the file is read.");
    }

    [DataTestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void ASavedParameterFileSetsBothAsItHasThem(bool savedFirst, bool savedSecond) {
        var (model, first, second) = Create(!savedFirst, !savedSecond);
        WithFile(".mdparameter", path => {
            using (var stream = File.Create(path)) {
                new MsdialLcmsDataStorage { MsdialLcmsParameter = Parameter(savedFirst, savedSecond) }.SaveParameterAsync(stream).GetAwaiter().GetResult();
            }
            model.LoadParameterFile(path);
        });
        Assert.AreEqual((savedFirst, savedSecond), (first.RemoveLadderNoise, second.RemoveLadderNoise));
    }

    [TestMethod]
    public void AFileThatCannotBeReadLeavesTheSwitchesLinked() {
        var (model, first, second) = Create();
        model.LoadParameterFile(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".txt"));
        first.RemoveLadderNoise = true;
        Assert.IsTrue(second.RemoveLadderNoise);
    }

    [TestMethod]
    public void WithoutAnAlignmentTheSecondStepIsKeptForALaterOne() {
        var (model, first, second) = Create();
        first.RemoveLadderNoise = true;
        second.LadderNoiseMinRows = 15;
        second.ShouldRunAlignment = false;
        Assert.IsTrue(second.TryCommit());
        var saved = model.Storage.Parameter.AlignmentBaseParam;
        Assert.AreEqual((true, 2, 15), (saved.RemoveLadderNoise, saved.LadderNoiseMaxFiles, saved.LadderNoiseMinRows));
        Assert.IsFalse(model.Storage.Parameter.ProcessOption.HasFlag(ProcessOption.Alignment));
    }

    [DataTestMethod]
    [DataRow(false, false, 4, true, "", "The first step, 'Remove ladder noise' on the Peak detection page, is off.")]
    [DataRow(true, true, 4, true, "Both steps will run.", "Both steps will run.")]
    [DataRow(true, false, 4, true, "Only this step will run.", "Only the first step will run.")]
    [DataRow(false, true, 4, true, "Only the second step will run.", "Only this step will run.")]
    [DataRow(true, true, 3, true, "Only this step will run. The second step needs an alignment of 4 files or more.", "Only the first step will run. The second step needs an alignment of 4 files or more.")]
    [DataRow(true, true, 4, false, "Only this step will run. The second step needs an alignment", "Only the first step will run. The second step needs an alignment")]
    public void BothPagesSayWhatWillRun(bool isFirstOn, bool isSecondOn, int files, bool aligns, string onPeakPage, string onAlignmentPage) {
        var (model, first, second) = Create(files: files);
        using var viewModel = new MethodSettingViewModel(model, Observable.Return(true));
        first.RemoveLadderNoise = isFirstOn;
        second.RemoveLadderNoise = isSecondOn;
        second.ShouldRunAlignment = aligns;
        var (peakPage, alignmentPage) = Pages(viewModel);
        StringAssert.StartsWith(peakPage.LadderNoiseHint.Value, onPeakPage);
        StringAssert.Contains(peakPage.LadderNoiseHint.Value, "This switch sets both steps of the cleanup.");
        StringAssert.StartsWith(alignmentPage.LadderNoiseHint.Value, onAlignmentPage);
        StringAssert.Contains(alignmentPage.LadderNoiseHint.Value, "Switching it switches this step too.");
    }

    [DataTestMethod]
    [DataRow(ProcessOption.Alignment)]
    [DataRow(ProcessOption.IdentificationPlusAlignment)]
    public void WhenOnlyTheAlignmentIsRepeatedThePagesTellHowThePeakListsWereMade(ProcessOption option) {
        var (model, first, second) = Create(savedFirst: true, option: option);
        using var viewModel = new MethodSettingViewModel(model, Observable.Return(true));
        var (peakPage, alignmentPage) = Pages(viewModel);
        Assert.IsTrue(peakPage.IsReadOnly);
        StringAssert.StartsWith(peakPage.LadderNoiseHint.Value, "The peak lists were made with this step on. The second step will not run.");
        Assert.AreEqual("This step will not run. The peak lists were made with the first step on ('Remove ladder noise' on the Peak detection page).", alignmentPage.LadderNoiseHint.Value);
        alignmentPage.RemoveLadderNoise.Value = true;
        StringAssert.Contains(peakPage.LadderNoiseHint.Value, "The second step will run.");
        StringAssert.StartsWith(alignmentPage.LadderNoiseHint.Value, "This step will run.");
        Assert.IsTrue(first.RemoveLadderNoise);
        Assert.IsTrue(second.TryCommit());
        Assert.IsTrue(model.Storage.Parameter.AlignmentBaseParam.RemoveLadderNoise);

        first.RemoveLadderNoise = false;
        Assert.IsTrue(second.RemoveLadderNoise, "A step that cannot run does not switch the other.");
    }

    [TestMethod]
    public void TheAlignmentPageOpensAtTheSecondStepWhenTheFirstSwitchSetIt() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var (model, first, _) = Create();
            using var viewModel = new MethodSettingViewModel(model, Observable.Return(true));
            var (peakPage, alignmentPage) = Pages(viewModel);
            Assert.IsFalse(IsAdvancedOpen(alignmentPage));
            first.RemoveLadderNoise = true;
            Assert.IsTrue(IsAdvancedOpen(alignmentPage));

            Assert.AreEqual(alignmentPage.LadderNoiseHint.Value, HintOf(new AlignmentParameterSettingView { DataContext = alignmentPage, }, "TextBlock_AlignmentLadderNoiseHint"));
            Assert.AreEqual(peakPage.LadderNoiseHint.Value, HintOf(new PeakDetectionSettingView { DataContext = peakPage, }, "TextBlock_LadderNoiseHint"));
        });
        TestApplication.WaitForBackgroundWork();
    }

    [DataTestMethod]
    [DataRow(".txt")]
    [DataRow(".mdparameter")]
    public void AFileLoadedWhileTheAlignmentPageIsShownOpensItAtTheSecondStep(string extension) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var (model, _, second) = Create();
            using var viewModel = new MethodSettingViewModel(model, Observable.Return(true));
            var view = new AlignmentParameterSettingView { DataContext = Pages(viewModel).Item2, };
            var panel = Find<Expander>(view, "Expander_AlignmentAdvanced");
            void Load(bool isSecondOn) => WithFile(extension, path => {
                if (extension == ".txt") {
                    File.WriteAllText(path, $"Remove ladder noise at alignment: {isSecondOn}\n");
                }
                else {
                    using var stream = File.Create(path);
                    new MsdialLcmsDataStorage { MsdialLcmsParameter = Parameter(false, isSecondOn) }.SaveParameterAsync(stream).GetAwaiter().GetResult();
                }
                model.LoadParameterFile(path);
            });
            Load(false);
            Assert.IsFalse(panel.IsExpanded);
            Load(true);
            Assert.IsTrue(second.RemoveLadderNoise);
            Assert.IsTrue(panel.IsExpanded);
            Load(false);
            Assert.IsTrue(panel.IsExpanded, "Only the person closes it.");
            panel.IsExpanded = false;
            Load(true);
            Assert.IsTrue(panel.IsExpanded);
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static bool IsAdvancedOpen(AlignmentParameterSettingViewModel page) =>
        Find<Expander>(new AlignmentParameterSettingView { DataContext = page, }, "Expander_AlignmentAdvanced").IsExpanded;

    private static string HintOf(FrameworkElement view, string id) => Find<TextBlock>(view, id).Text;

    private static T Find<T>(FrameworkElement view, string id) where T : DependencyObject {
        view.Measure(new Size(800, 2000));
        view.Arrange(new Rect(0, 0, 800, 2000));
        view.UpdateLayout();
        return Descendants(view).OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static (PeakDetectionSettingViewModel, AlignmentParameterSettingViewModel) Pages(MethodSettingViewModel viewModel) =>
        (viewModel.SettingViewModels.OfType<PeakDetectionSettingViewModel>().Single(), viewModel.SettingViewModels.OfType<AlignmentParameterSettingViewModel>().Single());

    private static (MethodSettingModel Model, PeakPickBaseParameterModel First, AlignmentParameterSettingModel Second) Create(
        bool savedFirst = false, bool savedSecond = false, int files = 4, ProcessOption option = ProcessOption.All) {
        var beans = Enumerable.Range(0, files).Select(i => new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = $"file{i}" }).ToList();
        var parameter = Parameter(savedFirst, savedSecond);
        var model = new MethodSettingModel(option,
            new AnalysisFileBeanModelCollection(beans),
            new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), beans),
            new MsdialLcmsDataStorage { AnalysisFiles = beans, MsdialLcmsParameter = parameter }, (_, _, _) => Task.CompletedTask,
            new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), new MessageBroker());
        return (model, ((PeakDetectionSettingModel)model.PeakDetectionSettingModel!).PeakPickSettingModel, (AlignmentParameterSettingModel)model.AlignmentParameterSettingModel!);
    }

    private static MsdialLcmsParameter Parameter(bool first, bool second) {
        var parameter = new MsdialLcmsParameter();
        parameter.ProjectParam.ProjectFolderPath = Path.GetTempPath();
        parameter.PeakPickBaseParam.RemoveLadderNoise = first;
        parameter.AlignmentBaseParam.RemoveLadderNoise = second;
        parameter.AlignmentBaseParam.LadderNoiseMaxFiles = 2;
        return parameter;
    }

    private static void WithFile(string extension, Action<string> use) {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + extension);
        try {
            use(path);
        }
        finally {
            File.Delete(path);
        }
    }
}
