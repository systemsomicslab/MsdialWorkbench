using CompMs.Common.Algorithm.IsotopeCalc;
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
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Annotation.Tests;

/// <summary>
/// The measured M+2 of a sulfur compound must not put another formula of the same mass before it.
/// </summary>
/// <remarks>
/// The isotope similarity is a term of the text library score, and it compares by position with the list that the library reader
/// makes. For a compound with N and S the third entry of that list is 33S (0.8 % per S) and not 34S (4.5 % per S), so the right M+2
/// intensity looks like an error of the right compound, while a compound without S has no third entry and is not compared there.
/// </remarks>
[TestClass]
public class TextDbSulfurIsotopeTests
{
    private const string SulfurFormula = "C9H14N2O3S2";
    private const string OtherFormula = "C8H10N2O8";
    private const double SulfurMz = 263.05186;
    private const double OtherMz = 263.05099;
    private const double MeasuredMz = SulfurMz + .003;

    [TestMethod]
    public void TheSulfurCompoundKeepsItsPlaceBeforeAnIsobaricOne() {
        var candidates = Annotate();

        Assert.AreEqual(2, candidates.Count);
        Assert.AreEqual(SulfurFormula, candidates[0].Name);
    }

    [TestMethod]
    public void TheListsOfTheLibraryReaderAreStillNotMPlus1AndMPlus2() {
        // If this fails, the lists were corrected: then the queries should read the isotopes with DataAccess.GetIsotopicPeaks.
        var peaks = Reference(0, SulfurFormula, SulfurMz).IsotopicPeaks;

        Assert.IsTrue(peaks[1].RelativeAbundance < 1, "15N alone, where 13C should be counted too");
        Assert.IsTrue(peaks[2].RelativeAbundance < 2, "33S, where 34S should be counted");
    }

    private static List<MsScanMatchResult> Annotate() {
        var parameter = new MsRefSearchParameterBase { Ms1Tolerance = .01f, TotalScoreCutoff = 0f, };
        var database = new MoleculeDataBase(
            new List<MoleculeMsReference> { Reference(0, SulfurFormula, SulfurMz), Reference(1, OtherFormula, OtherMz), }, "TextDB", DataBaseSource.Text, SourceType.TextDB, string.Empty);
        var annotator = new LcmsTextDBAnnotator(database, parameter, "TextDB", 0);
        var factory = new AnnotationQueryFactory(annotator, new PeakPickBaseParameter(), parameter, ignoreIsotopicPeak: false);
        var peak = new ChromatogramPeakFeature { PrecursorMz = MeasuredMz, ChromXs = new ChromXs(5d), };

        return factory.Create(peak, new MSScanProperty { PrecursorMz = MeasuredMz, }, MeasuredSpectrum(), new IonFeatureCharacter(), parameter).FindCandidates().ToList();
    }

    /// <summary>The spectrum of the sulfur compound: 13C, 15N and 33S in M+1, two 34S and the 13C2 in M+2.</summary>
    private static RawPeakElement[] MeasuredSpectrum() {
        return new[] {
            new RawPeakElement { Mz = MeasuredMz, Intensity = 10000, },
            new RawPeakElement { Mz = MeasuredMz + MassDiffDictionary.C13_C12, Intensity = 1210, },
            new RawPeakElement { Mz = MeasuredMz + MassDiffDictionary.S34_S32, Intensity = 895, },
            new RawPeakElement { Mz = MeasuredMz + MassDiffDictionary.C13_C12_Plus_C13_C12, Intensity = 40, },
        };
    }

    private static MoleculeMsReference Reference(int id, string formula, double mz) {
        return new MoleculeMsReference {
            ScanID = id, Name = formula, PrecursorMz = mz, ChromXs = new ChromXs(5d),
            IsotopicPeaks = IsotopeCalculator.GetAccurateIsotopeProperty(formula, 2, IupacResourceParser.GetIUPACDatabase())!.IsotopeProfile,
        };
    }
}
