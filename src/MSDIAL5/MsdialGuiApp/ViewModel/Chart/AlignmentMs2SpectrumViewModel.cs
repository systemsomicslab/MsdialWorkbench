using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Utility;
using CompMs.App.Msdial.ViewModel.Service;
using CompMs.CommonMVVM;
using CompMs.Graphics.Base;
using CompMs.Graphics.Core.Base;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Chart
{
    internal sealed class AlignmentMs2SpectrumViewModel : ViewModelBase
    {
        private readonly AlignmentMs2SpectrumModel _model;
        private readonly IMessageBroker _broker;

        public AlignmentMs2SpectrumViewModel(AlignmentMs2SpectrumModel model, IMessageBroker broker, Action? focusAction = null, IObservable<bool>? isFocused = null) {
            if (model is null) {
                throw new ArgumentNullException(nameof(model));
            }

            SpectrumLoaded = model.SpectrumLoaded;
            ReferenceHasSpectrumInformation = model.ReferenceHasSpectrumInformation;

            UpperSpectraViewModel = model.UpperSpectraModel.ToReadOnlyReactiveCollection(m => new SingleSpectrumViewModel(m, broker)).AddTo(Disposables);
            UpperSpectrumViewModel = UpperSpectraViewModel[model.UpperSpectraModel.IndexOf(model.UpperSpectrumModel)];
            LowerSpectrumViewModel = new SingleSpectrumViewModel(model.LowerSpectrumModel, broker).AddTo(Disposables);

            HorizontalAxis = model.HorizontalAxis.ToReadOnlyReactivePropertySlim<IAxisManager<double>>().AddTo(Disposables);

            LowerVerticalAxis = model.LowerVerticalAxisSelector.GetAxisItemAsObservable().Select(item => item.AxisManager).ToReadOnlyReactivePropertySlim<IAxisManager<double>>().AddTo(Disposables);

            UpperVerticalAxis = model.UpperVerticalAxisSelector.GetAxisItemAsObservable().Select(item => item.AxisManager).ToReadOnlyReactivePropertySlim<IAxisManager<double>>().AddTo(Disposables);

            GraphTitle = Observable.Return(model.GraphLabels.GraphTitle).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            HorizontalTitle = Observable.Return(model.GraphLabels.HorizontalTitle).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            VerticalTitles = model.VerticalTitles;

            SaveMatchedSpectraCommand = model.CanSaveMatchedSpectra.ToReactiveCommand()
                .WithSubscribe(SaveSpectrum(model.SaveMatchedSpectra,  filter: "tab separated values(*.txt)|*.txt"))
                .AddTo(Disposables);

            SaveUpperSpectrumCommand = model.CanSaveUpperSpectrum.ToReactiveCommand()
                .WithSubscribe(SaveSpectrum(model.SaveUpperSpectrum,  filter: "NIST format(*.msp)|*.msp"))
                .AddTo(Disposables);

            SaveLowerSpectrumCommand = model.CanSaveLowerSpectrum.ToReactiveCommand()
                .WithSubscribe(SaveSpectrum(model.SaveLowerSpectrum, filter:  "NIST format(*.msp)|*.msp"))
                .AddTo(Disposables);

            SwitchAllSpectrumCommand = new ReactiveCommand()
                .WithSubscribe(model.SwitchViewToAllSpectrum)
                .AddTo(Disposables);

            SwitchCompareSpectrumCommand = new ReactiveCommand()
                .WithSubscribe(model.SwitchViewToCompareSpectrum)
                .AddTo(Disposables);
            ShowMs2SpectrumListCommand = new ReactiveCommand()
                .WithSubscribe(() => broker.Publish(new Ms2SpectrumListViewModel(model.CreateMs2SpectrumListModel())))
                .AddTo(Disposables);
            FileChoices = new Ms2FileChoices(model.Files, model.SelectedFile, model.SetRepresentativeFile is null ? null : model.SetRepresentativeFileAsync, model.SplitsSamplesByMs2).AddTo(Disposables);
            // The aligned peaks may load off the UI thread; the choices apply what they are told on their own thread.
            model.Ms2Acquisition.Subscribe(FileChoices.Tell).AddTo(Disposables);
            _model = model;
            _broker = broker;
            FocusAction = focusAction;
            IsFocused = (isFocused ?? Observable.Never<bool>()).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        }

        public ReadOnlyReactiveCollection<SingleSpectrumViewModel> UpperSpectraViewModel { get; }
        public SingleSpectrumViewModel UpperSpectrumViewModel { get; }
        public SingleSpectrumViewModel LowerSpectrumViewModel { get; }
        public ReadOnlyReactivePropertySlim<bool> SpectrumLoaded { get; }
        public ReadOnlyReactivePropertySlim<bool> ReferenceHasSpectrumInformation { get; }
        /// <summary>Opens a window that draws the MS2 spectrum of every sample of the selected spot.</summary>
        public ReactiveCommand ShowMs2SpectrumListCommand { get; }
        public ReadOnlyReactivePropertySlim<IAxisManager<double>> HorizontalAxis { get; }
        public ReadOnlyReactivePropertySlim<IAxisManager<double>> UpperVerticalAxis { get; }
        public AxisItemSelector<double> UpperVerticalAxisSelector => _model.UpperVerticalAxisSelector;
        public ReadOnlyReactivePropertySlim<IAxisManager<double>> LowerVerticalAxis { get; }
        public AxisItemSelector<double> LowerVerticalAxisSelector => _model.LowerVerticalAxisSelector;

        public ReadOnlyObservableCollection<AnalysisFileBeanModel> Files => _model.Files;
        public ReactiveProperty<AnalysisFileBeanModel?> SelectedFile => _model.SelectedFile;
        /// <summary>The samples offered for the upper spectrum, those with MS2 for the selected spot first.</summary>
        public Ms2FileChoices FileChoices { get; }

        public ReadOnlyReactivePropertySlim<string?> GraphTitle { get; }

        public ReadOnlyReactivePropertySlim<string?> HorizontalTitle { get; }

        /// <summary>Follows the axis types chosen for the upper and the lower spectrum.</summary>
        public ReadOnlyReactivePropertySlim<AxisTitles> VerticalTitles { get; }

        public ReactiveCommand SwitchAllSpectrumCommand { get; }

        public ReactiveCommand SwitchCompareSpectrumCommand { get; }

        public Action? FocusAction { get; }
        public ReadOnlyReactivePropertySlim<bool> IsFocused { get; }

        public ReactiveCommand SaveMatchedSpectraCommand { get; }

        public ReactiveCommand SaveUpperSpectrumCommand { get; }

        public ReactiveCommand SaveLowerSpectrumCommand { get; }

        private Action SaveSpectrum(Action<Stream> handler, string filter) {
            void result() {
                var request = new SaveFileNameRequest(path =>
                {
                    using (var fs = File.Open(path, FileMode.Create, FileAccess.Write)) {
                        handler(fs);
                    }
                })
                {
                    Title = "Save spectra",
                    Filter = filter,
                    RestoreDirectory = true,
                    AddExtension = true,
                };
                _broker.Publish(request);
            }
            return result;
        }
    }
}
