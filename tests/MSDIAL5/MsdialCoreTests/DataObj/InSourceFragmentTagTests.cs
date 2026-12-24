using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.DataObj.Tests;

[TestClass]
public class InSourceFragmentTagTests
{
    private const InSourceFragmentEvidence Likely = InSourceFragmentEvidence.Likely;
    private const InSourceFragmentEvidence Unlikely = InSourceFragmentEvidence.Unlikely;
    private const InSourceFragmentEvidence MolecularIon = InSourceFragmentEvidence.MolecularIon;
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
        low.PeakCharacter.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = 2, Character = PeakLinkFeatureEnum.FoundInUpperMsMs, InSourceFragment = Likely });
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
    [DataRow(false, new[] { InSourceFragmentEvidence.NotEvaluated })]
    [DataRow(false, new[] { Unlikely })]
    [DataRow(false, new[] { MolecularIon })]
    [DataRow(true, new[] { Unlikely, Likely, MolecularIon })]
    public void PeakIsTaggedWhenOneLinkIsLikely(bool expected, InSourceFragmentEvidence[] links) {
        var peak = new ChromatogramPeakFeature();
        peak.PeakCharacter.PeakLinks.AddRange(links.Select((evidence, i) => new LinkedPeakFeature { LinkedPeakID = i + 1, Character = PeakLinkFeatureEnum.FoundInUpperMsMs, InSourceFragment = evidence }));
        InSourceFragmentTag.Refresh(new[] { peak });
        Assert.AreEqual(expected, peak.TagCollection.IsSelected(Tag));
    }

    [TestMethod]
    public void TagOfFirstRuleIsReplacedAndOthersAreKept() {
        var peaks = Enumerable.Range(0, 5).Select(i => new ChromatogramPeakFeature { PeakID = i }).ToArray();
        foreach (var peak in peaks.Take(2)) {
            peak.PeakCharacter.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = 9, Character = PeakLinkFeatureEnum.FoundInUpperMsMs, InSourceFragment = Likely });
        }
        peaks[0].TagCollection.Select(Tag, InSourceFragmentTag.FirstSource);
        peaks[1].TagCollection.Suppress(Tag);
        peaks[2].TagCollection.Select(Tag, InSourceFragmentTag.FirstSource);
        peaks[3].TagCollection.Select(Tag, InSourceFragmentTag.Source);
        peaks[4].TagCollection.Select(Tag, "Other");
        InSourceFragmentTag.Refresh(peaks);
        Assert.AreEqual(InSourceFragmentTag.Source, peaks[0].TagCollection.GetSource(Tag));
        Assert.IsFalse(peaks[1].TagCollection.IsSelected(Tag));
        Assert.IsFalse(peaks[2].TagCollection.IsSelected(Tag));
        Assert.IsFalse(peaks[3].TagCollection.IsSelected(Tag));
        Assert.AreEqual("Other", peaks[4].TagCollection.GetSource(Tag));
    }

    [TestMethod]
    // The files that judged the ion decide; the two others have no MS/MS spectrum of a parent.
    [DataRow(true, new[] { Likely, InSourceFragmentEvidence.NotEvaluated, InSourceFragmentEvidence.NotEvaluated })]
    [DataRow(true, new[] { Likely, Likely, Unlikely })]
    [DataRow(true, new[] { Likely, Unlikely })]
    [DataRow(false, new[] { Likely, Unlikely, Unlikely })]
    [DataRow(false, new[] { Likely, MolecularIon })]
    [DataRow(false, new[] { MolecularIon, MolecularIon, Unlikely })]
    // A molecular ion in one file of five or fewer is one in all of them. One in six can be a chance match.
    [DataRow(false, new[] { Likely, Likely, Likely, Likely, MolecularIon })]
    [DataRow(true, new[] { Likely, Likely, Likely, Likely, Likely, MolecularIon })]
    public void SpotIsTaggedWhenFilesAgree(bool expected, InSourceFragmentEvidence[] files) {
        var (fragment, parent) = CreateSpots(files, files.Select(_ => 1e5).ToArray(), files.Select(_ => 1e6).ToArray());
        InSourceFragmentTag.Refresh(new[] { parent, fragment });
        Assert.AreEqual(expected, fragment.TagCollection.IsSelected(Tag));
        Assert.IsFalse(parent.TagCollection.IsSelected(Tag));
    }

    [TestMethod]
    [DataRow(true, 2, 1, true, true)]
    [DataRow(false, 3, 1, true, true)]
    [DataRow(true, 6, 3, true, true)]
    [DataRow(true, 9, 1, false, true, DisplayName = "the parent has no MS/MS spectrum there")]
    [DataRow(true, 9, 1, true, false, DisplayName = "the parent was not detected there")]
    public void ParentWithoutThisProductIonCountsHalfAgainstIt(bool expected, int others, int likely, bool hasSpectrum, bool isDetected) {
        var files = Enumerable.Repeat(Likely, likely).Concat(Enumerable.Repeat(InSourceFragmentEvidence.NotEvaluated, others)).ToArray();
        var (fragment, parent) = CreateSpots(files, files.Select(_ => 1e5).ToArray(), files.Select(_ => 1e6).ToArray());
        foreach (var peak in parent.AlignedPeakProperties.Skip(likely)) {
            peak.MS2RawSpectrumID = hasSpectrum ? 1 : -1;
            peak.PeakID = isDetected ? peak.PeakID : -2;
        }
        InSourceFragmentTag.Refresh(new[] { parent, fragment });
        Assert.AreEqual(expected, fragment.TagCollection.IsSelected(Tag));
    }

    [TestMethod]
    // The fragment follows its parent.
    [DataRow(true, new[] { 1d, 2d, 4d, 8d, 16d }, new[] { 1.1, 1.8, 4.2, 7.5, 17d })]
    // It does not: another compound.
    [DataRow(false, new[] { 1d, 2d, 4d, 8d, 16d }, new[] { 9d, 3d, 8d, 2d, 5d })]
    // The abundances vary too little, or are known in too few files, to tell.
    [DataRow(true, new[] { 1d, 1.1, 1.2, 1.1, 1d }, new[] { 1.2, 1d, 1d, 1.1, 1.2 })]
    [DataRow(true, new[] { 1d, 2d, 4d, 8d }, new[] { 9d, 3d, 8d, 2d })]
    public void SpotThatDoesNotFollowItsParentIsNotTagged(bool expected, double[] fragmentHeights, double[] parentHeights) {
        var (fragment, parent) = CreateSpots(fragmentHeights.Select(_ => Likely).ToArray(), fragmentHeights, parentHeights);
        InSourceFragmentTag.Refresh(new[] { fragment, parent });
        Assert.AreEqual(expected, fragment.TagCollection.IsSelected(Tag));
    }

    [TestMethod]
    public void ParentOfMostFilesDecides() {
        // The main parent varies as little as the fragment. A minor parent, likely in one file by chance, varies on its own.
        var (fragment, parent) = CreateSpots(Enumerable.Repeat(Likely, 5).ToArray(), new[] { 1d, 1.1, 1.2, 1.1, 1d }, new[] { 1.2, 1d, 1d, 1.1, 1.2 });
        var (_, minor) = CreateSpots(Enumerable.Repeat(Likely, 5).ToArray(), new[] { 1d, 1d, 1d, 1d, 1d }, new[] { 9d, 3d, 8d, 2d, 5d });
        minor.AlignmentID = 4;
        foreach (var peak in minor.AlignedPeakProperties) peak.PeakID += 100;
        fragment.AlignedPeakProperties[0].PeakCharacter.PeakLinks.Insert(0, new LinkedPeakFeature { LinkedPeakID = 170, Character = PeakLinkFeatureEnum.FoundInUpperMsMs, InSourceFragment = Likely });
        InSourceFragmentTag.Refresh(new[] { minor, fragment, parent });
        Assert.IsTrue(fragment.TagCollection.IsSelected(Tag));
    }

    [TestMethod]
    public void GapFilledHeightsAreNotCompared() {
        var (fragment, parent) = CreateSpots(Enumerable.Repeat(Likely, 5).ToArray(), new[] { 1d, 2d, 4d, 8d, 16d }, new[] { 9d, 3d, 8d, 2d, 5d });
        parent.AlignedPeakProperties[4].PeakID = -2;
        InSourceFragmentTag.Refresh(new[] { fragment, parent });
        Assert.IsTrue(fragment.TagCollection.IsSelected(Tag));
    }

    private static (AlignmentSpotProperty Fragment, AlignmentSpotProperty Parent) CreateSpots(InSourceFragmentEvidence[] files, double[] fragmentHeights, double[] parentHeights) {
        var fragment = new AlignmentSpotProperty { AlignmentID = 5, MassCenter = 120 };
        var parent = new AlignmentSpotProperty { AlignmentID = 3, MassCenter = 240 };
        fragment.AlignedPeakProperties = new List<AlignmentChromPeakFeature>();
        parent.AlignedPeakProperties = new List<AlignmentChromPeakFeature>();
        for (var i = 0; i < files.Length; i++) {
            var character = new IonFeatureCharacter();
            character.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = 70 + i, Character = PeakLinkFeatureEnum.FoundInUpperMsMs, InSourceFragment = files[i] });
            fragment.AlignedPeakProperties.Add(new AlignmentChromPeakFeature { FileID = i, PeakID = 40 - i, PeakHeightTop = fragmentHeights[i], PeakCharacter = character });
            parent.AlignedPeakProperties.Add(new AlignmentChromPeakFeature { FileID = i, PeakID = 70 + i, PeakHeightTop = parentHeights[i], MS2RawSpectrumID = files[i] == InSourceFragmentEvidence.NotEvaluated ? -1 : 1 });
        }
        return (fragment, parent);
    }
}
