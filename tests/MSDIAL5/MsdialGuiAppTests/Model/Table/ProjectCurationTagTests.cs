using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Dims;
using CompMs.App.Msdial.Model.Service;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using System.Linq;

namespace CompMs.App.Msdial.Model.Table.Tests;

[TestClass]
public sealed class ProjectCurationTagTests {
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
