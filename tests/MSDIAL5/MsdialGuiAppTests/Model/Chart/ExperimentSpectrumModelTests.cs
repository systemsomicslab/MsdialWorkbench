using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.ViewModel.Chart;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Graphics.Core.Base;
using CompMs.MsdialCore.Algorithm;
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

namespace CompMs.App.Msdial.Model.Chart.Tests;

[TestClass]
public class ExperimentSpectrumModelTests {
    // MS1 scans every 0.5 min from 0 to 10 min. m/z 300 is the analyte (only between 4 and 6 min),
    // m/z 200 is background everywhere (1000 counts).
    private static List<RawSpectrum> Ms1Scans() {
        var scans = new List<RawSpectrum>();
        for (int i = 0; i <= 20; i++) {
            var rt = i * 0.5;
            var peaks = new List<RawPeakElement> { new RawPeakElement { Mz = 200d, Intensity = 1000d } };
            if (rt >= 4d && rt <= 6d) {
                peaks.Add(new RawPeakElement { Mz = 300d, Intensity = 5000d });
            }
            scans.Add(new RawSpectrum { Index = i, ScanStartTime = rt, MsLevel = 1, ExperimentID = 0, Spectrum = peaks.ToArray() });
        }
        return scans;
    }

    // MS/MS scans for two experiments (1 and 2) at the same RTs.
    private static List<RawSpectrum> Ms2Scans() {
        var scans = new List<RawSpectrum>();
        for (int i = 0; i <= 20; i++) {
            var rt = i * 0.5 + 0.1;
            foreach (var exp in new[] { 1, 2 }) {
                var peaks = new List<RawPeakElement> { new RawPeakElement { Mz = 100d + exp, Intensity = 200d } };
                if (rt >= 4d && rt <= 6d) {
                    peaks.Add(new RawPeakElement { Mz = 150d + exp, Intensity = 800d });
                }
                scans.Add(new RawSpectrum { ScanStartTime = rt, MsLevel = 2, ExperimentID = exp, Spectrum = peaks.ToArray() });
            }
        }
        return scans;
    }

    private static ChromatogramsModel Chromatogram() {
        var chromatogram = new Chromatogram(Enumerable.Range(0, 21).Select(i => new ValuePeak(i, i * 0.5, 300d, 100d)).ToArray(), ChromXType.RT, ChromXUnit.Min);
        return new ChromatogramsModel("test", new List<DisplayChromatogram> { new DisplayChromatogram(chromatogram, name: "EIC") }, "", "RT", "Abundance");
    }

    private static void Select(RangeSelectableChromatogramModel model, double start, double end) {
        var axis = model.ChromatogramModel.ChromAxisItemSelector.SelectedAxisItem!.AxisManager;
        model.SelectedRange = new AxisRange(axis.TranslateToAxisValue(start), axis.TranslateToAxisValue(end));
    }

    private static ExperimentSpectrumModel Create(RangeSelectableChromatogramModel range, IDataProvider provider) {
        return new ExperimentSpectrumModel(range, new AnalysisFileBean { AnalysisFileName = "test" }, provider, new ChromatogramPeakFeature(), null!, new ParameterBase());
    }

    [TestMethod]
    public void AccumulateNeedsOnlyTheBlueRange() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        var model = Create(range, new FakeProvider(Ms1Scans(), Ms2Scans()));
        Assert.IsFalse(model.CanSetExperimentSpectrum());
        Assert.AreEqual(ExperimentSpectrumModel.NoMainRangeMessage, model.GetStatusMessage());

        Select(range, 3.9d, 6.2d);
        range.SetMainRange();

        Assert.IsTrue(model.CanSetExperimentSpectrum());
        StringAssert.Contains(model.GetStatusMessage(), "no background subtraction");
    }

    [TestMethod]
    public async Task TheBlueRangeAloneGivesMs1AndMsmsForEachExperiment() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        var model = Create(range, new FakeProvider(Ms1Scans(), Ms2Scans()));
        Select(range, 3.9d, 6.2d);
        range.SetMainRange();

        await model.SetExperimentSpectrumAsync(CancellationToken.None);

        Assert.AreEqual(ExperimentSpectrumState.Accumulated, model.State);
        Assert.IsNotNull(model.Ms1Spectrum);
        CollectionAssert.AreEqual(new[] { 200d, 300d }, model.Ms1Spectrum!.Spectrums.Select(p => p.Mass).ToArray());
        // 5 scans (4.0 .. 6.0) in the range; both are present in all of them, so the average keeps the raw intensity.
        Assert.AreEqual(1000d, model.Ms1Spectrum.Spectrums[0].Intensity, 1e-6);
        Assert.AreEqual(5000d, model.Ms1Spectrum.Spectrums[1].Intensity, 1e-6);

        CollectionAssert.AreEqual(new[] { 1, 2 }, model.Ms2Spectrums.Select(s => s.ExperimentId).ToArray());
        CollectionAssert.AreEqual(new[] { 101d, 151d }, model.Ms2Spectrums[0].Spectrums.Select(p => p.Mass).ToArray());
        CollectionAssert.AreEqual(new[] { 102d, 152d }, model.Ms2Spectrums[1].Spectrums.Select(p => p.Mass).ToArray());

        Assert.IsNull(model.Ms1Placeholder);
        Assert.IsNull(model.Ms2Placeholder);
        StringAssert.StartsWith(model.GetStatusMessage(), "Accumulated (blue range, no background subtraction)");
    }

    [TestMethod]
    public async Task ARedRangeSubtractsItsBackgroundAsBefore() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        var ms1 = Ms1Scans();
        var ms2 = Ms2Scans();
        var model = Create(range, new FakeProvider(ms1, ms2));
        Select(range, 3.9d, 6.2d);
        range.SetMainRange();
        Select(range, 0.9d, 2.2d);
        range.SetSubtractRange();
        StringAssert.Contains(model.GetStatusMessage(), "subtracts the average of the 1 red range(s)");

        await model.SetExperimentSpectrumAsync(CancellationToken.None);

        // The background m/z 200 cancels out, the analyte m/z 300 stays.
        CollectionAssert.AreEqual(new[] { 300d }, model.Ms1Spectrum!.Spectrums.Select(p => p.Mass).ToArray());
        CollectionAssert.AreEqual(new[] { 151d }, model.Ms2Spectrums[0].Spectrums.Select(p => p.Mass).ToArray());
        CollectionAssert.AreEqual(new[] { 152d }, model.Ms2Spectrums[1].Spectrums.Select(p => p.Mass).ToArray());

        // Same as the former implementation, which took the first red range only.
        var (mainStart, mainEnd) = range.ConvertToRt(range.MainRange!);
        var (subStart, subEnd) = range.ConvertToRt(range.SubtractRanges[0]);
        var expected = DataAccess.GetSubtractSpectrum(ms1, mainStart, mainEnd, subStart, subEnd, 1e-3, -1).Where(s => s.Intensity > 5).OrderBy(s => s.Mass).ToList();
        CollectionAssert.AreEqual(expected.Select(p => (p.Mass, p.Intensity)).ToArray(), model.Ms1Spectrum.Spectrums.Select(p => (p.Mass, p.Intensity)).ToArray());
        var expectedMs2 = DataAccess.GetSubtractSpectrum(ms2, mainStart, mainEnd, subStart, subEnd, 1e-3, 1).OrderBy(s => s.Mass).ToList();
        CollectionAssert.AreEqual(expectedMs2.Select(p => (p.Mass, p.Intensity)).ToArray(), model.Ms2Spectrums[0].Spectrums.Select(p => (p.Mass, p.Intensity)).ToArray());

        StringAssert.StartsWith(model.GetStatusMessage(), "Accumulated (blue range minus 1 red range(s))");
    }

    [TestMethod]
    public void EveryRedRangeIsSubtracted() {
        var scans = new List<RawSpectrum>
        {
            new RawSpectrum { ScanStartTime = 1d, Spectrum = new[] { new RawPeakElement { Mz = 100d, Intensity = 30d } } },
            new RawSpectrum { ScanStartTime = 5d, Spectrum = new[] { new RawPeakElement { Mz = 100d, Intensity = 100d } } },
            new RawSpectrum { ScanStartTime = 9d, Spectrum = new[] { new RawPeakElement { Mz = 100d, Intensity = 50d } } },
        };

        var one = ExperimentSpectrumModel.Accumulate(scans, (4d, 6d), new[] { (0d, 2d) }, -1, 0d);
        var both = ExperimentSpectrumModel.Accumulate(scans, (4d, 6d), new[] { (0d, 2d), (8d, 10d) }, -1, 0d);
        var none = ExperimentSpectrumModel.Accumulate(scans, (4d, 6d), Array.Empty<(double, double)>(), -1, 0d);

        Assert.AreEqual(70d, one.Single().Intensity, 1e-6);
        Assert.AreEqual(60d, both.Single().Intensity, 1e-6, "The red ranges are averaged together: (30 + 50) / 2.");
        Assert.AreEqual(100d, none.Single().Intensity, 1e-6);
    }

    [TestMethod]
    public async Task AFileWithoutMsmsSaysSo() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        var model = Create(range, new FakeProvider(Ms1Scans(), new List<RawSpectrum>()));
        Assert.AreEqual(ExperimentSpectrumModel.NotAccumulatedPlaceholder, model.Ms2Placeholder);
        Select(range, 3.9d, 6.2d);
        range.SetMainRange();

        await model.SetExperimentSpectrumAsync(CancellationToken.None);

        Assert.AreEqual(0, model.Ms2Spectrums.Count);
        Assert.AreEqual("This file has no MS/MS scans.", model.Ms2Placeholder);
        Assert.IsNull(model.Ms1Placeholder);
    }

    [TestMethod]
    public async Task ARangeWithoutScansShowsEmptyPlaceholders() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        var ms1 = Ms1Scans().Where(s => s.ScanStartTime < 3d).ToList();
        var ms2 = Ms2Scans().Where(s => s.ScanStartTime < 3d).ToList();
        var model = Create(range, new FakeProvider(ms1, ms2));
        Select(range, 3.9d, 6.2d);
        range.SetMainRange();

        await model.SetExperimentSpectrumAsync(CancellationToken.None);

        Assert.IsNull(model.Ms1Spectrum);
        Assert.AreEqual(0, model.Ms2Spectrums.Count);
        Assert.AreEqual("No MS1 peak in the blue range.", model.Ms1Placeholder);
        Assert.AreEqual("No MS/MS scan in the blue range.", model.Ms2Placeholder);
    }

    [TestMethod]
    public async Task AFailureIsReportedAndTheNextTryCanRun() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        var provider = new FakeProvider(Ms1Scans(), Ms2Scans()) { Failure = new InvalidOperationException("broken file") };
        var model = Create(range, provider);
        Select(range, 3.9d, 6.2d);
        range.SetMainRange();

        await model.SetExperimentSpectrumAsync(CancellationToken.None);
        Assert.AreEqual(ExperimentSpectrumState.Failed, model.State);
        Assert.AreEqual("Accumulation failed: broken file", model.GetStatusMessage());

        provider.Failure = null;
        await model.SetExperimentSpectrumAsync(CancellationToken.None);
        Assert.AreEqual(ExperimentSpectrumState.Accumulated, model.State);
        Assert.AreEqual(2, model.Ms2Spectrums.Count);
    }

    [TestMethod]
    public async Task TheStatusGoesBackToReadyWhenTheRangesChange() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        var model = Create(range, new FakeProvider(Ms1Scans(), Ms2Scans()));
        Select(range, 3.9d, 6.2d);
        range.SetMainRange();
        await model.SetExperimentSpectrumAsync(CancellationToken.None);
        StringAssert.StartsWith(model.GetStatusMessage(), "Accumulated");

        Select(range, 0.9d, 2.2d);
        range.SetSubtractRange();
        StringAssert.StartsWith(model.GetStatusMessage(), "Ready");
    }

    [TestMethod]
    public void RemoveRangesClearsTheBlueRangeVisibly() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        Select(range, 3.9d, 6.2d);
        range.SetMainRange();
        var changed = new List<string?>();
        range.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        range.RemoveRanges();

        Assert.IsNull(range.MainRange);
        CollectionAssert.Contains(changed, nameof(RangeSelectableChromatogramModel.MainRange));
    }

    [TestMethod]
    public void TheAccumulateCommandFollowsTheBlueRange() {
        using var chromatogram = Chromatogram();
        var range = new RangeSelectableChromatogramModel(chromatogram);
        var model = Create(range, new FakeProvider(Ms1Scans(), Ms2Scans()));
        using var viewModel = new ExperimentSpectrumViewModel(model);

        Assert.IsFalse(viewModel.AccumulateSpectrumCommand.CanExecute());
        Assert.AreEqual(ExperimentSpectrumModel.NoMainRangeMessage, viewModel.StatusMessage.Value);

        Select(range, 3.9d, 6.2d);
        range.SetMainRange();
        Assert.IsTrue(viewModel.AccumulateSpectrumCommand.CanExecute());
        StringAssert.StartsWith(viewModel.StatusMessage.Value, "Ready");

        range.RemoveRanges();
        Assert.IsFalse(viewModel.AccumulateSpectrumCommand.CanExecute());
    }

    sealed class FakeProvider : IDataProvider {
        private readonly ReadOnlyCollection<RawSpectrum> _ms1;
        private readonly ReadOnlyCollection<RawSpectrum> _ms2;

        public FakeProvider(List<RawSpectrum> ms1, List<RawSpectrum> ms2) {
            _ms1 = ms1.AsReadOnly();
            _ms2 = ms2.AsReadOnly();
        }

        public Exception? Failure { get; set; }

        private ReadOnlyCollection<RawSpectrum> Get(ReadOnlyCollection<RawSpectrum> spectra) => Failure is null ? spectra : throw Failure;

        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => Get(_ms1.Concat(_ms2).OrderBy(s => s.ScanStartTime).ToList().AsReadOnly());
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => Get(_ms1);
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => Get(level == 2 ? _ms2 : new List<RawSpectrum>().AsReadOnly());
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.Run(LoadMsSpectrums);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.Run(LoadMs1Spectrums);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.Run(() => LoadMsNSpectrums(level));
    }
}
