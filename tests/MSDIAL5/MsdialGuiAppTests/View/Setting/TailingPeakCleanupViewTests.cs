using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.Common.Enum;
using CompMs.Common.Algorithm.PeakPick;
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
            using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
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
                var strength = Descendants(view).OfType<ComboBox>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "ComboBox_TailingPeakCleanupStrength");
                var strengthPeer = new ComboBoxAutomationPeer(strength);
                ((IExpandCollapseProvider)strengthPeer.GetPattern(PatternInterface.ExpandCollapse)).Expand();
                window.UpdateLayout();
                var strongPeer = new ListBoxItemAutomationPeer(strength.Items[2], strengthPeer);
                ((ISelectionItemProvider)strongPeer.GetPattern(PatternInterface.SelectionItem)).Select();
                model.Commit();
                Assert.AreEqual(TailingPeakCleanupStrength.Strong, parameter.TailingPeakCleanupStrength);
                toggle.Toggle();
                model.Commit();
                Assert.IsFalse(parameter.RemoveTailingPeakArtifacts);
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
