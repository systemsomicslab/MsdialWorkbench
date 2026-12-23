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

    /// <summary>The reference and the other files of its class are unlabelled files when the labelled samples have classes of their own.</summary>
    [TestMethod]
    [DataRow(false, DisplayName = "the unlabelled files have a class of their own")]
    [DataRow(true, DisplayName = "all files have one class, as the application sets it")]
    public void AnAnnotationInAnUnlabelledFileIsKeptWhenALabelledFileScoresHigher(bool hasOneClass) {
        var hexose = Hexose with { Annotated = Scores((0, .7f), (1, .6f), (2, .95f)), };
        var alignment = new IsotopeLabelAlignment(FourFiles, hexose);
        if (hasOneClass) GiveOneClass(alignment);

        alignment.Align();

        var row = alignment.Row(hexose, 0);
        Assert.AreEqual(0, row.RepresentativeFileID);
        Assert.AreEqual("Hexose", row.Name);
        Assert.AreEqual("KEY-Hexose", row.InChIKey);
        Assert.AreEqual("C6H12O6", row.Formula.FormulaString);
        Assert.AreEqual(.7f, row.MatchResults.Representative.TotalScore);
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(hexose));
    }

    /// <summary>The selected reference may have missed the spectrum, or the match, that a replicate of it has.</summary>
    [TestMethod]
    [DataRow(false, false, 1, "Hexose", DisplayName = "the unlabelled files have a class of their own")]
    [DataRow(true, false, 0, "", DisplayName = "all files have one class")]
    [DataRow(false, true, 0, "", DisplayName = "the class of the reference holds the fully labelled reference")]
    public void AnotherUnlabelledFileRepresentsTheRowWhenTheReferenceHasNoSpectrum(bool hasOneClass, bool isFullyLabelledInClass, int representative, string name) {
        var hexose = Hexose with { Annotated = Scores((1, .8f), (2, .9f)), FilesWithMsms = [1, 2, 3], };
        var alignment = new IsotopeLabelAlignment(FourFiles, hexose).WithFullyLabelledReference();
        if (hasOneClass) GiveOneClass(alignment);
        if (isFullyLabelledInClass) alignment.Parameter.FileID_ClassName[3] = alignment.Parameter.FileID_ClassName[0];

        alignment.Align();

        foreach (var labels in new[] { 0, 1, 2 }) {
            Assert.AreEqual(representative, alignment.Row(hexose, labels).RepresentativeFileID, $"{labels} labels");
        }
        Assert.AreEqual(name, alignment.Row(hexose, 0).Name ?? string.Empty);
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(hexose));
    }

    /// <summary>Both rows match one record of the library, the labelled one better. Its name goes, so the other one keeps its own.</summary>
    [TestMethod]
    public void TheTopHitOfARecordIsNotTakenByALabelledFile() {
        var hexose = Hexose with { Annotated = Scores((0, .8f)), };
        var mistaken = Triacylglycerol with { Annotated = Scores((3, .95f)), AnnotatedForm = 57, };
        var alignment = new IsotopeLabelAlignment(FourFiles, hexose, mistaken);
        alignment.Parameter.OnlyReportTopHitInMspSearch = true;

        alignment.Align();

        Assert.AreEqual("Hexose", alignment.Row(hexose, 0).Name);
        Assert.IsTrue(alignment.Row(mistaken, 57).IsUnknown);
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

    // Alanine, glutamine, arginine, a hexose, methionine, glutathione, its disulfide, AMP, ATP, cytidine, tryptophan, NAD, FAD,
    // coenzyme A, rutin, a lysophosphatidylcholine, a phosphatidylcholine, a triacylglycerol and a peptide.
    private static readonly string[] Formulas = [
        "C3H7NO2", "C5H10N2O3", "C6H14N4O2", "C6H12O6", "C5H11NO2S", "C10H17N3O6S", "C20H32N6O12S2", "C10H14N5O7P", "C10H16N5O13P3", "C9H13N3O5",
        "C11H12N2O2", "C21H27N7O14P2", "C27H33N9O15P2", "C21H36N7O16P3S", "C27H30O16", "C24H50NO7P", "C42H82NO8P", "C55H102O6", "C50H67N10O12",
    ];

    /// <summary>Two unlabelled files and one with 99 % of the atoms of the label heavy.</summary>
    [TestMethod]
    [DynamicData(nameof(Labels))]
    public void TheFullyLabelledFormOfAnIdentifiedCompoundHasTheNumberOfItsAtoms(string label) {
        foreach (var compound in Compounds(label, isIdentified: true)) {
            foreach (var seed in Enumerable.Range(0, 5)) {
                var alignment = Align(seed, label, hasFullyLabelledReference: seed % 2 == 0, compound);
                Assert.AreEqual($"{compound.Atoms(label)}", alignment.FullyLabelled(compound), $"{compound.Name}, {label}, seed {seed}");
            }
        }
    }

    /// <summary>With every carbon atom labelled, 18O and 34S make the second natural isotope higher than the first one in many compounds.</summary>
    [TestMethod]
    public void TheNaturalIsotopesOnTopOfTheFullLabelAreNumberedFromOneThousand() {
        foreach (var compound in Compounds("13C", isIdentified: true)) {
            foreach (var seed in Enumerable.Range(0, 5)) {
                var alignment = Align(seed, "13C", seed % 2 == 0, compound);
                foreach (var isotope in new[] { 1, 2 }) {
                    var mz = compound.FullyLabelledMz("13C") + isotope * 1.00336;
                    if (alignment.Nearest(compound, mz) is not null) {
                        Assert.AreEqual($"{1000 + compound.Atoms("13C") + isotope}", alignment.Labels(compound, mz), $"{compound.Name}, seed {seed}");
                    }
                }
            }
        }
    }

    /// <summary>Without a formula a compound gets up to six labels of 15N, and none of a label of several elements.</summary>
    [TestMethod]
    [DynamicData(nameof(Labels))]
    public void WithoutAFormulaOnlyALabelOfOneElementIsTracked(string label) {
        foreach (var compound in Compounds(label, isIdentified: false)) {
            var alignment = Align(0, label, true, compound);
            if (label.Contains('+')) {
                Assert.IsTrue(alignment.Result.AlignmentSpotProperties.All(row => (row.PeakCharacter.IsotopeParentPeakID, row.PeakCharacter.IsotopeWeightNumber) == (row.AlignmentID, 0)), compound.Name);
            }
            else {
                Assert.AreEqual(label == "15N" && compound.Atoms(label) > 6 ? "own parent" : $"{compound.Atoms(label)}", alignment.FullyLabelled(compound), compound.Name);
            }
        }
    }

    /// <summary>
    /// Phosphatidylcholines that elute together, as in HILIC. Two hydrogen atoms and two labels of 13C differ by 9 mDa, so the
    /// labelled forms of one are within the tolerance of forms that the next one would have with more labels than carbon atoms.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void IdentifiedCompoundsThatDifferByTwoHydrogenAtomsKeepTheirOwnForms(bool hasFullyLabelledReference) {
        foreach (var seed in Enumerable.Range(0, 5)) {
            var random = new Random(seed);
            var lipids = new[] { (40, 0), (40, 1), (42, 1), (42, 2), (42, 3), (44, 1), (44, 2), (44, 3), (44, 4), (46, 2), (46, 4), (46, 5), (46, 6) }
                .Select(lipid => Identified($"C{lipid.Item1}H{2 * (lipid.Item1 - lipid.Item2)}NO8P") with { Rt = 5 + .06 * random.NextDouble(), }).ToArray();

            var alignment = Align(seed, "13C", hasFullyLabelledReference, lipids);

            foreach (var lipid in lipids) {
                Assert.AreEqual($"{lipid.Atoms("13C")}", alignment.FullyLabelled(lipid), $"{lipid.Name}, seed {seed}");
                var parent = alignment.Nearest(lipid, lipid.Mz);
                var numbers = alignment.Result.AlignmentSpotProperties.Where(row => row.PeakCharacter.IsotopeParentPeakID == parent.AlignmentID).Select(row => row.PeakCharacter.IsotopeWeightNumber);
                Assert.IsFalse(numbers.Any(number => number > lipid.Atoms("13C") && number < 1000), $"{lipid.Name}, seed {seed}: {string.Join(", ", numbers)}");
            }
        }
    }

    [TestMethod]
    [DataRow("C20H32N6O12S2", "[M+2H]2+", 20)]
    [DataRow("C21H27N7O14P2", "[M+2H]2+", 21)]
    [DataRow("C50H67N10O12", "[M+2H]2+", 50)]
    [DataRow("C6H12O6", "[2M+H]+", 12)]
    public void TheLabelsOfAnIdentifiedIonFollowItsChargeAndItsNumberOfMolecules(string formula, string adduct, int labels) {
        var compound = Identified(formula) with { Adduct = adduct, };

        Assert.AreEqual($"{labels}", Align(0, "13C", true, compound).FullyLabelled(compound));
    }

    /// <summary>An ion half a mass unit above another one looks like the isotope of a doubly charged ion.</summary>
    [TestMethod]
    [DataRow(true, DisplayName = "the reference match has the adduct [M+H]+")]
    [DataRow(false, DisplayName = "the peak detection found an isotope one mass unit above")]
    public void AnUnrelatedIonDoesNotDoubleTheNumberOfLabels(bool isIdentified) {
        var hexose = isIdentified ? Hexose with { Annotated = Scores((0, .8f)), } : Hexose;

        var alignment = new IsotopeLabelAlignment(FourFiles, hexose).WithOtherIon(Hexose.MzOf(0) + .5017, 5).Align();

        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(hexose));
    }

    /// <summary>From 1000 on, an ion holds natural isotopes of other elements on top of the full label. A formula tells it without a fully labelled reference.</summary>
    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(true, false)]
    public void AnIonAboveTheFullyLabelledFormIsNumberedFromOneThousand(bool isIdentified, bool hasFullyLabelledReference) {
        var hexose = Hexose with { BeyondFullyLabelled = 5e4, Annotated = isIdentified ? Scores((0, .8f)) : Scores(), };
        var alignment = new IsotopeLabelAlignment(FourFiles, hexose);
        if (hasFullyLabelledReference) alignment.WithFullyLabelledReference();

        alignment.Align();

        var row = alignment.Row(hexose, 7);
        Assert.AreEqual((alignment.Row(hexose, 0).AlignmentID, 1007), (row.PeakCharacter.IsotopeParentPeakID, row.PeakCharacter.IsotopeWeightNumber));
        Assert.AreEqual(IsotopeLabelAlignment.Assigned(0, 1, 2, 3, 5, 6), alignment.Forms(hexose));
    }

    /// <summary>As in MS-DIAL 4: a low ion one mass below, such as [M-2H]- beside [M-H]-, begins the group but is not the ion without label.</summary>
    [TestMethod]
    public void ALowIonOneMassBelowTheUnlabelledIonIsNumberedMinusOne() {
        var hexose = Hexose with { Annotated = Scores((0, .5f)), IsReferenceMatched = false, Adduct = "[M+NH4]+", };
        var alignment = new IsotopeLabelAlignment(FourFiles, hexose).WithOtherIon(Hexose.MzOf(-1), 5).Align();

        var below = alignment.Row(Hexose.MzOf(-1), 5);
        Assert.AreEqual((below.AlignmentID, -1), (below.PeakCharacter.IsotopeParentPeakID, below.PeakCharacter.IsotopeWeightNumber));
        foreach (var labels in new[] { 0, 1, 2, 3, 5, 6 }) {
            var row = alignment.Row(Hexose, labels);
            Assert.AreEqual((below.AlignmentID, labels), (row.PeakCharacter.IsotopeParentPeakID, row.PeakCharacter.IsotopeWeightNumber));
            Assert.AreEqual("[M+NH4]+", row.AdductType.AdductIonName, $"the adduct of the unlabelled ion, {labels} labels");
        }
        Assert.AreEqual("[M+H]+", below.AdductType.AdductIonName);
    }

    [TestMethod]
    public void TheIonAboveTheFullyLabelledFormKeepsItsNumberWhenALowIonBeginsTheGroup() {
        var hexose = Hexose with { BeyondFullyLabelled = 5e4, };

        var alignment = new IsotopeLabelAlignment(FourFiles, hexose).WithOtherIon(Hexose.MzOf(-1), 5, isInFullyLabelled: false).WithFullyLabelledReference().Align();

        Assert.AreEqual(-1, alignment.Row(Hexose.MzOf(-1), 5).PeakCharacter.IsotopeWeightNumber);
        Assert.AreEqual(6, alignment.Row(Hexose, 6).PeakCharacter.IsotopeWeightNumber);
        Assert.AreEqual(1007, alignment.Row(Hexose, 7).PeakCharacter.IsotopeWeightNumber);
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

    [TestMethod]
    public void AnAlignmentOfReferenceMatchedPeaksOnlyIsStoppedWithTheReason() {
        var alignment = new IsotopeLabelAlignment(FourFiles, Hexose);
        alignment.Parameter.AlignmentBaseParam.UseRefMatchedPeaksOnly = true;

        StringAssert.Contains(Assert.ThrowsException<InvalidOperationException>(alignment.Align).Message, "reference-matched peaks only");
        alignment.Parameter.TrackingIsotopeLabels = false;
        Assert.IsNotNull(alignment.Align().Result);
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

    private static IEnumerable<object[]> Labels => new IsotopeTrackingDictionary().IsotopeElements.Select(element => new object[] { element.ElementName });

    private static FormulaCompound Identified(string formula) => new(formula, formula) { IsIdentified = true, };

    private static IEnumerable<FormulaCompound> Compounds(string label, bool isIdentified) => Formulas
        .Select(formula => Identified(formula) with { IsIdentified = isIdentified, })
        .Where(compound => label.Split('+').All(element => compound.Atoms(element) > 0));

    private static IsotopeLabelAlignment Align(int seed, string label, bool hasFullyLabelledReference, params FormulaCompound[] compounds) {
        var alignment = new IsotopeLabelAlignment([Unlabelled, Unlabelled, Fully]).WithCompounds(seed, compounds);
        var labels = alignment.Parameter.IsotopeTrackingDictionary;
        labels.SelectedID = labels.IsotopeElements.FindIndex(element => element.ElementName == label);
        if (hasFullyLabelledReference) alignment.WithFullyLabelledReference();
        return alignment.Align();
    }

    private static void GiveOneClass(IsotopeLabelAlignment alignment) {
        foreach (var file in alignment.Parameter.FileID_ClassName.Keys.ToArray()) alignment.Parameter.FileID_ClassName[file] = "1";
    }

    private static string[] Removed(IsotopeLabelAlignment alignment) {
        return alignment.Aligner.RemovedIsotopeSpots.Select(spot => FormattableString.Invariant($"{spot.Mz:F4} {spot.Time:F2} M + {spot.IsotopeWeightNumber} of {spot.ParentMz:F4}")).ToArray();
    }

    private static Dictionary<int, float> Scores(params (int File, float Score)[] scores) => scores.ToDictionary(pair => pair.File, pair => pair.Score);
}
