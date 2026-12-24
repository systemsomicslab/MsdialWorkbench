using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.FormulaGenerator.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;

namespace CompMs.MsdialCore.Algorithm.MassCalibration.Tests;

[TestClass]
public class FragmentFormulaAssignerTests
{
    private const double H = 1.00782503207, C = 12d, N = 14.0030740048, O = 15.99491461956, P = 30.97376163, Electron = 0.00054857990946;

    private static MoleculeMsReference Record(string formula, string adduct) {
        var f = FormulaStringParcer.OrganicElementsReader(formula);
        var a = AdductIon.GetAdductIon(adduct);
        return new MoleculeMsReference { Formula = f, AdductType = a, PrecursorMz = a.ConvertToMz(f.Mass), Spectrum = new List<SpectrumPeak>() };
    }

    [DataTestMethod]
    [DataRow("C8H10N4O2", "[M+H]+")]
    [DataRow("C8H10N4O2", "[M+Na]+")]
    [DataRow("C8H10N4O2", "[M+NH4]+")]
    [DataRow("C8H10N4O2", "[2M+H]+")]
    [DataRow("C6H12O6", "[M-H2O+H]+")]
    [DataRow("C16H32O2", "[M-H]-")]
    [DataRow("C6H12O6", "[M+FA-H]-")]
    [DataRow("C6H12O6", "[M+Hac-H]-")]
    [DataRow("C6H12O6", "[M+Cl]-")]
    // Terms whose text repeats the start of a later term, as "-H" begins "-H2O" and "-HCOOH".
    [DataRow("C6H12O6", "[M-H-H2O]-")]
    [DataRow("C8H10N4O2", "[M+H+H2O]+")]
    [DataRow("C6H12O6", "[M-H-HCOOH]-")]
    // A neutral molecule whose abbreviation holds the letter M.
    [DataRow("C8H10N4O2", "[M+DMSO+H]+")]
    public void ThePrecursorIonIsTheFormulaThroughTheAdduct(string formula, string adduct) {
        var record = Record(formula, adduct);
        Assert.IsTrue(record.AdductType.FormatCheck, "MS-DIAL reads the adduct");

        var assigner = FragmentFormulaAssigner.FromReference(record);

        Assert.IsNotNull(assigner);
        Assert.AreEqual(record.PrecursorMz, assigner!.PrecursorIonMz, record.PrecursorMz * 0.2e-6);
    }

    [TestMethod]
    public void TheAdductsTermsAreCountedOnceEach() {
        var assigner = FragmentFormulaAssigner.FromReference(Record("C6H12O6", "[M-H-H2O]-"))!;

        CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["C"] = 6, ["H"] = 9, ["O"] = 5 }, new Dictionary<string, int>(assigner.Ion));
    }

    [TestMethod]
    public void ACharacterNotReadAsAnElementOrAMultiplyChargedIonGivesNoAssigner() {
        Assert.IsNull(FragmentFormulaAssigner.FromReference(Record("C8H10N4O2", "[M+2H]2+")));
        var labelled = Record("C8H10N4O2", "[M+H]+");
        labelled.Formula.FormulaString = "C8H7D3N4O2";
        Assert.IsNull(FragmentFormulaAssigner.FromReference(labelled));
        Assert.IsNull(FragmentFormulaAssigner.FromReference(new MoleculeMsReference { PrecursorMz = 195d }));
    }

    [DataTestMethod]
    [DataRow("[MH]+")]
    [DataRow("[MNa]+")]
    [DataRow("[2M H]+")]
    [DataRow("[MM]+")]
    [DataRow("[MTHM]+")]
    public void ATermWithoutItsSignGivesNoAssigner(string adduct) {
        Assert.IsNull(FragmentFormulaAssigner.FromReference(Record("C6H12O6", adduct)));
    }

    [TestMethod]
    public void TheBareMoleculeIsReadWithoutTerms() {
        var assigner = FragmentFormulaAssigner.FromReference(Record("C6H12O6", "[M]+"))!;

        CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["C"] = 6, ["H"] = 12, ["O"] = 6 }, new Dictionary<string, int>(assigner.Ion));
    }

    [TestMethod]
    public void ACountBeyondTheRangeOfAnIntegerGivesNoAssignerRatherThanAnError() {
        Assert.IsNull(FragmentFormulaAssigner.ReadElements("C99999999999H2"));
        Assert.AreEqual(8, FragmentFormulaAssigner.ReadElements("C8H10N4O2")!["C"]);
        var record = Record("C8H10N4O2", "[M+H]+");
        record.AdductType = AdductIon.GetAdductIon("[M+99999999999H]+");

        Assert.IsNull(FragmentFormulaAssigner.FromReference(record));
    }

    [TestMethod]
    public void TheChargeSignIsTheAdducts() {
        Assert.AreEqual(1, FragmentFormulaAssigner.FromReference(Record("C8H10N4O2", "[M+H]+"))!.ChargeSign);
        Assert.AreEqual(-1, FragmentFormulaAssigner.FromReference(Record("C16H32O2", "[M-H]-"))!.ChargeSign);
    }

    [TestMethod]
    public void AFragmentWithinTheToleranceIsGivenItsSubformulasMz() {
        // Phenylalanine [M+H]+ and its C8H10N+ fragment.
        var assigner = FragmentFormulaAssigner.FromReference(Record("C9H11NO2", "[M+H]+"))!;
        var exact = 8 * C + 10 * H + N - Electron;

        Assert.IsTrue(assigner.TryAssign(exact * (1d + 5e-6), FragmentFormulaAssigner.DefaultTolerancePpm, out var theoretical));
        Assert.AreEqual(exact, theoretical, 1e-9);
        Assert.IsFalse(assigner.TryAssign(exact * (1d + 30e-6), FragmentFormulaAssigner.DefaultTolerancePpm, out _), "30 ppm off lies outside 10 ppm");
        Assert.IsTrue(assigner.TryAssign(assigner.PrecursorIonMz, FragmentFormulaAssigner.DefaultTolerancePpm, out var precursor), "the precursor ion is its own subformula");
        Assert.AreEqual(assigner.PrecursorIonMz, precursor, 1e-9);
    }

    [TestMethod]
    public void TheNearestSubformulaIsTakenUnlessOneOfAnotherMzLiesAlmostAsNear() {
        // C8H10N+ and C9H12+ (both subformulas of C9H12NO2+) lie 105 ppm apart at m/z 120.
        var assigner = FragmentFormulaAssigner.FromReference(Record("C9H11NO2", "[M+H]+"))!;
        var c8h10n = 8 * C + 10 * H + N - Electron;
        var c9h12 = 9 * C + 12 * H - Electron;

        Assert.IsTrue(assigner.TryAssign(c8h10n, 200d, out var nearest), "both lie within 200 ppm, one 105 ppm nearer");
        Assert.AreEqual(c8h10n, nearest, 1e-9);
        Assert.IsFalse(assigner.TryAssign(0.5d * (c8h10n + c9h12), 200d, out _), "halfway, neither is nearer");
    }

    [TestMethod]
    public void CaffeinesC6H8N3OFragmentIsTakenThoughAnotherSubformulaLies10PpmAway() {
        var assigner = FragmentFormulaAssigner.FromReference(Record("C8H10N4O2", "[M+H]+"))!;
        var exact = 6 * C + 8 * H + 3 * N + O - Electron;

        Assert.IsTrue(assigner.TryAssign(exact * (1d + 2e-6), FragmentFormulaAssigner.DefaultTolerancePpm, out var theoretical));
        Assert.AreEqual(exact, theoretical, 1e-9);
        Assert.IsFalse(assigner.TryAssign(exact * (1d + 4e-6), FragmentFormulaAssigner.DefaultTolerancePpm, out _), "4 ppm off, the other lies only 1.7 ppm farther");
    }

    [TestMethod]
    public void AnAnionsFragmentKeepsTheElectronItGained() {
        // Glucose [M-H]- and its C3H5O3- fragment at m/z 89.024.
        var assigner = FragmentFormulaAssigner.FromReference(Record("C6H12O6", "[M-H]-"))!;
        var exact = 3 * C + 5 * H + 3 * O + Electron;

        Assert.IsTrue(assigner.TryAssign(exact, FragmentFormulaAssigner.DefaultTolerancePpm, out var theoretical));
        Assert.AreEqual(exact, theoretical, 1e-9);
    }

    [TestMethod]
    public void ASubformulaJustBeyondTheToleranceMakesTheNearestAmbiguous() {
        // PE 36:2 [M-H]- (C41H77NO8P-). A library fragment at 140.0104 lies 7.9 ppm from C6H4O4- (140.01151) and
        // 10.1 ppm from C2H7NO4P- (140.01182), the phosphoethanolamine ion, only 2.2 ppm farther.
        var assigner = FragmentFormulaAssigner.FromReference(Record("C41H78NO8P", "[M-H]-"))!;

        Assert.IsFalse(assigner.TryAssign(140.0104, FragmentFormulaAssigner.DefaultTolerancePpm, out _));
    }

    [TestMethod]
    public void PhosphocholineIsNeverGivenAnotherSubformula() {
        // PC 34:1 [M+H]+ (C42H83NO8P+). Its head group C5H15NO4P+ (184.07332) has C9H12O4+ (184.07301) 1.7 ppm away,
        // which no library m/z can tell apart within the margin.
        var assigner = FragmentFormulaAssigner.FromReference(Record("C42H82NO8P", "[M+H]+"))!;
        var phosphocholine = 5 * C + 15 * H + N + 4 * O + P - Electron;

        Assert.IsFalse(assigner.TryAssign(phosphocholine, FragmentFormulaAssigner.DefaultTolerancePpm, out _), "exact, C9H12O4+ lies 1.7 ppm away");
        // Recorded 10.3 ppm low: C9H12O4+ lies 8.6 ppm away within the tolerance, phosphocholine 1.7 ppm farther beyond it.
        Assert.IsFalse(assigner.TryAssign(184.07143, FragmentFormulaAssigner.DefaultTolerancePpm, out _), "10.3 ppm low");
        // Written with 2 decimals: C2H17O7P+ (184.07064) lies 3.5 ppm away, but no structure has it (equivalent -5),
        // and every other subformula lies beyond the tolerance.
        Assert.IsFalse(assigner.TryAssign(184.07, FragmentFormulaAssigner.DefaultTolerancePpm, out _), "2 decimals");
    }

    [TestMethod]
    public void AFattyAcylAnionIsTakenThoughAnImpossibleSubformulaLiesNearer() {
        // PE 36:2 [M-H]- (C41H77NO8P-) and its oleate anion C18H33O2- (281.24860). C14H36NO2P- (281.24891, 1.1 ppm
        // away) has PNH3 for C4 and a ring-and-double-bond equivalent of -2, so it is no candidate.
        var assigner = FragmentFormulaAssigner.FromReference(Record("C41H78NO8P", "[M-H]-"))!;
        var oleate = 18 * C + 33 * H + 2 * O + Electron;
        var impossible = 14 * C + 36 * H + N + 2 * O + P + Electron;

        Assert.IsTrue(assigner.TryAssign(oleate, FragmentFormulaAssigner.DefaultTolerancePpm, out var theoretical));
        Assert.AreEqual(oleate, theoretical, 1e-9);
        Assert.IsTrue(assigner.TryAssign(impossible, FragmentFormulaAssigner.DefaultTolerancePpm, out theoretical), "at the impossible subformula's own m/z");
        Assert.AreEqual(oleate, theoretical, 1e-9);
    }

    [TestMethod]
    public void AnEvenElectronIonAtEquivalentMinusOneHalfAndARadicalIonAreKept() {
        // Glycerophosphocholine [M+H]+ (C8H21NO6P+, itself at equivalent -1/2) and its phosphocholine C5H15NO4P+, also
        // at -1/2; glycerophosphocholine has too few carbons for C9H12O4+.
        var glycerophosphocholine = FragmentFormulaAssigner.FromReference(Record("C8H20NO6P", "[M+H]+"))!;
        var phosphocholine = 5 * C + 15 * H + N + 4 * O + P - Electron;

        Assert.IsTrue(glycerophosphocholine.TryAssign(phosphocholine, FragmentFormulaAssigner.DefaultTolerancePpm, out var theoretical));
        Assert.AreEqual(phosphocholine, theoretical, 1e-9);
        Assert.IsTrue(glycerophosphocholine.TryAssign(glycerophosphocholine.PrecursorIonMz, FragmentFormulaAssigner.DefaultTolerancePpm, out _), "the precursor ion");

        // Rutin [M-H]- and the quercetin radical anion C15H8O7-, an odd-electron ion at equivalent 12.
        var rutin = FragmentFormulaAssigner.FromReference(Record("C27H30O16", "[M-H]-"))!;
        var radical = 15 * C + 8 * H + 7 * O + Electron;

        Assert.IsTrue(rutin.TryAssign(radical, FragmentFormulaAssigner.DefaultTolerancePpm, out theoretical));
        Assert.AreEqual(radical, theoretical, 1e-9);
    }

    [TestMethod]
    public void AnAmmoniumAdductIsNeverAssignedButItsFragmentAfterTheLossOfASaturatedNeutralIs() {
        // Glycerol [M+NH4]+, C3H12NO3+, reads -3/2, NH4 counting as a trivalent N with four hydrogens. Its loss of
        // water, C3H10NO2+, keeps the NH4 and gains a ring or double bond: -1/2.
        var glycerol = FragmentFormulaAssigner.FromReference(Record("C3H8O3", "[M+NH4]+"))!;
        var dehydrated = 3 * C + 10 * H + N + 2 * O - Electron;

        Assert.IsFalse(glycerol.TryAssign(glycerol.PrecursorIonMz, FragmentFormulaAssigner.DefaultTolerancePpm, out _), "the precursor ion");
        Assert.IsTrue(glycerol.TryAssign(dehydrated, FragmentFormulaAssigner.DefaultTolerancePpm, out var theoretical));
        Assert.AreEqual(dehydrated, theoretical, 1e-9);
    }
}
