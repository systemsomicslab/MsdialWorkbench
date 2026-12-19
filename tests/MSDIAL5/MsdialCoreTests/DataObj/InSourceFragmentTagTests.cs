using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.MsdialCore.DataObj.Tests;

[TestClass]
public class InSourceFragmentTagTests
{
    private static readonly PeakSpotTag Tag = PeakSpotTag.SUSPECTED_IN_SOURCE_FRAGMENT;

    [TestMethod]
    public void AutomaticStatusCannotBeAppliedRemovedOrClaimedByPerson() {
        var tags = new PeakSpotTagCollection();
        tags.SelectByPerson(Tag);
        Assert.IsFalse(tags.IsSelected(Tag));
        tags.Select(Tag, "FoundInUpperMsMs");
        tags.SelectByPerson(Tag);
        tags.DeselectByPerson(Tag);
        Assert.IsTrue(tags.IsSelected(Tag));
        Assert.AreEqual("FoundInUpperMsMs", tags.GetSource(Tag));
        Assert.IsFalse(tags.IsSelected(PeakSpotTag.CONFIRMED));
    }

    [TestMethod]
    public void OnlyLowerEndpointSurvivesXmlAndWithdrawsOnReanalysis() {
        var low = new ChromatogramPeakFeature { PeakID = 9 };
        var high = new ChromatogramPeakFeature { PeakID = 2 };
        low.PeakFeature.Mass = 110;
        high.PeakFeature.Mass = 220;
        low.PeakCharacter.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = 2, Character = PeakLinkFeatureEnum.FoundInUpperMsMs });
        high.PeakCharacter.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = 9, Character = PeakLinkFeatureEnum.FoundInUpperMsMs });
        var peaks = new[] { high, low };
        low.TagCollection.Select(PeakSpotTag.CONFIRMED);
        InSourceFragmentTag.Refresh(peaks);
        Assert.IsTrue(Tag.IsAutomatic);
        Assert.IsFalse(high.TagCollection.IsSelected(Tag));
        var xml = PeakSpotTagXml.Create(peaks, p => p.PeakID, p => p.TagCollection);
        low.TagCollection.Deselect(Tag);
        PeakSpotTagXml.Apply(xml, peaks, p => p.PeakID, p => p.TagCollection);
        Assert.IsTrue(low.TagCollection.IsSelected(Tag));
        low.PeakCharacter.PeakLinks.Clear();
        InSourceFragmentTag.Refresh(peaks);
        Assert.IsFalse(low.TagCollection.IsSelected(Tag));
        Assert.IsTrue(low.TagCollection.IsSelected(PeakSpotTag.CONFIRMED));
    }

    [TestMethod]
    public void AlignmentRequiresHigherProductEvidenceAndPreservesForeignSource() {
        var low = new AlignmentSpotProperty { AlignmentID = 5, MassCenter = 120 };
        var high = new AlignmentSpotProperty { AlignmentID = 3, MassCenter = 240 };
        var spots = new[] { low, high };
        var link = new LinkedPeakFeature { LinkedPeakID = 3, Character = PeakLinkFeatureEnum.ChromSimilar };
        low.PeakCharacter.PeakLinks.Add(link);
        InSourceFragmentTag.Refresh(spots);
        Assert.IsFalse(low.TagCollection.IsSelected(Tag));
        link.Character = PeakLinkFeatureEnum.FoundInUpperMsMs;
        InSourceFragmentTag.Refresh(spots);
        Assert.IsTrue(low.TagCollection.IsSelected(Tag));
        high.MassCenter = low.MassCenter;
        high.TagCollection.Select(Tag, "Other");
        InSourceFragmentTag.Refresh(spots);
        Assert.IsFalse(low.TagCollection.IsSelected(Tag));
        Assert.AreEqual("Other", high.TagCollection.GetSource(Tag));
    }
}
