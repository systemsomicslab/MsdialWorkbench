using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Result;
using CompMs.MsdialCore.DataObj;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.MassCalibration.Tests;

[TestClass]
public class MassRecalibrationBeanTests
{
    private static MassErrorModelBean Offset(double ppm) {
        return new MassErrorModelBean
        {
            Terms = MassErrorTerms.Offset,
            ErrorAtReferencePpm = ppm,
            ReferenceMz = 500d,
            ReferenceRetentionTime = 5d,
            MinimumMz = 100d,
            MaximumMz = 1000d,
            MinimumRetentionTime = 0d,
            MaximumRetentionTime = 10d,
        };
    }

    private static RawSpectrum Scan(int level, double rt, double[] mzs, RawPrecursorIon? precursor = null) {
        var peaks = mzs.Select(mz => new RawPeakElement { Mz = mz, Intensity = 1000d }).ToArray();
        return new RawSpectrum
        {
            MsLevel = level,
            ScanStartTime = rt,
            Spectrum = peaks,
            BasePeakMz = mzs.Length > 0 ? mzs[0] : 0d,
            LowestObservedMz = mzs.Length > 0 ? mzs.Min() : 0d,
            HighestObservedMz = mzs.Length > 0 ? mzs.Max() : 0d,
            Precursor = precursor,
        };
    }

    private static RawPrecursorIon Window(double target, double halfWidth) {
        return new RawPrecursorIon { SelectedIonMz = target, IsolationTargetMz = target, IsolationWindowLowerOffset = halfWidth, IsolationWindowUpperOffset = halfWidth };
    }

    private static void AssertPpm(double expectedPpm, double observed, double corrected, string message) {
        Assert.AreEqual(expectedPpm, (observed - corrected) / corrected * 1e6, 1e-6, message);
    }

    [TestMethod]
    public void EachLevelIsCorrectedByItsOwnModelAndEachSwathWindowByItsOffset() {
        var ms2 = Offset(-25d);
        ms2.Windows.Add(new MassErrorWindowBean { LowerMz = 300d, UpperMz = 500d, OffsetPpm = -10d });
        var recalibration = new MassRecalibrationBean { Ms1 = Offset(8d), Ms2 = ms2 };
        var survey = Scan(1, 2d, new[] { 200d, 400d, 800d });
        var inWindow = Scan(2, 2d, new[] { 150d, 350d }, Window(400d, 100d));
        var otherWindow = Scan(2, 2d, new[] { 150d, 350d }, Window(600d, 100d));

        recalibration.ApplyTo(new[] { survey, inWindow, otherWindow });

        AssertPpm(8d, 400d, survey.Spectrum[1].Mz, "a survey m/z by the MS1 model");
        AssertPpm(8d, 200d, survey.BasePeakMz, "the base peak with its spectrum");
        AssertPpm(8d, 800d, survey.HighestObservedMz, "the range with its spectrum");
        AssertPpm(-35d, 350d, inWindow.Spectrum[1].Mz, "a product ion by the MS2 model and its window's offset");
        AssertPpm(-25d, 350d, otherWindow.Spectrum[1].Mz, "a window the model has no offset for takes none");
        Assert.AreEqual(400d, inWindow.Precursor!.SelectedIonMz, "a SWATH window is a setting and is left as it is");
        Assert.AreEqual(100d, inWindow.Precursor.IsolationWindowLowerOffset);
    }

    [TestMethod]
    public void TheSurveyMeasuredPrecursorOfADdaScanIsCorrectedByTheMs1Model() {
        var recalibration = new MassRecalibrationBean { Ms1 = Offset(8d), Ms2 = Offset(-25d) };
        var dda = Scan(2, 2d, new[] { 184.07d }, Window(760.5851d, 0.5d));

        recalibration.ApplyTo(new[] { dda });

        AssertPpm(8d, 760.5851d, dda.Precursor!.SelectedIonMz, "selected ion");
        AssertPpm(8d, 760.5851d, dda.Precursor.IsolationTargetMz, "isolation target");
        AssertPpm(-25d, 184.07d, dda.Spectrum[0].Mz, "the product ion by the MS2 model");
    }

    [TestMethod]
    public void ALevelWithoutAModelIsReadAsRecorded() {
        var recalibration = new MassRecalibrationBean { Ms2 = Offset(-25d) };
        var survey = Scan(1, 2d, new[] { 200d, 400d });
        var dda = Scan(2, 2d, new[] { 184.07d }, Window(760.5851d, 0.5d));

        recalibration.ApplyTo(new[] { survey, dda });

        CollectionAssert.AreEqual(new[] { 200d, 400d }, survey.Spectrum.Select(peak => peak.Mz).ToArray());
        Assert.AreEqual(760.5851d, dda.Precursor!.SelectedIonMz, "without an MS1 model the precursor is left too");
        AssertPpm(-25d, 184.07d, dda.Spectrum[0].Mz, "the product ion is corrected");
    }

    [TestMethod]
    public void TheRecordedModelPredictsWhatTheFittedModelPredicts() {
        var random = new Random(5);
        var windowOffsets = new[] { -5d, 7d, -17d, 3d };
        var bounds = new[] { (100d, 300d), (300d, 500d), (500d, 700d), (700d, 900d) };
        var calibrants = new List<AnnotationCalibrant>();
        for (var i = 0; i < 600; i++) {
            var mz = 120d + 760d * random.NextDouble();
            var w = Math.Min(3, (int)((mz - 100d) / 200d));
            var rt = 1d + 9d * random.NextDouble();
            var ppm = -30d + 600d / Math.Sqrt(mz) + 0.5d * (rt - 5d) + windowOffsets[w] + random.NextDouble() - 0.5d;
            calibrants.Add(new AnnotationCalibrant(i, rt, 2, mz * (1d + ppm * 1e-6), mz, AnnotationCalibrant.FromLibraryFragment, 1e4, 900d, false, "x", "lbm",
                DataBaseSource.Lbm, 0.9d, i, bounds[w].Item1, bounds[w].Item2));
        }
        var points = MassCalibrationPoint.FromAnnotation(calibrants, 2, out var windowBounds);
        var model = MassCalibrationDecision.Decide(points, 100d).Model;
        Assert.IsTrue((model.Terms & MassErrorTerms.Window) != 0, MassErrorModel.Describe(model.Terms));

        var bean = MassErrorModelBean.FromModel(model, windowBounds);
        var offsets = bean.WindowOffsets();

        foreach (var (mz, rt) in new[] { (50d, 0d), (150d, 2d), (450d, 5d), (650d, 9d), (850d, 12d) }) {
            var w = Math.Max(0, Math.Min(3, (int)((mz - 100d) / 200d)));
            var key = MassCalibrationPoint.WindowIndex.Key(bounds[w].Item1, bounds[w].Item2)!.Value;
            Assert.AreEqual(model.PredictPpm(mz, rt, w), bean.PredictPpm(mz, rt, offsets[key]), 1e-9, $"m/z {mz}, RT {rt}");
        }
    }

    [TestMethod]
    public void TheRecordedPiecewiseModelPredictsWhatTheFittedModelPredicts() {
        var random = new Random(7);
        var calibrants = new List<AnnotationCalibrant>();
        for (var i = 0; i < 1200; i++) {
            var mz = 55d * Math.Pow(700d / 55d, random.NextDouble());
            var ppm = (mz >= 150d ? -1d : -1d + 10d * Math.Log(150d / mz) / Math.Log(150d / 60d)) + random.NextDouble() - 0.5d;
            calibrants.Add(new AnnotationCalibrant(i / 4, 1d + 9d * random.NextDouble(), 2, mz * (1d + ppm * 1e-6), mz, AnnotationCalibrant.FromFragmentFormula, 1e4, 900d, false, "x", "msp",
                DataBaseSource.Msp, 0.9d, i));
        }
        var points = MassCalibrationPoint.FromAnnotation(calibrants, 2, out var windowBounds);
        var model = MassCalibrationDecision.Decide(points, 100d, 0d).Model;
        Assert.IsTrue((model.Terms & MassErrorTerms.PiecewiseMz) != 0, MassErrorModel.Describe(model.Terms));

        var bean = MassErrorModelBean.FromModel(model, windowBounds);
        using var stream = new System.IO.MemoryStream();
        CompMs.Common.MessagePack.MessagePackDefaultHandler.SaveToStream(bean, stream);
        stream.Position = 0;
        var read = CompMs.Common.MessagePack.MessagePackDefaultHandler.LoadFromStream<MassErrorModelBean>(stream);

        CollectionAssert.AreEqual(model.PiecewiseKnotsMz.ToArray(), read.PiecewiseKnotsMz.ToArray());
        foreach (var mz in new[] { 20d, 55d, 70d, 100d, 140d, 300d, 699d, 2000d }) {
            Assert.AreEqual(model.PredictPpm(mz, 5d), read.PredictPpm(mz, 5d, 0d), 1e-9, $"m/z {mz}");
        }
    }

    [TestMethod]
    public void AModelWithNoTermIsNotRecorded() {
        Assert.ThrowsException<ArgumentException>(() => MassErrorModelBean.FromModel(MassErrorModel.None, Array.Empty<(double, double)>()));
    }

    [TestMethod]
    public void EachBendOfThePiecewiseTermIsZeroAtTheReference() {
        var knots = new[] { 100d, 200d, 400d, 600d };
        var design = new MassErrorDesign(MassErrorTerms.Offset | MassErrorTerms.PiecewiseMz | MassErrorTerms.RetentionTime, 300d, 10d, 50d, 1000d, 1d, 20d, Array.Empty<int>(), knots);
        // a, s, a change of slope at each knot, d.
        var coefficients = new[] { 2d, -4d, 6d, -3d, 1.5d, 2d, 0.1d };
        var model = new MassErrorModel(design, coefficients, new double[coefficients.Length, coefficients.Length]);

        Assert.AreEqual(2d, model.ErrorAtReferencePpm);
        Assert.AreEqual(2d, model.PredictPpm(300d, 10d), 1e-12, "two knots lie below the reference, and their bends are 0 there too");
        foreach (var mz in new[] { 50d, 80d, 150d, 250d, 300d, 350d, 500d, 800d, 1000d }) {
            var expected = 2d - 4d * Math.Log(mz / 300d) + 0.1d * (15d - 10d);
            for (var i = 0; i < knots.Length; i++) {
                expected += coefficients[2 + i] * (Math.Max(0d, Math.Log(mz / knots[i])) - Math.Max(0d, Math.Log(300d / knots[i])));
            }
            Assert.AreEqual(expected, model.PredictPpm(mz, 15d), 1e-9, $"m/z {mz}");
        }
    }

    [TestMethod]
    public void TheOffsetOfAFittedPiecewiseModelIsItsErrorAtTheReference() {
        var model = FittedPiecewiseModel(seed: 21);
        Assert.IsTrue(model.PiecewiseKnotsMz.Any(knot => knot < model.ReferenceMz), "a knot below the reference, whose bend is not 0 there unless centred");

        Assert.AreEqual(model.PredictPpm(model.ReferenceMz, model.ReferenceRetentionTime), model.ErrorAtReferencePpm, 1e-12);
        Assert.AreEqual(HockeyStick(model.ReferenceMz), model.ErrorAtReferencePpm, 0.5d, $"the true error at m/z {model.ReferenceMz}");

        var bean = MassErrorModelBean.FromModel(model, Array.Empty<(double, double)>());
        Assert.AreEqual(model.ErrorAtReferencePpm, bean.ErrorAtReferencePpm);
        Assert.AreEqual(bean.ErrorAtReferencePpm, bean.PredictPpm(bean.ReferenceMz, bean.ReferenceRetentionTime, 0d), 1e-12);
        for (var i = 0; i <= 60; i++) {
            var mz = 10d * Math.Pow(500d, i / 60d);
            foreach (var rt in new[] { -5d, 0.5d, 7d, 15d, 40d }) {
                Assert.AreEqual(model.PredictPpm(mz, rt), bean.PredictPpm(mz, rt, 0d), 1e-9, $"m/z {mz}, RT {rt}");
            }
        }
    }

    [TestMethod]
    public void AModelRecordedWithoutThePiecewiseTermReadsAndPredictsAsBefore() {
        var written = new MassErrorModelBeanWithoutPiecewise
        {
            Terms = MassErrorTerms.Offset | MassErrorTerms.InverseSqrtMz | MassErrorTerms.RetentionTime | MassErrorTerms.Window,
            ErrorAtReferencePpm = -3d,
            InverseSqrtMzCoefficient = 600d,
            RetentionTimeSlope = 0.4d,
            ReferenceMz = 400d,
            ReferenceRetentionTime = 8d,
            MinimumMz = 100d,
            MaximumMz = 900d,
            MinimumRetentionTime = 1d,
            MaximumRetentionTime = 15d,
            Windows = new List<MassErrorWindowBean> { new MassErrorWindowBean { LowerMz = 300d, UpperMz = 325d, OffsetPpm = 12.5d } },
        };

        var read = RoundTrip<MassErrorModelBeanWithoutPiecewise, MassErrorModelBean>(written);

        Assert.AreEqual(written.Terms, read.Terms);
        Assert.AreEqual(0, read.PiecewiseKnotsMz?.Count ?? 0);
        Assert.AreEqual(0, read.PiecewiseCoefficients?.Count ?? 0);
        Assert.AreEqual(12.5d, read.WindowOffsets().Single().Value);
        foreach (var (mz, rt) in new[] { (50d, 0d), (150d, 2d), (400d, 8d), (650d, 12d), (2000d, 30d) }) {
            var expected = -3d + 12.5d
                + 600d * (1d / Math.Sqrt(Math.Min(900d, Math.Max(100d, mz))) - 1d / Math.Sqrt(400d))
                + 0.4d * (Math.Min(15d, Math.Max(1d, rt)) - 8d);
            Assert.AreEqual(expected, read.PredictPpm(mz, rt, 12.5d), 1e-12, $"m/z {mz}, RT {rt}");
        }
    }

    [TestMethod]
    public void AnMsdialWithoutThePiecewiseTermReadsTheErrorAtTheReferenceOfAPiecewiseModel() {
        var bean = MassErrorModelBean.FromModel(FittedPiecewiseModel(seed: 21), Array.Empty<(double, double)>());

        var read = RoundTrip<MassErrorModelBean, MassErrorModelBeanWithoutPiecewise>(bean);

        Assert.AreEqual(bean.PredictPpm(bean.ReferenceMz, bean.ReferenceRetentionTime, 0d), read.ErrorAtReferencePpm, 1e-12);
        Assert.AreEqual(bean.MaximumRetentionTime, read.MaximumRetentionTime);
    }

    [TestMethod]
    public void APiecewiseTermSetAfterAPredictionIsTheOneUsed() {
        var bean = Offset(0d);
        bean.Terms |= MassErrorTerms.PiecewiseMz;
        bean.PiecewiseKnotsMz = new List<double> { 300d };
        bean.PiecewiseCoefficients = new List<double> { 0d, 10d };

        Assert.AreEqual(10d * Math.Log(800d / 500d), bean.PredictPpm(800d, 5d, 0d), 1e-9, "above the knot");
        Assert.AreEqual(0d, bean.PredictPpm(500d, 5d, 0d), 1e-12, "at the reference");
        Assert.AreEqual(-10d * Math.Log(500d / 300d), bean.PredictPpm(200d, 5d, 0d), 1e-9, "below the knot");

        bean.PiecewiseCoefficients = new List<double> { 0d, 20d };
        Assert.AreEqual(20d * Math.Log(800d / 500d), bean.PredictPpm(800d, 5d, 0d), 1e-9, "other coefficients");
        bean.ReferenceMz = 400d;
        Assert.AreEqual(20d * Math.Log(800d / 400d), bean.PredictPpm(800d, 5d, 0d), 1e-9, "another reference");
        bean.PiecewiseKnotsMz = new List<double>();
        Assert.AreEqual(0d, bean.PredictPpm(800d, 5d, 0d), "no knot, no piecewise term");
    }

    // The product-ion error MassBank Human shows for an Orbitrap: +9 ppm at m/z 60, falling to -1 ppm at m/z 150 and
    // flat above.
    private static double HockeyStick(double mz) => mz >= 150d ? -1d : -1d + 10d * Math.Log(150d / mz) / Math.Log(150d / 60d);

    private static MassErrorModel FittedPiecewiseModel(int seed) {
        var random = new Random(seed);
        var points = new List<MassCalibrationPoint>();
        for (var i = 0; i < 1200; i++) {
            var mz = 55d * Math.Pow(700d / 55d, random.NextDouble());
            points.Add(new MassCalibrationPoint(mz, HockeyStick(mz) + Normal(random), 1d + 19d * random.NextDouble(), 1e3 * Math.Pow(100d, random.NextDouble()), i / 4, MassCalibrationPoint.NoWindow));
        }
        var model = MassCalibrationDecision.Decide(points, 100d, minimumCorrectionPpm: 0d).Model;
        Assert.IsTrue((model.Terms & MassErrorTerms.PiecewiseMz) != 0, MassErrorModel.Describe(model.Terms));
        return model;
    }

    private static double Normal(Random random) {
        var u1 = 1d - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2d * Math.Log(u1)) * Math.Cos(2d * Math.PI * u2);
    }

    private static TRead RoundTrip<TWritten, TRead>(TWritten written) {
        using var stream = new System.IO.MemoryStream();
        CompMs.Common.MessagePack.MessagePackDefaultHandler.SaveToStream(written, stream);
        stream.Position = 0;
        return CompMs.Common.MessagePack.MessagePackDefaultHandler.LoadFromStream<TRead>(stream);
    }

    /// <summary><see cref="MassErrorModelBean"/> as an MS-DIAL without the piecewise term declares it: keys 0-10.</summary>
    [MessagePackObject]
    public class MassErrorModelBeanWithoutPiecewise
    {
        [Key(0)] public MassErrorTerms Terms { get; set; }
        [Key(1)] public double ErrorAtReferencePpm { get; set; }
        [Key(2)] public double InverseSqrtMzCoefficient { get; set; }
        [Key(3)] public double RetentionTimeSlope { get; set; }
        [Key(4)] public double ReferenceMz { get; set; }
        [Key(5)] public double ReferenceRetentionTime { get; set; }
        [Key(6)] public double MinimumMz { get; set; }
        [Key(7)] public double MaximumMz { get; set; }
        [Key(8)] public double MinimumRetentionTime { get; set; }
        [Key(9)] public double MaximumRetentionTime { get; set; }
        [Key(10)] public List<MassErrorWindowBean> Windows { get; set; } = new List<MassErrorWindowBean>();
    }
}
