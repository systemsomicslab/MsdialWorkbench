using CompMs.Common.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;

namespace CompMs.Common.Algorithm.Scoring.Tests;

[TestClass]
public class MsScanMatchingBoundaryFixTests
{
    private const double Bin = 0.5d;

    [TestMethod]
    public void LastReferencePeakAtPlusHalf_IsNotRecountedInNextWindow() {
        var query = CreateQuery((50, 50), (57.5, 100));
        var reference = CreateReference((50, 50), (57, 100));

        // Window 50 matches (0.5, 0.5); window 57 sees only ref 1.0; window 57.5 sees only query 1.0.
        var expectedWeighted = Math.Pow(0.5d * 50d, 2) / (0.5d * 50d + 1d * 57.5d) / (0.5d * 50d) * 0.88d;
        Assert.AreEqual(expectedWeighted, MsScanMatching.GetWeightedDotProduct(query, reference, Bin, 0d, double.MaxValue), 1e-15d);
        Assert.AreEqual(1d / 9d, MsScanMatching.GetSimpleDotProduct(query, reference, Bin, 0d, double.MaxValue), 1e-15d);
        CollectionAssert.AreEqual(new[] { 0.5d, 1d },
            MsScanMatching.GetMatchedPeaksScores(query, reference, Bin, 0d, double.MaxValue));
    }

    [TestMethod]
    public void LastQueryPeakAtPlusHalf_IsNotRecountedInWeightedWindow() {
        var query = CreateQuery((50, 50), (57, 100));
        var reference = CreateReference((50, 50), (57.5, 100));

        // In weighted scoring, window 57 consumes query 57 before window 57.5 runs; window 57.5 has zero query intensity and is skipped.
        var expectedWeighted = Math.Pow(0.5d * 50d, 2) / (0.5d * 50d + 1d * 57d) / (0.5d * 50d) * 0.88d;
        Assert.AreEqual(expectedWeighted, MsScanMatching.GetWeightedDotProduct(query, reference, Bin, 0d, double.MaxValue), 1e-15d);
        // Reference-driven reverse and matched-peak scoring focus only on 50 and 57.5, so query 57 is consumed once at 57.5.
        Assert.AreEqual(0.88d, MsScanMatching.GetReverseDotProduct(query, reference, Bin, 0d, double.MaxValue), 1e-15d);
        CollectionAssert.AreEqual(new[] { 1d, 2d },
            MsScanMatching.GetMatchedPeaksScores(query, reference, Bin, 0d, double.MaxValue));
    }

    [DataTestMethod]
    [DataRow(0.49d, 1d, 1d)]
    [DataRow(-0.49d, 1d, 1d)]
    [DataRow(0.50d, 0d, 0d)]
    [DataRow(-0.50d, 1d, 1d)]
    public void ReferenceDrivenWindowsMakeTheHalfOpenBoundaryExplicit(double queryOffset, double expectedRatio, double expectedCount) {
        var query = CreateQuery((100d + queryOffset, 100d));
        var reference = CreateReference((100d, 100d));

        CollectionAssert.AreEqual(new[] { expectedRatio, expectedCount },
            MsScanMatching.GetMatchedPeaksScores(query, reference, Bin, 0d, double.MaxValue));
    }

    [TestMethod]
    public void OverlappingReferenceBins_ConsumeQueryPeakOnce() {
        var query = CreateQuery((100.03, 20));
        var reference = CreateReference((100.00, 20), (100.06, 20));

        // GetReverseDotProduct skips bins where reference intensity < 0.01, so bin 100.06 still contributes to scalarR while query 100.03 is consumed only at 100.00.
        var expectedReverse = Math.Pow(100d, 2) / 100d / (100d + 100.06d) * 0.88d;
        Assert.AreEqual(expectedReverse, MsScanMatching.GetReverseDotProduct(query, reference, 0.05d, 0d, double.MaxValue), 1e-15d);
        CollectionAssert.AreEqual(new[] { 0.5d, 1d },
            MsScanMatching.GetMatchedPeaksScores(query, reference, 0.05d, 0d, double.MaxValue));
    }

    [TestMethod]
    public void TailRescan_DoesNotThrowOrLoopWhenOneSpectrumEndsEarly() {
        var query = CreateQuery((50, 100), (60, 50));
        var reference = CreateReference((50, 100), (70, 40), (90, 30), (120, 20), (150, 10));

        Assert.AreEqual(1d, MsScanMatching.GetMatchedPeaksScores(query, reference, Bin, 0d, double.MaxValue)[1], 0d);
        Assert.IsTrue(MsScanMatching.GetWeightedDotProduct(query, reference, Bin, 0d, double.MaxValue) > 0d);
        Assert.IsTrue(MsScanMatching.GetReverseDotProduct(query, reference, Bin, 0d, double.MaxValue) > 0d);

        // Reverse exhaustion: query has a longer tail than reference.
        var longQuery = CreateQuery((50, 100), (70, 40), (90, 30), (120, 20), (150, 10));
        var shortReference = CreateReference((50, 100), (60, 50));
        Assert.AreEqual(0.5d, MsScanMatching.GetMatchedPeaksScores(longQuery, shortReference, Bin, 0d, double.MaxValue)[0], 0d);
        Assert.IsTrue(MsScanMatching.GetWeightedDotProduct(longQuery, shortReference, Bin, 0d, double.MaxValue) > 0d);
        Assert.IsTrue(MsScanMatching.GetReverseDotProduct(longQuery, shortReference, Bin, 0d, double.MaxValue) > 0d);
    }

    [TestMethod]
    public void HighResNarrowTolerance_PreservesDistinctPeaksAndSingleConsumption() {
        var query = CreateQuery((73.028, 100), (73.047, 100));
        var exactReference = CreateReference((73.028, 100), (73.047, 100));
        CollectionAssert.AreEqual(new[] { 1d, 2d },
            MsScanMatching.GetMatchedPeaksScores(query, exactReference, 0.01d, 0d, double.MaxValue));
        Assert.AreEqual(0.88d,
            MsScanMatching.GetWeightedDotProduct(query, exactReference, 0.01d, 0d, double.MaxValue), 1e-15d);

        // Reference sits halfway between two distinct HR ions with bin = 0.01:
        // left-closed [73.028, 73.048) consumes both 73.028 and 73.047 once.
        var shiftedQuery = CreateQuery((73.038, 100));
        var splitReference = CreateReference((73.029, 100), (73.047, 100));
        CollectionAssert.AreEqual(new[] { 0.5d, 1d },
            MsScanMatching.GetMatchedPeaksScores(shiftedQuery, splitReference, 0.01d, 0d, double.MaxValue));
    }

    [TestMethod]
    public void NonPositiveOrNonFiniteBinReturnsUnmatchedInsteadOfLooping() {
        var query = CreateQuery((50, 100));
        var reference = CreateReference((50, 100));

        foreach (var bin in new[] { 0d, -0.01d, double.NaN, double.PositiveInfinity }) {
            CollectionAssert.AreEqual(new[] { -1d, -1d },
                MsScanMatching.GetMatchedPeaksScores(query, reference, bin, 0d, double.MaxValue));
            Assert.AreEqual(-1d, MsScanMatching.GetWeightedDotProduct(query, reference, bin, 0d, double.MaxValue));
            Assert.AreEqual(-1d, MsScanMatching.GetSimpleDotProduct(query, reference, bin, 0d, double.MaxValue));
            Assert.AreEqual(-1d, MsScanMatching.GetReverseDotProduct(query, reference, bin, 0d, double.MaxValue));
        }
    }

    [TestMethod]
    public void PositiveBinTooSmallToAdvanceMzReturnsUnmatchedInsteadOfLoopingOrThrowing() {
        var query = CreateQuery((100, 100), (150, 150));
        var reference = CreateReference((100, 100), (150, 150));
        const double subUlpBin = 1e-30;

        CollectionAssert.AreEqual(new[] { -1d, -1d },
            MsScanMatching.GetMatchedPeaksScores(query, reference, subUlpBin, 0d, double.MaxValue));
        Assert.AreEqual(-1d, MsScanMatching.GetWeightedDotProduct(query, reference, subUlpBin, 0d, double.MaxValue));
        Assert.AreEqual(-1d, MsScanMatching.GetSimpleDotProduct(query, reference, subUlpBin, 0d, double.MaxValue));
        Assert.AreEqual(-1d, MsScanMatching.GetReverseDotProduct(query, reference, subUlpBin, 0d, double.MaxValue));
    }

    private static MSScanProperty CreateQuery(params (double Mass, double Intensity)[] values) => new() {
        Spectrum = CreatePeaks(values),
    };

    private static MoleculeMsReference CreateReference(params (double Mass, double Intensity)[] values) => new() {
        Spectrum = CreatePeaks(values),
    };

    private static List<SpectrumPeak> CreatePeaks(params (double Mass, double Intensity)[] values) {
        var peaks = new List<SpectrumPeak>(values.Length);
        foreach (var (mass, intensity) in values) {
            peaks.Add(new SpectrumPeak(mass, intensity));
        }
        return peaks;
    }
}
