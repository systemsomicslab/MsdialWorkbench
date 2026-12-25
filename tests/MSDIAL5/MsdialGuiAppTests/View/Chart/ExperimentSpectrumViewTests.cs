using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Chart;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Graphics.Core.Base;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Chart.Tests;

/// <summary>
/// The experiment spectrum window, built but not shown: it tells what Accumulate needs, and its
/// placeholders cover the charts only while there is nothing to draw.
/// </summary>
[TestClass]
public class ExperimentSpectrumViewTests {
    [TestMethod]
    public async Task ThePlaceholdersGiveWayToTheSpectra() {
        TestApplication.Ensure();
        await Application.Current.Dispatcher.InvokeAsync(async () => {
            using var chromatogram = new ChromatogramsModel("test", new List<DisplayChromatogram> {
                new DisplayChromatogram(new Chromatogram(Enumerable.Range(0, 11).Select(i => new ValuePeak(i, i, 300d, 100d)).ToArray(), ChromXType.RT, ChromXUnit.Min), name: "EIC"),
            }, "", "RT", "Abundance");
            var range = new RangeSelectableChromatogramModel(chromatogram);
            var ms1 = Enumerable.Range(0, 11).Select(i => new RawSpectrum { ScanStartTime = i, MsLevel = 1, Spectrum = new[] { new RawPeakElement { Mz = 300d, Intensity = 1000d } } }).ToList();
            var ms2 = Enumerable.Range(0, 11).Select(i => new RawSpectrum { ScanStartTime = i, MsLevel = 2, ExperimentID = 1, Spectrum = new[] { new RawPeakElement { Mz = 150d, Intensity = 100d } } }).ToList();
            var model = new ExperimentSpectrumModel(range, new AnalysisFileBean { AnalysisFileName = "test" }, new Provider(ms1, ms2), new ChromatogramPeakFeature(), null!, new ParameterBase());
            using var viewModel = new ExperimentSpectrumViewModel(model);
            var view = new ExperimentSpectrumView { DataContext = viewModel };
            try {
                // Bindings in a window that is not shown resolve once the dispatcher idles.
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                var style = (Style)view.FindResource("PlaceholderStyle");
                var placeholders = Descendants(view).OfType<Border>().Where(b => b.Style == style).ToArray();
                Assert.AreEqual(2, placeholders.Length);
                Assert.IsTrue(placeholders.All(p => p.Visibility == Visibility.Visible), string.Join(";", placeholders.Select(p => $"{p.Visibility}|{((TextBlock)p.Child).Text}|{viewModel.Ms1Placeholder.Value}")));
                Assert.IsTrue(placeholders.All(p => ((TextBlock)p.Child).Text == ExperimentSpectrumModel.NotAccumulatedPlaceholder));
                Assert.IsTrue(Descendants(view).OfType<TextBlock>().Any(t => t.Text == ExperimentSpectrumModel.NoMainRangeMessage));
                var accumulate = Descendants(view).OfType<Button>().Single(b => (string)b.Content == "Accumulate");
                Assert.IsFalse(accumulate.IsEnabled);
                Assert.IsNotNull(accumulate.ToolTip);

                var axis = chromatogram.ChromAxisItemSelector.SelectedAxisItem!.AxisManager;
                range.SelectedRange = new AxisRange(axis.TranslateToAxisValue(3.5d), axis.TranslateToAxisValue(6.5d));
                range.SetMainRange();
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                Assert.IsTrue(accumulate.IsEnabled, "A blue range alone is enough.");

                await viewModel.AccumulateSpectrumCommand.ExecuteAsync();
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);

                Assert.IsTrue(placeholders.All(p => p.Visibility == Visibility.Collapsed));
                Assert.AreEqual(1, viewModel.Ms2Spectrums.Count);
                Assert.IsNotNull(viewModel.Ms1Spectrum.Value);
            }
            finally {
                view.Close();
            }
        }).Task.Unwrap();
        TestApplication.WaitForBackgroundWork();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root) {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) {
            yield return child;
            foreach (var descendant in Descendants(child)) {
                yield return descendant;
            }
        }
    }

    sealed class Provider : IDataProvider {
        private readonly ReadOnlyCollection<RawSpectrum> _ms1, _ms2;

        public Provider(List<RawSpectrum> ms1, List<RawSpectrum> ms2) {
            _ms1 = ms1.AsReadOnly();
            _ms2 = ms2.AsReadOnly();
        }

        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _ms1;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => _ms1;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => level == 2 ? _ms2 : new List<RawSpectrum>().AsReadOnly();
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.Run(LoadMsSpectrums);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.Run(LoadMs1Spectrums);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.Run(() => LoadMsNSpectrums(level));
    }
}
