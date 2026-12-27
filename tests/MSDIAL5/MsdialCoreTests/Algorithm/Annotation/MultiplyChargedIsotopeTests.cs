using CompMs.Common.Algorithm.IsotopeCalc;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Annotation.Tests;

/// <summary>
/// The isotopes of a multiply charged library ion are read at 1/z of the spacing. An invented compound, C40H66N8O14 as [M+2H]2+, and
/// its own spectrum: read at the spacing of a singly charged ion, its M+2 would be compared with the M+1 of the library.
/// </summary>
[TestClass]
public class MultiplyChargedIsotopeTests
{
    private const double Mz = 442.24220;

    [TestMethod]
    public void MassAnnotator() {
        var parameter = new MsRefSearchParameterBase();
        var annotator = new MassAnnotator(Library(DataBaseSource.Msp, SourceType.MspDB), parameter, TargetOmics.Metabolomics, SourceType.MspDB, "DB", 0);

        Assert.AreEqual(1, Query(annotator, parameter).FindCandidates().Single().IsotopeSimilarity, .01);
    }

    [TestMethod]
    public void MsReferenceScorer() {
        var library = Library(DataBaseSource.Msp, SourceType.MspDB);
        var scorer = new MsReferenceScorer("DB", 0, TargetOmics.Metabolomics, SourceType.MspDB, CollisionType.CID, true, DataBaseSource.Msp);

        Assert.AreEqual(1, scorer.Score(Query(null, new MsRefSearchParameterBase()), library.Database.Single()).IsotopeSimilarity, .01);
    }

    [TestMethod]
    public void QueryWithoutASpectrumDoesNotCompareMultiplyChargedIons() {
        IsotopicPeak[] isotopes = [new() { RelativeAbundance = 100, }, new() { RelativeAbundance = 14, }];
        var property = new ChromatogramPeakFeature { PrecursorMz = Mz, };
        var query = new AnnotationQuery(property, new MSScanProperty(), isotopes, new IonFeatureCharacter(), new MsRefSearchParameterBase(), null);

        Assert.AreSame(isotopes, query.GetIsotopes(AdductIon.GetAdductIon("[M+H]+")));
        Assert.AreSame(isotopes, query.GetIsotopes(AdductIon.Default));
        Assert.AreSame(isotopes, query.GetIsotopes(null));
        Assert.IsNull(query.GetIsotopes(AdductIon.GetAdductIon("[M+2H]2+")));
    }

    private static AnnotationQuery Query(IMatchResultFinder<AnnotationQuery, MsScanMatchResult>? annotator, MsRefSearchParameterBase parameter) {
        // The factory needs an annotator to name itself; the scorer does not use it.
        annotator ??= new MassAnnotator(Library(DataBaseSource.Msp, SourceType.MspDB), parameter, TargetOmics.Metabolomics, SourceType.MspDB, "DB", 0);
        var factory = new AnnotationQueryFactory(annotator, new PeakPickBaseParameter(), parameter, ignoreIsotopicPeak: false);
        return factory.Create(new ChromatogramPeakFeature { PrecursorMz = Mz, }, new MSScanProperty { PrecursorMz = Mz, }, Spectrum(), new IonFeatureCharacter(), parameter);
    }

    private static MoleculeDataBase Library(DataBaseSource source, SourceType type) {
        var formula = FormulaStringParcer.OrganicElementsReader("C40H66N8O14");
        var adduct = AdductIon.GetAdductIon("[M+2H]2+");
        var reference = new MoleculeMsReference {
            Name = "A", PrecursorMz = Mz, Formula = formula, AdductType = adduct, IsotopicPeaks = LibraryIsotopicPeaks.Create(formula, adduct),
        };
        return new MoleculeDataBase([reference], "DB", source, type, "DB");
    }

    private static RawPeakElement[] Spectrum() {
        var step = MassDiffDictionary.C13_C12 / 2;
        return [
            new() { Mz = Mz, Intensity = 10000, }, new() { Mz = Mz + step, Intensity = 4750, }, new() { Mz = Mz + 2 * step, Intensity = 1392, },
            new() { Mz = Mz + 3 * step, Intensity = 304, }, new() { Mz = Mz + 4 * step, Intensity = 54, },
        ];
    }
}
