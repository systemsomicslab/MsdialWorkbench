using CompMs.App.Msdial.Model.MsResult;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.RawDataHandler.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MsdialGuiAppTests.Model.MsResult;

[TestClass]
public sealed partial class AccumulateSpectraUsecaseTests
{
    [TestMethod]
    public async Task LoadMs1ScanAtRtAsyncChoosesNearestRealScanAndEarlierScanOnTie() {
        var provider = new TestDataProvider(
            Spectrum(10, 1.0),
            Spectrum(20, 2.0),
            Spectrum(30, 3.0));
        var usecase = new AccumulateSpectraUsecase(provider, new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);

        var tied = await usecase.LoadMs1ScanAtRtAsync(2.5);
        var closest = await usecase.LoadMs1ScanAtRtAsync(2.8);
        var outside = await usecase.LoadMs1ScanAtRtAsync(3.1);

        Assert.AreEqual(20, tied!.ScanID);
        Assert.AreEqual(2.0, tied.ChromXs.RT.Value);
        Assert.AreEqual(30, closest!.ScanID);
        Assert.IsNull(outside);
    }

    [TestMethod]
    public async Task TargetAndBackgroundIntervalsIncludeStartAndExcludeEnd() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(Spectrum(5, 1), Spectrum(10, 2), Spectrum(30, 3), Spectrum(90, 4)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var result = await usecase.AccumulateMs1ResultAsync((2, 4), new[] { (1d, 2d) });

        Assert.AreEqual(2, result.TargetScanCount);
        Assert.AreEqual(1, result.BackgroundScanCount);
        Assert.AreEqual(0, result.ExcludedTargetScanCount, "Adjacent intervals must not share the boundary scan.");
        Assert.AreEqual(20d, result.RawTarget.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(5d, result.Background.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(15d, result.Subtracted.Spectrum.Single().Intensity, 1e-8);
    }

    [TestMethod]
    public async Task EmptyIntervalDoesNotAcquireAPointScan() {
        var usecase = new AccumulateSpectraUsecase(new TestDataProvider(Spectrum(20, 2)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var result = await usecase.AccumulateMs1ResultAsync((2, 2), new[] { (2d, 2d) });

        Assert.AreEqual(0, result.TargetScanCount);
        Assert.AreEqual(0, result.BackgroundScanCount);
        Assert.AreEqual(0, result.RawTarget.Spectrum.Count);
    }

    [TestMethod]
    public async Task BackgroundUsesUniqueScansAndExcludesTargetScans() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(Spectrum(5, 1), Spectrum(10, 2), Spectrum(30, 3)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var average = (await usecase.AccumulateMs1ResultAsync((1.9, 3.1), new (double, double)[0])).Subtracted;
        var subtracted = (await usecase.AccumulateMs1ResultAsync((1.9, 3.1), new[] { (.9, 2.1), (.9, 1.1) })).Subtracted;
        Assert.AreEqual(20d, average.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(15d, subtracted.Spectrum.Single().Intensity, 1e-8);
    }

    [TestMethod]
    public async Task LegacyAccumulateMs1AsyncPreservesUpstreamNonGcContract() {
        var target = Spectrum(100, 2);
        target.Spectrum = [new() { Mz = 73.00, Intensity = 100 }];
        var background = Spectrum(20, 1);
        background.Spectrum = [new() { Mz = 72.99, Intensity = 20 }];
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(background, target),
            new PeakPickBaseParameter { CentroidMs1Tolerance = .5f, CentroidMs2Tolerance = .5f },
            IonMode.Positive, AcquisitionType.DDA, AccuracyType.IsNominal);

        var legacy = await usecase.AccumulateMs1Async((1.9, 2.1), [(.9, 1.1)]);
        var gc = await usecase.AccumulateMs1ResultAsync((1.9, 2.1), [(.9, 1.1)]);

        Assert.AreEqual(100d, legacy.Spectrum.Single().Intensity, 1e-8,
            "AccumulateMs1Async must preserve upstream DataAccess behavior for non-GC callers.");
        Assert.AreEqual(80d, gc.Subtracted.Spectrum.Single().Intensity, 1e-8);
    }

    [TestMethod]
    public async Task ResultKeepsRawUniqueBackgroundAndSubtractedSpectraForComparison() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(Spectrum(4, 1), Spectrum(8, 1.5), Spectrum(20, 2), Spectrum(40, 3)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var result = await usecase.AccumulateMs1ResultAsync((1.9, 3.1), new[] { (.9, 2.1), (1.4, 2.1) });

        Assert.AreEqual(2, result.TargetScanCount);
        Assert.AreEqual(2, result.BackgroundScanCount);
        Assert.AreEqual(1, result.ExcludedTargetScanCount, "Repeated background ranges must report an overlapping target scan only once.");
        Assert.AreEqual(30d, result.RawTarget.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(6d, result.Background.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(24d, result.Subtracted.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(1.25, result.Background.ChromXs.RT.Value, 1e-8);
    }

    [TestMethod]
    public async Task SinglePointTargetCanSubtractBackgroundWithoutIncludingTheTargetScan() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(Spectrum(5, 1), Spectrum(20, 2), Spectrum(30, 3)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var result = await usecase.AccumulateMs1ResultAsync((2, 2), new[] { (.9, 2.1), (.9, 1.1) }, targetScanNumber: 20);

        Assert.AreEqual(1, result.TargetScanCount);
        Assert.AreEqual(1, result.BackgroundScanCount);
        Assert.AreEqual(20, result.RawTarget.ScanID);
        Assert.AreEqual(2d, result.Subtracted.ChromXs.RT.Value, 1e-8);
        Assert.AreEqual(20d, result.RawTarget.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(5d, result.Background.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(15d, result.Subtracted.Spectrum.Single().Intensity, 1e-8);
    }

    [TestMethod]
    public async Task BackgroundContainingOnlyTheTargetLeavesRawTargetUnchanged() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(Spectrum(20, 2)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var result = await usecase.AccumulateMs1ResultAsync((2, 2), new[] { (1.9, 2.1) }, targetScanNumber: 20);

        Assert.AreEqual(0, result.BackgroundScanCount);
        Assert.AreEqual(1, result.ExcludedTargetScanCount);
        Assert.AreEqual(0, result.Background.Spectrum.Count);
        Assert.AreEqual(20d, result.Subtracted.Spectrum.Single().Intensity, 1e-8);
    }

    [TestMethod]
    public async Task PointSelectionsUseScanIdentityAndDeduplicateBackgroundScans() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(Spectrum(5, 1), Spectrum(20, 2), Spectrum(21, 2)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var result = await usecase.AccumulateMs1ResultAsync((2, 2), new[] { (1d, 1d) },
            targetScanNumber: 20, backgroundScanNumbers: new[] { 5, 5, 20 });

        Assert.AreEqual(1, result.TargetScanCount);
        Assert.AreEqual(20, result.RawTarget.ScanID);
        Assert.AreEqual(1, result.BackgroundScanCount);
        Assert.AreEqual(1, result.ExcludedTargetScanCount);
        Assert.AreEqual(15d, result.Subtracted.Spectrum.Single().Intensity, 1e-8);
    }

    [TestMethod]
    public async Task BackgroundLargerThanTargetProducesNoNegativePeak() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(Spectrum(40, 1), Spectrum(10, 2)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var result = await usecase.AccumulateMs1ResultAsync((1.9, 2.1), new[] { (.9, 1.1) });
        Assert.AreEqual(0, result.Subtracted.Spectrum.Count);
        Assert.AreEqual(10d, result.RawTarget.Spectrum.Single().Intensity, 1e-8);
        Assert.AreEqual(40d, result.Background.Spectrum.Single().Intensity, 1e-8);
    }

    [TestMethod]
    public async Task AccumulateMs1ResultAsync_SelectsApexScanRetentionTimeForAsymmetricRange() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(
                Spectrum(10, 1.0),
                Spectrum(100, 1.2),
                Spectrum(20, 1.6),
                Spectrum(15, 2.0)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);
        var result = await usecase.AccumulateMs1ResultAsync((1.0, 2.2), new (double, double)[0]);

        Assert.AreEqual(1.2, result.RawTarget.ChromXs.RT.Value, 1e-8);
        Assert.AreEqual(1.2, result.Subtracted.ChromXs.RT.Value, 1e-8);

        var flat = await usecase.AccumulateMs1ResultAsync((5.0, 6.0), new (double, double)[0]);
        Assert.AreEqual(5.5, flat.RawTarget.ChromXs.RT.Value, 1e-8);
    }

    [TestMethod]
    public async Task AccumulateMs1RangeExcludingAsyncExcludesSpecifiedScansForRangeAndSingleScan() {
        var usecase = new AccumulateSpectraUsecase(
            new TestDataProvider(Spectrum(10, 1.0), Spectrum(20, 1.5), Spectrum(30, 2.0)),
            new PeakPickBaseParameter(), IonMode.Positive, AcquisitionType.DDA);

        var rangeResult = await usecase.AccumulateMs1RangeExcludingAsync((0.9, 2.1), singleScanNumber: null, [20]);
        Assert.AreEqual(2, rangeResult.ScanCount);
        Assert.AreEqual(1, rangeResult.ExcludedCount);
        Assert.AreEqual(20d, rangeResult.Spectrum.Spectrum.Single().Intensity, 1e-8);

        var singleResult = await usecase.AccumulateMs1RangeExcludingAsync((1.5, 1.5), singleScanNumber: 20, [20]);
        Assert.AreEqual(0, singleResult.ScanCount);
        Assert.AreEqual(1, singleResult.ExcludedCount);
        Assert.AreEqual(0, singleResult.Spectrum.Spectrum.Count);
    }

    private static RawSpectrum Spectrum(int scanNumber, double rt) => new() {
        ScanNumber = scanNumber,
        ScanStartTime = rt,
        MsLevel = 1,
        ScanPolarity = ScanPolarity.Positive,
        Spectrum = [new RawPeakElement { Mz = 50d, Intensity = scanNumber }],
    };

    private sealed class TestDataProvider(params RawSpectrum[] spectra) : IDataProvider {
        public int Ms1Loads { get; private set; }
        private readonly ReadOnlyCollection<RawSpectrum> _all = new(spectra.ToList());
        private readonly ReadOnlyCollection<RawSpectrum> _ms1 = new(spectra.Where(s => s.MsLevel == 1).ToList());

        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _all;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => _ms1;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => new(_all.Where(s => s.MsLevel == level).ToList());
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(_all);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) {
            Ms1Loads++;
            return Task.FromResult(_ms1);
        }
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(LoadMsNSpectrums(level));
    }
}
