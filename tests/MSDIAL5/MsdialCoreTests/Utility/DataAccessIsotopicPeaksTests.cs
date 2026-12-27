using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.FormulaGenerator.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Utility.Tests;

/// <summary>
/// The isotope intensities that go into the "MS1 isotopic spectrum" column and the MS-FINDER and SIRIUS files, and that are compared
/// with the isotope list of a library compound.
/// </summary>
[TestClass]
public class DataAccessIsotopicPeaksTests
{
    private const float Mz = 300.1000f;
    private const float Tolerance = .01f;

    [DataTestMethod]
    [DataRow(1.9957959, 4.5, DisplayName = "34S")]
    [DataRow(1.99704991, 32d, DisplayName = "37Cl")]
    [DataRow(1.9979535, 97.3, DisplayName = "81Br")]
    [DataRow(2.006709676, 1.5, DisplayName = "13C2")]
    [DataRow(2.00424638, .2, DisplayName = "18O")]
    public void MPlus2IsReadForEveryElement(double massDifference, double abundance) {
        var isotopes = DataAccess.GetIsotopicPeaks(Spectrum((0, 1000), (MassDiffDictionary.C13_C12, 110), (massDifference, abundance * 10)), Mz, Tolerance);

        Assert.AreEqual(3, isotopes.Count);
        Assert.AreEqual(100, isotopes[0].RelativeAbundance, 1e-3);
        Assert.AreEqual(11, isotopes[1].RelativeAbundance, 1e-3);
        Assert.AreEqual(abundance, isotopes[2].RelativeAbundance, 1e-3);
    }

    [TestMethod]
    public void ResolvedPeaksOfOneIsotopeAreAddedOnce() {
        var isotopes = DataAccess.GetIsotopicPeaks(
            Spectrum((0, 1000), (MassDiffDictionary.S34_S32, 45), (MassDiffDictionary.O18_O16, 10), (MassDiffDictionary.C13_C12_Plus_C13_C12, 15)), Mz, Tolerance);

        Assert.AreEqual(7, isotopes[2].RelativeAbundance, 1e-3);
    }

    [TestMethod]
    public void HeavierIsotopesWithChlorineAreRead() {
        var isotopes = DataAccess.GetIsotopicPeaks(
            Spectrum((0, 1000), (MassDiffDictionary.C13_C12, 100), (MassDiffDictionary.Cl37_Cl35, 640), (MassDiffDictionary.Cl37_Cl35 + MassDiffDictionary.C13_C12, 64), (MassDiffDictionary.Cl37_Cl35 * 2, 102)),
            Mz, Tolerance, 4);

        CollectionAssert.AreEqual(new[] { 100d, 10d, 64d, 6.4d, 10.2d }, isotopes.Select(p => System.Math.Round(p.RelativeAbundance, 3)).ToArray());
    }

    [DataTestMethod]
    [DataRow(1.984, DisplayName = "below 34S")]
    [DataRow(2.021, DisplayName = "above the CHNO step")]
    [DataRow(1.5, DisplayName = "between M+1 and M+2")]
    public void OtherPeaksAreLeftOut(double massDifference) {
        var isotopes = DataAccess.GetIsotopicPeaks(Spectrum((0, 1000), (massDifference, 500)), Mz, Tolerance);

        Assert.AreEqual(0, isotopes[1].AbsoluteAbundance);
        Assert.AreEqual(0, isotopes[2].AbsoluteAbundance);
    }

    [TestMethod]
    public void NarrowToleranceLeavesTheGapBetweenBromineAndChnoOut() {
        var isotopes = DataAccess.GetIsotopicPeaks(Spectrum((0, 1000), (1.9976, 300), (2.0035, 70), (2.0092, 20)), Mz, .002f);

        Assert.AreEqual(32, isotopes[2].RelativeAbundance, 1e-3);
    }

    [TestMethod]
    public void MassesOfTheIsotopesStayAtTheChnoSteps() {
        var isotopes = DataAccess.GetIsotopicPeaks(Spectrum((0, 1000), (MassDiffDictionary.Cl37_Cl35, 320)), Mz, Tolerance);

        Assert.AreEqual((double)Mz + 2 * MassDiffDictionary.CHNO_AverageStepSize, isotopes[2].Mass, 1e-9);
        Assert.AreEqual(2 * MassDiffDictionary.CHNO_AverageStepSize, isotopes[2].MassDifferenceFromMonoisotopicIon, 1e-9);
    }

    [DataTestMethod]
    [DataRow(2)]
    [DataRow(3)]
    public void ChargedIonIsReadAtItsOwnSpacing(int charge) {
        var spectrum = Spectrum(
            (0, 1000), (MassDiffDictionary.C13_C12 / charge, 500), (MassDiffDictionary.Cl37_Cl35 / charge, 320), (2 * MassDiffDictionary.C13_C12 / charge, 120),
            (3 * MassDiffDictionary.C13_C12 / charge, 60), (4 * MassDiffDictionary.C13_C12 / charge, 30));

        var isotopes = DataAccess.GetIsotopicPeaks(spectrum, Mz, Tolerance, 2, charge);

        CollectionAssert.AreEqual(new[] { 100d, 50d, 44d }, isotopes.Select(p => System.Math.Round(p.RelativeAbundance, 3)).ToArray());
        Assert.AreEqual((double)Mz + 2 * MassDiffDictionary.CHNO_AverageStepSize / charge, isotopes[2].Mass, 1e-9);
        Assert.AreEqual(2 * MassDiffDictionary.CHNO_AverageStepSize / charge, isotopes[2].MassDifferenceFromMonoisotopicIon, 1e-9);
    }

    [TestMethod]
    public void ChlorineCompoundIsSimilarToItsOwnPattern() {
        var isotopes = DataAccess.GetIsotopicPeaks(Spectrum((0, 1000), (MassDiffDictionary.C13_C12, 110), (MassDiffDictionary.Cl37_Cl35, 325)), Mz, Tolerance);
        var theory = new List<IsotopicPeak> { new() { RelativeAbundance = 100 }, new() { RelativeAbundance = 11 }, new() { RelativeAbundance = 32.5 } };

        Assert.AreEqual(1, MsScanMatching.GetIsotopeRatioSimilarity(isotopes, theory, Mz, Tolerance), 1e-3);
    }

    private static RawPeakElement[] Spectrum(params (double Difference, double Intensity)[] peaks) {
        return peaks.OrderBy(p => p.Difference).Select(p => new RawPeakElement { Mz = (double)Mz + p.Difference, Intensity = p.Intensity }).ToArray();
    }
}
