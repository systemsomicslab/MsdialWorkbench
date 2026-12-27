using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Annotation.Tests;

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
    public void MassAnnotator(float isotopeSimilarity, double expected, TargetOmics omics) {
        var annotator = new MassAnnotator(Library(DataBaseSource.Msp, SourceType.MspDB), new MsRefSearchParameterBase(), omics, SourceType.MspDB, "DB", 0);

        Assert.AreEqual(expected, annotator.CalculateAnnotatedScore(Result(isotopeSimilarity)), 1e-6);
        Assert.AreEqual(expected, annotator.CalculateSuggestedScore(Result(isotopeSimilarity)), 1e-6);
    }


    private static MsScanMatchResult Result(float isotopeSimilarity) => new() { AcurateMassSimilarity = 1, MatchedPeaksPercentage = -1, IsotopeSimilarity = isotopeSimilarity, };

    private static MoleculeDataBase Library(DataBaseSource source, SourceType type) => new(Enumerable.Empty<MoleculeMsReference>(), "DB", source, type, "DB");
}
