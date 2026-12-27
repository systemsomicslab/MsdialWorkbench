using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.Parameter;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Annotation.Tests;

/// <summary>
/// The isotope pattern puts the right formula of a text library before a wrong one whose m/z fits better.
/// </summary>
/// <remarks>
/// All compounds are invented. The measured m/z is a few mDa off to the side of the wrong formula, so the m/z alone names the wrong
/// one. The list of the library and the reading of the spectrum both have to be M+0, M+1 and M+2: with the earlier list (no 13C, 37Cl
/// and 81Br) or the earlier reading (no 34S, 37Cl and 81Br) on either side, the wrong formula is first in every case but [M+Cl]-.
/// </remarks>
[TestClass]
public class TextDbIsotopeTests
{
    private static readonly double C13 = MassDiffDictionary.C13_C12;

    [TestMethod]
    public void Sulfur() {
        AssertRightFormulaIsFirst(
            "C9H14N2O3S2", 263.05186, "C8H10N2O8", 263.05099, "[M+H]+", -.003,
            (C13, 12.33), (MassDiffDictionary.S34_S32, 9.0), (2 * C13, 1.26));
    }

    [TestMethod]
    public void SulfurWithTheMzOnItsOwnSide() {
        AssertRightFormulaIsFirst(
            "C9H14N2O3S2", 263.05186, "C8H10N2O8", 263.05099, "[M+H]+", .003,
            (C13, 12.33), (MassDiffDictionary.S34_S32, 9.0), (2 * C13, 1.26));
    }

    [TestMethod]
    public void Chlorine() {
        AssertRightFormulaIsFirst(
            "C9H10ClNO2", 200.04728, "C10H5N3O2", 200.04545, "[M+H]+", -.004,
            (C13, 10.30), (MassDiffDictionary.Cl37_Cl35, 32.0), (2 * C13, .88));
    }

    [TestMethod]
    public void Bromine() {
        AssertRightFormulaIsFirst(
            "C9H10BrNO2", 243.99677, "C10HN3O5", 243.99890, "[M+H]+", .004,
            (C13, 10.30), (MassDiffDictionary.Br81_Br79, 97.29), (2 * C13, .88));
    }

    [TestMethod]
    public void TwoChlorines() {
        AssertRightFormulaIsFirst(
            "C10H8Cl2N2O", 243.00864, "C16H2O3", 243.00767, "[M+H]+", -.004,
            (C13, 11.69), (MassDiffDictionary.Cl37_Cl35, 64.0), (2 * C13, .82));
    }

    [TestMethod]
    public void ChlorineOfTheAdduct() {
        AssertRightFormulaIsFirst(
            "C9H18O5", 241.08482, "C10H14N2O5", 241.08300, "[M-H]-", -.003, "[M+Cl]-",
            (C13, 10.13), (MassDiffDictionary.Cl37_Cl35, 32.0), (2 * C13, 1.48));
    }

    [TestMethod]
    public void TheRightFormulaScoresNearlyOneOnItsOwnPattern() {
        var candidates = Annotate(
            Library(("C9H10ClNO2", 200.04728, "[M+H]+")), 200.04728,
            Spectrum(200.04728, (C13, 10.30), (MassDiffDictionary.Cl37_Cl35, 32.0), (2 * C13, .88)));

        Assert.AreEqual(1, candidates.Single().TotalScore, .002);
    }

    [TestMethod]
    public void TheWorstMismatchDoesNotSkipTheIsotopeTerm() {
        // No M+1 and M+2 for a compound with bromine: the difference is above 1, so the similarity is below 0.
        var candidate = Annotate(Library(("C9H10BrNO2", 243.99677, "[M+H]+")), 243.99677, Spectrum(243.99677)).Single();

        Assert.IsTrue(candidate.IsotopeSimilarity < 0);
        Assert.AreEqual(.5, candidate.TotalScore, .001, "the mean of 1 for the m/z and 0 for the isotopes");
    }

    private static void AssertRightFormulaIsFirst(
        string right, double rightMz, string wrong, double wrongMz, string adduct, double error, params (double Difference, double Abundance)[] isotopes) {
        AssertRightFormulaIsFirst(right, rightMz, wrong, wrongMz, adduct, error, adduct, isotopes);
    }

    private static void AssertRightFormulaIsFirst(
        string right, double rightMz, string wrong, double wrongMz, string wrongAdduct, double error, string rightAdduct,
        params (double Difference, double Abundance)[] isotopes) {
        var candidates = Annotate(Library((wrong, wrongMz, wrongAdduct), (right, rightMz, rightAdduct)), rightMz + error, Spectrum(rightMz + error, isotopes));

        Assert.AreEqual(2, candidates.Count);
        Assert.AreEqual(right, candidates[0].Name);
        Assert.IsTrue(candidates[0].TotalScore > candidates[1].TotalScore);
        if (error < 0 == wrongMz < rightMz) {
            Assert.IsTrue(candidates[0].AcurateMassSimilarity < candidates[1].AcurateMassSimilarity, "the m/z alone names the wrong one");
        }
    }

    private static List<MsScanMatchResult> Annotate(List<MoleculeMsReference> library, double mz, RawPeakElement[] spectrum) {
        var parameter = new MsRefSearchParameterBase { Ms1Tolerance = .01f, TotalScoreCutoff = 0f, };
        var annotator = new LcmsTextDBAnnotator(new MoleculeDataBase(library, "TextDB", DataBaseSource.Text, SourceType.TextDB, string.Empty), parameter, "TextDB", 0);
        var factory = new AnnotationQueryFactory(annotator, new PeakPickBaseParameter(), parameter, ignoreIsotopicPeak: false);
        var peak = new ChromatogramPeakFeature { PrecursorMz = mz, ChromXs = new ChromXs(5d), };

        return factory.Create(peak, new MSScanProperty { PrecursorMz = mz, }, spectrum, new IonFeatureCharacter(), parameter).FindCandidates().ToList();
    }

    private static List<MoleculeMsReference> Library(params (string Formula, double Mz, string Adduct)[] rows) {
        var lines = rows.Select(row => $"{row.Formula}\t{row.Mz.ToString(CultureInfo.InvariantCulture)}\t5\t{row.Adduct}\t\t{row.Formula}");
        using var reader = new StringReader("Name\tMZ\tRT\tAdduct\tInChIKey\tFormula\n" + string.Join("\n", lines));
        return TextLibraryParser.TextLibraryReader(reader, out _);
    }

    private static RawPeakElement[] Spectrum(double mz, params (double Difference, double Abundance)[] isotopes) {
        return isotopes.Append((0d, 100d)).OrderBy(p => p.Item1).Select(p => new RawPeakElement { Mz = mz + p.Item1, Intensity = 1000 * p.Item2, }).ToArray();
    }
}
