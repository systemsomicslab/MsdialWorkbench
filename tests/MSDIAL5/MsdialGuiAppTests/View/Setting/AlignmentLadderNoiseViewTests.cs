using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.Setting.Tests;

[TestClass]
public class AlignmentLadderNoiseViewTests
{
    [TestMethod]
    public void TheAlignmentSettingsPageHasTheLadderNoiseCleanup() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var parameter = new MsdialLcmsParameter();
            var files = Enumerable.Range(0, 3).Select(i => new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = $"file{i}" }).ToList();
            var alignments = new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files);
            var model = new AlignmentParameterSettingModel(parameter, DateTime.Now, files, alignments, ProcessOption.All);
            using var vm = new AlignmentParameterSettingViewModel(model, Observable.Return(true));
            var view = new AlignmentParameterSettingView { DataContext = vm, };
            void Update() {
                view.Measure(new Size(800, 2000));
                view.Arrange(new Rect(0, 0, 800, 2000));
                view.UpdateLayout();
            }
            Update();
            foreach (var expander in Descendants(view).OfType<Expander>().Distinct().ToArray()) {
                expander.IsExpanded = true;
            }
            Update();
            T Find<T>(string id) where T : FrameworkElement => Descendants(view).OfType<T>().Distinct().Single(item => AutomationProperties.GetAutomationId(item) == id);
            var numbers = new[] { ("TextBox_AlignmentLadderNoiseMaxRise", "40"), ("TextBox_AlignmentLadderNoiseMaxFiles", "1"), ("TextBox_AlignmentLadderNoiseMinRows", "10"), };
            foreach (var (id, text) in numbers) {
                Assert.AreEqual(text, Find<TextBox>(id).Text);
                Assert.IsFalse(Find<TextBox>(id).IsEnabled);
                Assert.AreEqual(HorizontalAlignment.Right, Find<TextBox>(id).HorizontalContentAlignment, "as the other numbers of the page");
            }
            var toggle = Find<CheckBox>("CheckBox_AlignmentRemoveLadderNoise");
            Assert.AreEqual(false, toggle.IsChecked);
            StringAssert.Contains((string)toggle.ToolTip, RemovedLadderNoiseRowWriter.FileSuffix);
            toggle.IsChecked = true;
            Assert.IsTrue(numbers.All(number => Find<TextBox>(number.Item1).IsEnabled));

            foreach (var (number, wrong, right) in new[] { (vm.LadderNoiseMaxRise, "81", "32.5"), (vm.LadderNoiseMaxFiles, "0", "3"), (vm.LadderNoiseMinRows, "99999999999", "15"), }) {
                number.Value = wrong;
                Assert.IsTrue(vm.ObserveHasErrors.Value, wrong);
                vm.RemoveLadderNoise.Value = false;
                Assert.IsFalse(vm.ObserveHasErrors.Value, "a number that is not used does not stop the run");
                vm.RemoveLadderNoise.Value = true;
                number.Value = right;
                Assert.IsFalse(vm.ObserveHasErrors.Value, right);
            }
            Assert.IsTrue(model.TryCommit());
            var options = parameter.AlignmentBaseParam.GetLadderNoiseRowCleanupOptions();
            Assert.IsTrue(parameter.AlignmentBaseParam.RemoveLadderNoise);
            Assert.AreEqual((32.5, 3, 15), (options.MaxRisePercent, options.MaxFiles, options.MinRows));
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root) {
        var children = LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().ToList();
        if (root is Visual) {
            children.AddRange(Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root)).Select(i => VisualTreeHelper.GetChild(root, i)));
        }
        return children.Distinct().SelectMany(child => new[] { child }.Concat(Descendants(child)));
    }
}
