using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm.Tests;

[TestClass]
public class PeakSpottingCoreTests
{
    // Nominal-mass MS1 data whose observed range is 100-600, with one chromatographic peak at
    // m/z 300 and one at m/z 600, the very end of the range.
    private const double LastSliceMz = 600d;
    private static readonly TimeSpan DetectionTimeout = TimeSpan.FromSeconds(5);

    [TestMethod]
    public void GetMassSlices_NominalMass_IncludesBothEndsOfTheMs1Range() {
        var parameter = CreateNominalParameter();
        var core = new PeakSpottingCore(parameter);

        var (targetMasses, massStep) = core.GetMassSlices(new FakeProvider(CreateSpectra()));

        Assert.AreEqual(1f, massStep);
        Assert.AreEqual(100d, targetMasses.First());
        Assert.AreEqual(LastSliceMz, targetMasses.Last());
        Assert.AreEqual(501, targetMasses.Count);
    }

    [DataTestMethod]
    [DataRow(2)]
    [DataRow(4)]
    public void Execute3DFeatureDetection_SingleThread_GivesTheMultiThreadPeakList(int numThreads) {
        var parameter = CreateNominalParameter();
        var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA, };
        var range = new ChromatogramRange(0d, 100d, ChromXType.RT, ChromXUnit.Min);

        var single = new PeakSpottingCore(parameter).Execute3DFeatureDetection(file, new FakeProvider(CreateSpectra()), 1, CancellationToken.None, null, range);
        var multi = new PeakSpottingCore(parameter).Execute3DFeatureDetection(file, new FakeProvider(CreateSpectra()), numThreads, CancellationToken.None, null, range);

        // The single-thread path used to stop before the last mass slice and so lost the m/z 600 peak.
        Assert.IsTrue(single.Any(f => Math.Abs(f.PeakFeature.Mass - LastSliceMz) < 0.5), "The peak in the last mass slice was not detected with one thread.");
        Assert.IsTrue(single.Any(f => Math.Abs(f.PeakFeature.Mass - 300d) < 0.5));
        Assert.AreEqual(multi.Count, single.Count);
        for (int i = 0; i < single.Count; i++) {
            Assert.AreEqual(multi[i].PeakFeature.Mass, single[i].PeakFeature.Mass);
            Assert.AreEqual(multi[i].PeakFeature.ChromXsTop.Value, single[i].PeakFeature.ChromXsTop.Value);
            Assert.AreEqual(multi[i].PeakFeature.ChromXsLeft.Value, single[i].PeakFeature.ChromXsLeft.Value);
            Assert.AreEqual(multi[i].PeakFeature.ChromXsRight.Value, single[i].PeakFeature.ChromXsRight.Value);
            Assert.AreEqual(multi[i].PeakFeature.PeakHeightTop, single[i].PeakFeature.PeakHeightTop);
            Assert.AreEqual(multi[i].PeakFeature.PeakAreaAboveZero, single[i].PeakFeature.PeakAreaAboveZero);
            Assert.AreEqual(multi[i].MS1RawSpectrumIdTop, single[i].MS1RawSpectrumIdTop);
            Assert.AreEqual(multi[i].PeakID, single[i].PeakID);
        }
    }

    [DataTestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public async Task Execute3DFeatureDetection_CanceledDuringSpotting_ThrowsCallerCancellation(int numThreads) {
        var core = new PeakSpottingCore(CreateNominalParameter());
        var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA, };
        var provider = new FakeProvider(CreateSpectra());
        var range = new ChromatogramRange(0d, 100d, ChromXType.RT, ChromXUnit.Min);
        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        int reports = 0;
        // Cancel after the first slice with 500 more slices and only eight queue slots in the two-thread case.
        var reporter = new ReportProgress(new CallbackProgress(() => {
            reports++;
            cts.Cancel();
        }), 0d, 100d);

        var detection = Task.Run(() => core.Execute3DFeatureDetection(file, provider, numThreads, token, reporter, range));
        var exception = await Assert.ThrowsExceptionAsync<OperationCanceledException>(() => detection.WaitAsync(DetectionTimeout));

        Assert.AreEqual(token, exception.CancellationToken);
        Assert.AreEqual(1, reports);
    }

    [TestMethod]
    public async Task Execute3DFeatureDetection_ProducerFails_PropagatesFailure() {
        var core = new PeakSpottingCore(CreateNominalParameter());
        var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA, };
        var provider = new FakeProvider(CreateSpectra());
        // The producer rejects this axis when it tries to extract the chromatograms.
        var range = new ChromatogramRange(0d, 100d, ChromXType.Mz, ChromXUnit.Mz);

        var detection = Task.Run(() => core.Execute3DFeatureDetection(file, provider, 2, CancellationToken.None, null, range));
        var exception = await Assert.ThrowsExceptionAsync<AggregateException>(() => detection.WaitAsync(DetectionTimeout));

        Assert.IsTrue(exception.InnerExceptions.Any(error => error is ArgumentException));
    }

    [TestMethod]
    public async Task Execute3DFeatureDetection_ConsumerFails_PropagatesFailure() {
        var core = new PeakSpottingCore(CreateNominalParameter());
        var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA, };
        var provider = new FakeProvider(CreateSpectra());
        var range = new ChromatogramRange(0d, 100d, ChromXType.RT, ChromXUnit.Min);
        var failure = new InvalidOperationException("Progress reporting failed.");
        var reporter = new ReportProgress(new CallbackProgress(() => throw failure), 0d, 100d);

        var detection = Task.Run(() => core.Execute3DFeatureDetection(file, provider, 2, CancellationToken.None, reporter, range));
        var exception = await Assert.ThrowsExceptionAsync<AggregateException>(() => detection.WaitAsync(DetectionTimeout));

        CollectionAssert.Contains(exception.InnerExceptions, failure);
    }

    [DataTestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void Execute3DFeatureDetectionTargetMode_Canceled_ThrowsCallerCancellation(int numThreads) {
        var parameter = CreateNominalParameter();
        parameter.CompoundListInTargetMode = [new MoleculeMsReference { PrecursorMz = 300d }];
        var core = new PeakSpottingCore(parameter);
        var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA, };
        var provider = new FakeProvider(CreateSpectra());
        var range = new ChromatogramRange(0d, 100d, ChromXType.RT, ChromXUnit.Min);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var exception = Assert.ThrowsException<OperationCanceledException>(
            () => core.Execute3DFeatureDetectionTargetMode(file, provider, numThreads, cts.Token, range));

        Assert.AreEqual(cts.Token, exception.CancellationToken);
    }

    [TestMethod]
    public void FinalizeAndCleanupMethods_Canceled_ThrowsCallerCancellation() {
        var core = new PeakSpottingCore(CreateNominalParameter());
        var provider = new FakeProvider(CreateSpectra());
        var feature = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature
        {
            Mass = 300d,
            ChromXsLeft = new ChromXs(2.9),
            ChromXsTop = new ChromXs(3.0),
            ChromXsRight = new ChromXs(3.1),
        });
        var featureList = new List<ChromatogramPeakFeature> { feature };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var finalizeEx = Assert.ThrowsException<OperationCanceledException>(
            () => core.FinalizePeakSpottingResult([featureList], 1f, provider, AcquisitionType.DDA, token: cts.Token));
        var combineEx = Assert.ThrowsException<OperationCanceledException>(
            () => core.GetCombinedChromPeakFeatures([featureList], provider, AcquisitionType.DDA, token: cts.Token));
        var recalcEx = Assert.ThrowsException<OperationCanceledException>(
            () => core.GetRecalculatedChromPeakFeaturesByMs1MsTolerance(featureList, provider, AcquisitionType.DDA, cts.Token));
        var cleanupEx = Assert.ThrowsException<OperationCanceledException>(
            () => core.GetFurtherCleanupedChromPeakFeatures(featureList, cts.Token));

        Assert.AreEqual(cts.Token, finalizeEx.CancellationToken);
        Assert.AreEqual(cts.Token, combineEx.CancellationToken);
        Assert.AreEqual(cts.Token, recalcEx.CancellationToken);
        Assert.AreEqual(cts.Token, cleanupEx.CancellationToken);
    }

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void GetRecalculatedChromPeakFeaturesByMs1MsTolerance_DropsPeakWhenRecalculatedChromatogramIsTooShort(int scanCount) {
        var spectra = new List<RawSpectrum>();
        for (int i = 0; i < scanCount; i++) {
            spectra.Add(new RawSpectrum
            {
                Index = i,
                ScanStartTime = 1d + i * 0.01,
                MsLevel = 1,
                ScanPolarity = ScanPolarity.Positive,
                Spectrum = [new RawPeakElement { Mz = 100d, Intensity = 1000d, }],
            });
        }
        var parameter = new ParameterBase { IonMode = IonMode.Positive, };
        var feature = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature
        {
            Mass = 100d,
            ChromXsLeft = new ChromXs(0.99),
            ChromXsTop = new ChromXs(1.0),
            ChromXsRight = new ChromXs(1.01),
        });

        var core = new PeakSpottingCore(parameter);
        var actual = core.GetRecalculatedChromPeakFeaturesByMs1MsTolerance([feature], new FakeProvider(spectra), AcquisitionType.SWATH);

        Assert.AreEqual(0, actual.Count);
    }

    private static ParameterBase CreateNominalParameter() {
        return new ParameterBase
        {
            IonMode = IonMode.Positive,
            AccuracyType = AccuracyType.IsNominal,
            MassSliceWidth = .5f,
            MassRangeBegin = 0f,
            MassRangeEnd = 1000f,
            CentroidMs1Tolerance = .5f,
            MinimumAmplitude = 1000d,
            MinimumDatapoints = 5d,
        };
    }

    private static List<RawSpectrum> CreateSpectra() {
        var spectra = new List<RawSpectrum>();
        for (int i = 0; i < 200; i++) {
            var rt = i * .05d;
            var elements = new[]
            {
                new RawPeakElement { Mz = 100d, Intensity = 10d, },
                new RawPeakElement { Mz = 300d, Intensity = Gaussian(rt, 3d), },
                new RawPeakElement { Mz = LastSliceMz, Intensity = Gaussian(rt, 6d), },
            };
            spectra.Add(new RawSpectrum
            {
                Index = i,
                ScanNumber = i,
                OriginalIndex = i,
                MsLevel = 1,
                ScanPolarity = ScanPolarity.Positive,
                ScanStartTime = rt,
                ScanStartTimeUnit = Units.Minute,
                Spectrum = elements,
                DefaultArrayLength = elements.Length,
                LowestObservedMz = elements.First().Mz,
                HighestObservedMz = elements.Last().Mz,
                BasePeakMz = elements.OrderByDescending(e => e.Intensity).First().Mz,
                BasePeakIntensity = elements.Max(e => e.Intensity),
                TotalIonCurrent = elements.Sum(e => e.Intensity),
            });
        }
        return spectra;
    }

    private static double Gaussian(double rt, double center) {
        const double height = 1e6, sigma = .1d;
        return 10d + height * Math.Exp(-(rt - center) * (rt - center) / (2 * sigma * sigma));
    }

    private sealed class CallbackProgress(Action callback) : IProgress<int>
    {
        public void Report(int value) => callback();
    }

    private sealed class FakeProvider : IDataProvider
    {
        private readonly ReadOnlyCollection<RawSpectrum> _spectra;

        public FakeProvider(List<RawSpectrum> spectra) {
            _spectra = spectra.AsReadOnly();
        }

        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => _spectra;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(_spectra);
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => level == 1 ? _spectra : new List<RawSpectrum>().AsReadOnly();
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(LoadMsNSpectrums(level));
        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _spectra;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(_spectra);
    }
}
