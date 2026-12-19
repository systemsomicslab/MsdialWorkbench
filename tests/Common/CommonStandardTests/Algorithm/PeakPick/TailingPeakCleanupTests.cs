using CompMs.Common.Components;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.Common.Algorithm.PeakPick.Tests;

[TestClass]
public class TailingPeakCleanupTests
{
    [TestMethod]
    public void RejectsOnlySmallNarrowProtrusionOnAnUnresolvedTail() {
        using var trace = CreateTrace();
        var parent = Peak(0, 10, 30);
        var spike = Peak(30, 40, 50);
        var peaks = new List<PeakDetectionResult> { parent, spike };

        var result = TailingPeakCleanup.RemoveArtifacts(peaks, trace);

        CollectionAssert.AreEqual(new[] { parent }, result);
        Assert.AreEqual(2, peaks.Count, "Do not mutate the input list or retained peak quantification.");
        Assert.AreEqual(30, parent.ScanNumAtRightPeakEdge);
    }

    [TestMethod]
    public void KeepsResolvedSmallPeakAfterBaselineReturn() {
        using var trace = CreateTrace(baselineReturn: true);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace));
    }

    [TestMethod]
    public void KeepsBroadShoulderAndLargeSecondPeak() {
        foreach (var (broad, large) in new[] { (true, false), (false, true) }) {
            using var trace = CreateTrace(broad: broad, large: large);
            var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 55) };
            Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace));
        }
    }

    [TestMethod]
    public void KeepsIsolatedPeakAndInvalidOrNonFiniteEvidence() {
        using var trace = CreateTrace();
        var single = new List<PeakDetectionResult> { Peak(30, 40, 50) };
        Assert.AreSame(single, TailingPeakCleanup.RemoveArtifacts(single, trace));
        var invalid = new List<PeakDetectionResult> { Peak(-1, 10, 30), Peak(30, 40, 50) };
        Assert.AreSame(invalid, TailingPeakCleanup.RemoveArtifacts(invalid, trace));
        using var nonFinite = CreateTrace(nonFinite: true);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, nonFinite));
    }

    [TestMethod]
    public void DoesNotTreatAnEarlierSmallPeakAsATailingArtifact() {
        using var trace = new Chromatogram(Enumerable.Range(0, 60)
            .Select(i => new ValuePeak(i, i * .01, 147d, i < 30 ? 100d : 1000d)), ChromXType.RT, ChromXUnit.Min);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 20), Peak(30, 40, 50) };
        Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace));
    }

    [DataTestMethod]
    [DataRow(0d)]
    [DataRow(.1d)]
    public void KeepsNarrowPeakOnFlatOrRisingBackground(double slope) {
        using var original = CreateTrace();
        using var trace = new Chromatogram(Enumerable.Range(0, original.Length).Select(i =>
            new ValuePeak(i, i * .01, 147d, i < 20 ? original.Intensity(i)
                : 150d + slope * (i - 20) + 12d * Math.Max(0d, 1d - Math.Abs(i - 40) / 2d))), ChromXType.RT, ChromXUnit.Min);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace));
    }

    private static PeakDetectionResult Peak(int left, int top, int right) => new() {
        ScanNumAtLeftPeakEdge = left, ScanNumAtPeakTop = top, ScanNumAtRightPeakEdge = right,
    };

    private static Chromatogram CreateTrace(bool baselineReturn = false, bool broad = false, bool large = false, bool nonFinite = false) {
        var values = Enumerable.Range(0, 65).Select(i => {
            double value;
            if (i <= 10) value = i * 100d;
            else if (i <= 20) value = 1000d - (i - 10) * 85d;
            else value = 150d - (i - 20) * 2d;
            if (baselineReturn && i >= 25) value = 0d;
            var width = broad ? 12d : 2d;
            var bump = (baselineReturn || large ? 500d : 12d) * Math.Max(0d, 1d - Math.Abs(i - 40) / width);
            return new ValuePeak(i, i * .01, 147d, nonFinite && i == 20 ? double.NaN : Math.Max(0d, value + bump));
        });
        return new Chromatogram(values, ChromXType.RT, ChromXUnit.Min);
    }
}
