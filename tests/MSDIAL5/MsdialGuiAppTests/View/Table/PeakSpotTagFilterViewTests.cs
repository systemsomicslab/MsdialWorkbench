using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Lcms;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Table;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.View.Lcms;
using CompMs.App.Msdial.ViewModel.Lcms;
using CompMs.App.Msdial.ViewModel.Search;
using CompMs.App.Msdial.ViewModel.Service;
using CompMs.App.Msdial.ViewModel.Table;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.Table.Tests;

[TestClass]
public sealed class PeakSpotTagFilterViewTests {
    [TestMethod]
    public void AnalysisTagControlsStartExpandedAndFilterByRenamableTags() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var registry = new PeakSpotTagRegistry();
            var review = registry.Create("Review again", "?");
            var rtPass = PeakSpotTag.LIPID_RT_CHECK_PASSED;
            var confirmed = PeakSpotTag.CONFIRMED;
            var peaks = new ObservableCollection<ChromatogramPeakFeatureModel> {
                Peak(0, "keep manual", review.Tag),
                Peak(1, "keep RT", rtPass),
                Peak(2, "keep reviewed", rtPass, confirmed),
                Peak(3, "keep untagged"),
                Peak(4, "skip other", review.Tag),
            };
            const FilterEnableStatus status = FilterEnableStatus.Metabolite | FilterEnableStatus.Amplitude;
            using var filtering = new PeakSpotFiltering<ChromatogramPeakFeatureModel>(status);
            using var manager = new FilterRegistrationManager<ChromatogramPeakFeatureModel>(peaks, filtering);
            manager.AttachFilter(peaks, new PeakFilterModel(DisplayFilter.All), new Evaluator(), status);
            using var navigator = new PeakSpotNavigatorViewModel(manager.PeakSpotNavigatorModel);
            using var target = new ReactivePropertySlim<ChromatogramPeakFeatureModel?>();
            var undo = new UndoManager();
            using var undoViewModel = new UndoManagerViewModel(undo);
            using var model = new LcmsAnalysisPeakTableModel(peaks, target, manager.PeakSpotNavigatorModel, TargetOmics.Lipidomics, undo) {
                CurationTags = registry,
            };
            using var table = new LcmsAnalysisPeakTableViewModel(model, Observable.Return<EicLoader?>(null), navigator, NeverCommand.Instance, undoViewModel);
            var view = new LcmsAnalysisPeakTableView { DataContext = table };
            Layout(view);

            var expander = Descendants(view).OfType<Expander>().Single(e => Equals(e.Header, "Tag filter"));
            Assert.IsTrue(expander.IsExpanded);
            Assert.IsTrue(Descendants(expander).OfType<CurationTagEditorView>().Any());
            Assert.IsTrue(Descendants(expander).OfType<CurationTagLayoutView>().Any());
            var tagActions = Descendants(expander).OfType<Button>().ToArray();
            Assert.IsTrue(tagActions.Any(button => button.Command == table.MarkAllAsConfirmedCommand));
            Assert.IsTrue(tagActions.Any(button => button.Command == table.MarkAllAsUnconfirmedCommand));
            CollectionAssert.AreEqual(
                table.CurationTagLayout.OrderedDefinitions.Select(tag => $"Include {tag.Label}").ToArray(),
                IncludeControls(view).Select(AutomationProperties.GetName).ToArray());

            navigator.KeywordFilterViewModels.Single().Keywords.Value = "keep";
            Toggle(view, "Include Review again");
            Toggle(view, "Include Lipid RT check passed");
            Toggle(view, "Exclude Confirmed");
            AssertRows(view, 0, 1);

            registry.UpdateDisplay(review.Id, "Inspect again", "I");
            Layout(view);
            Assert.IsTrue(FindControl<ToggleButton>(view, "Include Inspect again").IsChecked == true);
            AssertRows(view, 0, 1);

            Toggle(view, "Include Inspect again");
            AssertRows(view, 1);

            Toggle(view, "Include Inspect again");
            Toggle(view, "Exclude Inspect again");
            Assert.IsFalse(FindControl<ToggleButton>(view, "Include Inspect again").IsChecked == true);
            Assert.IsTrue(FindControl<ToggleButton>(view, "Exclude Inspect again").IsChecked == true);
            AssertRows(view, 1);

            var clear = FindControl<Button>(view, "Clear tag filters");
            ((IInvokeProvider)new ButtonAutomationPeer(clear).GetPattern(PatternInterface.Invoke)).Invoke();
            AssertRows(view, 0, 1, 2, 3);
            Assert.AreEqual("keep", navigator.KeywordFilterViewModels.Single().Keywords.Value);
        });
    }

    [TestMethod]
    public void ReorderingFiltersKeepsTheActiveTagCondition() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var tags = new PeakSpotTagRegistry();
            var review = tags.Create("Revisit", "R");
            using var layout = new CurationTagLayout(tags, new CurationTagPresentationPreferences());
            var builder = new PeakSpotTagSearchQueryBuilderModel();
            using var filter = new PeakSpotTagFilterViewModel(layout.OrderedDefinitions, builder);
            var view = new PeakSpotTagFilterView {
                DataContext = new {
                    TagFilter = filter,
                    MarkAllAsConfirmedCommand = NeverCommand.Instance,
                    MarkAllAsUnconfirmedCommand = NeverCommand.Instance,
                },
            };
            Layout(view);

            var row = Peak(0, "Lipid", review.Tag);
            var untagged = Peak(1, "Lipid");
            Assert.AreEqual("Include Confirmed", AutomationProperties.GetName(IncludeControls(view).First()));
            Toggle(view, "Include Revisit");
            Assert.IsTrue(builder.Filter(row));
            Assert.IsFalse(builder.Filter(untagged));

            layout.Move(review.Id, -layout.OrderedDefinitions.IndexOf(review));
            Layout(view);
            var first = IncludeControls(view).First();
            Assert.AreEqual("Include Revisit", AutomationProperties.GetName(first));
            Assert.IsTrue(first.IsChecked == true);
            Assert.IsTrue(builder.Filter(row));
            Assert.IsFalse(builder.Filter(untagged));
        });
    }

    private static IEnumerable<ToggleButton> IncludeControls(DependencyObject root) {
        return Descendants(root).OfType<ToggleButton>()
            .Where(element => AutomationProperties.GetName(element).StartsWith("Include ", System.StringComparison.Ordinal));
    }

    private static ChromatogramPeakFeatureModel Peak(int id, string name, params PeakSpotTag[] tags) {
        var feature = new ChromatogramPeakFeature {
            MasterPeakID = id,
            Name = name,
        };
        feature.PeakFeature.Mass = 100d + id;
        feature.PeakFeature.ChromXsTop = new ChromXs(1d + id);
        foreach (var tag in tags) {
            feature.TagCollection.Select(tag);
        }
        return new ChromatogramPeakFeatureModel(feature);
    }

    private static void Toggle(FrameworkElement view, string name) {
        var control = FindControl<ToggleButton>(view, name);
        ((IToggleProvider)new ToggleButtonAutomationPeer(control).GetPattern(PatternInterface.Toggle)).Toggle();
        Layout(view);
    }

    private static void AssertRows(FrameworkElement view, params int[] ids) {
        Layout(view);
        var grid = Descendants(view).OfType<DataGrid>().Single();
        CollectionAssert.AreEqual(ids, grid.Items.OfType<ChromatogramPeakFeatureModel>().Select(peak => peak.MasterPeakID).ToArray());
    }

    private static T FindControl<T>(DependencyObject root, string name) where T : FrameworkElement {
        return Descendants(root).OfType<T>().Single(element => AutomationProperties.GetName(element) == name);
    }

    private static void Layout(FrameworkElement view) {
        var size = new Size(560, 400);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root) {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var element in Descendants(child)) {
                yield return element;
            }
        }
    }

    private sealed class Evaluator : IMatchResultEvaluator<ChromatogramPeakFeatureModel> {
        public List<ChromatogramPeakFeatureModel> FilterByThreshold(IEnumerable<ChromatogramPeakFeatureModel> results) => results.ToList();
        public bool IsAnnotationSuggested(ChromatogramPeakFeatureModel result) => false;
        public bool IsReferenceMatched(ChromatogramPeakFeatureModel result) => false;
        public List<ChromatogramPeakFeatureModel> SelectReferenceMatchResults(IEnumerable<ChromatogramPeakFeatureModel> results) => results.ToList();
        public ChromatogramPeakFeatureModel SelectTopHit(IEnumerable<ChromatogramPeakFeatureModel> results) => results.First();
    }
}
