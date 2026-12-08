using CompMs.Common.DataObj.Result;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.MassCalibration.Tests;

[TestClass]
public class MassCalibrationDecisionTests
{
    private const double SearchPpm = 100d;

    // Features eluting over 1-20 min, each giving ionsPerFeature ions over m/z 100-1000 that read the true error plus
    // normal scatter, among wrong matches spread evenly over the ±100 ppm window. With windows > 0, an ion's window is
    // its m/z's share of 100-1000.
    private static List<MassCalibrationPoint> Points(
        Func<double, double, int, double> error,
        int features,
        int ionsPerFeature,
        double sd,
        int backgroundCount,
        int seed,
        int windows = 0,
        double lowestIntensity = 1e3,
        double highestIntensity = 1e5,
        int firstFeature = 0) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        for (var f = 0; f < features; f++) {
            var rt = 1d + 19d * random.NextDouble();
            for (var i = 0; i < ionsPerFeature; i++) {
                var mz = 100d + 900d * random.NextDouble();
                var window = windows > 0 ? Math.Min(windows - 1, (int)((mz - 100d) / 900d * windows)) : MassCalibrationPoint.NoWindow;
                var intensity = lowestIntensity * Math.Pow(highestIntensity / lowestIntensity, random.NextDouble());
                points.Add(new MassCalibrationPoint(mz, error(mz, rt, window) + sd * Normal(random), rt, intensity, firstFeature + f, window));
            }
        }
        for (var i = 0; i < backgroundCount; i++) {
            var mz = 100d + 900d * random.NextDouble();
            var window = windows > 0 ? Math.Min(windows - 1, (int)((mz - 100d) / 900d * windows)) : MassCalibrationPoint.NoWindow;
            points.Add(new MassCalibrationPoint(mz, -SearchPpm + 2d * SearchPpm * random.NextDouble(), 1d + 19d * random.NextDouble(),
                lowestIntensity * Math.Pow(highestIntensity / lowestIntensity, random.NextDouble()), random.Next(features), window));
        }
        return points;
    }

    private static double Normal(Random random) {
        var u1 = 1d - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2d * Math.Log(u1)) * Math.Cos(2d * Math.PI * u2);
    }

    [TestMethod]
    [DataRow(8d)]
    [DataRow(-25d)]
    [DataRow(-60d)]
    public void AConstantErrorIsModelledAsAnOffsetAndApplied(double offset) {
        var points = Points((mz, rt, w) => offset, features: 150, ionsPerFeature: 2, sd: 2d, backgroundCount: 300, seed: 3);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.AreEqual(MassErrorTerms.Offset, decision.Model.Terms, decision.Reason);
        Assert.AreEqual(offset, decision.Model.ErrorAtReferencePpm, 0.5d);
        Assert.IsTrue(decision.IsApplied, decision.Reason);
        Assert.IsTrue(decision.HeldOutLossWithoutModel > decision.Candidates[0].HeldOutLoss);
        Assert.AreEqual(0d, decision.ResidualEstimate!.OffsetPpm, 0.5d, "the model leaves no offset behind");
    }

    // The product-ion error MassBank Human shows for an Orbitrap (Fig. 1b): +9 ppm at m/z 60, falling to -1 ppm at
    // m/z 150 and flat above, which no 1/√(m/z) term follows.
    private static double HockeyStick(double mz) => mz >= 150d ? -1d : -1d + 10d * Math.Log(150d / mz) / Math.Log(150d / 60d);

    private static List<MassCalibrationPoint> HockeyStickPoints(int seed) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        for (var i = 0; i < 1200; i++) {
            var mz = 55d * Math.Pow(700d / 55d, random.NextDouble());
            points.Add(new MassCalibrationPoint(mz, HockeyStick(mz) + 1d * Normal(random), 1d + 19d * random.NextDouble(), 1e3 * Math.Pow(100d, random.NextDouble()), i / 4, MassCalibrationPoint.NoWindow));
        }
        return points;
    }

    [TestMethod]
    public void AnErrorThatRisesOnlyBelowMz150IsModelledByThePiecewiseTerm() {
        var decision = MassCalibrationDecision.Decide(HockeyStickPoints(seed: 21), SearchPpm, minimumCorrectionPpm: 0d);

        Assert.IsTrue((decision.Model.Terms & MassErrorTerms.PiecewiseMz) != 0, MassErrorModel.Describe(decision.Model.Terms));
        Assert.IsTrue(decision.IsApplied, decision.Reason);
        foreach (var mz in new[] { 60d, 80d, 120d, 200d, 400d, 650d }) {
            Assert.AreEqual(HockeyStick(mz), decision.Model.PredictPpm(mz, 10d), 1d, $"at m/z {mz}");
        }
        var inverseSqrt = decision.Candidates.Single(candidate => candidate.Terms == (MassErrorTerms.Offset | MassErrorTerms.InverseSqrtMz));
        var piecewise = decision.Candidates.Single(candidate => candidate.Terms == (MassErrorTerms.Offset | MassErrorTerms.PiecewiseMz));
        Assert.IsTrue(piecewise.HeldOutLoss < inverseSqrt.HeldOutLoss, $"{piecewise.HeldOutLoss} against {inverseSqrt.HeldOutLoss}");
        Assert.AreEqual(4, decision.Model.PiecewiseKnotsMz.Count, "the quintiles of the points' m/z");
        Assert.AreEqual(decision.Model.PiecewiseKnotsMz.Count + 1, decision.Model.PiecewiseCoefficients.Count);
    }

    [TestMethod]
    public void ThePiecewiseTermIsHeldAtItsEndsBeyondThePoints() {
        var model = MassCalibrationDecision.Decide(HockeyStickPoints(seed: 22), SearchPpm, minimumCorrectionPpm: 0d).Model;

        Assert.AreEqual(model.PredictPpm(model.MinimumMz, 10d), model.PredictPpm(20d, 10d), 1e-12);
        Assert.AreEqual(model.PredictPpm(model.MaximumMz, 10d), model.PredictPpm(2000d, 10d), 1e-12);
    }

    // Whether the chosen model was refused for what it leaves of the errors: it widens the scatter of the peak as read,
    // moves its centre, or leaves too few points above the background.
    private static bool RefusedForWhatItLeaves(MassCalibrationDecision decision) {
        return decision.Reason.Contains("widens the scatter") || decision.Reason.Contains("moves the peak") || decision.Reason.Contains("points above the background (");
    }

    private static bool HasMzTerm(MassErrorTerms terms) => (terms & (MassErrorTerms.InverseSqrtMz | MassErrorTerms.PiecewiseMz)) != 0;

    // A 1/√(m/z) error smaller than the scatter: -2 ppm at m/z 300, from +1.7 to -1.0 ppm about it over m/z 100-1000,
    // read with a scatter of 3 ppm, a fifth of the points being wrong matches spread over the search window.
    private static List<MassCalibrationPoint> SmallSlopePoints(int count, int seed) {
        var random = new Random(seed);
        var trueCount = (int)Math.Round(0.8d * count);
        var points = new List<MassCalibrationPoint>();
        for (var i = 0; i < trueCount; i++) {
            var mz = 100d + 900d * random.NextDouble();
            var error = -2d + 40d * (1d / Math.Sqrt(mz) - 1d / Math.Sqrt(300d)) + 3d * Normal(random);
            points.Add(new MassCalibrationPoint(mz, error, 1d + 19d * random.NextDouble(), 1e3 * Math.Pow(100d, random.NextDouble()), i));
        }
        for (var i = trueCount; i < count; i++) {
            var mz = 100d + 900d * random.NextDouble();
            points.Add(new MassCalibrationPoint(mz, -SearchPpm + 2d * SearchPpm * random.NextDouble(), 1d + 19d * random.NextDouble(), 1e3 * Math.Pow(100d, random.NextDouble()), random.Next(trueCount)));
        }
        return points;
    }

    // The hockey stick read with a constant scatter in mDa: sigma ppm above m/z 150 and sigma × 150/m below, where a
    // share `low` of the points lie.
    private static List<MassCalibrationPoint> RisingScatterHockeyStickPoints(int count, int seed, double sigma, double low) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        for (var i = 0; i < count; i++) {
            var mz = random.NextDouble() < low ? 60d * Math.Pow(150d / 60d, random.NextDouble()) : 150d * Math.Pow(700d / 150d, random.NextDouble());
            var error = HockeyStick(mz) + sigma * Math.Max(1d, 150d / mz) * Normal(random);
            points.Add(new MassCalibrationPoint(mz, error, 1d + 19d * random.NextDouble(), 1e3 * Math.Pow(100d, random.NextDouble()), i));
        }
        return points;
    }

    // Simulated product ions: most near the offset over m/z 60-900, and below m/z 110 a cluster of distorted peaks
    // reading 55 ppm lower that outnumbers them there, among wrong matches.
    private static List<MassCalibrationPoint> PulledPoints(int seed, double offset, double sd) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        var id = 0;
        for (var i = 0; i < 100; i++) {
            var mz = 60d * Math.Pow(900d / 60d, random.NextDouble());
            points.Add(new MassCalibrationPoint(mz, offset + sd * Normal(random), 1d + 19d * random.NextDouble(), 1e2 * Math.Pow(100d, random.NextDouble()), id++));
        }
        for (var i = 0; i < 40; i++) {
            var mz = 60d * Math.Pow(110d / 60d, random.NextDouble());
            points.Add(new MassCalibrationPoint(mz, -55d + sd * Normal(random), 1d + 19d * random.NextDouble(), 1e2 * Math.Pow(100d, random.NextDouble()), id++));
        }
        for (var i = 0; i < 60; i++) {
            var mz = 60d * Math.Pow(900d / 60d, random.NextDouble());
            points.Add(new MassCalibrationPoint(mz, -SearchPpm + 2d * SearchPpm * random.NextDouble(), 1d + 19d * random.NextDouble(), 1e2 * Math.Pow(100d, random.NextDouble()), id++));
        }
        return points;
    }

    [TestMethod]
    public void AModelThatAClusterOfFarLowMzPointsPullsIsNotApplied() {
        // The m/z term follows the distorted cluster and moves the normal points of the peak apart below m/z 110 by
        // some 55 ppm; whatever else is applied has no m/z term. Judged by the fit's own loss, the pulled model does not
        // always improve the held-out points on the m/z as read, and is then not chosen, or gives way to one with fewer
        // of its terms.
        var widened = 0;
        for (var seed = 0; seed < 10; seed++) {
            var decision = MassCalibrationDecision.Decide(PulledPoints(seed, offset: -1d, sd: 8d), SearchPpm);

            if (decision.ChosenTerms == MassErrorTerms.None) {
                StringAssert.StartsWith(decision.Reason, "No model improved the held-out points on the m/z as read: ", $"seed {seed}");
            }
            else if (decision.Reason.Contains(", the model the cross-validation preferred, does not improve the held-out points on the m/z as read")) {
                Assert.IsTrue(HasMzTerm(decision.ChosenTerms), $"seed {seed}: {MassErrorModel.Describe(decision.ChosenTerms)}");
                Assert.IsTrue(decision.IsApplied, $"seed {seed}: {decision.Reason}");
            }
            else {
                Assert.IsTrue(HasMzTerm(decision.ChosenTerms), $"seed {seed}: {MassErrorModel.Describe(decision.ChosenTerms)}");
                StringAssert.Contains(decision.Reason, "The model widens the scatter of the ", $"seed {seed}");
                widened++;
            }
            Assert.IsFalse(decision.IsApplied && HasMzTerm(decision.Model.Terms), $"seed {seed}: {decision.Reason}");
        }
        Assert.IsTrue(widened >= 3, $"the scatter check refused the pulled model in {widened} of 10 files");
    }

    [TestMethod]
    public void AModelThatLeavesTooFewPointsAboveTheBackgroundIsNotApplied() {
        // 34 true points among 400 wrong matches: 60% over m/z 100-1000 reading -8 ppm, with a 1/√(m/z) term and an RT
        // drift, and 40% below m/z 110 reading -80 ppm. The 1/√(m/z) term that the far points pull spreads the others
        // so that no peak stands above the background in what it leaves.
        var random = new Random(39);
        var points = new List<MassCalibrationPoint>();
        for (var i = 0; i < 34; i++) {
            var low = random.NextDouble() < 0.4d;
            var mz = low ? 60d + 50d * random.NextDouble() : 100d + 900d * random.NextDouble();
            var rt = 1d + 19d * random.NextDouble();
            var error = (low ? -80d : -8d - 850d * (1d / Math.Sqrt(mz) - 1d / Math.Sqrt(300d)) + 1.5d * (rt - 10d)) + 3.5d * Normal(random);
            points.Add(new MassCalibrationPoint(mz, error, rt, 1e2 * Math.Pow(1000d, random.NextDouble()), i));
        }
        for (var i = 0; i < 400; i++) {
            points.Add(new MassCalibrationPoint(60d + 940d * random.NextDouble(), -SearchPpm + 2d * SearchPpm * random.NextDouble(), 1d + 19d * random.NextDouble(), 1e2 * Math.Pow(1000d, random.NextDouble()), random.Next(34)));
        }

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.IsTrue(decision.Estimate.IsReliable);
        Assert.AreEqual(MassErrorTerms.Offset | MassErrorTerms.InverseSqrtMz, decision.ChosenTerms, MassErrorModel.Describe(decision.ChosenTerms));
        Assert.IsFalse(decision.ResidualEstimate!.IsReliable);
        Assert.IsFalse(decision.IsApplied, decision.Reason);
        StringAssert.StartsWith(decision.Reason, "What the model leaves of the errors has fewer than 10 points above the background (");
    }

    [TestMethod]
    public void WhenTheChosenModelIsRefusedAnotherThatPassesIsAppliedInstead() {
        // The same pull over a peak that reads 6 ppm low: the offset, which the cluster does not move, is applied.
        var decision = MassCalibrationDecision.Decide(PulledPoints(seed: 1, offset: -6d, sd: 4d), SearchPpm);

        Assert.IsTrue(HasMzTerm(decision.ChosenTerms), MassErrorModel.Describe(decision.ChosenTerms));
        Assert.IsTrue(decision.IsApplied, decision.Reason);
        Assert.AreEqual(MassErrorTerms.Offset, decision.Model.Terms, decision.Reason);
        Assert.AreEqual(-6d, decision.Model.ErrorAtReferencePpm, 1d);
        StringAssert.StartsWith(decision.Reason, $"{MassErrorModel.Describe(decision.ChosenTerms)}, chosen by the held-out points, is not applied.");
        StringAssert.Contains(decision.Reason, "Of the models with fewer of its terms that improved the held-out points and pass, Offset has the lowest held-out loss and is applied instead.");
        StringAssert.Contains(MassCalibrationReport.Describe(decision), $"Offset in place of {MassErrorModel.Describe(decision.ChosenTerms)}");
    }

    // SWATH product ions over eight isolation windows of 100 m/z from m/z 100, each window reading its own offset about
    // `offset` with a scatter of sd, the product ions spread evenly from m/z 60 to their precursor's; below m/z 110 a
    // cluster of `cluster` distorted ions reading -55 ppm in any window; wrong matches over the search window.
    private static List<MassCalibrationPoint> WindowsAndClusterPoints(int seed, double offset, double[] windowOffsets, int ions, int cluster, int wrong, double sd) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        var windows = windowOffsets.Length;
        var feature = 0;
        for (var i = 0; i < ions; i++) {
            var window = random.Next(windows);
            var precursor = 100d + 100d * window + 100d * random.NextDouble();
            var mz = 60d + (precursor - 60d) * random.NextDouble();
            points.Add(new MassCalibrationPoint(mz, offset + windowOffsets[window] + sd * Normal(random), 1d + 19d * random.NextDouble(), 1e2 * Math.Pow(100d, random.NextDouble()), feature++ / 3, window));
        }
        for (var i = 0; i < cluster; i++) {
            var window = random.Next(windows);
            var mz = 60d * Math.Pow(110d / 60d, random.NextDouble());
            points.Add(new MassCalibrationPoint(mz, -55d + sd * Normal(random), 1d + 19d * random.NextDouble(), 1e2 * Math.Pow(100d, random.NextDouble()), random.Next(feature / 3 + 1), window));
        }
        for (var i = 0; i < wrong; i++) {
            var window = random.Next(windows);
            var mz = 60d * Math.Pow(1000d / 60d, random.NextDouble());
            points.Add(new MassCalibrationPoint(mz, -SearchPpm + 2d * SearchPpm * random.NextDouble(), 1d + 19d * random.NextDouble(), 1e2 * Math.Pow(100d, random.NextDouble()), random.Next(feature / 3 + 1), window));
        }
        return points;
    }

    [TestMethod]
    public void WhenTheChosenModelIsRefusedTheBestModelWithFewerOfItsTermsThatPassesIsApplied() {
        // Windows reading up to 10 ppm apart about +3 ppm, and the low-m/z cluster that pulls a piecewise term: the
        // model with both is chosen and widens the peak. Of the models with some of its terms dropped, the one with the
        // piecewise term is pulled too, and the window offsets do far better than the offset alone.
        var windowOffsets = new[] { -6d, 6d, -10d, 4d, -2d, 8d, -8d, 2d };
        var points = WindowsAndClusterPoints(seed: 2, offset: 3d, windowOffsets, ions: 400, cluster: 100, wrong: 80, sd: 6d);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.AreEqual(MassErrorTerms.Offset | MassErrorTerms.PiecewiseMz | MassErrorTerms.Window, decision.ChosenTerms, MassErrorModel.Describe(decision.ChosenTerms));
        Assert.IsTrue(decision.IsApplied, decision.Reason);
        Assert.AreEqual(MassErrorTerms.Offset | MassErrorTerms.Window, decision.Model.Terms, decision.Reason);
        StringAssert.StartsWith(decision.Reason, "Offset + piecewise m/z + window, chosen by the held-out points, is not applied. The model widens the scatter of the ");
        StringAssert.Contains(decision.Reason, "Of the models with fewer of its terms that improved the held-out points and pass, Offset + window has the lowest held-out loss and is applied instead.");
        var offset = decision.Candidates.Single(candidate => candidate.Terms == MassErrorTerms.Offset);
        var windows = decision.Candidates.Single(candidate => candidate.Terms == (MassErrorTerms.Offset | MassErrorTerms.Window));
        Assert.IsTrue(windows.HeldOutLoss < offset.HeldOutLoss - 0.3d, $"{windows.HeldOutLoss} against {offset.HeldOutLoss}");
        Assert.IsTrue(decision.PeakScatterLeftPpm < 0.8d * decision.PeakScatterAsReadPpm, "the window offsets narrow the peak");
        for (var w = 0; w < windowOffsets.Length; w++) {
            Assert.AreEqual(3d + windowOffsets[w], decision.Model.PredictPpm(300d, 10d, w), 2.5d, $"window {w}");
        }
    }

    [TestMethod]
    public void WhenThePreferredModelDoesNotImproveTheHeldOutPointsOneWithFewerOfItsTermsThatDoesAndPassesIsApplied() {
        // The same windows and cluster. Here the capped loss prefers the piecewise term alone, which the cluster pulls;
        // by the fit's own loss it does no better than the m/z as read, but the offset alone does, and passes: it is
        // applied, near the +3 ppm about which the windows read.
        var windowOffsets = new[] { -6d, 6d, -10d, 4d, -2d, 8d, -8d, 2d };
        foreach (var seed in new[] { 7, 12, 13 }) {
            var decision = MassCalibrationDecision.Decide(WindowsAndClusterPoints(seed, offset: 3d, windowOffsets, ions: 400, cluster: 100, wrong: 80, sd: 6d), SearchPpm);

            var preferred = decision.Candidates.Single(candidate => candidate.Terms == (MassErrorTerms.Offset | MassErrorTerms.PiecewiseMz));
            var offset = decision.Candidates.Single(candidate => candidate.Terms == MassErrorTerms.Offset);
            Assert.AreEqual(preferred.Terms, decision.ChosenTerms, $"seed {seed}: {MassErrorModel.Describe(decision.ChosenTerms)}");
            Assert.IsTrue(decision.IsApplied, $"seed {seed}: {decision.Reason}");
            Assert.AreEqual(MassErrorTerms.Offset, decision.Model.Terms, $"seed {seed}: {decision.Reason}");
            Assert.AreEqual(3d, decision.Model.ErrorAtReferencePpm, 1d, $"seed {seed}");
            Assert.IsTrue(offset.HeldOutBiweightLoss < decision.HeldOutBiweightLossWithoutModel, $"seed {seed}");
            Assert.AreEqual(offset.HeldOutBiweightLoss, decision.HeldOutBiweightLossOfModel, $"seed {seed}");
            StringAssert.StartsWith(decision.Reason, $"Offset + piecewise m/z, the model the cross-validation preferred, does not improve the held-out points on the m/z as read: it leaves them a mean biweight loss of {preferred.HeldOutBiweightLoss.ToString("0.000", CultureInfo.InvariantCulture)}, against {decision.HeldOutBiweightLossWithoutModel.ToString("0.000", CultureInfo.InvariantCulture)} as read", $"seed {seed}");
            StringAssert.Contains(decision.Reason, "Of the models with fewer of its terms that improved the held-out points and pass, Offset has the lowest held-out loss and is applied instead.", $"seed {seed}");
            StringAssert.Contains(MassCalibrationReport.Describe(decision), "Offset in place of Offset + piecewise m/z", $"seed {seed}");
        }
    }

    // Simulated product ions of a peak at `offset` whose scatter falls with intensity, 12 ppm at 1e2 to 5 ppm at 1e4,
    // with a shoulder of satellite peaks 33-55 ppm below it and wrong matches over the search window.
    private static List<MassCalibrationPoint> ShoulderPoints(int seed, double offset, int peak, int shoulder, int wrong) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        static double Sd(double logIntensity) => 12d * Math.Pow(10d, -0.19d * (logIntensity - 2d));
        var features = Math.Max(1, peak / 2);
        for (var i = 0; i < peak; i++) {
            var logIntensity = 2d + 2d * random.NextDouble();
            points.Add(new MassCalibrationPoint(60d * Math.Pow(15d, random.NextDouble()), offset + Sd(logIntensity) * Normal(random), 1d + 19d * random.NextDouble(), Math.Pow(10d, logIntensity), i / 2));
        }
        for (var i = 0; i < shoulder; i++) {
            var logIntensity = 2d + 2d * random.NextDouble();
            points.Add(new MassCalibrationPoint(60d * Math.Pow(15d, random.NextDouble()), offset - 33d - 22d * random.NextDouble() + 3d * Normal(random), 1d + 19d * random.NextDouble(), Math.Pow(10d, logIntensity), random.Next(features)));
        }
        for (var i = 0; i < wrong; i++) {
            var logIntensity = 2d + 2d * random.NextDouble();
            points.Add(new MassCalibrationPoint(60d * Math.Pow(15d, random.NextDouble()), -SearchPpm + 2d * SearchPpm * random.NextDouble(), 1d + 19d * random.NextDouble(), Math.Pow(10d, logIntensity), random.Next(features)));
        }
        return points;
    }

    [TestMethod]
    public void AnOffsetBesideAShoulderOfSatellitePeaksIsJudgedByTheFitsOwnLoss() {
        // The weak ions' scatter is so wide that the capped square takes in the shoulder 33-55 ppm below the peak, and
        // scores the offset no better than the m/z as read; the biweight, which the fit minimizes, scores it better.
        var decision = MassCalibrationDecision.Decide(ShoulderPoints(seed: 5, offset: 7d, peak: 100, shoulder: 60, wrong: 30), SearchPpm);

        var offset = decision.Candidates.Single(candidate => candidate.Terms == MassErrorTerms.Offset);
        Assert.IsTrue(offset.HeldOutLoss > decision.HeldOutLossWithoutModel, $"capped: {offset.HeldOutLoss} against {decision.HeldOutLossWithoutModel} as read");
        Assert.IsTrue(offset.HeldOutBiweightLoss < decision.HeldOutBiweightLossWithoutModel - 0.2d, $"biweight: {offset.HeldOutBiweightLoss} against {decision.HeldOutBiweightLossWithoutModel} as read");
        Assert.AreEqual(MassErrorTerms.Offset, decision.ChosenTerms, MassErrorModel.Describe(decision.ChosenTerms));
        Assert.IsTrue(decision.IsApplied, decision.Reason);
        Assert.AreEqual(7d, decision.Model.ErrorAtReferencePpm, 1.5d);
        Assert.AreEqual(offset.HeldOutBiweightLoss, decision.HeldOutBiweightLossOfModel);
    }

    [TestMethod]
    public void WhenNoModelImprovesTheHeldOutPointsTheReasonAndTheReportGiveTheLossesOfTheModelPreferred() {
        var decision = MassCalibrationDecision.Decide(ShoulderPoints(seed: 5, offset: 0d, peak: 100, shoulder: 0, wrong: 30), SearchPpm);

        Assert.IsFalse(decision.IsApplied);
        Assert.AreEqual(MassErrorTerms.None, decision.ChosenTerms);
        Assert.AreEqual(MassErrorTerms.None, decision.Model.Terms);
        var invariant = CultureInfo.InvariantCulture;
        var preferred = decision.Candidates.Single(candidate => decision.Reason.Contains($": {MassErrorModel.Describe(candidate.Terms)}, the model the cross-validation preferred, "));
        Assert.AreEqual(preferred.HeldOutBiweightLoss, decision.HeldOutBiweightLossOfModel, "the loss of the model the reason names");
        StringAssert.StartsWith(decision.Reason, "No model improved the held-out points on the m/z as read: ");
        StringAssert.Contains(decision.Reason, $", the model the cross-validation preferred, leaves them a mean biweight loss of {preferred.HeldOutBiweightLoss.ToString("0.000", invariant)}, against {decision.HeldOutBiweightLossWithoutModel.ToString("0.000", invariant)} as read, and an improvement must exceed ");
        Assert.IsFalse(decision.Reason.Contains("chose"), decision.Reason);

        var text = new StringWriter(invariant);
        MassCalibrationReport.WriteHeader(text);
        MassCalibrationReport.WriteRow(text, "s1", "MS2 product ion", decision);
        var lines = text.ToString().TrimEnd('\r', '\n').Split(new[] { Environment.NewLine }, StringSplitOptions.None);
        var header = lines[0].Split('\t').ToList();
        var row = lines[1].Split('\t');
        Assert.AreEqual("None", row[header.IndexOf("Chosen model")]);
        Assert.AreEqual(MassCalibrationReport.DoNotApply, row[header.IndexOf("Decision")]);
        Assert.AreEqual(preferred.HeldOutBiweightLoss.ToString("0.000", invariant), row[header.IndexOf("Held-out biweight loss of model")]);
        Assert.AreEqual(decision.HeldOutBiweightLossWithoutModel.ToString("0.000", invariant), row[header.IndexOf("Held-out biweight loss as read")]);
    }

    // MS1 precursors whose error depends on intensity: a share of intense ions (1e5-1e6) read `delta` ppm above the weak
    // ones (1e3-1e4), with a scatter of 0.5 ppm against 2 ppm, among 5% wrong matches.
    private static List<MassCalibrationPoint> IntensityDependentPoints(int count, int seed, double weak, double delta, double intenseShare = 0.15d) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        for (var i = 0; i < count; i++) {
            var mz = 100d + 900d * random.NextDouble();
            var rt = 1d + 19d * random.NextDouble();
            double error, intensity;
            if (random.NextDouble() < 0.05d) {
                error = -SearchPpm + 2d * SearchPpm * random.NextDouble();
                intensity = 1e3 * Math.Pow(1000d, random.NextDouble());
            }
            else if (random.NextDouble() < intenseShare) {
                error = weak + delta + 0.5d * Normal(random);
                intensity = 1e5 * Math.Pow(10d, random.NextDouble());
            }
            else {
                error = weak + 2d * Normal(random);
                intensity = 1e3 * Math.Pow(10d, random.NextDouble());
            }
            points.Add(new MassCalibrationPoint(mz, error, rt, intensity, i));
        }
        return points;
    }

    [TestMethod]
    public void ACorrectOffsetIsNotRefusedWhenTheIntenseIonsReadApartFromTheWeakOnes() {
        // 15% intense ions at +3.5 ppm, the rest at +2.0 ppm. The fit weighs the intense ones by their narrower scatter
        // and puts the offset near +3.1 ppm; the weak ones are left centred some 0.6 ppm below zero, which a median
        // weighing every point alike reads as the centre of the peak, beyond the shift allowed. Measured as the fit
        // weighs the points, the centre left is zero; and that median, some +2.4 ppm as read, moves toward zero.
        for (var seed = 0; seed < 5; seed++) {
            var points = IntensityDependentPoints(400, seed, weak: 2d, delta: 1.5d);

            var decision = MassCalibrationDecision.Decide(points, SearchPpm);

            Assert.AreEqual(MassErrorTerms.Offset, decision.ChosenTerms, $"seed {seed}: {MassErrorModel.Describe(decision.ChosenTerms)}");
            Assert.IsTrue(decision.IsApplied, $"seed {seed}: {decision.Reason}");
            Assert.AreEqual(3.1d, decision.Model.ErrorAtReferencePpm, 0.3d, $"seed {seed}");
            Assert.AreEqual(0d, decision.PeakCentreLeftPpm, 0.1d, $"seed {seed}");
            var estimate = decision.Estimate;
            var left = points.Where(point => Math.Abs(point.ErrorPpm - estimate.OffsetPpm) <= estimate.HalfWidthPpm).Select(point => point.ErrorPpm - decision.Model.ErrorAtReferencePpm).OrderBy(value => value).ToArray();
            var median = left[left.Length / 2];
            var formerAllowance = Math.Max(MassCalibrationDecision.MaximumPeakShift * 1.2533d * decision.PeakScatterLeftPpm / Math.Sqrt(left.Length), MassCalibrationDecision.MaximumPeakShiftOfScatter * decision.PeakScatterLeftPpm);
            Assert.IsTrue(median < -formerAllowance, $"seed {seed}: the median weighing every point alike, {median}, against {formerAllowance}");
            Assert.AreEqual(median, decision.PeakMedianLeftPpm, 0.05d, $"seed {seed}");
            Assert.IsTrue(decision.PeakMedianAsReadPpm > 2d && Math.Abs(decision.PeakMedianLeftPpm) < decision.PeakMedianAsReadPpm, $"seed {seed}: {decision.PeakMedianAsReadPpm} as read, {decision.PeakMedianLeftPpm} left");
        }
    }

    [TestMethod]
    public void AnOffsetSetByAMinorityOfIntenseIonsIsRefusedForMovingTheBulkOfThePeakAwayFromZero() {
        // A fifth of the ions, the intense ones, read +3 ppm with a scatter of 0.5 ppm, the rest 0 ppm with 2 ppm. The fit
        // weighs the intense ones by 1/σ² and puts the offset at +1.8 to +2.8 ppm, which leaves the centre as the fit
        // weighs the points at zero, but the median of all the points of the peak, some +0.5 to +0.9 ppm as read, 1.2 to
        // 2 ppm below zero: four ions in five would be moved away from their true m/z.
        for (var seed = 0; seed < 5; seed++) {
            var decision = MassCalibrationDecision.Decide(IntensityDependentPoints(400, seed, weak: 0d, delta: 3d, intenseShare: 0.2d), SearchPpm);

            Assert.AreEqual(MassErrorTerms.Offset, decision.ChosenTerms, $"seed {seed}: {MassErrorModel.Describe(decision.ChosenTerms)}");
            Assert.IsFalse(decision.IsApplied, $"seed {seed}: {decision.Reason}");
            Assert.IsTrue(decision.Model.ErrorAtReferencePpm > 1.5d && decision.Model.ErrorAtReferencePpm < 3d, $"seed {seed}: {decision.Model.ErrorAtReferencePpm}");
            Assert.AreEqual(0d, decision.PeakCentreLeftPpm, 0.1d, $"seed {seed}: as the fit weighs the points, the peak is left centred");
            Assert.IsTrue(decision.PeakMedianAsReadPpm > 0d && decision.PeakMedianLeftPpm < -decision.PeakMedianAsReadPpm - 0.3d, $"seed {seed}: {decision.PeakMedianAsReadPpm} as read, {decision.PeakMedianLeftPpm} left");
            StringAssert.StartsWith(decision.Reason, $"The model leaves the {decision.PeakPointCount} points of the peak as read with a median of ", $"seed {seed}");
            StringAssert.Contains(decision.Reason, "every point weighing alike: farther from zero than their ", $"seed {seed}");
            StringAssert.Contains(decision.Reason, $"({MassCalibrationDecision.MaximumMedianShift.ToString("0.0", CultureInfo.InvariantCulture)} standard errors of that median) from zero.", $"seed {seed}");
        }
    }

    [TestMethod]
    public void ACorrectModelOfAnErrorWhoseMedianIsNearZeroIsNotRefusedForTheMedianItLeaves() {
        // 80/√(m/z) - 3.41 ppm over m/z 100-1000 is +4.6 ppm at 100 and -0.9 ppm at 1000, its median near zero. The
        // median a correct model leaves is zero within its noise, and as often as not lies a little farther from zero
        // than the median as read; it is refused only when it is also more than MaximumMedianShift standard errors off.
        var farther = 0;
        for (var seed = 0; seed < 20; seed++) {
            var decision = MassCalibrationDecision.Decide(Points((mz, rt, window) => 80d / Math.Sqrt(mz) - 3.41d, features: 100, ionsPerFeature: 3, sd: 4d, backgroundCount: 60, seed), SearchPpm);

            Assert.IsTrue(decision.IsApplied, $"seed {seed}: {decision.Reason}");
            Assert.IsTrue((decision.Model.Terms & MassErrorTerms.InverseSqrtMz) != 0, $"seed {seed}: {MassErrorModel.Describe(decision.Model.Terms)}");
            if (Math.Abs(decision.PeakMedianLeftPpm) > Math.Abs(decision.PeakMedianAsReadPpm)) {
                farther++;
            }
        }
        Assert.IsTrue(farther >= 2, $"the median left lay farther from zero than as read in {farther} of 20 files");
    }

    [TestMethod]
    public void ACentreZeroButForRoundingIsWrittenWithoutASign() {
        // The offset's weighted centre of what it leaves is zero to within the fit's convergence, of either sign.
        var negative = Enumerable.Range(0, 5)
            .Select(seed => MassCalibrationDecision.Decide(IntensityDependentPoints(400, seed, weak: 2d, delta: 1.5d), SearchPpm))
            .FirstOrDefault(decision => decision.IsApplied && decision.PeakCentreLeftPpm < 0d);
        Assert.IsNotNull(negative, "an applied offset whose centre left is a hair below zero");
        Assert.IsTrue(negative!.PeakCentreLeftPpm > -0.005d, $"{negative.PeakCentreLeftPpm}");
        StringAssert.EndsWith(negative.Reason, "centred at 0.0 ppm.");

        var invariant = CultureInfo.InvariantCulture;
        var text = new StringWriter(invariant);
        MassCalibrationReport.WriteHeader(text);
        MassCalibrationReport.WriteRow(text, "s1", "MS1 precursor", negative);
        var lines = text.ToString().TrimEnd('\r', '\n').Split(new[] { Environment.NewLine }, StringSplitOptions.None);
        var header = lines[0].Split('\t').ToList();
        Assert.AreEqual("0.00", lines[1].Split('\t')[header.IndexOf("Peak centre after model (ppm)")]);

        Assert.AreEqual("0.00", MassAccuracySummary.Format(-1e-9, "0.00"));
        Assert.AreEqual("0", MassAccuracySummary.Format(-0d, "0"));
        Assert.AreEqual("-0.01", MassAccuracySummary.Format(-0.006, "0.00"));
        Assert.AreEqual("-10.00", MassAccuracySummary.Format(-10d, "0.00"));
    }

    // Product ions at 0 ppm of which a share `share` read a satellite 33-55 ppm below, all with a scatter of 12 ppm at
    // 1e2 falling to 3 ppm at 1e5; a fifth are wrong matches.
    private static List<MassCalibrationPoint> SatellitePoints(int seed, int count, double share) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        for (var i = 0; i < count; i++) {
            var logIntensity = 2d + 3d * random.NextDouble();
            var sigma = 12d * Math.Pow(10d, -0.2d * (logIntensity - 2d));
            double error;
            if (random.NextDouble() < 0.2d) {
                error = -SearchPpm + 2d * SearchPpm * random.NextDouble();
            }
            else {
                error = sigma * Normal(random);
                if (random.NextDouble() < share) {
                    error -= 33d + 22d * random.NextDouble();
                }
            }
            points.Add(new MassCalibrationPoint(60d * Math.Pow(15d, random.NextDouble()), error, 1d + 19d * random.NextDouble(), Math.Pow(10d, logIntensity), i / 3));
        }
        return points;
    }

    [TestMethod]
    public void AnOffsetLockedOnTheSatellitesIsRefusedForMovingThePeak() {
        // The satellites outnumber the peak but spread over 22 ppm, so the peak as read is the one at 0 ppm; the fit,
        // started there, is drawn to the satellites and leaves the peak 40 ppm off, as the fit itself weighs its points.
        var decision = MassCalibrationDecision.Decide(SatellitePoints(seed: 2, count: 200, share: 0.55d), SearchPpm);

        Assert.AreEqual(0d, decision.Estimate.OffsetPpm, 2d, "the peak as read");
        Assert.AreEqual(MassErrorTerms.Offset, decision.ChosenTerms, MassErrorModel.Describe(decision.ChosenTerms));
        Assert.IsFalse(decision.IsApplied, decision.Reason);
        Assert.IsTrue(decision.Model.ErrorAtReferencePpm < -30d, $"{decision.Model.ErrorAtReferencePpm}");
        Assert.IsTrue(decision.PeakCentreLeftPpm > 30d, $"{decision.PeakCentreLeftPpm}");
        StringAssert.StartsWith(decision.Reason, $"The model leaves the {decision.PeakPointCount} points of the peak as read centred at ");
        StringAssert.Contains(decision.Reason, "it moves the peak rather than taking its error out.");
    }

    [TestMethod]
    public void TheBiweightLossIsTheSquareNearZeroAndLevelsOffAtTheCutOff() {
        const double c = MassErrorModelFitter.TuningConstant;
        Assert.AreEqual(0.01d, MassErrorModelFitter.BiweightLoss(0.2d, 2d), 1e-5, "u² near zero");
        Assert.AreEqual(c * c / 3d, MassErrorModelFitter.BiweightLoss(c * 2d, 2d), 1e-12);
        Assert.AreEqual(c * c / 3d, MassErrorModelFitter.BiweightLoss(-50d, 2d), 1e-12);
        Assert.IsTrue(MassErrorModelFitter.BiweightLoss(3d, 1d) < MassErrorModelFitter.Loss(3d, 1d), "it weighs a far point less than the capped square");
        Assert.AreEqual(MassErrorModelFitter.BiweightLoss(-1.3d, 1.1d), MassErrorModelFitter.BiweightLoss(1.3d, 1.1d), 1e-12);
    }

    [TestMethod]
    public void TheCentreIsMeasuredAsTheFitWeighsThePoints() {
        // Ten points at +1 with a scatter of 0.5 ppm and thirty at -1 with 3 ppm: the weights 1/σ² favour the first.
        var values = Enumerable.Repeat(1d, 10).Concat(Enumerable.Repeat(-1d, 30)).ToArray();
        var sigmas = Enumerable.Repeat(0.5d, 10).Concat(Enumerable.Repeat(3d, 30)).ToArray();

        var centre = MassErrorModelFitter.Location(values, sigmas, out var standardError);

        Assert.IsTrue(centre > 0.8d, $"{centre}");
        Assert.IsTrue(standardError > 0d && standardError < 0.5d, $"{standardError}");
        Assert.AreEqual(5d, MassErrorModelFitter.Location(Enumerable.Repeat(5d, 7).ToArray(), Enumerable.Repeat(1d, 7).ToArray(), out _), 1e-9);
        Assert.IsTrue(double.IsNaN(MassErrorModelFitter.Location(Array.Empty<double>(), Array.Empty<double>(), out var none)) && double.IsNaN(none));
    }

    [TestMethod]
    public void ACorrectModelOfAnErrorSmallerThanTheScatterIsNotRefusedForWhatItLeaves() {
        // 1000 files of each size refused none in simulation; the old guard, on the robust SDs of two separate peaks,
        // refused about one in eleven.
        foreach (var count in new[] { 60, 100 }) {
            var refused = new List<int>();
            var applied = 0;
            for (var seed = 0; seed < 100; seed++) {
                var decision = MassCalibrationDecision.Decide(SmallSlopePoints(count, seed), SearchPpm);
                if (RefusedForWhatItLeaves(decision)) {
                    refused.Add(seed);
                }
                applied += decision.IsApplied ? 1 : 0;
            }

            Assert.AreEqual(0, refused.Count, $"{count} points, seeds {string.Join(", ", refused)}");
            Assert.IsTrue(applied >= 95, $"{count} points: {applied} of 100 applied");
        }
    }

    [TestMethod]
    public void ACorrectPiecewiseModelOfAnErrorRisingBelowMz150IsRarelyRefusedThoughTheScatterRisesThere() {
        // Over 1000 files of each kind (seeds 0-999), 0.1-0.6% at 80-100 points and none at 150 or more were refused in
        // simulation.
        var refused = new List<string>();
        var applied = 0;
        var files = 0;
        foreach (var (sigma, low) in new[] { (0.7d, 0.4d), (1d, 0.3d) }) {
            foreach (var count in new[] { 100, 150 }) {
                for (var seed = 0; seed < 50; seed++) {
                    var decision = MassCalibrationDecision.Decide(RisingScatterHockeyStickPoints(count, seed, sigma, low), SearchPpm);
                    files++;
                    if (RefusedForWhatItLeaves(decision)) {
                        refused.Add($"sigma {sigma} low {low} n {count} seed {seed}");
                    }
                    applied += decision.IsApplied && (decision.Model.Terms & MassErrorTerms.PiecewiseMz) != 0 ? 1 : 0;
                }
            }
        }

        Assert.IsTrue(refused.Count <= 1, string.Join("; ", refused));
        Assert.IsTrue(applied >= files - 5, $"{applied} of {files} applied the piecewise term");
    }

    [TestMethod]
    public void TooFewPointsOrTooNarrowARangeGiveNoKnots() {
        Assert.AreEqual(0, MassCalibrationDecision.Knots(Enumerable.Range(0, 40).Select(i => 100d + i)).Count, "fewer than 50 points");
        Assert.AreEqual(0, MassCalibrationDecision.Knots(Enumerable.Range(0, 500).Select(i => 300d + 0.01d * i)).Count, "a range narrower than the knot spacing");
        var knots = MassCalibrationDecision.Knots(Enumerable.Range(0, 500).Select(i => 100d + i));
        CollectionAssert.AreEqual(new[] { 200d, 300d, 400d, 500d }, knots.ToArray());
    }

    [TestMethod]
    public void AnErrorThatFollowsOneOverTheSquareRootOfMzIsModelledWithThatTerm() {
        // A time-of-flight offset t0 that is off: +30 ppm at m/z 100, -11 ppm at m/z 1000.
        static double Truth(double mz) => -30d + 600d / Math.Sqrt(mz);
        var points = Points((mz, rt, w) => Truth(mz), features: 200, ionsPerFeature: 3, sd: 2d, backgroundCount: 400, seed: 5);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.IsTrue((decision.Model.Terms & MassErrorTerms.InverseSqrtMz) != 0, MassErrorModel.Describe(decision.Model.Terms));
        Assert.AreEqual(600d, decision.Model.InverseSqrtMzCoefficient, 60d);
        foreach (var mz in new[] { 120d, 300d, 600d, 950d }) {
            Assert.AreEqual(Truth(mz), decision.Model.PredictPpm(mz, 10d), 1d, $"at m/z {mz}");
        }
        Assert.IsTrue(decision.IsApplied, decision.Reason);
        Assert.IsTrue(decision.LargestErrorPpm > 20d && decision.SmallestErrorPpm < -8d);
    }

    [TestMethod]
    public void AnErrorThatDriftsThroughTheRunIsModelledWithTheRetentionTimeTerm() {
        var points = Points((mz, rt, w) => 4d + 0.8d * (rt - 10d), features: 200, ionsPerFeature: 2, sd: 2d, backgroundCount: 300, seed: 7);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.IsTrue((decision.Model.Terms & MassErrorTerms.RetentionTime) != 0, MassErrorModel.Describe(decision.Model.Terms));
        Assert.AreEqual(0.8d, decision.Model.RetentionTimeSlope, 0.08d);
        Assert.AreEqual(4d + 0.8d * (decision.Model.ReferenceRetentionTime - 10d), decision.Model.ErrorAtReferencePpm, 0.5d);
        Assert.IsTrue(decision.IsApplied, decision.Reason);
    }

    [TestMethod]
    public void IsolationWindowsThatReadApartGetOffsetsOfTheirOwn() {
        var windowOffsets = new[] { -5d, 7d, -17d, -5d, 7d, -17d, -5d, 7d };
        var points = Points((mz, rt, w) => windowOffsets[w], features: 400, ionsPerFeature: 2, sd: 2d, backgroundCount: 400, seed: 9, windows: 8);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.IsTrue((decision.Model.Terms & MassErrorTerms.Window) != 0, MassErrorModel.Describe(decision.Model.Terms));
        for (var w = 0; w < windowOffsets.Length; w++) {
            var mz = 100d + 900d * (w + 0.5d) / windowOffsets.Length;
            Assert.AreEqual(windowOffsets[w], decision.Model.PredictPpm(mz, 10d, w), 1.5d, $"window {w}");
        }
        Assert.IsTrue(decision.IsApplied, decision.Reason);
    }

    [TestMethod]
    public void NoErrorIsLeftAlone() {
        var points = Points((mz, rt, w) => 0d, features: 200, ionsPerFeature: 2, sd: 3d, backgroundCount: 300, seed: 13);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.IsFalse(decision.IsApplied, decision.Reason);
    }

    [TestMethod]
    public void AnErrorBelowTheMinimumCorrectionIsNotApplied() {
        var points = Points((mz, rt, w) => 1d, features: 1000, ionsPerFeature: 2, sd: 1d, backgroundCount: 200, seed: 17);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.AreEqual(MassErrorTerms.Offset, decision.Model.Terms, "a 1 ppm error over 2000 points is plain to see");
        Assert.IsFalse(decision.IsApplied);
        StringAssert.Contains(decision.Reason, "smaller than the minimum correction of 1.5 ppm");

        Assert.IsTrue(MassCalibrationDecision.Decide(points, SearchPpm, minimumCorrectionPpm: 0.5d).IsApplied, "a lower minimum lets it through");
    }

    [TestMethod]
    public void AnErrorNoLargerThanItsScatterOverAFewPointsIsNotApplied() {
        // 12 points scattered by 10 ppm: an offset of 2 ppm is no more than chance.
        var points = Points((mz, rt, w) => 2d, features: 12, ionsPerFeature: 1, sd: 10d, backgroundCount: 0, seed: 19);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.IsFalse(decision.IsApplied, decision.Reason);
    }

    [TestMethod]
    public void AnErrorPlainOverMostOfTheMzIsAppliedThoughWhereItIsLargestItIsUncertain() {
        // -3 ppm above m/z 150, rising to +5 ppm at m/z 60, read with a scatter of 4 ppm over 80 points. The piecewise
        // term's end segment rests on few points, so where the modelled error is largest it is within 3 standard
        // errors; over the flat part it is several.
        static double Truth(double mz) => mz >= 150d ? -3d : -3d + 8d * Math.Log(150d / mz) / Math.Log(150d / 60d);
        var random = new Random(13);
        var points = new List<MassCalibrationPoint>();
        for (var i = 0; i < 80; i++) {
            var mz = 55d * Math.Pow(700d / 55d, random.NextDouble());
            points.Add(new MassCalibrationPoint(mz, Truth(mz) + 4d * Normal(random), 1d + 19d * random.NextDouble(), 1e3 * Math.Pow(100d, random.NextDouble()), i));
        }

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.IsTrue((decision.Model.Terms & MassErrorTerms.PiecewiseMz) != 0, MassErrorModel.Describe(decision.Model.Terms));
        var largest = Math.Max(Math.Abs(decision.SmallestErrorPpm), Math.Abs(decision.LargestErrorPpm));
        Assert.IsTrue(largest < MassCalibrationDecision.SignificanceFactor * decision.LargestErrorStandardErrorPpm, $"{largest} ± {decision.LargestErrorStandardErrorPpm}");
        Assert.IsTrue(decision.IsApplied, decision.Reason);
        Assert.IsTrue(Math.Abs(decision.TestedErrorPpm) >= MassCalibrationDecision.DefaultMinimumCorrectionPpm);
        Assert.IsTrue(Math.Abs(decision.TestedErrorPpm) >= MassCalibrationDecision.SignificanceFactor * decision.TestedErrorStandardErrorPpm, $"{decision.TestedErrorPpm} ± {decision.TestedErrorStandardErrorPpm}");
        Assert.IsTrue(decision.TestedMz > 150d, $"tested at m/z {decision.TestedMz}");
        StringAssert.StartsWith(decision.Reason, $"The modelled error reaches {decision.TestedErrorPpm.ToString("0.0#", CultureInfo.InvariantCulture)} ppm at m/z ");
    }

    [TestMethod]
    public void AModelledErrorSignificantOnlyBelowTheMinimumCorrectionIsNotApplied() {
        // A 1/√(m/z) error from +1.7 to -1.0 ppm about -0.2 ppm, over 2000 points with a scatter of 1 ppm: plain, but
        // where it is significant it is smaller than the minimum correction.
        var points = Points((mz, rt, w) => -0.2d + 40d * (1d / Math.Sqrt(mz) - 1d / Math.Sqrt(300d)), features: 1000, ionsPerFeature: 2, sd: 1d, backgroundCount: 200, seed: 59);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm, minimumCorrectionPpm: 2d);

        Assert.IsTrue(HasMzTerm(decision.Model.Terms), MassErrorModel.Describe(decision.Model.Terms));
        Assert.IsFalse(decision.IsApplied);
        StringAssert.StartsWith(decision.Reason, "The largest modelled error, ");
        StringAssert.Contains(decision.Reason, "is smaller than the minimum correction of 2.0 ppm.");
        Assert.AreEqual(decision.ChosenTerms, decision.Model.Terms, "a model below the minimum correction is not replaced");
    }

    [TestMethod]
    public void TooFewPointsAboveTheBackgroundGiveNoModel() {
        var points = Points((mz, rt, w) => 20d, features: 6, ionsPerFeature: 1, sd: 1d, backgroundCount: 100, seed: 23);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.IsFalse(decision.IsApplied);
        Assert.AreEqual(MassErrorTerms.None, decision.Model.Terms);
        StringAssert.StartsWith(decision.Reason, "Fewer than 10 points above the background");
        Assert.AreEqual(0, decision.Candidates.Count);
    }

    [TestMethod]
    public void TheScatteredWeakIonsCountForLessThanTheStrongOnes() {
        // Strong ions read -3 ppm; a third of the ions are weak, a few ion counts each, and read +13 ppm with a wide scatter.
        var strong = Points((mz, rt, w) => -3d, features: 150, ionsPerFeature: 1, sd: 2d, backgroundCount: 100, seed: 29, lowestIntensity: 1e4, highestIntensity: 1e5);
        var weak = Points((mz, rt, w) => 13d, features: 75, ionsPerFeature: 1, sd: 11d, backgroundCount: 50, seed: 31, lowestIntensity: 10d, highestIntensity: 100d, firstFeature: 150);

        var decision = MassCalibrationDecision.Decide(strong.Concat(weak).ToList(), SearchPpm);

        Assert.AreEqual(-3d, decision.Model.ErrorAtReferencePpm, 1d);
        Assert.IsTrue(decision.IsApplied, decision.Reason);
    }

    [TestMethod]
    public void TheModelIsFoundAmongABackgroundTwiceTheTruePoints() {
        var points = Points((mz, rt, w) => -40d, features: 200, ionsPerFeature: 1, sd: 4d, backgroundCount: 400, seed: 37);

        var decision = MassCalibrationDecision.Decide(points, SearchPpm);

        Assert.AreEqual(-40d, decision.Model.ErrorAtReferencePpm, 1.5d);
        Assert.IsTrue(decision.IsApplied, decision.Reason);
    }

    [TestMethod]
    public void TheDecisionDoesNotDependOnTheOrderOfThePoints() {
        var points = Points((mz, rt, w) => -30d + 600d / Math.Sqrt(mz), features: 150, ionsPerFeature: 2, sd: 2d, backgroundCount: 200, seed: 41);
        var shuffled = points.OrderBy(point => point.Mz * 7919d % 1d).ToList();

        var first = MassCalibrationDecision.Decide(points, SearchPpm);
        var second = MassCalibrationDecision.Decide(shuffled, SearchPpm);

        Assert.AreEqual(first.Model.Terms, second.Model.Terms);
        Assert.AreEqual(first.Model.ErrorAtReferencePpm, second.Model.ErrorAtReferencePpm, 1e-6d);
        Assert.AreEqual(first.IsApplied, second.IsApplied);
    }

    [TestMethod]
    public void CorrectingAnMzTakesTheModelledErrorOutAndTheModelIsNotCarriedBeyondItsPoints() {
        var points = Points((mz, rt, w) => -30d + 600d / Math.Sqrt(mz), features: 200, ionsPerFeature: 2, sd: 1d, backgroundCount: 100, seed: 43);
        var model = MassCalibrationDecision.Decide(points, SearchPpm).Model;

        foreach (var trueMz in new[] { 150d, 500d, 900d }) {
            var observed = trueMz * (1d + model.PredictPpm(trueMz, 10d) * 1e-6);
            Assert.AreEqual(trueMz, model.CorrectMz(observed, 10d), trueMz * 1e-8);
        }
        var lowest = points.Min(point => point.Mz);
        Assert.AreEqual(model.PredictPpm(lowest, 10d), model.PredictPpm(50d, 10d), 0.5d, "below the lowest point the error stays as there");
        Assert.AreEqual(model.PredictPpm(10d, 1d), model.PredictPpm(10d, -5d), 1e-9, "before the first retention time too");

        Assert.AreEqual(0d, MassErrorModel.None.PredictPpm(500d, 10d));
        Assert.AreEqual(500d, MassErrorModel.None.CorrectMz(500d, 10d));
    }

    [TestMethod]
    public void PointsAreTakenFromTheAnnotationCalibrantsOfOneLevelWithTheFixedWindowsNumberedInMzOrder() {
        AnnotationCalibrant Calibrant(int level, double lower, double upper) {
            return new AnnotationCalibrant(1, 5d, level, 300.003d, 300d, AnnotationCalibrant.FromLibraryFragment, 1e4, 500d, false, "x", "lbm", DataBaseSource.Lbm, 0.9d, 7, lower, upper);
        }
        var calibrants = new[]
        {
            Calibrant(2, 525d, 550d),
            Calibrant(2, 500d, 525d),
            Calibrant(2, 499.5d, 500.5d),
            Calibrant(2, double.NaN, double.NaN),
            Calibrant(1, double.NaN, double.NaN),
        };

        var ms2 = MassCalibrationPoint.FromAnnotation(calibrants, 2);
        var ms1 = MassCalibrationPoint.FromAnnotation(calibrants, 1);

        CollectionAssert.AreEqual(new[] { 1, 0, MassCalibrationPoint.NoWindow, MassCalibrationPoint.NoWindow }, ms2.Select(point => point.Window).ToArray());
        Assert.AreEqual(1, ms1.Count);
        Assert.AreEqual(MassCalibrationPoint.NoWindow, ms1[0].Window);
        Assert.AreEqual(10d, ms1[0].ErrorPpm, 1e-6);
        Assert.AreEqual(1e4, ms1[0].Intensity);
    }

    [TestMethod]
    public void TheReportHasOneColumnPerHeaderAndSaysWhy() {
        var applied = MassCalibrationDecision.Decide(Points((mz, rt, w) => 8d, features: 100, ionsPerFeature: 2, sd: 2d, backgroundCount: 100, seed: 47), SearchPpm);
        var tooFew = MassCalibrationDecision.Decide(Points((mz, rt, w) => 8d, features: 3, ionsPerFeature: 1, sd: 2d, backgroundCount: 20, seed: 53), SearchPpm);
        var text = new StringWriter(CultureInfo.InvariantCulture);

        MassCalibrationReport.WriteHeader(text);
        MassCalibrationReport.WriteRow(text, "s1", "MS1 precursor", applied);
        MassCalibrationReport.WriteRow(text, "s1", "MS2 product ion", tooFew);

        var lines = text.ToString().TrimEnd('\r', '\n').Split(new[] { Environment.NewLine }, StringSplitOptions.None);
        var header = lines[0].Split('\t').ToList();
        Assert.AreEqual(3, lines.Length);
        Assert.IsTrue(lines.All(line => line.Split('\t').Length == header.Count));
        var first = lines[1].Split('\t');
        Assert.AreEqual(MassCalibrationReport.Apply, first[header.IndexOf("Decision")]);
        Assert.AreEqual("Offset", first[header.IndexOf("Model")]);
        StringAssert.StartsWith(first[header.IndexOf("Held-out loss of models tried")], "Offset ");
        Assert.AreEqual("Offset", first[header.IndexOf("Chosen model")]);
        Assert.AreEqual(applied.TestedErrorPpm.ToString("0.00", CultureInfo.InvariantCulture), first[header.IndexOf("Tested modelled error (ppm)")]);
        Assert.AreEqual(applied.TestedErrorStandardErrorPpm.ToString("0.000", CultureInfo.InvariantCulture), first[header.IndexOf("SE of tested error (ppm)")]);
        Assert.AreEqual(applied.PeakPointCount.ToString(CultureInfo.InvariantCulture), first[header.IndexOf("Points in peak as read")]);
        Assert.AreEqual(first[header.IndexOf("Peak scatter as read (ppm)")], first[header.IndexOf("Peak scatter after model (ppm)")], "an offset leaves the scatter as it is");
        Assert.AreEqual(applied.HeldOutBiweightLossWithoutModel.ToString("0.000", CultureInfo.InvariantCulture), first[header.IndexOf("Held-out biweight loss as read")]);
        Assert.AreEqual(applied.HeldOutBiweightLossOfModel.ToString("0.000", CultureInfo.InvariantCulture), first[header.IndexOf("Held-out biweight loss of model")]);
        Assert.IsTrue(applied.HeldOutBiweightLossOfModel < applied.HeldOutBiweightLossWithoutModel);
        StringAssert.StartsWith(first[header.IndexOf("Held-out biweight loss of models tried")], "Offset ");
        Assert.IsTrue(header.IndexOf("Held-out loss as read") < header.IndexOf("Held-out biweight loss as read") && header.IndexOf("Held-out biweight loss of models tried") < header.IndexOf("Chosen model"));
        var second = lines[2].Split('\t');
        Assert.AreEqual(MassCalibrationReport.DoNotApply, second[header.IndexOf("Decision")]);
        Assert.AreEqual("None", second[header.IndexOf("Model")]);
        Assert.AreEqual("None", second[header.IndexOf("Chosen model")]);
        Assert.AreEqual(string.Empty, second[header.IndexOf("SE of tested error (ppm)")]);
        Assert.AreEqual(string.Empty, second[header.IndexOf("Points in peak as read")]);
        Assert.AreEqual(string.Empty, second[header.IndexOf("Held-out biweight loss as read")]);
        Assert.AreEqual(string.Empty, second[header.IndexOf("Held-out biweight loss of model")]);
        StringAssert.StartsWith(second[header.IndexOf("Reason")], "Fewer than 10");

        StringAssert.EndsWith(MassCalibrationReport.Describe(applied), ": apply");
        StringAssert.StartsWith(MassCalibrationReport.Describe(applied), "Offset, modelled error ");
        StringAssert.StartsWith(MassCalibrationReport.Describe(tooFew), "do not apply: Fewer than 10");
    }
}
