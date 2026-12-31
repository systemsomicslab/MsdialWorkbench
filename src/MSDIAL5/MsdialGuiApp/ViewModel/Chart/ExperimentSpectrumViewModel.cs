using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Properties;
using CompMs.App.Msdial.ViewModel.MsResult;
using CompMs.App.Msdial.ViewModel.Service;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.ViewModel.Chart
{
    internal class ExperimentSpectrumViewModel : ViewModelBase
    {
        public ExperimentSpectrumViewModel(ExperimentSpectrumModel model) {
            this.model = model;
            RangeSelectableChromatogramViewModel = new RangeSelectableChromatogramViewModel(model.RangeSelectableChromatogramModel).AddTo(Disposables);
            Ms1Spectrum = model.ObserveProperty(m => m.Ms1Spectrum)
                .Select(m => m is null ? null : new SummarizedSpectrumViewModel(m))
                .DisposePreviousValue()
                .ToReadOnlyReactivePropertySlim()
                .AddTo(Disposables);
            Ms2Spectrums = model.Ms2Spectrums.ToReadOnlyReactiveCollection(m => new SummarizedSpectrumViewModel(m)).AddTo(Disposables);

            var rangeModel = model.RangeSelectableChromatogramModel;
            var mainRange = rangeModel.ObserveProperty(m => m.MainRange);
            var changes = Observable.Merge(
                mainRange.ToUnit(),
                ((INotifyCollectionChanged)rangeModel.SubtractRanges).CollectionChangedAsObservable().ToUnit(),
                model.ObserveProperty(m => m.State).ToUnit(),
                model.ObserveProperty(m => m.LastResult).ToUnit());
            StatusMessage = changes.Select(_ => model.GetStatusMessage())
                .ToReadOnlyReactivePropertySlim(model.GetStatusMessage())
                .AddTo(Disposables);
            IsAccumulating = model.ObserveProperty(m => m.State)
                .Select(s => s == ExperimentSpectrumState.Accumulating)
                .ToReadOnlyReactivePropertySlim()
                .AddTo(Disposables);
            Ms1Placeholder = model.ObserveProperty(m => m.Ms1Placeholder)
                .ToReadOnlyReactivePropertySlim()
                .AddTo(Disposables);
            Ms2Placeholder = model.ObserveProperty(m => m.Ms2Placeholder)
                .ToReadOnlyReactivePropertySlim()
                .AddTo(Disposables);

            AccumulateSpectrumCommand = mainRange.Select(range => range is not null)
                .ToAsyncReactiveCommand()
                .WithSubscribe(AccumulateSpectrumAsync)
                .AddTo(Disposables);
            SaveSpectraAsNistCommand = model.Ms2Spectrums.CollectionChangedAsObservable().ToUnit()
                .StartWith(Unit.Default)
                .Select(_ => model.Ms2Spectrums.Count > 0)
                .ToReactiveCommand()
                .WithSubscribe(SaveSpectraAsNist)
                .AddTo(Disposables);
        }

        private readonly ExperimentSpectrumModel model;

        public RangeSelectableChromatogramViewModel RangeSelectableChromatogramViewModel { get; }

        public ReadOnlyReactivePropertySlim<SummarizedSpectrumViewModel?> Ms1Spectrum { get; }

        public ReadOnlyReactiveCollection<SummarizedSpectrumViewModel> Ms2Spectrums { get; }

        /// <summary>What Accumulate does now, what it is missing, or what it found.</summary>
        public ReadOnlyReactivePropertySlim<string> StatusMessage { get; }

        public ReadOnlyReactivePropertySlim<bool> IsAccumulating { get; }

        public ReadOnlyReactivePropertySlim<string?> Ms1Placeholder { get; }

        public ReadOnlyReactivePropertySlim<string?> Ms2Placeholder { get; }

        public AsyncReactiveCommand AccumulateSpectrumCommand { get; }

        private Task AccumulateSpectrumAsync() {
            if (model.CanSetExperimentSpectrum()) {
                return model.SetExperimentSpectrumAsync(default);
            }
            return Task.CompletedTask;
        }

        public ReactiveCommand SaveSpectraAsNistCommand { get; }

        private void SaveSpectraAsNist() {
            if (string.IsNullOrEmpty(Resources.EXPORT_DIR) || !Directory.Exists(Resources.EXPORT_DIR)) {
                MessageBroker.Default.Publish(new SaveFileNameRequest(model.SaveSpectrumAsNist)
                {
                    Title = "Save spectra",
                    Filter = "NIST format(*.msp)|*.msp",
                    RestoreDirectory = true,
                    AddExtension = true,
                });
            }
            else {
                var fileName = Path.GetFileNameWithoutExtension(model.AnalysisFile.FileName);
                model.SaveSpectrumAsNist(Path.Combine(Resources.EXPORT_DIR, $"{fileName}.msp"));
            }
        }
    }
}
