using CompMs.App.Msdial.Model.Search;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;

namespace CompMs.App.Msdial.ViewModel.Table;

internal sealed class PeakSpotTagFilterViewModel : ViewModelBase {
    public PeakSpotTagFilterViewModel(ReadOnlyObservableCollection<PeakSpotTagDefinition> definitions, PeakSpotTagSearchQueryBuilderModel model) {
        Tags = definitions.ToReadOnlyReactiveCollection(definition => new TagCondition(definition, model)).AddTo(Disposables);
        ClearCommand = new DelegateCommand(model.Reset);
    }

    public ReadOnlyReactiveCollection<TagCondition> Tags { get; }
    public ICommand ClearCommand { get; }

    public sealed class TagCondition : BindableBase {
        private readonly PeakSpotTagSearchQueryBuilderModel _model;

        public TagCondition(PeakSpotTagDefinition definition, PeakSpotTagSearchQueryBuilderModel model) {
            Definition = definition;
            _model = model;
            PropertyChangedEventManager.AddHandler(model, OnQueryChanged, nameof(model.Query));
        }

        public PeakSpotTagDefinition Definition { get; }

        public bool IsIncluded {
            get => _model.GetCondition(Definition.Tag) == PeakSpotTagFilterCondition.Include;
            set => SetCondition(PeakSpotTagFilterCondition.Include, value);
        }

        public bool IsExcluded {
            get => _model.GetCondition(Definition.Tag) == PeakSpotTagFilterCondition.Exclude;
            set => SetCondition(PeakSpotTagFilterCondition.Exclude, value);
        }

        private void SetCondition(PeakSpotTagFilterCondition condition, bool enabled) {
            if (enabled) {
                _model.SetCondition(Definition.Tag, condition);
            }
            else if (_model.GetCondition(Definition.Tag) == condition) {
                _model.SetCondition(Definition.Tag, PeakSpotTagFilterCondition.Unspecified);
            }
        }

        private void OnQueryChanged(object sender, PropertyChangedEventArgs e) {
            OnPropertyChanged(nameof(IsIncluded));
            OnPropertyChanged(nameof(IsExcluded));
        }
    }
}
