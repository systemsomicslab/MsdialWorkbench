using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.Common.Enum;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Setting.Tests;

[TestClass]
public class DataCollectionSettingViewTests
{
    private const string AccumulatedRangeLabel = "Accumulation retention time range:";

    /// <summary>The range of frames whose sum is the mobility trace of a peak, which only LC-IM-MS uses.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void TheAccumulatedRetentionTimeRangeIsShownAndStoredInLcImMs() {
        var parameter = new MsdialLcImMsParameter();
        OnPage(parameter, (page, model) => {
            var row = Rows(page).Single(item => Equals(item.PrependLabel, AccumulatedRangeLabel));
            Assert.IsTrue(row.IsVisible);
            var box = (TextBox)row.Content;
            Assert.AreEqual("0.2", box.Text);

            box.Text = "0.4";
            box.GetBindingExpression(TextBox.TextProperty).UpdateSource();
            Assert.IsTrue(model.TryCommit());
        });
        Assert.AreEqual(0.4f, parameter.AccumulatedRtRange);
    }

    [TestMethod]
    [TestCategory("UI")]
    public void TheAccumulatedRetentionTimeRangeIsNotShownInOtherModes() {
        foreach (var parameter in new ParameterBase[] { new MsdialLcmsParameter(), new MsdialImmsParameter(), }) {
            OnPage(parameter, (page, _) => {
                Assert.IsTrue(Rows(page).Any(item => Equals(item.PrependLabel, "MS1 mass range begin:") && item.IsVisible), "the range boxes are shown");
                Assert.IsFalse(Rows(page).Any(item => Equals(item.PrependLabel, AccumulatedRangeLabel) && item.IsVisible));
            });
        }
    }

    private static void OnPage(ParameterBase parameter, Action<DataCollectionSettingView, DataCollectionSettingModel> use) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var model = new DataCollectionSettingModel(parameter, new PeakPickBaseParameterModel(parameter.PeakPickBaseParam), new AnalysisFileBean[0], ProcessOption.All);
            using var viewModel = new DataCollectionSettingViewModel(model, Observable.Return(true));
            var page = new DataCollectionSettingView { DataContext = viewModel };
            var window = new Window { Content = page, Width = 1000, Height = 900, Title = "Data collection page test" };
            try {
                window.Show();
                window.UpdateLayout();
                Descendants(page).OfType<Expander>().Single().IsExpanded = true;
                page.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                window.UpdateLayout();
                use(page, model);
            }
            finally {
                window.Close();
            }
        });
    }

    private static IEnumerable<LabeledContent> Rows(DependencyObject page) => Descendants(page).OfType<LabeledContent>();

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
