using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Utility;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.CommonMVVM;
using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Base;
using CompMs.Graphics.Core.Base;
using CompMs.MsdialCore.Export;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Chart
{
    internal sealed class AlignmentMs2SpectrumModel : DisposableModelBase
    {
        private readonly bool? _isNominalMass;
        private readonly TargetSpectraManager _spectraManager;
        private readonly SingleSpectrumModel _upperSpectrumModel;
        private readonly SingleSpectrumModel _upperDifferenceModel;
        private readonly SingleSpectrumModel _upperProductModel;
        private readonly ReadOnlyReactivePropertySlim<MsScanMatchResult?> _matchResult;
        private readonly IReadOnlyReactiveProperty<AlignmentSpotPropertyModel?> _target;
        private readonly AlignmentSpotSpectraLoader _loader;

        public AlignmentMs2SpectrumModel(
            IReadOnlyReactiveProperty<AlignmentSpotPropertyModel?> target,
            IObservable<MsScanMatchResult?> matchResult,
            AnalysisFileBeanModelCollection files,
            PropertySelector<SpectrumPeak, double> horizontalPropertySelector,
            PropertySelector<SpectrumPeak, double> verticalPropertySelector,
            ChartHueItem upperHueItem,
            ChartHueItem lowerHueItem,
            GraphLabels labels,
            IObservable<ISpectraExporter> upperSpectraExporter,
            IObservable<ISpectraExporter> lowerSpectraExporter,
            ReadOnlyReactivePropertySlim<bool>? spectrumLoaded,
            AlignmentSpotSpectraLoader loader,
            bool? isNominalMass = null) {
            _isNominalMass = isNominalMass;
            _target = target;
            _matchResult = matchResult.ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            _loader = loader;
            var spectraManager = new TargetSpectraManager(target, files, matchResult, loader).AddTo(Disposables);
            _spectraManager = spectraManager;
            SpectrumLoaded = spectrumLoaded ?? new ReadOnlyReactivePropertySlim<bool>(Observable.Return(true));
            // Nothing is told while a spot's aligned peaks load, so the samples are not shown without MS2 meanwhile.
            Ms2Acquisition = target
                .Select(spot => spot is null
                    ? Observable.Return<SpotMs2Acquisition?>(null)
                    : spot.AlignedPeakPropertiesModelProperty
                        .Where(peaks => peaks is not null)
                        .Select(peaks => (SpotMs2Acquisition?)SpotMs2Acquisition.Of(spot.RepresentativeFileID, peaks!)))
                .Switch();

            var horizontalAxis = spectraManager.GetHorizontalAxis(horizontalPropertySelector);
            var horizontalAxisItem = new AxisItemModel<double>("m/z", horizontalAxis, "m/z");
            var horizontalAxisSelector = new AxisItemSelector<double>(horizontalAxisItem).AddTo(Disposables);
            var horizontalAxisSelectors = new AxisPropertySelectors<double>(horizontalAxisSelector);
            horizontalAxisSelectors.Register(horizontalPropertySelector);

            var canSaveMatchedSpectrum = new[]{
                spectraManager.CurrentSpectrum.Select(s => s is null),
                spectraManager.ReferenceSpectrum.Select(s => s is null),
            }.CombineLatestValuesAreAllFalse().Publish();
            Disposables.Add(canSaveMatchedSpectrum.Connect());

            var upperObservableMsSpectrum = new ObservableMsSpectrum(spectraManager.CurrentSpectrum, SpectrumLoaded, upperSpectraExporter).AddTo(Disposables);
            var upperVerticalAxisSelectors = upperObservableMsSpectrum.CreateAxisPropertySelectors2(verticalPropertySelector, "abundance");
            _upperSpectrumModel = new SingleSpectrumModel(
                upperObservableMsSpectrum,
                horizontalAxisSelectors,
                upperVerticalAxisSelectors,
                upperHueItem,
                labels).AddTo(Disposables);
            var upperDifferenceObservableMsSpectrum = new ObservableMsSpectrum(spectraManager.DifferenceSpectrum, SpectrumLoaded, upperSpectraExporter).AddTo(Disposables);
            _upperDifferenceModel = new SingleSpectrumModel(
                upperDifferenceObservableMsSpectrum,
                horizontalAxisSelectors,
                upperVerticalAxisSelectors,
                upperHueItem,
                labels).AddTo(Disposables);
            _upperDifferenceModel.IsVisible.Value = false;
            _upperDifferenceModel.LineThickness.Value = 1d;
            var upperProductObservableMsSpectrum = new ObservableMsSpectrum(spectraManager.ProductSpectrum, SpectrumLoaded, upperSpectraExporter).AddTo(Disposables);
            _upperProductModel = new SingleSpectrumModel(
                upperProductObservableMsSpectrum,
                horizontalAxisSelectors,
                upperVerticalAxisSelectors,
                upperHueItem,
                labels).AddTo(Disposables);
            _upperProductModel.IsVisible.Value = false;
            _upperProductModel.LineThickness.Value = 3d;
            UpperSpectraModel = new ReactiveCollection<SingleSpectrumModel>
            {
                _upperSpectrumModel, _upperDifferenceModel, _upperProductModel,
            }.AddTo(Disposables);

            var lowerObservableMsSpectrum = new ObservableMsSpectrum(spectraManager.ReferenceSpectrum, spectrumLoaded, lowerSpectraExporter).AddTo(Disposables);
            var lowerVerticalAxisSelectors = lowerObservableMsSpectrum.CreateAxisPropertySelectors2(verticalPropertySelector, "abundance");
            LowerSpectrumModel = new SingleSpectrumModel(
                lowerObservableMsSpectrum,
                horizontalAxisSelectors,
                lowerVerticalAxisSelectors,
                lowerHueItem,
                labels).AddTo(Disposables);
            HorizontalAxis = Observable.Return(horizontalAxis);
            // The axis titles follow the chosen axis types, as in the other MS/MS views.
            VerticalTitles = UpperVerticalAxisSelector.GetAxisItemAsObservable()
                .CombineLatest(LowerVerticalAxisSelector.GetAxisItemAsObservable(),
                    (upper, lower) => new AxisTitles { Titles = upper.GraphLabel == lower.GraphLabel ? [upper.GraphLabel] : [upper.GraphLabel, lower.GraphLabel] })
                .ToReadOnlyReactivePropertySlim(AxisTitles.Empty).AddTo(Disposables);

            GraphLabels = labels;
            ReferenceHasSpectrumInformation = spectraManager.ReferenceSpectrum.Select(spectrum => spectrum?.Spectrum.Any() ?? false).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            CanSaveMatchedSpectra = canSaveMatchedSpectrum;
        }

        public ReactiveCollection<SingleSpectrumModel> UpperSpectraModel { get; }
        public SingleSpectrumModel UpperSpectrumModel => _upperSpectrumModel;
        public SingleSpectrumModel LowerSpectrumModel { get; }

        public IObservable<IAxisManager<double>> HorizontalAxis { get; }
        /// <summary>The vertical titles of the upper and the lower spectrum, one title when both are drawn the same way.</summary>
        public ReadOnlyReactivePropertySlim<AxisTitles> VerticalTitles { get; }
        public AxisItemSelector<double> LowerVerticalAxisSelector => LowerSpectrumModel.VerticalAxisItemSelector;
        public AxisItemSelector<double> UpperVerticalAxisSelector => UpperSpectrumModel.VerticalAxisItemSelector;
        public ReadOnlyObservableCollection<AnalysisFileBeanModel> Files => _spectraManager.Files;
        public ReactiveProperty<AnalysisFileBeanModel?> SelectedFile => _spectraManager.SelectedFile;

        /// <summary>
        /// Which samples of the selected spot have MS2, once its aligned peaks are loaded; null while no spot is selected.
        /// It may be told off the UI thread.
        /// </summary>
        public IObservable<SpotMs2Acquisition?> Ms2Acquisition { get; }

        /// <summary>False where the spectra are not MS2, as the EI spectra of GC-MS: the samples are then not split by MS2.</summary>
        public bool SplitsSamplesByMs2 { get; set; } = true;

        /// <summary>
        /// Makes a sample the representative of a spot, where the method offers it (LC-MS); null where it does not.
        /// </summary>
        public Func<AlignmentSpotPropertyModel, AnalysisFileBeanModel, Task>? SetRepresentativeFile { get; set; }

        /// <summary>Makes <paramref name="file"/> the representative of the selected spot; nothing without a spot, or where it is not offered.</summary>
        public Task SetRepresentativeFileAsync(AnalysisFileBeanModel file) {
            return _target.Value is AlignmentSpotPropertyModel spot && SetRepresentativeFile is { } set ? set(spot, file) : Task.CompletedTask;
        }

        public GraphLabels GraphLabels { get; }
        public ReadOnlyReactivePropertySlim<bool> SpectrumLoaded { get; }
        public ReadOnlyReactivePropertySlim<bool> ReferenceHasSpectrumInformation { get; }

        public IObservable<bool> CanSaveMatchedSpectra { get; }

        public void SaveMatchedSpectra(Stream stream) {
            if (_target.Value is null || _matchResult.Value is null) {
                throw new Exception("Peak spot is not selected.");
            }
            var spectra =_loader.GetMatchedSpectraMatrixsAsync(_target.Value, _matchResult.Value).Result;
            spectra?.Export(stream);
        }

        public IObservable<bool> CanSaveUpperSpectrum => _upperSpectrumModel.CanSave;

        public void SaveUpperSpectrum(Stream stream) {
            _upperSpectrumModel.Save(stream);
        }

        public IObservable<bool> CanSaveLowerSpectrum => LowerSpectrumModel.CanSave;

        public void SaveLowerSpectrum(Stream stream) {
            LowerSpectrumModel.Save(stream);
        }

        /// <summary>The reference candidates of the selected spot's annotation, offered in the MS2 spectrum list.</summary>
        public Information.MatchResultCandidatesModel? Candidates { get; set; }

        /// <summary>
        /// The MS2 tolerance in Da of the chosen candidate's annotator, with which the MS2 spectrum list scores the spectra against the reference.
        /// The list shows no scores while it is null, or when it is not set.
        /// </summary>
        public IObservable<double?>? Ms2Tolerance { get; set; }

        /// <summary>
        /// The MS2 spectra of every sample of the selected spot, the representative sample first.
        /// It follows the selected spot until it is disposed.
        /// </summary>
        public Ms2SpectrumListModel CreateMs2SpectrumListModel() {
            var list = Ms2SpectrumListModel.Create(
                "MS2 spectra across samples",
                "samples",
                _target,
                DescribeSpot,
                _loader.LoadMs2SpectrumListAsync,
                _spectraManager.ReferenceSpectrum,
                UpperVerticalAxisSelector.GetAxisItemAsObservable().Select(item => (string?)item?.Label),
                Candidates,
                Ms2Tolerance,
                _isNominalMass);
            if (SetRepresentativeFile is not null) {
                list.SetRepresentativeFile = fileId => Files.FirstOrDefault(file => file.AnalysisFileId == fileId) is { } file ? SetRepresentativeFileAsync(file) : Task.CompletedTask;
            }
            return list;
        }

        private string DescribeSpot(AlignmentSpotPropertyModel spot) {
            var mass = MassDisplayFormat.Format(spot.Mass, _isNominalMass, "F4", System.Globalization.CultureInfo.InvariantCulture);
            var header = string.Format(System.Globalization.CultureInfo.InvariantCulture, "Alignment spot ID {0}, m/z {1}", spot.MasterAlignmentID, mass);
            return string.IsNullOrWhiteSpace(spot.Name) ? header : $"{header}, {spot.Name}";
        }

        public void SwitchViewToAllSpectrum() {
            _upperSpectrumModel.IsVisible.Value = true;
            _upperDifferenceModel.IsVisible.Value = false;
            _upperProductModel.IsVisible.Value = false;
        }

        public void SwitchViewToCompareSpectrum() {
            _upperSpectrumModel.IsVisible.Value = false;
            _upperDifferenceModel.IsVisible.Value = true;
            _upperProductModel.IsVisible.Value = true;
        }

        private sealed class TargetSpectraManager : IDisposable {
            private readonly double _ms2Tolerance = .05d;

            private readonly AnalysisFileBeanModelCollection _files;
            private CompositeDisposable? _disposables = new CompositeDisposable();

            public TargetSpectraManager(IReadOnlyReactiveProperty<AlignmentSpotPropertyModel?> target, AnalysisFileBeanModelCollection files, IObservable<MsScanMatchResult?> matchResult, AlignmentSpotSpectraLoader loader) {
                _files = files ?? throw new ArgumentNullException(nameof(files));

                SelectedFile = target.Select(t => t != null && files.FindByID(t.RepresentativeFileID) is AnalysisFileBeanModel repFile ? repFile : files.AnalysisFiles[0]).ToReactiveProperty().AddTo(_disposables);
                MsSpectrum emptySpectrum = new MsSpectrum(new List<SpectrumPeak>(0));
                ReferenceSpectrum = matchResult.DefaultIfNull(loader.LoadReferenceSpectrumAsObservable, Observable.Return(emptySpectrum)).SelectSwitch(x => x!).ToReadOnlyReactivePropertySlim(emptySpectrum).AddTo(_disposables);
                var dictionary = loader.LoadSpectraAsObservable(files, target);
                foreach (var rp in dictionary.Values) {
                    _disposables.Add(rp);
                }
                CurrentSpectrum = SelectedFile.DefaultIfNull(file => dictionary[file], Observable.Return(emptySpectrum)).Switch().ToReadOnlyReactivePropertySlim(emptySpectrum).AddTo(_disposables);

                DifferenceSpectrum = ReferenceSpectrum.CombineLatest(CurrentSpectrum, (r, c) => c.Difference(r, _ms2Tolerance)).ToReadOnlyReactivePropertySlim(emptySpectrum).AddTo(_disposables);
                ProductSpectrum = ReferenceSpectrum.CombineLatest(CurrentSpectrum, (r, c) => c.Product(r, _ms2Tolerance)).ToReadOnlyReactivePropertySlim(emptySpectrum).AddTo(_disposables);
            }

            public ReadOnlyObservableCollection<AnalysisFileBeanModel> Files => _files.AnalysisFiles;
            public ReactiveProperty<AnalysisFileBeanModel?> SelectedFile { get; }
            public ReadOnlyReactivePropertySlim<MsSpectrum> ReferenceSpectrum { get; }
            public ReadOnlyReactivePropertySlim<MsSpectrum> CurrentSpectrum { get; }
            public ReadOnlyReactivePropertySlim<MsSpectrum> DifferenceSpectrum { get; }
            public ReadOnlyReactivePropertySlim<MsSpectrum> ProductSpectrum { get; }

            public ReactiveAxisManager<double> GetHorizontalAxis(PropertySelector<SpectrumPeak, double> selector) {
                var horizontalRangeSource = new[]
                {
                    CurrentSpectrum.Select(msSpectrum => msSpectrum.GetSpectrumRange(selector.Selector)),
                    ReferenceSpectrum.Select(msSpectrum => msSpectrum.GetSpectrumRange(selector.Selector)),
                }.CombineLatest(xs => xs.Aggregate((x, y) => (Math.Min(x.Item1, y.Item1), Math.Max(x.Item2, y.Item2))));
                var horizontalAxis = horizontalRangeSource.ToReactiveContinuousAxisManager<double>(new ConstantMargin(40));
                return horizontalAxis;
            }

            public void Dispose() {
                _disposables?.Dispose();
                _disposables?.Clear();
                _disposables = null;
            }
        }
    }
}
