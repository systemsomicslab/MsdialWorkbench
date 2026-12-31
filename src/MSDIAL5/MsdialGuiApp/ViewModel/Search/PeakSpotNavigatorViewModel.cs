using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.Utility;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Linq;
using System.Windows.Data;

namespace CompMs.App.Msdial.ViewModel.Search
{
    internal sealed class PeakSpotNavigatorViewModel : ViewModelBase
    {
        private readonly PeakSpotNavigatorModel _model;

        public PeakSpotNavigatorViewModel(PeakSpotNavigatorModel model) {
            _model = model;
            SelectedAnnotationLabel = model
                .ToReactivePropertySlimAsSynchronized(m => m.SelectedAnnotationLabel)
                .AddTo(Disposables);
            PeakFilterViewModel = new PeakFilterViewModel(model.PeakFilters.ToArray()).AddTo(Disposables);
            ResetFiltersCommand = new ReactiveCommand().AddTo(Disposables);
            ResetFiltersCommand.Subscribe(_ => model.ResetFilters()).AddTo(Disposables);

            AmplitudeLowerValue = model.AmplitudeFilterModel
                .ToReactivePropertyAsSynchronized(m => m.Lower)
                .AddTo(Disposables);
            AmplitudeUpperValue = model.AmplitudeFilterModel
                .ToReactivePropertyAsSynchronized(m => m.Upper)
                .AddTo(Disposables);
            AmplitudeLowerValue.SetValidateNotifyError(v => AmplitudeUpperValue.Value >= v ? null : "Too large");
            AmplitudeUpperValue.SetValidateNotifyError(v => AmplitudeLowerValue.Value <= v ? null : "Too small");
            ValueFilterViewModels = model.ValueFilterModels.ToReadOnlyReactiveCollection(m => new ValueFilterViewModel(m)).AddTo(Disposables);
            KeywordFilterViewModels = model.KeywordFilterModels.ToReadOnlyReactiveCollection(m => new KeywordFilterViewModel(m)).AddTo(Disposables);

            PeakSpotsView = CollectionViewSource.GetDefaultView(model.PeakSpots);

            // A click on a check box or a tag condition is a single change and refreshes at once.
            var singleChanges = new[]
            {
                PeakFilterViewModel.CheckedFilter.ToUnit(),
                TagFilter.ObserveProperty(builder => builder.Query, isPushCurrentValueAtFirst: false).ToUnit(),
            }.Merge().Publish();
            // Typing in a filter box and dragging a slider change a filter many times a second, and each refresh
            // re-filters every spot and rebuilds the table rows: these refresh at once after a pause, and the changes
            // that follow quickly are gathered into one refresh.
            var continuousChanges = new[]
            {
                AmplitudeLowerValue.ToUnit(),
                AmplitudeUpperValue.ToUnit(),
                ValueFilterViewModels.ObserveElementObservableProperty(vm => vm.ObserveChanged).ToUnit(),
                KeywordFilterViewModels.ObserveElementObservableProperty(vm => vm.ObserveChanged).ToUnit(),
            }.Merge().Publish();

            // The navigator model holds back the refresh of a view in an edit transaction until that edit ends,
            // and reports a failed refresh without throwing, so these subscriptions keep going.
            var refreshLimiter = new RefreshRateLimiter(model.RefreshCollectionViews, MinimumRefreshInterval).AddTo(Disposables);
            singleChanges
                .ObserveOnUIDispatcher()
                .Subscribe(_ => refreshLimiter.RequestNow())
                .AddTo(Disposables);
            continuousChanges
                .ObserveOnUIDispatcher()
                .Subscribe(_ => refreshLimiter.Request())
                .AddTo(Disposables);
            Disposables.Add(singleChanges.Connect());
            Disposables.Add(continuousChanges.Connect());
        }

        // At most five refreshes a second while typing or dragging; short enough not to be noticed after the last change.
        private static readonly TimeSpan MinimumRefreshInterval = TimeSpan.FromMilliseconds(200);

        public ReactivePropertySlim<string?> SelectedAnnotationLabel { get; }

        public ICollectionView PeakSpotsView { get; }

        public ReactiveCommand ResetFiltersCommand { get; }

        public ReactiveProperty<double> AmplitudeLowerValue { get; }
        public ReactiveProperty<double> AmplitudeUpperValue { get; }
        public ReadOnlyReactiveCollection<ValueFilterViewModel> ValueFilterViewModels { get; }
        public ReadOnlyReactiveCollection<KeywordFilterViewModel> KeywordFilterViewModels { get; }

        public PeakFilterViewModel PeakFilterViewModel { get; }
        public PeakSpotTagSearchQueryBuilderModel TagFilter => _model.TagSearchQueryBuilder;
    }
}
