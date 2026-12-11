using CompMs.App.Msdial.Properties;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.ObjectModel;
using System.Configuration;
using System.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

internal sealed class CurationTagDefaultsViewModel : BindableBase {
    private readonly Settings _settings;
    private readonly PeakSpotTagRegistry _original;
    private string _errorMessage = string.Empty;

    public CurationTagDefaultsViewModel(Settings settings) {
        _settings = settings;
        _original = settings.LoadCurationTagDefaults();
        Tags = new ObservableCollection<TagRow>(_original.Definitions.Select(tag => new TagRow(tag)));
    }

    public ObservableCollection<TagRow> Tags { get; }

    public string ErrorMessage {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public TagRow AddTag() {
        var row = new TagRow();
        Tags.Add(row);
        return row;
    }

    public bool Save() {
        var defaults = new PeakSpotTagRegistry(_original.Snapshot());
        try {
            foreach (var tag in Tags) {
                if (tag.Id is int id) {
                    defaults.UpdateDisplay(id, tag.Label, tag.Glyph);
                }
                else {
                    defaults.Create(tag.Label, tag.Glyph);
                }
            }
            _settings.SaveCurationTagDefaults(defaults);
            ErrorMessage = string.Empty;
            return true;
        }
        catch (ArgumentException ex) {
            ErrorMessage = ex.Message;
        }
        catch (ConfigurationErrorsException ex) {
            ErrorMessage = $"Could not save personal curation tag defaults. {ex.Message}";
        }
        return false;
    }

    public sealed class TagRow {
        public TagRow(PeakSpotTagDefinition? definition = null) {
            Id = definition?.Id;
            CanonicalName = definition?.CanonicalName;
            Label = definition?.Label ?? string.Empty;
            Glyph = definition?.Glyph ?? string.Empty;
        }

        public int? Id { get; }
        public string? CanonicalName { get; }
        public string Label { get; set; }
        public string Glyph { get; set; }
    }
}
