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
    private static readonly TailingPeakCleanupStrength[] Profiles = {
        TailingPeakCleanupStrength.Conservative, TailingPeakCleanupStrength.Balanced, TailingPeakCleanupStrength.Strong,
    };

    [DataTestMethod]
    [DataRow(12d, 0)]
    [DataRow(45d, 1)]
    [DataRow(100d, 2)]
    [DataRow(190d, 3)]
    public void IncreasingStrengthOnlyAddsRejections(double amplitude, int firstRejection) {
        using var trace = CreateTrace(amplitude: amplitude);
        var parent = Peak(0, 10, 30);
        var candidate = Peak(30, 40, 50);
        var peaks = new List<PeakDetectionResult> { candidate, parent };
        foreach (var profile in Profiles) {
            var result = TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile);
            if ((int)profile < firstRejection) Assert.AreSame(peaks, result);
            else CollectionAssert.AreEqual(new[] { parent }, result);
            CollectionAssert.AreEqual(new[] { candidate, parent }, peaks);
            Assert.AreEqual(40, candidate.ScanNumAtPeakTop);
        }
    }

    [DataTestMethod]
    [DataRow(0, .2, .2, .5, 6d, .1)]
    [DataRow(1, .3, .4, 1d, 8d, .08)]
    [DataRow(2, .5, .6, 1.5, 10d, .04)]
    public void PresetsCompareWithTheRatiosTheyWereReleasedWith(int strength, double height, double prominence, double width, double distance, double decline) {
        // The limits are shown and saved as percentages. The comparisons must see the same doubles as before, or a peak
        // on the edge of a limit would change sides in an existing project.
        var preset = TailingPeakCleanupOptions.ForStrength((TailingPeakCleanupStrength)strength);
        CollectionAssert.AreEqual(
            new[] { height, prominence, width, distance, decline, 3d }.Select(BitConverter.DoubleToInt64Bits).ToArray(),
            new[] { preset.MaxHeightRatio, preset.MaxProminenceRatio, preset.MaxWidthRatio, preset.MaxDistance, preset.MinDeclineRatio, preset.MinRawSupport }
                .Select(BitConverter.DoubleToInt64Bits).ToArray());
        Assert.AreEqual((TailingPeakCleanupStrength)strength, preset.FindPreset());
    }

    [TestMethod]
    public void EveryLimitDecidesOnItsOwn() {
        // The spike is 122/1000 of the larger peak high. One number moved past what the spike has keeps it.
        using var trace = CreateTrace();
        using var noisy = Raw(trace, 5);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        List<PeakDetectionResult> Clean(TailingPeakCleanupOptions options) => TailingPeakCleanup.RemoveArtifacts(peaks, trace, options, noisy);
        CollectionAssert.AreEqual(new[] { peaks[0] }, Clean(new(20, 20, 50, 6, 10, 3)));
        CollectionAssert.AreEqual(new[] { peaks[0] }, Clean(new(13, 20, 50, 6, 10, 3)), "Still higher than the spike.");
        foreach (var options in new TailingPeakCleanupOptions[] {
            new(12, 20, 50, 6, 10, 3), new(20, 2, 50, 6, 10, 3), new(20, 20, 5, 6, 10, 3),
            new(20, 20, 50, 1, 10, 3), new(20, 20, 50, 6, 100, 3), new(20, 20, 50, 6, 10, 0),
        }) {
            Assert.AreSame(peaks, Clean(options));
            Assert.IsNull(options.FindPreset());
        }
    }

    [TestMethod]
    public void EvidenceIsWhatTheLimitsAreComparedWith() {
        using var trace = CreateTrace();
        using var noisy = Raw(trace, 5);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        var evidence = new Dictionary<PeakDetectionResult, TailingPeakEvidence>();
        TailingPeakCleanup.RemoveArtifacts(peaks, trace, TailingPeakCleanupOptions.ForStrength(TailingPeakCleanupStrength.Conservative), noisy, evidence);
        var measured = evidence.Single();
        Assert.AreSame(peaks[1], measured.Key);
        Assert.AreSame(peaks[0], measured.Value.LargerPeak);
        // The larger peak is 1000 high, 11 scans wide at half height and its top is 30 scans before the spike, which is
        // 122 high and follows a valley of 114.
        Assert.AreEqual(12.2, measured.Value.HeightPercent, 1e-9);
        Assert.AreEqual(100d * 8 / 122, measured.Value.ProminencePercent, 1e-9);
        Assert.AreEqual(30d / 11, measured.Value.Distance, 1e-9);
        // Each limit set to the measured value still removes; a little below keeps, and the reverse for the decline.
        List<PeakDetectionResult> Clean(double scale, int which) {
            double Limit(int i, double value) => i == which ? value * scale : value;
            var e = measured.Value;
            return TailingPeakCleanup.RemoveArtifacts(peaks, trace, new TailingPeakCleanupOptions(Limit(0, e.HeightPercent * 1.000001),
                Limit(1, e.ProminencePercent * 1.000001), Limit(2, e.WidthPercent * 1.000001), Limit(3, e.Distance * 1.000001),
                Limit(4, e.DeclinePercent * .999999), Limit(5, e.RawSupport.Value * 1.000001)), noisy);
        }
        Assert.AreEqual(1, Clean(1, -1).Count);
        for (int i = 0; i < 6; i++) Assert.AreEqual(2, Clean(i == 4 ? 1.01 : .99, i).Count, i.ToString());
    }

    [TestMethod]
    public void RawSupportIsAdjustable() {
        using var trace = CreateTrace();
        using var quiet = Raw(trace, .1);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace, new TailingPeakCleanupOptions(20, 20, 50, 6, 10), quiet));
        CollectionAssert.AreEqual(new[] { peaks[0] },
            TailingPeakCleanup.RemoveArtifacts(peaks, trace, new TailingPeakCleanupOptions(20, 20, 50, 6, 10, 1000), quiet));
    }

    [DataTestMethod]
    [DataRow(-1d, 20d, 50d, 6d, 10d, 3d)]
    [DataRow(101d, 20d, 50d, 6d, 10d, 3d)]
    [DataRow(20d, double.NaN, 50d, 6d, 10d, 3d)]
    [DataRow(20d, 20d, 1001d, 6d, 10d, 3d)]
    [DataRow(20d, 20d, 50d, 101d, 10d, 3d)]
    [DataRow(20d, 20d, 50d, 6d, double.PositiveInfinity, 3d)]
    [DataRow(20d, 20d, 50d, 6d, 10d, -3d)]
    public void LimitsOutsideTheirRangeAreRefused(double height, double prominence, double width, double distance, double decline, double support) {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new TailingPeakCleanupOptions(height, prominence, width, distance, decline, support));
    }

    [TestMethod]
    public void LocalNoiseWindowUsesElapsedTimeAndRequiresTwelveResiduals() {
        using var source = CreateTrace();
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        // Parent FWHM spans 11 time units. Scans 28..38 precede the half-bump
        // crossing at 39. After crossing 41, only scan 42 can fall before the gap.
        foreach (int gapStart in new[] { 42, 43 }) {
            using var trace = new Chromatogram(Enumerable.Range(0, source.Length).Select(i =>
                new ValuePeak(i, i < gapStart ? i : i + 12, 147d, source.Intensity(i))), ChromXType.RT, ChromXUnit.Min);
            using var raw = Raw(trace, 5);
            foreach (var profile in Profiles) {
                var result = TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile, raw);
                if (gapStart == 42) Assert.AreSame(peaks, result, "Eleven residuals cannot support rejection.");
                else CollectionAssert.AreEqual(new[] { peaks[0] }, result, "Twelve residuals with positive MAD.");
            }
        }
    }

    [TestMethod]
    public void UndefinedStrengthDoesNotSilentlySelectAProfile() {
        var invalid = (TailingPeakCleanupStrength)3;
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => TailingPeakCleanupOptions.ForStrength(invalid));
        using var trace = CreateTrace();
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => TailingPeakCleanup.RemoveArtifacts(peaks, trace, invalid));
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AsymmetricallySampledGaussianIsProtectedButMatchedSingleScanSpikeIsNot(bool gaussian) {
        // Same descending tail, apex and noisy flanks. Only the early neighbor
        // samples the Gaussian strongly; a lone high scan cannot establish a peak.
        double[] noise = { 2, -2, 1, -1 };
        using var raw = new Chromatogram(Enumerable.Range(0, 65).Select(i => {
            double t = i == 39 ? 39.35 : i == 41 ? 41.25 : i;
            double tail = i <= 10 ? 100 * t : i <= 20 ? 1000 - 85 * (t - 10) : 190 - 2 * t;
            double signal = gaussian ? 26 * Math.Exp(-.5 * Math.Pow((t - 40) / .65, 2)) : i == 40 ? 26 : 0;
            return new ValuePeak(i, t / 64, 147d, tail + signal + noise[i % noise.Length]);
        }), ChromXType.RT, ChromXUnit.Min);
        using var trace = raw.ChromatogramSmoothing(SmoothingMethod.LinearWeightedMovingAverage, 1);
        Assert.IsTrue(trace.Intensity(39) < trace.Intensity(40) && trace.Intensity(40) > trace.Intensity(41));
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        foreach (var profile in Profiles) {
            CollectionAssert.AreEqual(new[] { peaks[0] }, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile),
                "Geometry alone must reject both controls.");
            var result = TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile, raw);
            if (gaussian) Assert.AreSame(peaks, result);
            else CollectionAssert.AreEqual(new[] { peaks[0] }, result);
        }
    }

    [TestMethod]
    public void LocalNoiseSeparatesWeakBumpFromSupportedSmallCoeluter() {
        using var trace = CreateTrace();
        using var noisy = Raw(trace, 5);
        using var quiet = Raw(trace, .1);
        using var invalid = CreateTrace(nonFinite: true);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(30, 40, 50) };
        foreach (var profile in Profiles) {
            CollectionAssert.AreEqual(new[] { peaks[0] }, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile, noisy));
            Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile, quiet));
            Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile, trace), "Zero MAD");
            Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile, invalid));
        }
    }

    private static Chromatogram Raw(Chromatogram trace, double scale) =>
        new Chromatogram(Enumerable.Range(0, trace.Length).Select(i =>
            new ValuePeak(i, trace.Time(i), 147d, Math.Max(0, trace.Intensity(i)
                + (Math.Abs(i - 40) <= 1 ? 0 : (i % 5 - 2) * scale)))), ChromXType.RT, ChromXUnit.Min);

    [TestMethod]
    public void RejectedMiddlePeakStillSuppliesEvidenceForLaterBump() {
        // The last bump lies below the first parent's baseline, so only the middle peak can reject it.
        using var trace = new Chromatogram(Enumerable.Range(0, 90).Select(i => {
            double tail = i <= 10 ? 100 + 100 * i : i <= 20 ? 1100 - 86 * (i - 10) : Math.Max(0, 240 - 4 * (i - 20));
            double middle = 65 * Math.Max(0, 1 - Math.Abs(i - 40) / 5d);
            double bump = 10 * Math.Max(0, 1 - Math.Abs(i - 73) / 2d);
            return new ValuePeak(i, i * .01, 147, tail + middle + bump);
        }), ChromXType.RT, ChromXUnit.Min);
        var peaks = new List<PeakDetectionResult> { Peak(0, 10, 30), Peak(35, 40, 80), Peak(68, 73, 78) };
        CollectionAssert.AreEqual(new[] { peaks[0], peaks[1] }, TailingPeakCleanup.RemoveArtifacts(peaks, trace, Profiles[0]));
        foreach (var profile in Profiles.Skip(1)) {
            CollectionAssert.AreEqual(new[] { peaks[0] }, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile));
        }
    }

    [TestMethod]
    public void KeepsBroadGaussianOnRaisedTail() {
        using var trace = new Chromatogram(Enumerable.Range(0, 220).Select(i =>
            new ValuePeak(i, i * .01, 147d, 10 + 1000 * Math.Exp(-.5 * Math.Pow((i - 40) / 8d, 2))
                + 40 * Math.Exp(-Math.Abs(i - 40) / (i >= 40 ? 80d : 5d))
                + 10 * Math.Exp(-.5 * Math.Pow((i - 120) / 12d, 2)))), ChromXType.RT, ChromXUnit.Min);
        var peaks = new List<PeakDetectionResult> { Peak(10, 40, 75), Peak(80, 117, 180) };
        foreach (var profile in Profiles) Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile));
    }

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
        foreach (var profile in Profiles) Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile));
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
        foreach (var profile in Profiles) Assert.AreSame(peaks, TailingPeakCleanup.RemoveArtifacts(peaks, trace, profile));
    }

    private static PeakDetectionResult Peak(int left, int top, int right) => new() {
        ScanNumAtLeftPeakEdge = left, ScanNumAtPeakTop = top, ScanNumAtRightPeakEdge = right,
    };

    private static Chromatogram CreateTrace(bool baselineReturn = false, bool broad = false, bool large = false, bool nonFinite = false, double amplitude = 12d) {
        var values = Enumerable.Range(0, 65).Select(i => {
            double value;
            if (i <= 10) value = i * 100d;
            else if (i <= 20) value = 1000d - (i - 10) * 85d;
            else value = 150d - (i - 20) * 2d;
            if (baselineReturn && i >= 25) value = 0d;
            var width = broad ? 12d : 2d;
            var bump = (baselineReturn || large ? 500d : amplitude) * Math.Max(0d, 1d - Math.Abs(i - 40) / width);
            return new ValuePeak(i, i * .01, 147d, nonFinite && i == 20 ? double.NaN : Math.Max(0d, value + bump));
        });
        return new Chromatogram(values, ChromXType.RT, ChromXUnit.Min);
    }
}
