using CompMs.App.Msdial.Model.MsResult;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MsdialGuiAppTests.Model.MsResult;

public sealed partial class AccumulateSpectraUsecaseTests
{
    [TestMethod]
    public async Task GcmsNominalBackgroundAlignsCalibratedMassesWithoutChangingRawScans() {
        var target = Spectrum(100, 2);
        target.Spectrum = [new() { Mz = 73.00, Intensity = 100 }, new() { Mz = 74.00, Intensity = 10 }];
        var background = Spectrum(20, 1);
        background.Spectrum = [new() { Mz = 72.99, Intensity = 20 }];
        var usecase = GcmsUsecase(AccuracyType.IsNominal, target, background);
        var result = await usecase.AccumulateMs1ResultAsync((2, 3), [(1, 2)]);
        Assert.AreEqual(80d, result.Subtracted.Spectrum.Single(peak => peak.Mass == 73).Intensity);
        Assert.AreEqual(10d, result.Subtracted.Spectrum.Single(peak => peak.Mass == 74).Intensity);
        Assert.AreEqual(72.99, background.Spectrum[0].Mz);
        Assert.AreEqual(20d, background.Spectrum[0].Intensity);
    }

    [TestMethod]
    public async Task GcmsNominalAveragingUsesHalfUpIonMappingAndCountsMissingIonsAsZero() {
        var first = Spectrum(1, 1);
        first.Spectrum = [new() { Mz = 72.5, Intensity = 20 }, new() { Mz = 73.49, Intensity = 40 }, new() { Mz = 73.5, Intensity = 10 }];
        var second = Spectrum(2, 2);
        second.Spectrum = [new() { Mz = 73.01, Intensity = 100 }];
        var result = await GcmsUsecase(AccuracyType.IsNominal, first, second).AccumulateMs1ResultAsync((1, 3), []);
        Assert.AreEqual(80d, result.RawTarget.Spectrum.Single(peak => peak.Mass == 73).Intensity);
        Assert.AreEqual(5d, result.RawTarget.Spectrum.Single(peak => peak.Mass == 74).Intensity);
    }

    [TestMethod]
    public async Task GcmsAccurateAveragingAlignsAcrossOldBinBoundaries() {
        var first = Spectrum(1, 1);
        first.Spectrum = [new() { Mz = 72.999, Intensity = 20 }];
        var second = Spectrum(2, 2);
        second.Spectrum = [new() { Mz = 73.001, Intensity = 100 }];
        var result = await GcmsUsecase(AccuracyType.IsAccurate, first, second).AccumulateMs1ResultAsync((1, 3), []);
        Assert.AreEqual(1, result.RawTarget.Spectrum.Count);
        Assert.AreEqual(60d, result.RawTarget.Spectrum.Single().Intensity);
        Assert.IsTrue(result.RawTarget.Spectrum.Single().Mass > 72.99);
    }

    [TestMethod]
    public void GcmsAccurateSubtractionUsesInclusiveNearestUnmatchedPeaksAndKeepsTargetMasses() {
        var usecase = GcmsUsecase(AccuracyType.IsAccurate);
        // Binary-exact distances make the inclusive boundary independent of decimal representation.
        var target = new MSScanProperty { ChromXs = new(new RetentionTime(1, ChromXUnit.Min)), Spectrum = [new(100, 100), new(100.125, 100), new(101, 100), new(102, 100)] };
        var background = new MSScanProperty { Spectrum = [new(100.0625, 20), new(101.1251, 40), new(102.125, 20)] };
        var result = usecase.SubtractMs1Spectra(target, background);
        CollectionAssert.AreEqual(new[] { 80d, 100d, 100d, 80d }, result.Spectrum.Select(peak => peak.Intensity).ToArray());
        CollectionAssert.AreEqual(new[] { 100d, 100.125, 101d, 102d }, result.Spectrum.Select(peak => peak.Mass).ToArray());
    }

    [TestMethod]
    public void GcmsAccurateSubtractMatchesSingleBackgroundSubtractMaximum() {
        var target = new[] { new SpectrumPeak(100.001, 40), new SpectrumPeak(100.002, 50) };
        var background = new[] { new SpectrumPeak(100.002, 30) };

        var single = GcmsSpectrumMath.Subtract(target, background, AccuracyType.IsAccurate, 0.01);
        var max = GcmsSpectrumMath.SubtractMaximum(target, [background], AccuracyType.IsAccurate, 0.01).Subtracted;

        var expected = new[] { (100.001, 40d), (100.002, 20d) };
        CollectionAssert.AreEqual(expected, single.Select(peak => (peak.Mass, peak.Intensity)).ToArray());
        CollectionAssert.AreEqual(expected, max.Select(peak => (peak.Mass, peak.Intensity)).ToArray());
    }

    [TestMethod]
    public void GcmsSubtractMaximumValidatesToleranceEvenWhenBackgroundsAreEmpty() {
        var target = new[] { new SpectrumPeak(100, 50) };

        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            GcmsSpectrumMath.SubtractMaximum(target, Array.Empty<IReadOnlyList<SpectrumPeak>>(), AccuracyType.IsAccurate, 0d));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            GcmsSpectrumMath.SubtractMaximum(target, Array.Empty<IReadOnlyList<SpectrumPeak>>(), AccuracyType.IsAccurate, double.NaN));
    }

    [TestMethod]
    public async Task GcmsLoadMs1ScanAtRtNominalMatchesSingleScanAccumulation() {
        var raw = Spectrum(1, 1.0);
        raw.Spectrum = [new() { Mz = 72.99, Intensity = 20 }, new() { Mz = 73.01, Intensity = 30 }];
        var usecase = GcmsUsecase(AccuracyType.IsNominal, raw);

        var point = await usecase.LoadMs1ScanAtRtAsync(1.0);
        var accumulated = (await usecase.AccumulateMs1ResultAsync((1.0, 2.0), [])).RawTarget;

        var expected = new[] { (73d, 50d) };
        CollectionAssert.AreEqual(expected, point!.Spectrum.Select(peak => (peak.Mass, peak.Intensity)).ToArray());
        CollectionAssert.AreEqual(expected, accumulated.Spectrum.Select(peak => (peak.Mass, peak.Intensity)).ToArray());
    }

    [TestMethod]
    public async Task GcmsExploratorySpectraUseOnlyTheSelectedIonPolarity() {
        var positiveTarget = Spectrum(1, 1.0);
        positiveTarget.Spectrum = [new RawPeakElement { Mz = 73, Intensity = 100 }];
        var negativeInterference = Spectrum(2, 1.5);
        negativeInterference.ScanPolarity = ScanPolarity.Negative;
        negativeInterference.Spectrum = [new RawPeakElement { Mz = 73, Intensity = 900 }];
        var positiveBackground = Spectrum(3, 2.0);
        positiveBackground.Spectrum = [new RawPeakElement { Mz = 73, Intensity = 40 }];
        var usecase = GcmsUsecase(AccuracyType.IsNominal, positiveTarget, negativeInterference, positiveBackground);

        var point = await usecase.LoadMs1ScanAtRtAsync(1.5);
        var result = await usecase.AccumulateMs1ResultAsync((0.5, 1.4), [(1.4, 2.5)]);

        Assert.IsNotNull(point, "The query should resolve to a nearby scan with the selected polarity.");
        Assert.AreEqual(1d, point!.ChromXs.RT.Value, "The opposite-polarity scan must be skipped, with the earlier positive scan winning the tie.");
        Assert.AreEqual(100d, point.Spectrum.Single().Intensity);
        Assert.AreEqual(1, result.TargetScanCount);
        Assert.AreEqual(1, result.BackgroundScanCount);
        Assert.AreEqual(100d, result.RawTarget.Spectrum.Single().Intensity);
        Assert.AreEqual(40d, result.Background.Spectrum.Single().Intensity);
        Assert.AreEqual(60d, result.Subtracted.Spectrum.Single().Intensity);
        Assert.AreEqual(1d, result.RawTarget.ChromXs.RT.Value);
    }

    [TestMethod]
    public async Task GcmsPointSpectrumOrdersUnsortedRawMasses() {
        var raw = Spectrum(1, 1.0);
        raw.Spectrum = [
            new RawPeakElement { Mz = 90, Intensity = 30 },
            new RawPeakElement { Mz = 50, Intensity = 10 },
            new RawPeakElement { Mz = 70, Intensity = 20 },
        ];
        var point = await GcmsUsecase(AccuracyType.IsAccurate, raw).LoadMs1ScanAtRtAsync(1.0);

        CollectionAssert.AreEqual(new[] { 50d, 70d, 90d }, point!.Spectrum.Select(peak => peak.Mass).ToArray());
    }

    [TestMethod]
    public async Task DefaultAccuracyAveragesNullSpectrumScansAsZeroWithoutThrowing() {
        var nullScan = Spectrum(1, 1.0);
        nullScan.Spectrum = null!;
        var populatedScan = Spectrum(2, 2.0);
        populatedScan.Spectrum = [new RawPeakElement { Mz = 73, Intensity = 100 }];
        var usecase = new AccumulateSpectraUsecase(new TestDataProvider(nullScan, populatedScan),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);

        var result = await usecase.AccumulateMs1ResultAsync((0.5, 2.5), []);

        Assert.AreEqual(2, result.TargetScanCount);
        Assert.AreEqual(50d, result.RawTarget.Spectrum.Single().Intensity,
            "A scan with no spectrum contributes zero to the average.");
    }

    [TestMethod]
    public async Task LegacyMs1AccumulationAveragesNullSpectrumScansAsZero() {
        var nullScan = Spectrum(1, 1.0);
        nullScan.Spectrum = null!;
        var populatedScan = Spectrum(2, 2.0);
        populatedScan.Spectrum = [new RawPeakElement { Mz = 73, Intensity = 100 }];
        var parameter = new PeakPickBaseParameter { CentroidMs1Tolerance = .5f, CentroidMs2Tolerance = .5f };
        var usecase = new AccumulateSpectraUsecase(new TestDataProvider(nullScan, populatedScan),
            parameter, IonMode.Positive, AcquisitionType.DDA);

        var result = await usecase.AccumulateMs1Async((0.5, 2.5), []);

        Assert.AreEqual(50d, result.Spectrum.Single().Intensity,
            "A scan with no spectrum contributes zero to the average.");
    }

    [TestMethod]
    public async Task GcmsNullSpectraAreHandledWithoutNullReference() {
        var nullScan = new RawSpectrum {
            Index = 0, ScanNumber = 1, ScanStartTime = 1.0, MsLevel = 1, ScanPolarity = ScanPolarity.Positive,
            Spectrum = null!,
        };
        var parameter = new PeakPickBaseParameter { CentroidMs1Tolerance = 0.01f, SmoothingLevel = 0 };
        foreach (var dataType in new[] { MSDataType.Centroid, MSDataType.Profile }) {
            var usecase = new AccumulateSpectraUsecase(new TestDataProvider(nullScan), parameter,
                IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsAccurate, dataType);
            var point = await usecase.LoadMs1ScanAtRtAsync(1.0);
            var result = await usecase.AccumulateMs1ResultAsync((0.5, 1.5), []);
            Assert.AreEqual(0, point!.Spectrum.Count);
            Assert.AreEqual(0, result.RawTarget.Spectrum.Count);

            var nullTarget = new MSScanProperty { ChromXs = new(new RetentionTime(1, ChromXUnit.Min)), Spectrum = null! };
            var nullBackground = new MSScanProperty { Spectrum = null! };
            Assert.AreEqual(0, usecase.SubtractMs1Spectra(nullTarget, nullBackground).Spectrum.Count);
            var maxResult = usecase.SubtractMs1SpectraUsingMaximum(nullTarget, [nullBackground]);
            Assert.AreEqual(0, maxResult.Background.Spectrum.Count);
            Assert.AreEqual(0, maxResult.Subtracted.Spectrum.Count);
        }

        using var cache = new CompMs.App.Msdial.Model.Gcms.GcmsTicDataCache(new StaticFactory([nullScan]));
        var source = new CompMs.App.Msdial.Model.Gcms.GcmsTicFileSource(
            cache,
            new CompMs.MsdialCore.DataObj.AnalysisFileBean { AnalysisFileName = "NullScan" },
            new CompMs.MsdialCore.DataObj.ChromatogramRange(0, 2, ChromXType.RT, ChromXUnit.Min),
            parameter,
            IonMode.Positive);
        var prepared = await source.PrepareAsync([new CompMs.MsdialCore.DataObj.PeakFeatureSearchValue { Mass = 50, MassTolerance = 0.5 }], 0, 0, default);
        source.CommitPrepared(prepared);
        Assert.AreEqual(0d, source.TicLoader.LoadChromatogram().ChromatogramPeaks.Single().Intensity);
        Assert.AreEqual(0d, source.BpcLoader.LoadChromatogram().ChromatogramPeaks.Single().Intensity);
        Assert.AreEqual(0d, source.EicLoader.LoadChromatogram((50, 0.5)).ChromatogramPeaks.Single().Intensity);
    }

    [TestMethod]
    public void GcmsNominalMaximumBackgroundUsesLargestPerIonAndDoesNotDoubleSubtract() {
        var target = new[] { new SpectrumPeak(43, 1000), new SpectrumPeak(57, 1000), new SpectrumPeak(71, 1000), new SpectrumPeak(91, 1000) };
        IReadOnlyList<SpectrumPeak>[] backgrounds = [
            [new SpectrumPeak(43, 100), new SpectrumPeak(57, 300)],
            [new SpectrumPeak(43, 100), new SpectrumPeak(57, 100), new SpectrumPeak(71, 400)],
        ];

        var result = GcmsSpectrumMath.SubtractMaximum(target, backgrounds, AccuracyType.IsNominal, 0.5);

        CollectionAssert.AreEqual(new[] { 100d, 300d, 400d }, result.Background.Select(peak => peak.Intensity).ToArray());
        CollectionAssert.AreEqual(new[] { 900d, 700d, 600d, 1000d }, result.Subtracted.Select(peak => peak.Intensity).ToArray());
    }

    [TestMethod]
    public void GcmsAccurateMaximumBackgroundMatchesEachSpectrumAgainstOriginalTarget() {
        var target = new[] { new SpectrumPeak(100, 1000), new SpectrumPeak(100.25, 1000), new SpectrumPeak(101, 1000) };
        IReadOnlyList<SpectrumPeak>[] backgrounds = [
            [new SpectrumPeak(100.0625, 100), new SpectrumPeak(100.25, 300)],
            [new SpectrumPeak(100.0625, 100), new SpectrumPeak(100.25, 100), new SpectrumPeak(101.125, 400)],
        ];

        var forward = GcmsSpectrumMath.SubtractMaximum(target, backgrounds, AccuracyType.IsAccurate, .125);
        var reversed = GcmsSpectrumMath.SubtractMaximum(target, backgrounds.Reverse(), AccuracyType.IsAccurate, .125);

        CollectionAssert.AreEqual(new[] { 100d, 300d, 400d }, forward.Background.Select(peak => peak.Intensity).ToArray());
        CollectionAssert.AreEqual(new[] { 900d, 700d, 600d }, forward.Subtracted.Select(peak => peak.Intensity).ToArray());
        CollectionAssert.AreEqual(forward.Background.Select(peak => peak.Intensity).ToArray(), reversed.Background.Select(peak => peak.Intensity).ToArray());
        CollectionAssert.AreEqual(forward.Subtracted.Select(peak => peak.Intensity).ToArray(), reversed.Subtracted.Select(peak => peak.Intensity).ToArray());
    }

    [TestMethod]
    public void GcmsMaximumBackgroundRetainsUnmatchedBackgroundPeaksAndHandlesEmptyBackgrounds() {
        var target = new[] { new SpectrumPeak(100.001, 40), new SpectrumPeak(100.002, 50) };
        IReadOnlyList<SpectrumPeak>[] backgrounds = [
            [new SpectrumPeak(100.002, 30), new SpectrumPeak(207.032, 500)],
            [new SpectrumPeak(207.033, 300)],
        ];

        var result = GcmsSpectrumMath.SubtractMaximum(target, backgrounds, AccuracyType.IsAccurate, 0.01);
        CollectionAssert.AreEqual(new[] { (100.001, 40d), (100.002, 20d) },
            result.Subtracted.Select(peak => (peak.Mass, peak.Intensity)).ToArray());
        Assert.IsTrue(result.Background.Any(peak => Math.Abs(peak.Mass - 100.002) < 1e-8 && peak.Intensity == 30d));
        Assert.IsTrue(result.Background.Any(peak => Math.Abs(peak.Mass - 207.032) < 0.01 && peak.Intensity == 500d),
            "Background view must preserve background-only ions such as column bleed peaks.");

        var emptyResult = GcmsSpectrumMath.SubtractMaximum(target, [Array.Empty<SpectrumPeak>()], AccuracyType.IsAccurate, 0.01);
        Assert.AreEqual(0, emptyResult.Background.Count);
        CollectionAssert.AreEqual(new[] { (100.001, 40d), (100.002, 50d) },
            emptyResult.Subtracted.Select(peak => (peak.Mass, peak.Intensity)).ToArray());
    }

    [TestMethod]
    public async Task GcmsProfilePointAndAverageUseTheExistingCentroidingContract() {
        var raw = Spectrum(1, 1);
        raw.Spectrum = Enumerable.Range(0, 61).Select(i => new RawPeakElement {
            Mz = 72 + i * .05,
            Intensity = Math.Max(0, 100 - Math.Min(Math.Abs(i - 10), Math.Abs(i - 40)) * 25),
        }).ToArray();
        var expected = DataAccess.GetCentroidMassSpectra(raw, MSDataType.Profile, 0, float.MinValue, float.MaxValue);
        Assert.IsTrue(expected.Count < raw.Spectrum.Length);
        var usecase = new AccumulateSpectraUsecase(new TestDataProvider(raw), new PeakPickBaseParameter { CentroidMs1Tolerance = .01f },
            IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsAccurate, MSDataType.Profile);
        var point = await usecase.LoadMs1ScanAtRtAsync(1);
        var average = await usecase.AccumulateMs1ResultAsync((1, 2), []);
        CollectionAssert.AreEqual(expected.Select(p => p.Mass).ToArray(), point!.Spectrum.Select(p => p.Mass).ToArray());
        CollectionAssert.AreEqual(expected.Select(p => p.Intensity).ToArray(), average.RawTarget.Spectrum.Select(p => p.Intensity).ToArray());
        Assert.AreEqual(61, raw.Spectrum.Length);
    }

    [TestMethod]
    public async Task GcmsProfileCentroidingAppliesAmplitudeRelativeCutoffsAndMassRange() {
        static double Peak(double mz, double center, double height) =>
            Math.Max(0d, height * (1d - Math.Abs(mz - center) / 0.25d));

        var raw = Spectrum(1, 1);
        raw.Spectrum = Enumerable.Range(0, 2201).Select(i => {
            var mz = 50d + i * 0.05d;
            var intensity = Peak(mz, 70d, 1000d)
                + Peak(mz, 100d, 200d)
                + Peak(mz, 130d, 20d)
                + Peak(mz, 155d, 1000d);
            return new RawPeakElement { Mz = mz, Intensity = intensity };
        }).ToArray();
        var parameter = new PeakPickBaseParameter {
            CentroidMs1Tolerance = .01f,
            MassRangeBegin = 60f,
            MassRangeEnd = 150f,
        };

        var absExpected = DataAccess.GetCentroidMassSpectra(raw, MSDataType.Profile, 50f, 60f, 150f);
        var absUsecase = new AccumulateSpectraUsecase(new TestDataProvider(raw), parameter,
            IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsAccurate, MSDataType.Profile,
            profileAmplitudeCutoff: 50f);
        var absPoint = await absUsecase.LoadMs1ScanAtRtAsync(1);
        CollectionAssert.AreEqual(absExpected.Select(p => p.Mass).ToArray(), absPoint!.Spectrum.Select(p => p.Mass).ToArray());
        Assert.IsTrue(absPoint.Spectrum.All(p => p.Mass >= 60d && p.Mass <= 150d && p.Intensity >= 50d),
            "Absolute cutoff and mass range must filter profile ripples and out-of-range peaks.");
        Assert.IsTrue(absPoint.Spectrum.Any(p => Math.Abs(p.Mass - 70d) < 0.1d));
        Assert.IsTrue(absPoint.Spectrum.Any(p => Math.Abs(p.Mass - 100d) < 0.1d));
        Assert.IsFalse(absPoint.Spectrum.Any(p => Math.Abs(p.Mass - 130d) < 0.1d));
        Assert.IsFalse(absPoint.Spectrum.Any(p => Math.Abs(p.Mass - 155d) < 0.1d));

        var relUsecase = new AccumulateSpectraUsecase(new TestDataProvider(raw), parameter,
            IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsAccurate, MSDataType.Profile,
            profileAmplitudeCutoff: 10f, profileRelativeAmplitudeCutoff: 0.5f);
        var relPoint = await relUsecase.LoadMs1ScanAtRtAsync(1);
        Assert.IsTrue(relPoint!.Spectrum.Any(p => Math.Abs(p.Mass - 70d) < 0.1d));
        Assert.IsFalse(relPoint.Spectrum.Any(p => Math.Abs(p.Mass - 100d) < 0.1d),
            "Relative cutoff must suppress peaks below top * relativeCutoff.");
        Assert.IsFalse(relPoint.Spectrum.Any(p => Math.Abs(p.Mass - 130d) < 0.1d));

        var noise = Spectrum(2, 1);
        noise.Spectrum = Enumerable.Range(0, 200).Select(i => new RawPeakElement {
            Mz = 70d + i * 0.05d,
            Intensity = i % 5 == 0 ? 10d : 2d,
        }).ToArray();
        var noiseUsecase = new AccumulateSpectraUsecase(new TestDataProvider(noise), parameter,
            IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsAccurate, MSDataType.Profile,
            profileAmplitudeCutoff: 50f);
        var noisePoint = await noiseUsecase.LoadMs1ScanAtRtAsync(1);
        Assert.AreEqual(0, noisePoint!.Spectrum.Count,
            "A noise-only profile scan below cutoff must not leak raw profile points.");
    }

    [TestMethod]
    public async Task GcmsProfileCentroidingPreventsSpikeLeakageAndUsesInRangeRelativeCutoff() {
        var parameter = new PeakPickBaseParameter {
            CentroidMs1Tolerance = .01f,
            MassRangeBegin = 60f,
            MassRangeEnd = 150f,
        };

        // A single narrow raw spike above cutoff drops below cutoff after LWMA smoothing and must yield 0 peaks, not raw points.
        var spike = Spectrum(1, 1);
        spike.Spectrum = Enumerable.Range(0, 100).Select(i => new RawPeakElement {
            Mz = 80d + i * 0.05d,
            Intensity = i == 50 ? 60d : 0d,
        }).ToArray();
        var spikeUsecase = new AccumulateSpectraUsecase(new TestDataProvider(spike), parameter,
            IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsAccurate, MSDataType.Profile,
            profileAmplitudeCutoff: 50f);
        var spikePoint = await spikeUsecase.LoadMs1ScanAtRtAsync(1);
        Assert.AreEqual(0, spikePoint!.Spectrum.Count,
            "A smoothed-below-cutoff raw spike must not leak raw profile points.");

        // An intense peak outside [MassRangeBegin, MassRangeEnd] must not inflate relative cutoff for in-range peaks.
        static double Peak(double mz, double center, double height) =>
            Math.Max(0d, height * (1d - Math.Abs(mz - center) / 0.25d));
        var outOfRange = Spectrum(2, 1);
        outOfRange.Spectrum = Enumerable.Range(0, 2601).Select(i => {
            var mz = 50d + i * 0.05d;
            // Include two in-range peaks because CentroidByLocalMaximumMethod drops the final local maximum.
            var intensity = Peak(mz, 55d, 10000d) + Peak(mz, 90d, 100d) + Peak(mz, 120d, 80d);
            return new RawPeakElement { Mz = mz, Intensity = intensity };
        }).ToArray();
        var relUsecase = new AccumulateSpectraUsecase(new TestDataProvider(outOfRange), parameter,
            IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsAccurate, MSDataType.Profile,
            profileRelativeAmplitudeCutoff: 0.5f);
        var relPoint = await relUsecase.LoadMs1ScanAtRtAsync(1);
        Assert.IsTrue(relPoint!.Spectrum.Any(p => Math.Abs(p.Mass - 90d) < 0.1d),
            "Out-of-range peaks must not suppress valid in-range peaks via RelativeAmplitudeCutoff.");
        Assert.IsTrue(relPoint.Spectrum.All(p => p.Mass >= 60d && p.Mass <= 150d));
    }

    [TestMethod]
    public async Task GcmsProfileHighResStressDoesNotLeakRawProfilePoints() {
        const int scanCount = 50;
        const int pointsPerScan = 10000;
        const double mzStep = 0.04;
        var basePeaks = new RawPeakElement[pointsPerScan];
        double[] centers = [73.043, 147.066, 207.032, 281.051, 355.070];
        for (var i = 0; i < pointsPerScan; i++) {
            var mz = 50d + i * mzStep;
            var intensity = 0d;
            for (var c = 0; c < centers.Length; c++) {
                var d = Math.Abs(mz - centers[c]);
                if (d < 0.16) intensity += 1000d * (1d - d / 0.16);
            }
            basePeaks[i] = new RawPeakElement { Mz = mz, Intensity = intensity };
        }
        var scans = Enumerable.Range(0, scanCount).Select(s => new RawSpectrum {
            Index = s, ScanNumber = s + 1, ScanStartTime = s * 0.1, MsLevel = 1,
            ScanPolarity = ScanPolarity.Positive, Spectrum = basePeaks,
        }).ToArray();
        var parameter = new PeakPickBaseParameter {
            CentroidMs1Tolerance = 0.01f, SmoothingLevel = 0, MassRangeBegin = 50f, MassRangeEnd = 450f,
        };
        var file = new CompMs.MsdialCore.DataObj.AnalysisFileBean { AnalysisFileName = "ProfileStress" };
        var range = new CompMs.MsdialCore.DataObj.ChromatogramRange(0d, 10d, ChromXType.RT, ChromXUnit.Min);
        var ions = Enumerable.Range(0, 10).Select(i => new CompMs.MsdialCore.DataObj.PeakFeatureSearchValue {
            Mass = centers[i % centers.Length] + (i / centers.Length) * 0.5, MassTolerance = 0.01,
        }).ToArray();

        var usecase = new AccumulateSpectraUsecase(new TestDataProvider(scans), parameter,
            IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsAccurate, MSDataType.Profile,
            profileAmplitudeCutoff: 50f);
        var result = await usecase.AccumulateMs1ResultAsync((0d, 4d), [(4d, 5d)]);

        using var cache = new CompMs.App.Msdial.Model.Gcms.GcmsTicDataCache(new StaticFactory(scans));
        var source = new CompMs.App.Msdial.Model.Gcms.GcmsTicFileSource(cache, file, range, parameter, IonMode.Positive);
        var prepared = await source.PrepareAsync(ions, 0d, 0d, default);
        source.CommitPrepared(prepared);
        Assert.IsTrue(result.RawTarget.Spectrum.Count > 0 && result.RawTarget.Spectrum.Count < 20,
            $"Expected only centroided peaks without raw profile leakage, got {result.RawTarget.Spectrum.Count}.");
        Assert.AreEqual(scanCount, source.TicLoader.LoadChromatogram().ChromatogramPeaks.Count);
        Assert.AreEqual(scanCount, source.EicLoader.LoadChromatogram((centers[0], 0.01)).ChromatogramPeaks.Count);
    }

    private sealed class StaticFactory(RawSpectrum[] scans) : CompMs.MsdialCore.Algorithm.IDataProviderFactory<CompMs.MsdialCore.DataObj.AnalysisFileBean>
    {
        public CompMs.MsdialCore.Algorithm.IDataProvider Create(CompMs.MsdialCore.DataObj.AnalysisFileBean source) => new TestDataProvider(scans);
    }

    [TestMethod]
    public async Task GcmsAccurateClustersCannotChainBeyondTheConfiguredTolerance() {
        var first = Spectrum(1, 1);
        first.Spectrum = [new() { Mz = 100, Intensity = 20 }];
        var second = Spectrum(2, 2);
        second.Spectrum = [new() { Mz = 100.1, Intensity = 100 }, new() { Mz = 100.2, Intensity = 60 }];
        var result = await GcmsUsecase(AccuracyType.IsAccurate, first, second).AccumulateMs1ResultAsync((1, 3), []);
        CollectionAssert.AreEqual(new[] { 100.1, 100.2 }, result.RawTarget.Spectrum.Select(peak => peak.Mass).ToArray());
        CollectionAssert.AreEqual(new[] { 60d, 30d }, result.RawTarget.Spectrum.Select(peak => peak.Intensity).ToArray());
    }

    [TestMethod]
    public async Task GcmsMassAlignmentDoesNotChangeTheLegacyExtractionContract() {
        var target = Spectrum(100, 2);
        target.Spectrum = [new() { Mz = 73, Intensity = 100 }];
        var background = Spectrum(20, 1);
        background.Spectrum = [new() { Mz = 72.99, Intensity = 20 }];
        var legacy = new AccumulateSpectraUsecase(new TestDataProvider(target, background),
            new PeakPickBaseParameter { CentroidMs1Tolerance = .5f }, IonMode.Positive, AcquisitionType.DDA);
        var result = await legacy.AccumulateMs1ResultAsync((2, 3), [(1, 2)]);
        Assert.AreEqual(100d, result.Subtracted.Spectrum.Single().Intensity,
            "Legacy callers keep their existing binning contract; only explicit GC callers opt into the new alignment.");
    }

    [TestMethod]
    public async Task CancelledPointAcquisitionDoesNotReadTheProvider() {
        var provider = new TestDataProvider(Spectrum(1, 1));
        var usecase = new AccumulateSpectraUsecase(provider, new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => usecase.LoadMs1ScanAtRtAsync(1, cancellation.Token));
        Assert.AreEqual(0, provider.Ms1Loads);
    }

    private static AccumulateSpectraUsecase GcmsUsecase(AccuracyType accuracy, params RawSpectrum[] spectra) => new(
        new TestDataProvider(spectra), new PeakPickBaseParameter { CentroidMs1Tolerance = .125f },
        IonMode.Positive, AcquisitionType.DDA, accuracy);
}
