using CompMs.App.Msdial.Model.DataObj;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using System.Xml.Linq;

namespace CompMs.App.Msdial.Model.Table.Tests;

[TestClass]
public sealed class CurationTagLayoutTests {
    [TestMethod]
    public void AResultOnlyTagUsesItsSavedGlyphAndFallsBackToAWholeTextElement() {
        var raw = new AlignmentSpotProperty();
        PeakSpotTagXml.Apply(XElement.Parse("""
            <PeakSpotTags>
              <Definitions>
                <Tag><Id>1001</Id><Label>Needs reference</Label><Glyph>?</Glyph></Tag>
                <Tag><Id>1002</Id><Label>🧪 Sample</Label></Tag>
              </Definitions>
              <Peaks><Peak Id="0"><Tag>1001</Tag><Tag>1002</Tag></Peak></Peaks>
            </PeakSpotTags>
            """), new[] { raw }, _ => 0, spot => spot.TagCollection);
        using var row = new AlignmentSpotPropertyModel(raw);
        using var layout = new CurationTagLayout(new PeakSpotTagRegistry(), new CurationTagPresentationPreferences());

        Assert.AreEqual("?", layout.GetRow(row).VisibleTags.Single(tag => tag.Id == 1001).Glyph);
        Assert.AreEqual("🧪", layout.GetRow(row).PopupTags.Single(tag => tag.Id == 1002).Glyph);
    }

    [TestMethod]
    public void ProjectsSharingPreferencesExposeOnlyTheirEffectivePins() {
        var firstRegistry = new PeakSpotTagRegistry();
        var secondRegistry = new PeakSpotTagRegistry();
        var firstCustom = firstRegistry.Create("First project tag", "1");
        var secondCustom = secondRegistry.Create("Second project tag", "2");
        var preferences = new CurationTagPresentationPreferences();
        using var first = new CurationTagLayout(firstRegistry, preferences);
        using var second = new CurationTagLayout(secondRegistry, preferences);
        first.SetPinned(firstCustom.Id, true);
        second.SetPinned(secondCustom.Id, true);
        first.SetPinned(PeakSpotTag.LOW_QUALITY_SPECTRUM.Id, true);
        first.SetPinned(PeakSpotTag.MISANNOTATION.Id, true);

        var combinedRegistry = new PeakSpotTagRegistry(firstRegistry.Snapshot().Append(secondCustom));
        using var combined = new CurationTagLayout(combinedRegistry, preferences);
        using var peak = new ChromatogramPeakFeatureModel(new ChromatogramPeakFeature());
        CollectionAssert.AreEqual(combined.GetRow(peak).VisibleTags.Select(tag => tag.Id).ToArray(),
            combined.OrderedDefinitions.Where(tag => combined.IsPinned(tag.Id)).Select(tag => tag.Id).ToArray());

        var dormant = combined.OrderedDefinitions.Single(tag => tag.Id == firstCustom.Id && !combined.IsPinned(tag.Id)
            || tag.Id == secondCustom.Id && !combined.IsPinned(tag.Id));
        Assert.IsFalse(combined.CanPin(dormant.Id));
        combined.SetPinned(PeakSpotTag.CONFIRMED.Id, false);
        Assert.IsTrue(combined.IsPinned(dormant.Id));
        Assert.IsTrue(first.IsPinned(firstCustom.Id));
        Assert.IsTrue(second.IsPinned(secondCustom.Id));
    }

    [TestMethod]
    public void ConfirmedStaysFirstAndThePopupCountsOnlyHiddenAppliedTags() {
        var registry = new PeakSpotTagRegistry();
        var neutral = registry.Create("Needs standard", "S");
        using var layout = new CurationTagLayout(registry, new CurationTagPresentationPreferences());
        using var empty = new ChromatogramPeakFeatureModel(new ChromatogramPeakFeature());
        var row = new AlignmentSpotProperty();
        row.TagCollection.Select(PeakSpotTag.LOW_QUALITY_SPECTRUM);
        row.TagCollection.Select(PeakSpotTag.MISANNOTATION);
        row.TagCollection.Select(PeakSpotTag.COELUTION);
        row.TagCollection.Select(PeakSpotTag.LIPID_RT_CHECK_PASSED, "MsdialLipidRtCheck/1.0");
        row.TagCollection.Select(neutral.Tag);
        using var tagged = new AlignmentSpotPropertyModel(row);

        var first = layout.GetRow(empty);
        CollectionAssert.AreEqual(new[] { "Confirmed" }, first.VisibleTags.Select(t => t.Label).ToArray());
        Assert.AreEqual(0, first.HiddenAppliedCount);

        var second = layout.GetRow(tagged);
        CollectionAssert.AreEqual(new[] { "Confirmed", "Low quality spectrum", "Misannotation", "Coelution (mixed spectra)" },
            second.VisibleTags.Select(t => t.Label).ToArray());
        Assert.AreEqual(2, second.HiddenAppliedCount);
        Assert.IsTrue(second.PopupTags.Any(t => t.Id == neutral.Id));
        Assert.IsTrue(second.PopupTags.Any(t => t.Id == PeakSpotTag.LIPID_RT_CHECK_PASSED.Id));
        Assert.IsTrue(first.PopupTags.Any(t => t.Id == neutral.Id));
    }

    [TestMethod]
    public void PersonalOrderAndPinsFollowStableIdsAcrossRowsRenamesAndReopening() {
        string? saved = null;
        var registry = new PeakSpotTagRegistry();
        var custom = registry.Create("Needs standard", "S");
        var other = registry.Create("Recheck reference", "R");
        var preferences = new CurationTagPresentationPreferences(save: value => saved = value);
        using var analysisLayout = new CurationTagLayout(registry, preferences);
        using var alignmentLayout = new CurationTagLayout(registry, preferences);

        using var peak = new ChromatogramPeakFeatureModel(new ChromatogramPeakFeature());
        using var spot = new AlignmentSpotPropertyModel(new AlignmentSpotProperty());
        peak.SwitchPeakSpotTag(other.Tag);
        spot.SwitchPeakSpotTag(other.Tag);
        analysisLayout.SetPinned(custom.Id, true);
        analysisLayout.SetPinned(PeakSpotTag.LIPID_RT_CHECK_PASSED.Id, true);
        analysisLayout.Move(custom.Id, -5);
        alignmentLayout.Move(PeakSpotTag.LIPID_RT_CHECK_PASSED.Id, -7);

        registry.UpdateDisplay(custom.Id, "Standard requested", "A");
        string[] expected = ["Lipid RT check passed", "Standard requested", "Confirmed", "Recheck reference"];
        CollectionAssert.AreEqual(expected, analysisLayout.GetRow(peak).VisibleTags.Select(t => t.Label).ToArray());
        CollectionAssert.AreEqual(expected, alignmentLayout.GetRow(spot).VisibleTags.Select(t => t.Label).ToArray());
        Assert.AreEqual("A", analysisLayout.GetRow(peak).VisibleTags[1].Glyph);

        Assert.IsNotNull(saved);
        using var reopened = new CurationTagLayout(new PeakSpotTagRegistry(registry.Snapshot()), new CurationTagPresentationPreferences(saved));
        CollectionAssert.AreEqual(expected, reopened.GetRow(peak).VisibleTags.Select(t => t.Label).ToArray());
        CollectionAssert.AreEqual(new[] { "Standard requested", "Confirmed" },
            reopened.GetRow(peak).PopupTags.Take(2).Select(t => t.Label).ToArray());

        using var collaborator = new CurationTagLayout(registry, new CurationTagPresentationPreferences());
        CollectionAssert.AreEqual(new[] { "Confirmed", "Recheck reference" },
            collaborator.GetRow(peak).VisibleTags.Select(t => t.Label).ToArray());
    }
}
