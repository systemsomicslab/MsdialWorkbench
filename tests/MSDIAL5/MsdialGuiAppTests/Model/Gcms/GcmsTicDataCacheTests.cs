using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Gcms;
using CompMs.App.Msdial.Model.Search;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialGcMsApi.Algorithm;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MsdialGuiAppTests.Model.Gcms;

[TestClass]
public sealed class GcmsTicDataCacheTests
{
    [DataTestMethod]
    [DataRow(SmoothingMethod.LinearWeightedMovingAverage, 2)]
    [DataRow(SmoothingMethod.SimpleMovingAverage, 2)]
    [DataRow(SmoothingMethod.SavitzkyGolayFilter, 2)]
    [DataRow(SmoothingMethod.BinomialFilter, 2)]
    public async Task GcmsTicFileSourceSmoothingMatchesChromatogramSmoothing(SmoothingMethod method, int level) {
        var spectra = Enumerable.Range(0, 11).Select(i => new RawSpectrum {
            Index = i, ScanNumber = i, ScanStartTime = i * 0.5, MsLevel = 1, ScanPolarity = ScanPolarity.Positive,
            Spectrum = [new RawPeakElement { Mz = 50, Intensity = 100 * Math.Exp(-Math.Pow((i - 5) / 2d, 2)) }],
        }).ToArray();
        var parameter = new PeakPickBaseParameter { SmoothingMethod = method, SmoothingLevel = level };
        var range = new ChromatogramRange(0, 10, ChromXType.RT, ChromXUnit.Min);
        using var cache = new GcmsTicDataCache(new StaticSpectraFactory(spectra));
        var source = new GcmsTicFileSource(cache, new AnalysisFileBean(), range, parameter, IonMode.Positive);
        var prepared = await source.PrepareAsync([Ion(50)], 0, 0, default);
        source.CommitPrepared(prepared);

        var actual = source.EicLoader.LoadChromatogram((50, .5)).ChromatogramPeaks.Select(p => p.Intensity).ToArray();
        var rawPoints = spectra.Select(s => new ValuePeak(s.Index, s.ScanStartTime, 50, s.Spectrum[0].Intensity)).ToArray();
        using var rawChrom = new Chromatogram(rawPoints, ChromXType.RT, ChromXUnit.Min);
        using var expectedChrom = rawChrom.ChromatogramSmoothing(method, level);
        var expected = expectedChrom.AsPeakArray().Select(p => p.Intensity).ToArray();
        Assert.AreEqual(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++) {
            Assert.AreEqual(expected[i], actual[i], 1e-8);
        }
    }

    [TestMethod]
    public async Task GcmsTicFileSourceEicOrdersUnsortedRawMasses() {
        var scan = new RawSpectrum {
            Index = 0,
            ScanNumber = 1,
            ScanStartTime = 1,
            MsLevel = 1,
            ScanPolarity = ScanPolarity.Positive,
            Spectrum = [
                new RawPeakElement { Mz = 60, Intensity = 20 },
                new RawPeakElement { Mz = 50, Intensity = 10 },
                new RawPeakElement { Mz = 70, Intensity = 30 },
            ],
        };
        using var cache = new GcmsTicDataCache(new StaticSpectraFactory([scan]));
        var source = new GcmsTicFileSource(cache, new AnalysisFileBean(),
            new ChromatogramRange(0, 2, ChromXType.RT, ChromXUnit.Min),
            new PeakPickBaseParameter { SmoothingLevel = 0 }, IonMode.Positive);
        var prepared = await source.PrepareAsync([Ion(50)], 0, 0, default);
        source.CommitPrepared(prepared);

        var eic = source.EicLoader.LoadChromatogram((50, .5));

        Assert.AreEqual(10d, eic.ChromatogramPeaks.Single().Intensity);
    }

    [TestMethod]
    public async Task FileProxiesReuseOnlyTheCurrentRawFile() {
        var factory = new TestFactory();
        using var cache = new GcmsTicDataCache(factory);
        var first = cache.CreateProxy(new AnalysisFileBean());
        var second = cache.CreateProxy(new AnalysisFileBean());

        await first.LoadMsSpectrumsAsync(default);
        await first.LoadMs1SpectrumsAsync(default);
        Assert.AreEqual(1, factory.Created);
        await second.LoadMsSpectrumsAsync(default);
        Assert.AreEqual(2, factory.Created);
        await first.LoadMsSpectrumsAsync(default);
        Assert.AreEqual(3, factory.Created);
    }

    [TestMethod]
    public async Task FileProxiesReuseTheAnalysisProviderOnlyForItsOwnFile() {
        var factory = new TestFactory();
        var analysisFile = new AnalysisFileBean();
        var analysisProvider = new TestProvider();
        using var cache = new GcmsTicDataCache(factory, file => ReferenceEquals(file, analysisFile) ? analysisProvider : null);

        await cache.CreateProxy(analysisFile).LoadMsSpectrumsAsync(default);
        Assert.AreEqual(0, factory.Created);
        await cache.CreateProxy(new AnalysisFileBean()).LoadMsSpectrumsAsync(default);
        Assert.AreEqual(1, factory.Created);
        await cache.CreateProxy(analysisFile).LoadMsSpectrumsAsync(default);
        Assert.AreEqual(1, factory.Created);
    }

    [TestMethod]
    public async Task CancelledOrClosedWorkspaceDoesNotCreateAnotherReader() {
        var factory = new TestFactory();
        using var cache = new GcmsTicDataCache(factory);
        var provider = cache.CreateProxy(new AnalysisFileBean());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => provider.LoadMsSpectrumsAsync(cancelled.Token));
        Assert.AreEqual(0, factory.Created);
        cache.Dispose();
        await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => provider.LoadMsSpectrumsAsync(default));
        Assert.AreEqual(0, factory.Created);
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task InterruptedReadCannotPublishItsProvider(bool closeWorkspace) {
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new TestProvider { ReadGate = release.Task };
        var factory = new TestFactory(reader);
        using var cache = new GcmsTicDataCache(factory);
        using var cancellation = new CancellationTokenSource();
        var provider = cache.CreateProxy(new AnalysisFileBean());
        var pending = provider.LoadMsSpectrumsAsync(cancellation.Token);
        await reader.ReadStarted.Task;

        if (closeWorkspace) {
            cache.Dispose();
        }
        else {
            cancellation.Cancel();
        }
        release.SetResult(true);
        if (closeWorkspace) {
            await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => pending);
            await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => provider.LoadMsSpectrumsAsync(default));
            Assert.AreEqual(1, factory.Created);
        }
        else {
            await Assert.ThrowsExceptionAsync<OperationCanceledException>(() => pending);
            await provider.LoadMsSpectrumsAsync(default);
            Assert.AreEqual(2, factory.Created, "A cancelled read must not populate the workspace cache.");
        }
    }

    [TestMethod]
    public async Task PreparedCurvesRemainAvailableAfterRawEvictionAndPreserveEicType() {
        var factory = new TestFactory();
        using var cache = new GcmsTicDataCache(factory);
        var source = Source(cache);
        var prepared = await source.PrepareAsync([Ion(50)], 100, .5, default);
        source.CommitPrepared(prepared);
        await cache.CreateProxy(new AnalysisFileBean()).LoadMsSpectrumsAsync(default);
        Assert.AreEqual(2, factory.Created);

        var tic = source.TicLoader.LoadChromatogram();
        var bpc = source.BpcLoader.LoadChromatogram();
        var eic = source.EicLoader.LoadChromatogram((50, .5));
        CollectionAssert.AreEqual(new[] { 15d, 50d }, tic.ChromatogramPeaks.Select(peak => peak.Intensity).ToArray());
        CollectionAssert.AreEqual(new[] { 10d, 30d }, bpc.ChromatogramPeaks.Select(peak => peak.Intensity).ToArray());
        CollectionAssert.AreEqual(new[] { 10d, 20d }, eic.ChromatogramPeaks.Select(peak => peak.Intensity).ToArray());
        Assert.IsInstanceOfType<DisplayExtractedIonChromatogram>(eic);
        var repeated = await source.PrepareAsync([Ion(50)], 100, .5, default);
        source.CommitPrepared(repeated);
        Assert.AreEqual(2, factory.Created, "Repeated display must not reopen an evicted raw file.");
    }

    [TestMethod]
    public async Task PreparingChangedIonsDropsHistoricalCurvesAndNeverLoadsOnDisplay() {
        var factory = new TestFactory();
        using var cache = new GcmsTicDataCache(factory);
        var source = Source(cache);
        var original = await source.PrepareAsync([Ion(50)], 100, .5, default);
        source.CommitPrepared(original);
        var changed = await source.PrepareAsync([Ion(60)], 100, .5, default);
        Assert.AreEqual(2, source.EicLoader.LoadChromatogram((50, .5)).ChromatogramPeaks.Count);
        Assert.ThrowsException<InvalidOperationException>(() => source.EicLoader.LoadChromatogram((60, .5)));
        source.CommitPrepared(changed);

        Assert.ThrowsException<InvalidOperationException>(() => source.EicLoader.LoadChromatogram((50, .5)));
        Assert.AreEqual(1, factory.Created);
        var eic = source.EicLoader.LoadChromatogram((60, .5));
        CollectionAssert.AreEqual(new[] { 5d, 30d }, eic.ChromatogramPeaks.Select(peak => peak.Intensity).ToArray());
    }

    [TestMethod]
    public async Task OlderPreparedRequestCannotReplaceNewerCurves() {
        using var cache = new GcmsTicDataCache(new TestFactory());
        var source = Source(cache);
        var older = await source.PrepareAsync([Ion(50)], 100, .5, default);
        var newer = await source.PrepareAsync([Ion(60)], 100, .5, default);

        source.CommitPrepared(newer);
        source.CommitPrepared(older);

        Assert.ThrowsException<InvalidOperationException>(() => source.EicLoader.LoadChromatogram((50, .5)));
        Assert.AreEqual(2, source.EicLoader.LoadChromatogram((60, .5)).ChromatogramPeaks.Count);
    }

    [TestMethod]
    public async Task CancelledPreparationLeavesAppliedCurvesReadable() {
        using var cache = new GcmsTicDataCache(new TestFactory());
        var source = Source(cache);
        var original = await source.PrepareAsync([Ion(50)], 100, .5, default);
        source.CommitPrepared(original);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => source.PrepareAsync([Ion(60)], 100, .5, cancelled.Token));
        Assert.AreEqual(2, source.EicLoader.LoadChromatogram((50, .5)).ChromatogramPeaks.Count);
        Assert.ThrowsException<InvalidOperationException>(() => source.EicLoader.LoadChromatogram((60, .5)));
    }

    [TestMethod]
    public async Task PendingSmoothingChangeDoesNotChangeAppliedCurveLookup() {
        using var cache = new GcmsTicDataCache(new TestFactory());
        var parameter = new PeakPickBaseParameter { SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage, SmoothingLevel = 0 };
        var source = Source(cache, parameter);
        var original = await source.PrepareAsync([Ion(50)], 100, .5, default);
        source.CommitPrepared(original);
        parameter.SmoothingLevel = 1;
        await source.PrepareAsync([Ion(60)], 100, .5, default);

        Assert.AreEqual(2, source.EicLoader.LoadChromatogram((50, .5)).ChromatogramPeaks.Count);
    }

    [TestMethod]
    public async Task CacheMissForAllSpectraLoadsProviderOnlyOnce() {
        var provider = new TestProvider();
        using var cache = new GcmsTicDataCache(new TestFactory(provider));
        var file = new AnalysisFileBean();

        var spectra = await cache.LoadAsync(file, null, default);
        Assert.AreEqual(2, spectra.Count);
        Assert.AreEqual(1, provider.LoadAllCalls);
    }

    [DataTestMethod]
    [DataRow(1, false)]
    [DataRow(2, false)]
    [DataRow(1, true)]
    [DataRow(2, true)]
    public void CompoundSearchCacheForCalculatorsInvalidatesOnParameterSpectrumAndLibraryChanges(int calculatorCount, bool useRetention) {
        var calculators = Enumerable.Range(0, calculatorCount)
            .Select(i => CreateCalculator($"Lib{i}", 2))
            .ToArray();
        var cache = GcmsCompoundSearchCache.ForCalculators(calculators, useRetention);
        var parameter = new MsRefSearchParameterBase { RiTolerance = 100f };
        var target = new MSScanProperty {
            ChromXs = new ChromXs(1500d, ChromXType.RI, ChromXUnit.None),
            Spectrum = [new SpectrumPeak(73, 100), new SpectrumPeak(147, 60)],
        };
        var searches = 0;
        IReadOnlyList<GcmsCompoundResult> Search(MSScanProperty query, MsRefSearchParameterBase settings) {
            searches++;
            return [new GcmsCompoundResult(new MoleculeMsReference { Name = "Cached" }, new MsScanMatchResult { TotalScore = 0.8f })];
        }

        var first = cache.Search(target, parameter, Search, default);
        ((ICompoundResult)first[0]).MatchResult.TotalScore = 0f;
        var second = cache.Search(target, parameter, Search, default);
        Assert.AreEqual(1, searches);
        Assert.AreEqual(0.8f, ((ICompoundResult)second[0]).MatchResult.TotalScore);

        parameter.IsUseTimeForAnnotationScoring = true;
        cache.Search(target, parameter, Search, default);
        Assert.AreEqual(2, searches);

        target.Spectrum[0].Intensity++;
        cache.Search(target, parameter, Search, default);
        Assert.AreEqual(3, searches);

        calculators[0].GetAllReferences()[0].Spectrum[0].Intensity++;
        cache.Search(target, parameter, Search, default);
        Assert.AreEqual(4, searches);

        calculators[0].GetAllReferences()[1].Spectrum[0].Intensity++;
        cache.Search(target, parameter, Search, default);
        Assert.AreEqual(useRetention ? 4 : 5, searches,
            "A changed reference outside the retention window only invalidates an unrestricted search.");

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsException<OperationCanceledException>(() => cache.Search(target, parameter, Search, cancelled.Token));
        Assert.AreEqual(useRetention ? 4 : 5, searches);
    }

    private static CalculateMatchScore CreateCalculator(string name, int size) {
        var references = Enumerable.Range(0, size).Select(index => new MoleculeMsReference {
            Name = name + index,
            ScanID = index,
            ChromXs = new ChromXs(index == 0 ? 1500d : 5000d, ChromXType.RI, ChromXUnit.None),
            Spectrum = [new SpectrumPeak(73, 100), new SpectrumPeak(147, 60)],
        }).ToList();
        var database = new MoleculeDataBase(references, name, DataBaseSource.Msp, SourceType.MspDB, string.Empty);
        var item = new DataBaseItem<MoleculeDataBase>(database, new List<IAnnotatorParameterPair<MoleculeDataBase>>());
        return new CalculateMatchScore(item, new MsRefSearchParameterBase { Ms1Tolerance = 0.5f, Ms2Tolerance = 0.5f, RiTolerance = 100f },
            RetentionType.RI, RiCompoundType.Alkanes);
    }

    private static GcmsTicFileSource Source(GcmsTicDataCache cache, PeakPickBaseParameter? parameter = null) => new(cache, new AnalysisFileBean(),
        new ChromatogramRange(.5, 2.5, ChromXType.RT, ChromXUnit.Min),
        parameter ?? new PeakPickBaseParameter { SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage, SmoothingLevel = 0 },
        IonMode.Positive);

    private static PeakFeatureSearchValue Ion(double mz) => new() { Mass = mz, MassTolerance = .5 };

    private sealed class StaticSpectraFactory(RawSpectrum[] spectra) : IDataProviderFactory<AnalysisFileBean> {
        public IDataProvider Create(AnalysisFileBean source) => new StandardDataProvider(spectra);
    }

    private sealed class TestFactory(TestProvider? provider = null) : IDataProviderFactory<AnalysisFileBean> {
        public int Created { get; private set; }
        public IDataProvider Create(AnalysisFileBean source) {
            Created++;
            return provider ?? new TestProvider();
        }
    }

    private sealed class TestProvider : IDataProvider {
        public int LoadAllCalls { get; private set; }
        public Task ReadGate { get; set; } = Task.CompletedTask;
        public TaskCompletionSource<bool> ReadStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ReadOnlyCollection<RawSpectrum> _spectra = new(new[] {
            Spectrum(0, 1, 10, 5), Spectrum(1, 2, 20, 30),
        });
        private static RawSpectrum Spectrum(int id, double rt, double first, double second) => new() {
            Index = id, ScanNumber = id, ScanStartTime = rt, MsLevel = 1, ScanPolarity = ScanPolarity.Positive,
            Spectrum = [new RawPeakElement { Mz = 50, Intensity = first }, new RawPeakElement { Mz = 60, Intensity = second }],
        };
        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => _spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => new(_spectra.Where(scan => scan.MsLevel == level).ToArray());
        public async Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) {
            LoadAllCalls++;
            ReadStarted.TrySetResult(true);
            await ReadGate;
            return _spectra;
        }
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(_spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(LoadMsNSpectrums(level));
    }
}
