using CompMs.Common.Components;
using CompMs.Common.Interfaces;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.Common.Algorithm.Scoring.Tests;

/// <summary>
/// The enhanced reverse dot product: a query peak without a partner in the reference stays in the
/// query norm with its intensity multiplied by (1 - penalty).
/// </summary>
/// <remarks>
/// The function returns the square of the score and weights each intensity by its m/z, as the reverse
/// dot product does; the published score has no m/z weight. The expected values are therefore written
/// here from the formula, and one test puts all peaks at almost the same m/z, where the weights cancel
/// and the published values have to come out.
/// </remarks>
[TestClass]
public class EnhancedDotProductTests
{
    private const double Bin = .025;
    private const double MassBegin = 0d;
    private const double MassEnd = 2000d;

    private static readonly double[] ReferenceMzs = [85.03, 127.04, 145.05, 163.06, 205.07, 247.08];
    private static readonly double[] ReferenceIntensities = [100d, 300d, 600d, 1000d, 250d, 400d];
    private static readonly double[] ExtraMzs = [101.06, 119.05, 152.10, 184.07, 230.12];

    [DataTestMethod]
    [DataRow(0d, .6849)]
    [DataRow(.5, .7991)]
    [DataRow(.6, .8296)]
    [DataRow(1d, 1d)]
    public void GivesThePublishedValuesWhereTheMzWeightsCancel(double penalty, double expected) {
        // Six reference peaks and five further query peaks of intensity 600, all between m/z 1000 and 1001.1.
        var mzs = Enumerable.Range(0, 11).Select(i => 1000d + i * .1).ToArray();
        var reference = Scan(mzs.Take(6), ReferenceIntensities);
        var query = Scan(mzs, ReferenceIntensities.Concat(Enumerable.Repeat(600d, 5)));

        Assert.AreEqual(expected, Score(query, reference, penalty), .0005);
    }

    [DataTestMethod]
    [DataRow(0d, .6974)]
    [DataRow(.5, .8090)]
    [DataRow(.6, .8385)]
    [DataRow(1d, 1d)]
    public void QueryPeaksWithoutAPartnerLowerTheScore(double penalty, double expected) {
        var query = ReferenceWithExtraPeaks(600d);

        Assert.AreEqual(expected, Score(query, Reference(), penalty), .0001);
    }

    [DataTestMethod]
    [DataRow(0d)]
    [DataRow(.3)]
    [DataRow(.6)]
    [DataRow(1d)]
    public void FollowsTheFormulaWithPeaksMissingOnBothSides(double penalty) {
        for (int seed = 0; seed < 50; seed++) {
            var (query, reference) = PartlyOverlappingScans(seed);

            var expected = Formula(query, reference, penalty);
            var actual = Score(query, reference, penalty);

            Assert.AreEqual(expected, actual, .0001, $"seed {seed}");
        }
    }

    [TestMethod]
    public void PenaltyZeroIsTheForwardDotProduct() {
        // At almost the same m/z for all peaks the m/z weight cancels, so the forward cosine is GetSimpleDotProduct.
        var mzs = Enumerable.Range(0, 11).Select(i => 1000d + i * .1).ToArray();
        var reference = Scan(mzs.Skip(3), [900d, 200d, 1000d, 150d, 300d, 700d, 250d, 120d]);
        var query = Scan(mzs.Take(9), [500d, 80d, 1000d, 850d, 260d, 700d, 100d, 350d, 400d]);

        var forward = Math.Sqrt(MsScanMatching.GetSimpleDotProduct(query, reference, Bin, MassBegin, MassEnd));

        Assert.IsTrue(forward < .9, "the spectra have to differ for this test to say anything");
        Assert.AreEqual(forward, Score(query, reference, 0d), .0005);
    }

    [TestMethod]
    public void PenaltyOneIsTheReverseDotProduct() {
        for (int seed = 0; seed < 50; seed++) {
            var (query, reference) = PartlyOverlappingScans(seed);

            var reverse = Math.Sqrt(MsScanMatching.GetReverseDotProduct(query, reference, Bin, MassBegin, MassEnd));

            Assert.AreEqual(reverse, Score(query, reference, 1d), .0001, $"seed {seed}");
        }
    }

    [TestMethod]
    public void ScoreRisesWithThePenalty() {
        for (int seed = 0; seed < 50; seed++) {
            var (query, reference) = PartlyOverlappingScans(seed);

            var scores = Enumerable.Range(0, 11).Select(i => Score(query, reference, i / 10d)).ToArray();

            for (int i = 1; i < scores.Length; i++) {
                Assert.IsTrue(scores[i] > scores[i - 1], $"seed {seed}, penalty {i / 10d}: {scores[i]} after {scores[i - 1]}");
            }
        }
    }

    [TestMethod]
    public void MoreIntenseExtraPeaksLowerTheScoreFurther() {
        var scores = new[] { 0d, 200d, 600d, 2000d }.Select(intensity => Score(ReferenceWithExtraPeaks(intensity), Reference(), .6)).ToArray();

        Assert.AreEqual(1d, scores[0], 1e-9);
        for (int i = 1; i < scores.Length; i++) {
            Assert.IsTrue(scores[i] < scores[i - 1], $"{scores[i]} after {scores[i - 1]}");
        }
    }

    [TestMethod]
    public void AReferencePeakBelowTheCutoffIsNoPartner() {
        // The reference peak at m/z 300 is 0.5 % of the base peak, which the function leaves out of the reference.
        var query = Scan(ReferenceMzs.Append(300d), ReferenceIntensities.Append(600d));
        var withWeakPeak = Scan(ReferenceMzs.Append(300d), ReferenceIntensities.Append(5d));

        var expected = Score(query, Reference(), .6);

        Assert.IsTrue(expected < 1d);
        Assert.AreEqual(expected, Score(query, withWeakPeak, .6), 1e-9);
    }

    [TestMethod]
    public void QueryPeaksOutsideTheMassRangeDoNotCount() {
        var reference = Reference();
        var query = Scan(ReferenceMzs.Prepend(50d).Append(500d), ReferenceIntensities.Prepend(600d).Append(600d));

        Assert.IsTrue(Score(query, reference, .6) < 1d);
        Assert.AreEqual(1d, Math.Sqrt(MsScanMatching.GetEnhancedDotProduct(query, reference, Bin, 60d, 400d, .6)), 1e-9);
    }

    [DataTestMethod]
    [DataRow(0d)]
    [DataRow(.6)]
    [DataRow(1d)]
    public void AnEmptySpectrumIsNotCompared(double penalty) {
        var empty = Scan([], []);

        Assert.AreEqual(-1d, MsScanMatching.GetEnhancedDotProduct(empty, Reference(), Bin, MassBegin, MassEnd, penalty));
        Assert.AreEqual(-1d, MsScanMatching.GetEnhancedDotProduct(Reference(), empty, Bin, MassBegin, MassEnd, penalty));
        Assert.AreEqual(-1d, MsScanMatching.GetEnhancedDotProduct(empty, empty, Bin, MassBegin, MassEnd, penalty));
    }

    [DataTestMethod]
    [DataRow(0d)]
    [DataRow(.6)]
    [DataRow(1d)]
    public void SinglePeaksMatchOrDoNot(double penalty) {
        var reference = Scan([184.0733], [1000d]);
        // A reference of one peak keeps 0.75 of the squared score, as in the reverse dot product.
        const double onePeakFactor = .75;

        Assert.AreEqual(onePeakFactor, MsScanMatching.GetEnhancedDotProduct(Scan([184.0733], [20d]), reference, Bin, MassBegin, MassEnd, penalty), 1e-9);
        Assert.AreEqual(0d, MsScanMatching.GetEnhancedDotProduct(Scan([86.0964], [20d]), reference, Bin, MassBegin, MassEnd, penalty));

        // One matched and one further query peak of the same intensity.
        var twoPeaks = Scan([86.0964, 184.0733], [20d, 20d]);
        var expected = onePeakFactor * 184.0733 / (184.0733 + (1d - penalty) * 86.0964);
        Assert.AreEqual(expected, MsScanMatching.GetEnhancedDotProduct(twoPeaks, reference, Bin, MassBegin, MassEnd, penalty), 1e-9);
    }

    [TestMethod]
    public void TheInputSpectraAreNotChanged() {
        var query = ReferenceWithExtraPeaks(600d);
        var reference = Reference();
        var queryPeaks = query.Spectrum.Select(p => (Peak: p, p.Mass, p.Intensity)).ToArray();
        var referencePeaks = reference.Spectrum.Select(p => (Peak: p, p.Mass, p.Intensity)).ToArray();

        MsScanMatching.GetEnhancedDotProduct(query, reference, Bin, MassBegin, MassEnd, .6);

        CollectionAssert.AreEqual(queryPeaks, query.Spectrum.Select(p => (Peak: p, p.Mass, p.Intensity)).ToArray());
        CollectionAssert.AreEqual(referencePeaks, reference.Spectrum.Select(p => (Peak: p, p.Mass, p.Intensity)).ToArray());
    }

    private static double Score(IMSScanProperty query, IMSScanProperty reference, double penalty) {
        return Math.Sqrt(MsScanMatching.GetEnhancedDotProduct(query, reference, Bin, MassBegin, MassEnd, penalty));
    }

    // The published score with the intensities weighted by m/z, and the factor for references of few peaks.
    // Peaks pair up when they lie on the same whole m/z, which PartlyOverlappingScans provides.
    private static double Formula(IMSScanProperty query, IMSScanProperty reference, double penalty) {
        var partners = reference.Spectrum.ToDictionary(p => Math.Round(p.Mass));
        double queryNorm = 0d, product = 0d;
        foreach (var peak in query.Spectrum) {
            if (partners.TryGetValue(Math.Round(peak.Mass), out var partner)) {
                queryNorm += peak.Intensity * peak.Mass;
                product += Math.Sqrt(peak.Intensity * partner.Intensity) * peak.Mass;
            }
            else {
                queryNorm += peak.Intensity * (1d - penalty) * peak.Mass;
            }
        }
        var referenceNorm = reference.Spectrum.Sum(p => p.Intensity * p.Mass);
        return product / Math.Sqrt(queryNorm * referenceNorm);
    }

    // Peaks on whole m/z values with up to 5 mDa between partners. The reference keeps at least five peaks
    // above 10 % of its base peak, so the factor for references of few peaks is 1.
    private static (IMSScanProperty Query, IMSScanProperty Reference) PartlyOverlappingScans(int seed) {
        var random = new Random(seed);
        var mzs = Enumerable.Range(100, 400).OrderBy(_ => random.Next()).Take(20).OrderBy(mz => mz).Select(mz => (double)mz).ToArray();
        var order = Enumerable.Range(0, 20).OrderBy(_ => random.Next()).ToArray();
        var inQuery = order.Take(14).OrderBy(i => i).ToArray();
        var inReference = order.Skip(6).OrderBy(i => i).ToArray();
        return (
            Scan(inQuery.Select(i => mzs[i] + random.NextDouble() * .005), inQuery.Select(_ => 150d + random.NextDouble() * 850d)),
            Scan(inReference.Select(i => mzs[i] + random.NextDouble() * .005), inReference.Select(_ => 150d + random.NextDouble() * 850d)));
    }

    private static IMSScanProperty Reference() => Scan(ReferenceMzs, ReferenceIntensities);

    private static IMSScanProperty ReferenceWithExtraPeaks(double intensity) {
        return intensity == 0d
            ? Reference()
            : Scan(ReferenceMzs.Concat(ExtraMzs), ReferenceIntensities.Concat(ExtraMzs.Select(_ => intensity)));
    }

    private static IMSScanProperty Scan(IEnumerable<double> mzs, IEnumerable<double> intensities) {
        return new MSScanProperty
        {
            Spectrum = mzs.Zip(intensities, (mz, intensity) => new SpectrumPeak(mz, intensity)).OrderBy(p => p.Mass).ToList(),
        };
    }
}
