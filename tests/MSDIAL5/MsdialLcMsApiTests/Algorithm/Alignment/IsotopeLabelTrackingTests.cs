using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>
/// Isotope label tracking in the LC-MS alignment, from the joined rows to the result:
/// <see cref="CompMs.MsdialCore.Algorithm.Alignment.PeakAligner"/> with the LC-MS refiner.
/// </summary>
[TestClass]
public class IsotopeLabelTrackingTests
{
    private const LabelledSample Unlabelled = LabelledSample.Unlabelled, Partly = LabelledSample.PartlyLabelled, Fully = LabelledSample.FullyLabelled;

    private static readonly LabelledSample[] FourFiles = [Unlabelled, Unlabelled, Partly, Fully];

    private static readonly LabelledCompound Hexose = new("Hexose", 181.0707, 5d, 6, new Formula(6, 12, 0, 6, 0, 0, 0, 0, 0, 0, 0));
    private static readonly LabelledCompound Nucleoside = new("Nucleoside", 268.1040, 5d, 10, new Formula(10, 13, 5, 4, 0, 0, 0, 0, 0, 0, 0));
    private static readonly LabelledCompound Triacylglycerol = new("Triacylglycerol", 902.8171, 12d, 57, new Formula(57, 104, 0, 6, 0, 0, 0, 0, 0, 0, 0)) { Adduct = "[M+NH4]+", };

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EveryFormOfThreeCompoundsIsAssignedToItsUnlabelledIon(bool withFullyLabelledReference) {
        var alignment = new IsotopeLabelAlignment(FourFiles, Hexose, Nucleoside, Triacylglycerol);
        if (withFullyLabelledReference) alignment.WithFullyLabelledReference();

        alignment.Align();

        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(Hexose));
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 9, 10), alignment.Forms(Nucleoside));
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 56, 57), alignment.Forms(Triacylglycerol));
    }

    [TestMethod]
    public void TheUnlabelledReferenceNeedNotBeTheFirstFile() {
        var alignment = new IsotopeLabelAlignment([Fully, Partly, Unlabelled, Unlabelled], Hexose with { Annotated = Scores((2, .8f), (3, .9f)), }, Triacylglycerol).WithFullyLabelledReference();
        Assert.AreEqual(2, alignment.Parameter.NonLabeledReferenceID);

        alignment.Align();

        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(Hexose));
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 56, 57), alignment.Forms(Triacylglycerol));
        Assert.AreEqual("Hexose", alignment.Row(Hexose, 0).Name);
    }

    [TestMethod]
    public void AnAnnotationInTheUnlabelledReferenceIsKeptWhenAnotherFileScoresHigher() {
        var hexose = Hexose with { Annotated = Scores((0, .7f), (1, .9f), (2, .95f)), };

        var alignment = new IsotopeLabelAlignment(FourFiles, hexose).Align();

        var row = alignment.Row(hexose, 0);
        Assert.AreEqual(0, row.RepresentativeFileID);
        Assert.AreEqual("Hexose", row.Name);
        Assert.AreEqual("KEY-Hexose", row.InChIKey);
        Assert.AreEqual("C6H12O6", row.Formula.FormulaString);
        Assert.AreEqual(.7f, row.MatchResults.Representative.TotalScore);
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(hexose));
    }

    /// <summary>
    /// A library that holds an isobar of the labelled form names it in the labelled file. The unlabelled reference has no such
    /// peak, so the name goes, with everything that came with it, and the form is the ion that its unlabelled form is.
    /// </summary>
    [TestMethod]
    public void ANameThatOnlyALabelledFileGivesIsRemovedAndTheFormTakesTheAdductOfItsParent() {
        var glycerolipid = Triacylglycerol with { Annotated = Scores((0, .8f)), };
        var mistaken = Hexose with { Annotated = Scores((3, .9f)), AnnotatedForm = 6, Adduct = "[M+Na]+", };

        var alignment = new IsotopeLabelAlignment(FourFiles, mistaken, glycerolipid).Align();

        var row = alignment.Row(mistaken, 6);
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(mistaken));
        Assert.IsTrue(row.IsUnknown);
        Assert.IsTrue(string.IsNullOrEmpty(row.Name + row.InChIKey + row.SMILES + row.Ontology + row.Formula?.FormulaString), $"{row.Name} {row.InChIKey} {row.SMILES} {row.Ontology} {row.Formula?.FormulaString}");
        Assert.AreEqual("[M+H]+", row.AdductType.AdductIonName);
        Assert.AreEqual("[M+NH4]+", alignment.Row(glycerolipid, 57).AdductType.AdductIonName);
        Assert.AreEqual("[M+NH4]+", alignment.Row(glycerolipid, 57).PeakCharacter.AdductType.AdductIonName);
        // The table of the file itself is not changed.
        Assert.AreEqual("Hexose", row.AlignedPeakProperties[3].Name);
        Assert.IsFalse(row.AlignedPeakProperties[3].MatchResults.IsUnknown);
    }

    /// <summary>A suggested name (no product-ion spectrum) may be wrong, and so may its formula, which here has one carbon atom.</summary>
    [TestMethod]
    public void ASuggestedNameIsKeptButDoesNotLimitTheNumberOfLabels() {
        var suggested = Nucleoside with { Annotated = Scores((0, .5f)), IsReferenceMatched = false, Formula = new Formula(1, 4, 0, 1, 0, 0, 0, 0, 0, 0, 0), };

        var alignment = new IsotopeLabelAlignment(FourFiles, suggested).Align();

        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 9, 10), alignment.Forms(suggested));
        Assert.AreEqual("w/o MS2: Nucleoside", alignment.Row(suggested, 0).Name);
    }

    /// <summary>The mass of a compound that eluted beside Hexose is that of Hexose with four labels.</summary>
    [TestMethod]
    [DataRow("Another compound", 5d, false, DisplayName = "identified in the unlabelled reference")]
    [DataRow(null, 5d, true, DisplayName = "unknown, at the same retention time")]
    [DataRow(null, 5.5d, false, DisplayName = "unknown, at another retention time")]
    public void AnIdentifiedOrDistantIonAtTheMassOfALabelledFormIsNotAssigned(string name, double rt, bool isAssigned) {
        var alignment = new IsotopeLabelAlignment(FourFiles, Hexose).WithOtherIon(Hexose.MzOf(4), rt, name).Align();

        var other = alignment.Result.AlignmentSpotProperties.Single(spot => Math.Abs(spot.MassCenter - Hexose.MzOf(4)) < 1e-4);
        var parent = isAssigned ? alignment.Row(Hexose, 0) : other;
        Assert.AreEqual((parent.AlignmentID, isAssigned ? 4 : 0), (other.PeakCharacter.IsotopeParentPeakID, other.PeakCharacter.IsotopeWeightNumber));
        Assert.AreEqual(name ?? string.Empty, other.Name ?? string.Empty);
    }

    [TestMethod]
    public void AnIonBetweenTheLabelledFormsIsNotAssigned() {
        var alignment = new IsotopeLabelAlignment(FourFiles, Hexose).WithOtherIon(Hexose.MzOf(2) + .3, 5).Align();

        var other = alignment.Row(Hexose.MzOf(2) + .3, 5);
        Assert.AreEqual((other.AlignmentID, 0), (other.PeakCharacter.IsotopeParentPeakID, other.PeakCharacter.IsotopeWeightNumber));
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(Hexose));
    }

    /// <summary>The compound has C40H60N10O10S2, so each label can be in it four times.</summary>
    [TestMethod]
    [DynamicData(nameof(LabelsWithAndWithoutAName))]
    public void EveryLabelIsTrackedWithAndWithoutAFormula(int label, bool isIdentified) {
        var element = new IsotopeTrackingDictionary().IsotopeElements[label];
        var peptide = new LabelledCompound("Peptide", 905.4007, 5d, 4, new Formula(40, 60, 10, 10, 0, 2, 0, 0, 0, 0, 0))
        {
            Spacing = element.MassDifference,
            Annotated = isIdentified ? Scores((0, .8f)) : Scores(),
        };
        var alignment = new IsotopeLabelAlignment(FourFiles, peptide);
        alignment.Parameter.IsotopeTrackingDictionary.SelectedID = label;

        alignment.Align();

        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 4), alignment.Forms(peptide), element.ElementName);
    }

    private static IEnumerable<object[]> LabelsWithAndWithoutAName =>
        new IsotopeTrackingDictionary().IsotopeElements.SelectMany((_, label) => new[] { new object[] { label, false }, [label, true] });

    /// <summary>As in MS-DIAL 4: from 1000 on, an ion holds natural isotopes of other elements on top of the full label.</summary>
    [TestMethod]
    public void AnIonAboveTheFullyLabelledFormIsNumberedFromOneThousand() {
        var hexose = Hexose with { BeyondFullyLabelled = 5e4, };

        var alignment = new IsotopeLabelAlignment(FourFiles, hexose).WithFullyLabelledReference().Align();

        var row = alignment.Row(hexose, 7);
        Assert.AreEqual((alignment.Row(hexose, 0).AlignmentID, 1007), (row.PeakCharacter.IsotopeParentPeakID, row.PeakCharacter.IsotopeWeightNumber));
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(hexose));
    }

    /// <summary>As in MS-DIAL 4: a low ion one mass below, such as [M-2H]- beside [M-H]-, begins the group but is not the ion without label.</summary>
    [TestMethod]
    public void ALowIonOneMassBelowTheUnlabelledIonIsNumberedMinusOne() {
        var alignment = new IsotopeLabelAlignment(FourFiles, Hexose).WithOtherIon(Hexose.MzOf(-1), 5).Align();

        var below = alignment.Row(Hexose.MzOf(-1), 5);
        Assert.AreEqual((below.AlignmentID, -1), (below.PeakCharacter.IsotopeParentPeakID, below.PeakCharacter.IsotopeWeightNumber));
        foreach (var labels in new[] { 0, 1, 2, 3, 5, 6 }) {
            var row = alignment.Row(Hexose, labels);
            Assert.AreEqual((below.AlignmentID, labels), (row.PeakCharacter.IsotopeParentPeakID, row.PeakCharacter.IsotopeWeightNumber));
        }
    }

    [TestMethod]
    [DataRow(4, false, 0, "non-labeled reference ID, 4,")]
    [DataRow(-1, false, 0, "non-labeled reference ID, -1,")]
    [DataRow(0, true, 4, "fully labeled reference ID, 4,")]
    [DataRow(0, true, 0, "must be another file")]
    public void AReferenceThatIsNoFileStopsTheAlignmentWithTheReason(int unlabelled, bool hasFullyLabelled, int fullyLabelled, string reason) {
        var alignment = new IsotopeLabelAlignment(FourFiles, Hexose);
        alignment.Parameter.NonLabeledReferenceID = unlabelled;
        alignment.Parameter.SetFullyLabeledReferenceFile = hasFullyLabelled;
        alignment.Parameter.FullyLabeledReferenceID = fullyLabelled;

        var exception = Assert.ThrowsException<InvalidOperationException>(alignment.Align);

        StringAssert.Contains(exception.Message, reason);
    }

    /// <summary>A project of another mode can hold the setting from an earlier version. The references are not read there.</summary>
    [TestMethod]
    [DataRow(MachineCategory.GCMS)]
    [DataRow(MachineCategory.IFMS)]
    [DataRow(MachineCategory.IMMS)]
    [DataRow(MachineCategory.LCIMMS)]
    [DataRow(MachineCategory.IIMMS)]
    [DataRow(MachineCategory.IDIMS)]
    public void AModeOtherThanLcmsAlignsAsWithoutTracking(MachineCategory category) {
        var hexose = Hexose with { Annotated = Scores((0, .7f), (1, .9f), (2, .95f)), };
        IsotopeLabelAlignment Align(bool tracks) {
            var alignment = new IsotopeLabelAlignment(FourFiles, hexose, Nucleoside).WithFullyLabelledReference();
            alignment.Parameter.MachineCategory = category;
            alignment.Parameter.TrackingIsotopeLabels = tracks;
            alignment.Parameter.FullyLabeledReferenceID = 99;
            return alignment.Align();
        }

        CollectionAssert.AreEqual(Align(tracks: false).Table(), Align(tracks: true).Table());
    }

    [TestMethod]
    public void TheNumbersAreReadBackFromTheSavedResult() {
        var alignment = new IsotopeLabelAlignment(FourFiles, Hexose, Triacylglycerol).WithFullyLabelledReference().Align();
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"msdial-isotope-labels-{Guid.NewGuid():N}")).FullName;
        try {
            var file = new AlignmentFileBean { FilePath = Path.Combine(folder, "result.arf2"), };
            alignment.Result.Save(file);
            var saved = AlignmentResultContainer.Load(file);

            CollectionAssert.AreEqual(Numbers(alignment.Result), Numbers(saved));
        }
        finally {
            Directory.Delete(folder, recursive: true);
        }

        static string[] Numbers(AlignmentResultContainer result) => result.AlignmentSpotProperties
            .Select(spot => $"{spot.AlignmentID} {spot.PeakCharacter.IsotopeParentPeakID} {spot.PeakCharacter.IsotopeWeightNumber}").ToArray();
    }

    /// <summary>The expected values were read from the alignment before tracking was repaired.</summary>
    [TestMethod]
    public void WithoutTrackingTheResultIsWhatItWas() {
        var hexose = Hexose with { Annotated = Scores((0, .7f), (1, .9f), (2, .95f)), };
        var alignment = new IsotopeLabelAlignment(FourFiles, hexose, Triacylglycerol).WithFullyLabelledReference().WithOtherIon(300.2, 8);
        alignment.Parameter.TrackingIsotopeLabels = false;

        alignment.Align();

        CollectionAssert.AreEqual(new[] {
            "0 181.0707 5.00 file 2 parent 0 weight 0 'Hexose' [M+H]+ 800000",
            "1 186.0875 5.00 file 3 parent 1 weight 0 '' [M+H]+ 90000",
            "2 187.0908 5.00 file 3 parent 2 weight 0 '' [M+H]+ 900000",
            "3 300.2000 8.00 file 0 parent 3 weight 0 '' [M+H]+ 30000",
            "4 902.8171 12.00 file 0 parent 4 weight 0 '' [M+H]+ 800000",
            "5 959.0050 12.00 file 3 parent 5 weight 0 '' [M+H]+ 90000",
            "6 960.0083 12.00 file 3 parent 6 weight 0 '' [M+H]+ 900000",
        }, alignment.Table(), string.Join("\n", alignment.Table()));
        CollectionAssert.AreEqual(new[] {
            "182.0741 5.00 M + 1 of 181.0707",
            "183.0774 5.00 M + 2 of 181.0707",
            "184.0808 5.00 M + 3 of 181.0707",
            "903.8205 12.00 M + 1 of 902.8171",
            "904.8238 12.00 M + 2 of 902.8171",
            "905.8272 12.00 M + 3 of 902.8171",
        }, Removed(alignment), string.Join("\n", Removed(alignment)));
    }

    private static string[] Removed(IsotopeLabelAlignment alignment) {
        return alignment.Aligner.RemovedIsotopeSpots.Select(spot => FormattableString.Invariant($"{spot.Mz:F4} {spot.Time:F2} M + {spot.IsotopeWeightNumber} of {spot.ParentMz:F4}")).ToArray();
    }

    private static Dictionary<int, float> Scores(params (int File, float Score)[] scores) => scores.ToDictionary(pair => pair.File, pair => pair.Score);
}
