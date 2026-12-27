using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.MsdialLcImMsApi.Algorithm.Annotation.Tests;

/// <summary>
/// The isotope similarity is 1 minus the sum of the differences, so it is below 0 for the worst mismatches (a library compound with Cl
/// or Br and a measured ion without it). Such a term counts as 0; only -1, nothing to compare, leaves the term out.
/// </summary>
[TestClass]
public class IsotopeMismatchTests
{
    [DataTestMethod]
    [DataRow(-.05f, .5)]
    [DataRow(0f, .5)]
    [DataRow(.5f, .75)]
    [DataRow(-1f, 1d)]
    public void MspAnnotator(float isotopeSimilarity, double expected) {
        var annotator = new LcimmsMspAnnotator(Library(DataBaseSource.Msp, SourceType.MspDB), new MsRefSearchParameterBase(), TargetOmics.Metabolomics, "DB", 0);

        Assert.AreEqual(expected, annotator.CalculateAnnotatedScore(Result(isotopeSimilarity)), 1e-6);
        Assert.AreEqual(expected, annotator.CalculateSuggestedScore(Result(isotopeSimilarity)), 1e-6);
    }

    [DataTestMethod]
    [DataRow(-.05f, .5)]
    [DataRow(0f, .5)]
    [DataRow(.5f, .75)]
    [DataRow(-1f, 1d)]
    public void TextAnnotator(float isotopeSimilarity, double expected) {
        var annotator = new LcimmsTextDBAnnotator(Library(DataBaseSource.Text, SourceType.TextDB), new MsRefSearchParameterBase(), "DB", 0);

        Assert.AreEqual(expected, annotator.CalculateAnnotatedScore(Result(isotopeSimilarity)), 1e-6);
        Assert.AreEqual(expected, annotator.CalculateSuggestedScore(Result(isotopeSimilarity)), 1e-6);
    }


    private static MsScanMatchResult Result(float isotopeSimilarity) => new() { AcurateMassSimilarity = 1, MatchedPeaksPercentage = -1, IsotopeSimilarity = isotopeSimilarity, };

    private static MoleculeDataBase Library(DataBaseSource source, SourceType type) => new(Enumerable.Empty<MoleculeMsReference>(), "DB", source, type, "DB");
}
