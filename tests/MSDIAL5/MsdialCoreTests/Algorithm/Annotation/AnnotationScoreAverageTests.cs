using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.MsdialCore.Algorithm.Annotation.Tests;

[TestClass]
public class AnnotationScoreAverageTests
{
    [DataTestMethod]
    [DataRow(TargetOmics.Metabolomics, 2d / 3)]
    [DataRow(TargetOmics.Lipidomics, 1.55 / 2.1)]
    public void OnlyInLipidomicsTheIsotopePatternWeighsATenth(TargetOmics omics, double expected) {
        Assert.AreEqual(expected, AnnotationScoreAverage.WithIsotope(new[] { .9, .6, }, Isotope(.5f), omics), 1e-9);
    }

    [DataTestMethod]
    [DataRow(TargetOmics.Metabolomics)]
    [DataRow(TargetOmics.Lipidomics)]
    public void AnIsotopePatternThatWasNotComparedIsLeftOut(TargetOmics omics) {
        Assert.AreEqual(.75, AnnotationScoreAverage.WithIsotope(new[] { .9, .6, }, Isotope(-1f), omics), 1e-9);
        Assert.AreEqual(0, AnnotationScoreAverage.WithIsotope(new double[0], Isotope(-1f), omics));
    }

    [TestMethod]
    public void ALipidWithTheBetterMassWinsOverOneWithASlightlyBetterIsotopePattern() {
        var closer = AnnotationScoreAverage.WithIsotope(new[] { .95, }, Isotope(.80f), TargetOmics.Lipidomics);
        var farther = AnnotationScoreAverage.WithIsotope(new[] { .85, }, Isotope(.95f), TargetOmics.Lipidomics);

        Assert.IsTrue(closer > farther);
    }

    [TestMethod]
    public void AmongLipidsWithTheSameMassTheBetterIsotopePatternWins() {
        var better = AnnotationScoreAverage.WithIsotope(new[] { .9, }, Isotope(.95f), TargetOmics.Lipidomics);
        var worse = AnnotationScoreAverage.WithIsotope(new[] { .9, }, Isotope(.80f), TargetOmics.Lipidomics);

        Assert.IsTrue(better > worse);
    }

    private static MsScanMatchResult Isotope(float similarity) => new() { IsotopeSimilarity = similarity, };
}
