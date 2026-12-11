using CompMs.App.Msdial.Model.Table;
using CompMs.App.Msdial.ViewModel.Search;
using CompMs.App.Msdial.ViewModel.Service;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;

namespace CompMs.App.Msdial.ViewModel.Table
{
    internal abstract class PeakSpotTableViewModelBase : ViewModelBase
    {
        private readonly IPeakSpotTableModelBase _model;

        public PeakSpotTableViewModelBase(IPeakSpotTableModelBase model, PeakSpotNavigatorViewModel peakSpotNavigatorViewModel, ICommand setUnknownCommand, UndoManagerViewModel undoManagerViewModel) {
            _model = model ?? throw new ArgumentNullException(nameof(model));
            PeakSpotNavigatorViewModel = peakSpotNavigatorViewModel ?? throw new ArgumentNullException(nameof(peakSpotNavigatorViewModel));
            SetUnknownCommand = setUnknownCommand ?? throw new ArgumentNullException(nameof(setUnknownCommand));
            UndoManagerViewModel = undoManagerViewModel ?? throw new ArgumentNullException(nameof(undoManagerViewModel));
            PeakSpotsView = CollectionViewSource.GetDefaultView(model.PeakSpots);
            CurationTagLayout = new CurationTagLayout(CurationTags, CurationTagPresentationPreferences.Default).AddTo(Disposables);
            TagFilter = new PeakSpotTagFilterViewModel(CurationTagLayout.OrderedDefinitions, PeakSpotNavigatorViewModel.TagFilter).AddTo(Disposables);
            CustomCurationTags = new ListCollectionView((IList)CurationTags.Definitions) {
                Filter = definition => definition is PeakSpotTagDefinition tag && tag.CanonicalName is null,
            };
            CurationTagEditor = new CurationTagEditorViewModel(CurationTags).AddTo(Disposables);
            // Only the rows the filters leave in the table are marked; with no filter set, that is every row.
            MarkAllAsConfirmedCommand = new ReactiveCommand().WithSubscribe(() => model.MarkAllAsConfirmed(PeakSpotsView.Cast<object>())).AddTo(Disposables);
            MarkAllAsUnconfirmedCommand = new ReactiveCommand().WithSubscribe(() => model.MarkAllAsUnconfirmed(PeakSpotsView.Cast<object>())).AddTo(Disposables);
            SwitchTagCommand = new ReactiveCommand<PeakSpotTag>().WithSubscribe(model.SwitchTag).AddTo(Disposables);
        }

        public ICollectionView PeakSpotsView { get; }
        public PeakSpotTagRegistry CurationTags => _model.CurationTags;
        public CurationTagLayout CurationTagLayout { get; }
        public PeakSpotTagFilterViewModel TagFilter { get; }
        public ICollectionView CustomCurationTags { get; }
        public CurationTagEditorViewModel CurationTagEditor { get; }

        public IReactiveProperty Target => _model.Target;
        public PeakSpotNavigatorViewModel PeakSpotNavigatorViewModel { get; }

        public ICommand SetUnknownCommand { get; }
        public UndoManagerViewModel UndoManagerViewModel { get; }
        public ReactiveCommand MarkAllAsConfirmedCommand { get; }
        public ReactiveCommand MarkAllAsUnconfirmedCommand { get; }
        public ReactiveCommand<PeakSpotTag> SwitchTagCommand { get; }
    }
}
