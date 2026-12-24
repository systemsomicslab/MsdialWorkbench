using CompMs.Common.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.Common.Algorithm.PeakPick.Tests;

/// <summary>
/// What the cleanup must take and, more important, what it must leave: all traces are synthetic, one scan per second.
/// </summary>
[TestClass]
public class LadderNoiseCleanupTests
{
    private const int Scans = 1200;
    private static readonly LadderNoiseCleanupOptions Options = LadderNoiseCleanupOptions.Default;

    [TestMethod]
    public void RandomFluctuationOfAPersistentIonIsRemoved() {
        var trace = Sum(_ => 1000d, Noise(150d, seed: 1));
        var rungs = Maxima(trace, minProminence: 20d);
        Assert.IsTrue(rungs.Count > 60, $"{rungs.Count} rungs");
        var verdicts = rungs.Select(rung => Judge(trace, rung).Verdict).ToArray();
        Assert.IsTrue(verdicts.Count(v => v == LadderNoiseVerdict.Ripple) >= .95 * rungs.Count, $"{verdicts.Count(v => v == LadderNoiseVerdict.Ripple)} of {rungs.Count}");
    }

    [DataTestMethod]
    [DataRow(3d)]
    [DataRow(12d)]
    [DataRow(60d)]
    public void ATruePeakOnALadderStaysWhenItStandsOut(double sigma) {
        // Three times the background high: prominence 75 % of the height. Broad ones carry ripples on their top.
        var trace = Sum(_ => 1000d, Noise(150d, seed: 2), Gauss(600, sigma, 3000d));
        int top = Highest(trace, 600 - (int)sigma, 600 + (int)sigma);
        var evidence = Judge(trace, Peak(top - (int)(3 * sigma), top, top + (int)(3 * sigma)));
        Assert.AreEqual(LadderNoiseVerdict.None, evidence.Verdict);
        Assert.IsTrue(evidence.ProminencePercent > 60d);
        Assert.IsNull(evidence.Ripples, "Not compared with the ripples at all.");
    }

    [TestMethod]
    public void AShallowPeakStaysWhenItRisesWellAboveTheRipples() {
        // A third as high as the background, so 25 % prominence: only the ripples can tell. Theirs is about 60.
        var trace = Sum(_ => 1000d, Noise(60d, seed: 3), Gauss(600, 6, 330d));
        var evidence = Judge(trace, Peak(585, Highest(trace, 597, 603), 615));
        Assert.AreEqual(LadderNoiseVerdict.None, evidence.Verdict);
        Assert.IsTrue(evidence.ProminencePercent < 30d);
        Assert.IsTrue(evidence.RippleRatio > 2.5d);

        // The same peak is removed when more is asked of it.
        var strict = new LadderNoiseCleanupOptions(minRippleRatio: 10);
        Assert.AreEqual(LadderNoiseVerdict.Ripple, Judge(trace, Peak(585, evidence.Top, 615), strict).Verdict);
    }

    [TestMethod]
    public void PeaksOnAQuietOrEmptyTraceStay() {
        foreach (var trace in new[] {
            Sum(Gauss(600, 5, 1000d)),
            // A peak of a few scans between zero gaps, as Orbitrap data have.
            Sum(i => i is >= 598 and <= 602 ? 500d - 100d * Math.Abs(i - 600) : 0d),
            // A close doublet with a valley at 80 % on a flat background, and four ripples far from it.
            Sum(_ => 100d, Gauss(600, 5, 1000d), Gauss(613, 5, 900d), Gauss(500, 4, 15d), Gauss(530, 4, 15d), Gauss(660, 4, 15d), Gauss(690, 4, 15d)),
        }) {
            foreach (var peak in Maxima(trace, minProminence: 100d)) {
                Assert.AreEqual(LadderNoiseVerdict.None, Judge(trace, peak).Verdict);
            }
        }
    }

    [TestMethod]
    public void TheNumberOfRipplesDecidesWhetherThereIsALadder() {
        // The peak is one of many small bumps: with four others it stays, with five it goes.
        for (int others = 4; others <= 5; others++) {
            var positions = new[] { 520, 547, 571, 632, 655 }.Take(others);
            var trace = Sum(_ => 1000d, i => positions.Append(600).Sum(position => 50d * Math.Exp(-.5 * Math.Pow((i - position) / 4d, 2))));
            var evidence = Judge(trace, Peak(590, 600, 610));
            Assert.AreEqual(others, evidence.Ripples);
            Assert.AreEqual(others == 4 ? LadderNoiseVerdict.None : LadderNoiseVerdict.Ripple, evidence.Verdict);
        }
    }

    [TestMethod]
    public void AnIsomerSeriesStaysAndAPulsationGoes() {
        // Both have twelve deep peaks of similar height at one m/z. Isomers elute at uneven distances.
        var isomers = new[] { 100, 133, 151, 190, 214, 251, 270, 312, 330, 374, 395, 441 };
        var pulsation = Enumerable.Range(0, 12).Select(i => 100 + 31 * i).ToArray();
        foreach (var (positions, expected) in new[] { (isomers, LadderNoiseVerdict.None), (pulsation, LadderNoiseVerdict.RegularLadder) }) {
            var trace = Sum(_ => 200d, i => positions.Select((position, k) => (900d + 40d * (k % 3)) * Math.Exp(-.5 * Math.Pow((i - position) / 4d, 2))).Sum());
            foreach (var position in positions) {
                var evidence = Judge(trace, Peak(position - 8, position, position + 8));
                Assert.AreEqual(expected, evidence.Verdict, position.ToString());
                if (expected == LadderNoiseVerdict.RegularLadder) {
                    Assert.AreEqual(31d / 60, evidence.Spacing.Value, 1e-9);
                    Assert.AreEqual(0d, evidence.SpacingVariationPercent.Value, 1e-9);
                }
                Assert.AreEqual(LadderNoiseVerdict.None, Judge(trace, Peak(position - 8, position, position + 8),
                    new LadderNoiseCleanupOptions(removeRegularLadders: false)).Verdict, "The ripple test alone keeps peaks as deep as these.");
            }
        }
    }

    /// <summary>
    /// Twelve isomers within 2.3 min, hardly resolved or as evenly spaced as here (11 %), stay by default. A known limit,
    /// not a wish: a dense series can look like a ladder, however clean the trace is, and with wider limits it loses its
    /// shallowest peaks or counts as a regular ladder.
    /// </summary>
    [DataTestMethod]
    [DataRow(12, 4.5, 2.5, 30, 10, 0, 0)]
    [DataRow(12, 3.5, 2.5, 30, 10, 0, 0)]
    [DataRow(6, 4.5, 2.5, 30, 10, 0, 0)]
    [DataRow(12, 4.5, 2, 40, 15, 4, 0)]
    [DataRow(12, 3.5, 2, 40, 15, 0, 7)]
    [DataRow(6, 4.5, 2, 40, 15, 0, 0)]
    [DataRow(6, 3.5, 2, 40, 15, 0, 0)]
    public void ADenseSeriesOfIsomersLosesPeaksOnlyWithWiderLimits(int count, double sigma, double ratio, double prominence, double variation, int ripples, int regular) {
        var positions = new[] { 600, 612, 626, 637, 650, 665, 676, 690, 702, 715, 726, 740 };
        var heights = new[] { 1000d, 800, 1100, 900, 1000, 700, 900, 1100, 800, 1000, 900, 1000 };
        var trace = Sum(i => Enumerable.Range(0, count).Sum(k => heights[k] * Math.Exp(-.5 * Math.Pow((i - positions[k]) / sigma, 2))));
        var peaks = Maxima(trace, minProminence: 1d);
        Assert.AreEqual(count, peaks.Count);
        var options = new LadderNoiseCleanupOptions(ratio, prominence, maxSpacingVariationPercent: variation);
        var evidence = peaks.Select(peak => Judge(trace, peak, options)).ToArray();
        Assert.AreEqual(ripples, evidence.Count(e => e.Verdict == LadderNoiseVerdict.Ripple));
        Assert.AreEqual(regular, evidence.Count(e => e.Verdict == LadderNoiseVerdict.RegularLadder));
        Assert.IsTrue(evidence.All(e => e.Verdict != LadderNoiseVerdict.Ripple || e.ProminencePercent < 15d), "Only the shallowest.");
    }

    [DataTestMethod]
    [DataRow(8, false)]
    [DataRow(9, true)]
    public void ARegularLadderHasTheNumberOfPeaksSet(int count, bool removed) {
        var trace = Sum(_ => 200d, i => Enumerable.Range(0, count).Sum(k => 900d * Math.Exp(-.5 * Math.Pow((i - 100 - 30 * k) / 4d, 2))));
        Assert.AreEqual(removed ? LadderNoiseVerdict.RegularLadder : LadderNoiseVerdict.None, Judge(trace, Peak(182, 190, 198)).Verdict);
    }

    [TestMethod]
    public void APeakFarTallerThanTheRungsIsNotOneOfThem() {
        var trace = Sum(_ => 200d, i => Enumerable.Range(0, 20).Sum(k => 300d * Math.Exp(-.5 * Math.Pow((i - 100 - 30 * k) / 4d, 2))), Gauss(400, 5, 3000d));
        Assert.AreEqual(LadderNoiseVerdict.None, Judge(trace, Peak(385, 400, 415)).Verdict);
        Assert.AreEqual(LadderNoiseVerdict.RegularLadder, Judge(trace, Peak(212, 220, 228)).Verdict);
    }

    [TestMethod]
    public void TheOnlyDetectionOfALargerPeakStaysEvenIfItsTopIsARipple() {
        // A broad peak whose top fluctuates: the detected top may be any of the ripples on it.
        var trace = Sum(_ => 1000d, Noise(150d, seed: 4), Gauss(600, 60, 3000d));
        int highest = Highest(trace, 560, 640);
        var evidence = Maxima(trace, minProminence: 20d).Where(peak => peak.ScanNumAtPeakTop != highest && Math.Abs(peak.ScanNumAtPeakTop - 600) < 25)
            .Select(ripple => Judge(trace, ripple)).Where(e => e.Verdict == LadderNoiseVerdict.Ripple).ToArray();
        Assert.IsTrue(evidence.Length >= 2, $"{evidence.Length} ripples");

        // Alone, the highest of them stands for the larger peak.
        var masses = evidence.Select(_ => 500d).ToArray();
        var tops = evidence.Select(e => e.Top).ToArray();
        var noise = LadderNoiseCleanup.SelectNoise(masses, tops, evidence, .01);
        Assert.AreEqual(1, noise.Count(removed => !removed));
        Assert.AreEqual(evidence.Max(e => e.Height), evidence[Array.IndexOf(noise, false)].Height);

        // With the larger peak detected at its own top, all of them go.
        var top = Judge(trace, Peak(500, highest, 700));
        Assert.AreEqual(LadderNoiseVerdict.None, top.Verdict);
        noise = LadderNoiseCleanup.SelectNoise(masses.Append(500.005).ToArray(), tops.Append(top.Top).ToArray(), evidence.Append(top).ToArray(), .01);
        CollectionAssert.AreEqual(evidence.Select(_ => true).Append(false).ToArray(), noise);

        // A detection at another m/z does not represent it.
        noise = LadderNoiseCleanup.SelectNoise(masses.Append(500.02).ToArray(), tops.Append(top.Top).ToArray(), evidence.Append(top).ToArray(), .01);
        Assert.AreEqual(2, noise.Count(removed => !removed));
    }

    [TestMethod]
    public void ARungOnABackgroundHasNoLargerPeakToStandFor() {
        var trace = Sum(_ => 1000d, Noise(150d, seed: 1));
        var evidence = Maxima(trace, minProminence: 20d).Select(rung => Judge(trace, rung)).Where(e => e.Verdict == LadderNoiseVerdict.Ripple).ToArray();
        var noise = LadderNoiseCleanup.SelectNoise(evidence.Select(_ => 500d).ToArray(), evidence.Select(e => e.Top).ToArray(), evidence, .01);
        Assert.IsTrue(noise.All(removed => removed));
    }

    [TestMethod]
    public void AShallowRungOnARegularRungGoesWithIt() {
        var regular = new LadderNoiseEvidence { Verdict = LadderNoiseVerdict.RegularLadder, Top = 100, Height = 1000d };
        var onIt = new LadderNoiseEvidence { Verdict = LadderNoiseVerdict.Ripple, Top = 103, Height = 900d, Summit = (95, 106) };
        CollectionAssert.AreEqual(new[] { true, true }, LadderNoiseCleanup.SelectNoise(new[] { 500d, 500d }, new[] { 100, 103 }, new[] { regular, onIt }, .01));
        CollectionAssert.AreEqual(new[] { false }, LadderNoiseCleanup.SelectNoise(new[] { 500d }, new[] { 103 }, new[] { onIt }, .01));
    }

    [TestMethod]
    public void PeaksThatStandClearOfTheirEdgesNeedNoTrace() {
        var rippleOnly = new LadderNoiseCleanupOptions(removeRegularLadders: false);
        Assert.IsFalse(LadderNoiseCleanup.CanBeNoise(0d, 1000d, 700d, rippleOnly), "Exactly the limit stays.");
        Assert.IsTrue(LadderNoiseCleanup.CanBeNoise(0d, 1000d, 701d, rippleOnly));
        Assert.IsTrue(LadderNoiseCleanup.CanBeNoise(0d, 1000d, 60d, Options), "A regular rung can be deep.");
        Assert.IsFalse(LadderNoiseCleanup.CanBeNoise(0d, 1000d, 50d, Options));
        Assert.IsFalse(LadderNoiseCleanup.CanBeNoise(0d, 0d, 0d, Options));
    }

    [TestMethod]
    public void PeaksOffTheTraceAndUnusableTracesGiveNoVerdict() {
        var trace = Sum(_ => 1000d, Noise(150d, seed: 1));
        Assert.IsNull(Judge(trace, Peak(-1, 10, 20)));
        Assert.IsNull(Judge(trace, Peak(Scans - 20, Scans - 10, Scans)));
        Assert.IsNull(Judge(Sum(_ => 0d), Peak(10, 20, 30)));
        trace[5] = double.NaN;
        Assert.IsNull(Judge(trace, Peak(90, 100, 110)));
    }

    [TestMethod]
    public void TheDefaultsAreThoseTheDocumentationGives() {
        Assert.AreEqual((2.5d, 30d, 120, 5), (Options.MinRippleRatio, Options.MaxProminencePercent, Options.RippleWindow, Options.MinRipples));
        Assert.AreEqual((true, 9, 10d), (Options.RemoveRegularLadders, Options.MinRegularPeaks, Options.MaxSpacingVariationPercent));
    }

    [TestMethod]
    public void SettingsOutsideTheirRangeAreRefused() {
        foreach (var create in new Action[] {
            () => new LadderNoiseCleanupOptions(minRippleRatio: .9), () => new LadderNoiseCleanupOptions(minRippleRatio: double.NaN),
            () => new LadderNoiseCleanupOptions(maxProminencePercent: 81), () => new LadderNoiseCleanupOptions(rippleWindow: 29),
            () => new LadderNoiseCleanupOptions(minRipples: 2), () => new LadderNoiseCleanupOptions(minRegularPeaks: 5),
            () => new LadderNoiseCleanupOptions(maxSpacingVariationPercent: 31),
        }) {
            Assert.ThrowsException<ArgumentOutOfRangeException>(create);
        }
    }

    private static LadderNoiseEvidence Judge(double[] trace, PeakDetectionResult peak, LadderNoiseCleanupOptions options = null) {
        using var chromatogram = new Chromatogram(trace.Select((intensity, i) => new ValuePeak(i, i / 60d, 500d, intensity)), ChromXType.RT, ChromXUnit.Min);
        return LadderNoiseCleanup.Examine(peak, chromatogram, options ?? Options);
    }

    private static PeakDetectionResult Peak(int left, int top, int right) => new() {
        ScanNumAtLeftPeakEdge = left, ScanNumAtPeakTop = top, ScanNumAtRightPeakEdge = right,
    };

    private static double[] Sum(params Func<int, double>[] parts) =>
        Enumerable.Range(0, Scans).Select(i => Math.Max(0d, parts.Sum(part => part(i)))).ToArray();

    private static Func<int, double> Gauss(int center, double sigma, double height) =>
        i => height * Math.Exp(-.5 * Math.Pow((i - center) / sigma, 2));

    // White noise after the smoothing that peak detection applies: a linear weighted moving average of level 3.
    private static Func<int, double> Noise(double deviation, int seed) {
        var random = new Random(seed);
        var white = Enumerable.Range(0, Scans + 6).Select(_ => deviation * Math.Sqrt(-2d * Math.Log(1d - random.NextDouble())) * Math.Cos(2d * Math.PI * random.NextDouble())).ToArray();
        return i => Enumerable.Range(-3, 7).Sum(k => (4 - Math.Abs(k)) * white[i + 3 + k]) / 16d;
    }

    private static int Highest(double[] trace, int from, int to) =>
        Enumerable.Range(from, to - from + 1).OrderByDescending(i => trace[i]).First();

    // Every maximum with its neighbouring minima as edges, as the detection gives them.
    private static List<PeakDetectionResult> Maxima(double[] trace, double minProminence) {
        var peaks = new List<PeakDetectionResult>();
        for (int i = 2; i < trace.Length - 2; i++) {
            if (!(trace[i] > trace[i - 1] && trace[i] > trace[i + 1])) continue;
            int left = i, right = i;
            while (left > 0 && trace[left - 1] < trace[left]) left--;
            while (right < trace.Length - 1 && trace[right + 1] < trace[right]) right++;
            if (trace[i] - Math.Max(trace[left], trace[right]) >= minProminence) peaks.Add(Peak(left, i, right));
        }
        return peaks;
    }
}
