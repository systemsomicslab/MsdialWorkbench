using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Dims;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.Model.Service;
using CompMs.Common.DataObj.Result;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Data;
using System.Windows.Threading;

namespace CompMs.App.Msdial.Model.Table.Tests;

[TestClass]
public sealed class ProjectCurationTagTests {
    [STATestMethod]
    public void AnActiveTagFilterFollowsTableEditsAndUndo() {
        var registry = new PeakSpotTagRegistry();
        var custom = registry.Create("Needs standard", "S").Tag;
        using var first = new AlignmentSpotPropertyModel(new AlignmentSpotProperty());
        using var second = new AlignmentSpotPropertyModel(new AlignmentSpotProperty());
        first.SwitchPeakSpotTag(custom);
        var rows = new ObservableCollection<AlignmentSpotPropertyModel> { first, second };
        using var selected = new ReactivePropertySlim<AlignmentSpotPropertyModel?>(first);
        using var undo = new UndoManager();
        using var table = new DimsAlignmentSpotTableModel(rows, selected, null!, null!, null!, null!, null!, undo) {
            CurationTags = registry,
        };
        using var filtering = new PeakSpotFiltering<AlignmentSpotPropertyModel>(FilterEnableStatus.Amplitude);
        filtering.TagSearchQueryBuilder.SetCondition(custom, PeakSpotTagFilterCondition.Include);
        filtering.TagSearchQueryBuilder.SetCondition(PeakSpotTag.CONFIRMED, PeakSpotTagFilterCondition.Exclude);
        var view = new ListCollectionView(rows);
        var evaluator = new FacadeMatchResultEvaluator().Contramap<AlignmentSpotPropertyModel, MsScanMatchResult>(spot => spot.ScanMatchResult);
        filtering.AttachFilter(view, new PeakFilterModel(DisplayFilter.All), evaluator, FilterEnableStatus.Amplitude);

        Assert.AreSame(first, view.Cast<AlignmentSpotPropertyModel>().Single());
        table.SwitchTag(custom);
        CompleteLiveFiltering();
        Assert.IsTrue(view.IsEmpty);
        table.SwitchTag(custom);
        CompleteLiveFiltering();
        Assert.AreSame(first, view.Cast<AlignmentSpotPropertyModel>().Single());

        table.MarkAllAsConfirmed(new[] { first });
        CompleteLiveFiltering();
        Assert.IsTrue(view.IsEmpty);
        undo.Undo();
        CompleteLiveFiltering();
        Assert.AreSame(first, view.Cast<AlignmentSpotPropertyModel>().Single());
    }

    private static void CompleteLiveFiltering() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    [TestMethod]
    public void BothTablesApplyAProjectTagAndKeepItWhenTheLabelChanges() {
        var registry = new PeakSpotTagRegistry();
        using var peak = new ChromatogramPeakFeatureModel(new ChromatogramPeakFeature());
        using var spot = new AlignmentSpotPropertyModel(new AlignmentSpotProperty());
        using var selectedPeak = new ReactivePropertySlim<ChromatogramPeakFeatureModel?>(peak);
        using var selectedSpot = new ReactivePropertySlim<AlignmentSpotPropertyModel?>(spot);
        var undo = new UndoManager();
        using var analysis = new DimsAnalysisPeakTableModel([peak], selectedPeak, null!, undo) {
            CurationTags = registry,
        };
        using var alignment = new DimsAlignmentSpotTableModel([spot], selectedSpot, null!, null!, null!, null!, null!, undo) {
            CurationTags = registry,
        };

        var custom = analysis.CurationTags.Create("Needs standard", "S");
        analysis.SwitchTag(custom.Tag);
        var sameTag = alignment.CurationTags.Find(custom.Id)!;
        alignment.SwitchTag(sameTag.Tag);

        Assert.AreEqual(custom.Id, peak.SelectedTags.Single().Id);
        Assert.AreEqual(custom.Id, spot.SelectedTags.Single().Id);

        alignment.CurationTags.UpdateDisplay(custom.Id, "Standard requested", "R");
        var renamed = analysis.CurationTags.Find(custom.Id)!;
        analysis.SwitchTag(renamed.Tag);

        Assert.AreEqual("Standard requested", renamed.Label);
        Assert.IsFalse(peak.SelectedTags.Any());
        Assert.AreEqual(custom.Id, spot.SelectedTags.Single().Id);
    }
}
