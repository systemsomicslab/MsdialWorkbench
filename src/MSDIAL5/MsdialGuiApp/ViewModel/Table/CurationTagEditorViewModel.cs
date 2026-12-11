using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Reactive.Disposables;

namespace CompMs.App.Msdial.ViewModel.Table;

internal sealed class CurationTagEditorViewModel : ViewModelBase {
    private readonly PeakSpotTagRegistry _registry;
    private readonly ObservableCollection<TagOption> _options;
    private TagOption _selectedOption;
    private string _label = string.Empty;
    private string _glyph = string.Empty;
    private string _errorMessage = string.Empty;

    public CurationTagEditorViewModel(PeakSpotTagRegistry registry) {
        _registry = registry;
        _selectedOption = new TagOption(null, "New custom tag");
        _options = [_selectedOption, ..registry.Definitions.Select(definition => new TagOption(definition.Id, definition.Label))];
        Options = new ReadOnlyObservableCollection<TagOption>(_options);

        var observableDefinitions = (INotifyCollectionChanged)registry.Definitions;
        observableDefinitions.CollectionChanged += OnDefinitionsChanged;
        Disposables.Add(Disposable.Create(() => observableDefinitions.CollectionChanged -= OnDefinitionsChanged));
    }

    public ReadOnlyObservableCollection<TagOption> Options { get; }

    public TagOption SelectedOption {
        get => _selectedOption;
        set {
            if (value is not null && SetProperty(ref _selectedOption, value)) {
                LoadFields();
                ErrorMessage = string.Empty;
                OnPropertyChanged(nameof(CanonicalName));
                OnPropertyChanged(nameof(SaveLabel));
            }
        }
    }

    public string Label {
        get => _label;
        set => SetProperty(ref _label, value);
    }

    public string Glyph {
        get => _glyph;
        set => SetProperty(ref _glyph, value);
    }

    public string? CanonicalName => SelectedOption.Id is int id ? _registry.Find(id)?.CanonicalName : null;
    public string SaveLabel => SelectedOption.Id is null ? "Create tag" : "Apply changes";

    public string ErrorMessage {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public bool Save() {
        try {
            if (SelectedOption.Id is int id) {
                _registry.UpdateDisplay(id, Label, Glyph);
            }
            else {
                _registry.Create(Label, Glyph);
            }
        }
        catch (ArgumentException error) {
            ErrorMessage = error.Message;
            return false;
        }

        LoadFields();
        ErrorMessage = string.Empty;
        return true;
    }

    private void LoadFields() {
        var definition = SelectedOption.Id is int id ? _registry.Find(id) : null;
        Label = definition?.Label ?? string.Empty;
        Glyph = definition?.Glyph ?? string.Empty;
    }

    private void OnDefinitionsChanged(object? sender, NotifyCollectionChangedEventArgs e) {
        if (e.NewItems?[0] is not PeakSpotTagDefinition definition) {
            return;
        }
        if (e.Action == NotifyCollectionChangedAction.Add) {
            _options.Add(new TagOption(definition.Id, definition.Label));
            return;
        }
        if (e.OldItems?[0] is PeakSpotTagDefinition previous) {
            _options.Single(option => option.Id == definition.Id).Label = definition.Label;
            if (SelectedOption.Id == definition.Id && Label == previous.Label && Glyph == previous.Glyph) {
                LoadFields();
            }
        }
    }

    internal sealed class TagOption(int? id, string label) : BindableBase {
        private string _label = label;

        public int? Id { get; } = id;

        public string Label {
            get => _label;
            set => SetProperty(ref _label, value);
        }
    }
}
