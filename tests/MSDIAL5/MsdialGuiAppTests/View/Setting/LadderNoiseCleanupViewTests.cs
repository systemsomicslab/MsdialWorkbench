using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.Common.Enum;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Setting.Tests;

[TestClass]
public class LadderNoiseCleanupViewTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void EveryNumberIsShownAndEditableWithItsSwitchOnly() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
            using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All, supportsPeakCleanup: true), Observable.Return(true));
            var view = new PeakDetectionSettingView { DataContext = viewModel };
            var window = new Window { Content = view, Width = 1000, Height = 900, Title = "Ladder noise cleanup control test" };
            void Update() {
                view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                window.UpdateLayout();
            }
            try {
                window.Show();
                window.UpdateLayout();
                Descendants(view).OfType<Expander>().Single().IsExpanded = true;
                Update();
                T Find<T>(string id) where T : FrameworkElement => Descendants(view).OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);
                var numbers = new[] {
                    ("TextBox_LadderNoiseMinRippleRatio", "2.5"), ("TextBox_LadderNoiseMaxProminence", "30"), ("TextBox_LadderNoiseRippleWindow", "120"),
                    ("TextBox_LadderNoiseMinRipples", "5"), ("TextBox_RegularLadderMinPeaks", "9"), ("TextBox_RegularLadderMaxSpacingVariation", "10"),
                }.Select(item => (Box: Find<TextBox>(item.Item1), Default: item.Item2)).ToArray();
                foreach (var (box, text) in numbers) {
                    Assert.AreEqual(text, box.Text, AutomationProperties.GetAutomationId(box));
                    Assert.IsFalse(box.IsEnabled);
                }
                var ladder = Find<CheckBox>("CheckBox_RemoveLadderNoise");
                // Every number of both cleanups says what it does to the result, its default and its range.
                var group = Descendants(view).OfType<GroupBox>().Single(box => Equals(box.Header, "Peak cleanup"));
                var tips = Descendants(group).OfType<LabeledContent>().Where(item => item.Content is TextBox).Select(item => (string)item.ToolTip).ToArray();
                Assert.AreEqual(12, tips.Length);
                foreach (var tip in tips) {
                    StringAssert.Matches(tip, new Regex(@"removes (more|less)\. Default: [\d.]+, range: [\d.]+ to [\d.]+$"));
                }
                foreach (var toggle in new[] { ladder, Find<CheckBox>("CheckBox_RemoveTailingPeakArtifacts") }) {
                    StringAssert.Contains((string)toggle.ToolTip, RemovedPeakWriter.FileSuffix);
                }
                var regular = Find<CheckBox>("CheckBox_RemoveRegularLadders");
                ladder.IsChecked = true;
                Update();
                Assert.IsTrue(model.RemoveLadderNoise);
                Assert.IsTrue(numbers.All(number => number.Box.IsEnabled));
                regular.IsChecked = false;
                Update();
                Assert.AreEqual(false, model.RemoveRegularLadders);
                CollectionAssert.AreEqual(new[] { true, true, true, true, false, false }, numbers.Select(number => number.Box.IsEnabled).ToArray());
            }
            finally {
                window.Close();
            }
        });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root) {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) {
                yield return descendant;
            }
        }
    }
}
