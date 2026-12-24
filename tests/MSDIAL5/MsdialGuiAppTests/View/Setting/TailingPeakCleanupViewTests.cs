using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Setting.Tests;

[TestClass]
public class TailingPeakCleanupViewTests
{
    [TestMethod]
    [TestCategory("UI")]
    public void AnalystCanOptInAndBackOutUsingTheCheckbox() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var parameter = new PeakPickBaseParameter();
            var model = new PeakPickBaseParameterModel(parameter);
            using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All, supportsPeakCleanup: true), Observable.Return(true));
            var view = new PeakDetectionSettingView { DataContext = viewModel };
            var window = new Window { Content = view, Width = 1000, Height = 650, Title = "Peak tail cleanup control test" };
            try {
                window.Show();
                window.UpdateLayout();
                var advanced = Descendants(view).OfType<Expander>().Single();
                ((IExpandCollapseProvider)new ExpanderAutomationPeer(advanced).GetPattern(PatternInterface.ExpandCollapse)).Expand();
                window.UpdateLayout();
                var control = Descendants(view).OfType<CheckBox>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "CheckBox_RemoveTailingPeakArtifacts");
                Assert.AreEqual(false, control.IsChecked);
                var toggle = (IToggleProvider)new CheckBoxAutomationPeer(control).GetPattern(PatternInterface.Toggle);
                toggle.Toggle();
                Assert.IsTrue(viewModel.RemoveTailingPeakArtifacts.Value);
                model.Commit();
                Assert.IsTrue(parameter.RemoveTailingPeakArtifacts);
                Assert.IsFalse(((string)control.Content).Contains("experimental"));
                // As WPF opens the tool tip of a text; without wrapping it would be cut at the edge of the screen.
                var tip = new ToolTip { Content = control.ToolTip, PlacementTarget = control, IsOpen = true };
                view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                Assert.IsTrue(tip.ActualWidth is > 200 and < 520, $"{tip.ActualWidth} wide");
                Assert.IsTrue(tip.ActualHeight > 40, $"{tip.ActualHeight} high");
                tip.IsOpen = false;
                var preset = Descendants(view).OfType<ComboBox>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "ComboBox_TailingPeakCleanupPreset");
                CollectionAssert.AreEqual(new[] { "Conservative", "Balanced", "Strong", "Custom" },
                    preset.Items.Cast<object>().Select(item => item.ToString()).ToArray());
                preset.SelectedIndex = 2;
                // The text boxes hear of new numbers through the dispatcher.
                view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                var height = Descendants(view).OfType<TextBox>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "TextBox_TailingPeakMaxHeight");
                Assert.AreEqual("50", height.Text, "The preset fills in its numbers.");
                ((IValueProvider)new TextBoxAutomationPeer(height).GetPattern(PatternInterface.Value)).SetValue("35");
                height.GetBindingExpression(TextBox.TextProperty).UpdateSource();
                view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                Assert.AreEqual("Custom", preset.SelectedItem.ToString());
                model.Commit();
                Assert.AreEqual(35d, parameter.TailingPeakMaxHeightPercent);
                Assert.AreEqual(60d, parameter.TailingPeakMaxProminencePercent);
                toggle.Toggle();
                model.Commit();
                Assert.IsFalse(parameter.RemoveTailingPeakArtifacts);
            }
            finally {
                window.Close();
            }
        });
    }

    [TestMethod]
    [TestCategory("UI")]
    public void ModesWithoutPeakCleanupDoNotShowIt() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
            using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
            var view = new PeakDetectionSettingView { DataContext = viewModel };
            var window = new Window { Content = view, Width = 1000, Height = 650, Title = "Peak cleanup visibility test" };
            try {
                window.Show();
                window.UpdateLayout();
                Descendants(view).OfType<Expander>().Single().IsExpanded = true;
                window.UpdateLayout();
                Assert.IsTrue(Descendants(view).OfType<GroupBox>().Any(box => box.IsVisible));
                Assert.IsFalse(Descendants(view).OfType<GroupBox>().Any(box => box.IsVisible && Equals(box.Header, "Peak cleanup")));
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
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
