using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcImMsApi.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.MsdialLcImMsApi.Algorithm.Annotation.Tests;

/// <summary>
/// The isotope similarity is 1 minus the sum of the differences, so it is below 0 for the worst mismatches (a library compound with Cl
/// or Br and a measured ion without it). Such a term counts as 0; only -1, nothing to compare, leaves the term out. In lipidomics the term weighs a tenth of the others.
/// </summary>
[TestClass]
public class IsotopeMismatchTests
{
    [DataTestMethod]
    [DataRow(-.05f, .5, TargetOmics.Metabolomics)]
    [DataRow(0f, .5, TargetOmics.Metabolomics)]
    [DataRow(.5f, .75, TargetOmics.Metabolomics)]
    [DataRow(-1f, 1d, TargetOmics.Metabolomics)]
    [DataRow(-.05f, 1 / 1.1, TargetOmics.Lipidomics)]
    [DataRow(.5f, 1.05 / 1.1, TargetOmics.Lipidomics)]
    [DataRow(-1f, 1d, TargetOmics.Lipidomics)]
    public void MspAnnotator(float isotopeSimilarity, double expected, TargetOmics omics) {
        var annotator = new LcimmsMspAnnotator(Library(DataBaseSource.Msp, SourceType.MspDB), new MsRefSearchParameterBase(), omics, "DB", 0);

        Assert.AreEqual(expected, annotator.CalculateAnnotatedScore(Result(isotopeSimilarity)), 1e-6);
        Assert.AreEqual(expected, annotator.CalculateSuggestedScore(Result(isotopeSimilarity)), 1e-6);
    }

    [DataTestMethod]
    [DataRow(-.05f, .5, TargetOmics.Metabolomics)]
    [DataRow(0f, .5, TargetOmics.Metabolomics)]
    [DataRow(.5f, .75, TargetOmics.Metabolomics)]
    [DataRow(-1f, 1d, TargetOmics.Metabolomics)]
    [DataRow(-.05f, 1 / 1.1, TargetOmics.Lipidomics)]
    [DataRow(.5f, 1.05 / 1.1, TargetOmics.Lipidomics)]
    [DataRow(-1f, 1d, TargetOmics.Lipidomics)]
    public void TextAnnotator(float isotopeSimilarity, double expected, TargetOmics omics) {
        var annotator = new LcimmsTextDBAnnotator(Library(DataBaseSource.Text, SourceType.TextDB), new MsRefSearchParameterBase(), "DB", 0, omics);

        Assert.AreEqual(expected, annotator.CalculateAnnotatedScore(Result(isotopeSimilarity)), 1e-6);
        Assert.AreEqual(expected, annotator.CalculateSuggestedScore(Result(isotopeSimilarity)), 1e-6);
    }

    [DataTestMethod]
    [DataRow(.75, TargetOmics.Metabolomics)]
    [DataRow(1.05 / 1.1, TargetOmics.Lipidomics)]
    public void TheTextAnnotatorOfAProjectKnowsItsOmics(double expected, TargetOmics omics) {
        var library = Library(DataBaseSource.Text, SourceType.TextDB);
        var annotator = (LcimmsTextDBAnnotator)new StandardRestorationKey("DB", 0, new MsRefSearchParameterBase(), SourceType.TextDB).Accept(new LcimmsLoadAnnotatorVisitor(new MsdialLcImMsParameter { TargetOmics = omics, }), library);

        Assert.AreEqual(expected, annotator.CalculateAnnotatedScore(Result(.5f)), 1e-6);
    }

    private static MsScanMatchResult Result(float isotopeSimilarity) => new() { AcurateMassSimilarity = 1, MatchedPeaksPercentage = -1, IsotopeSimilarity = isotopeSimilarity, };

    private static MoleculeDataBase Library(DataBaseSource source, SourceType type) => new(Enumerable.Empty<MoleculeMsReference>(), "DB", source, type, "DB");
}
