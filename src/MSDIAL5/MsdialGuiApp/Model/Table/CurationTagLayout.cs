using CompMs.App.Msdial.Model.DataObj;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;

namespace CompMs.App.Msdial.Model.Table;

public sealed class CurationTagLayout : IDisposable {
    public const int MaxPinnedTags = 4;
    private readonly PeakSpotTagRegistry _registry;
    private readonly CurationTagPresentationPreferences _preferences;
    private readonly ObservableCollection<PeakSpotTagDefinition> _orderedDefinitions = [];

    internal CurationTagLayout(PeakSpotTagRegistry registry, CurationTagPresentationPreferences preferences) {
        _registry = registry;
        _preferences = preferences;
        OrderedDefinitions = new ReadOnlyObservableCollection<PeakSpotTagDefinition>(_orderedDefinitions);
        Refresh();
        ((INotifyCollectionChanged)_registry.Definitions).CollectionChanged += OnDefinitionsChanged;
        _preferences.Changed += OnPreferencesChanged;
    }

    public ReadOnlyObservableCollection<PeakSpotTagDefinition> OrderedDefinitions { get; }
    public event EventHandler<EventArgs>? Changed;

    public bool IsPinned(int id) => EffectivePins().Any(d => d.Id == id);

    public bool CanPin(int id) => _orderedDefinitions.Any(d => d.Id == id)
        && (IsPinned(id) || EffectivePins().Count() < MaxPinnedTags);

    public void SetPinned(int id, bool pinned) {
        if (!pinned || CanPin(id)) {
            _preferences.SetPinned(id, pinned);
        }
    }

    public bool CanMove(int id, int offset) {
        int index = IndexOf(id);
        return index >= 0 && index + offset >= 0 && index + offset < _orderedDefinitions.Count;
    }

    public void Move(int id, int offset) {
        if (offset == 0 || !CanMove(id, offset)) {
            return;
        }
        var orderedIds = OrderedDefinitions.Select(d => d.Id).ToList();
        int index = IndexOf(id);
        orderedIds.RemoveAt(index);
        orderedIds.Insert(index + offset, id);
        _preferences.SetOrder(orderedIds);
    }

    public CurationTagRow GetRow(IPeakSpotTagEditable row) {
        var applied = row.SelectedTags;
        var appliedIds = new HashSet<int>(applied.Select(t => t.Id));
        var pinned = EffectivePins().ToArray();
        var reservedIds = new HashSet<int>(pinned.Select(d => d.Id));
        var orphaned = applied.Where(t => IndexOf(t.Id) < 0)
            .Select(t => row.FindResultTagDefinition(t.Id)
                ?? new PeakSpotTagDefinition(t.Id, t.Label, PeakSpotTagRegistry.DefaultGlyph(t)));
        var available = OrderedDefinitions.Where(d => !d.IsAutomatic || appliedIds.Contains(d.Id)).Concat(orphaned);
        var visible = pinned.Concat(available.Where(d => appliedIds.Contains(d.Id) && !reservedIds.Contains(d.Id)))
            .Take(MaxPinnedTags).ToArray();
        return new CurationTagRow(visible, available.ToArray(), appliedIds.Count - visible.Count(d => appliedIds.Contains(d.Id)));
    }

    private IEnumerable<PeakSpotTagDefinition> EffectivePins() =>
        OrderedDefinitions.Where(d => _preferences.IsPinned(d.Id)).Take(MaxPinnedTags);

    private int IndexOf(int id) {
        for (int i = 0; i < _orderedDefinitions.Count; i++) {
            if (_orderedDefinitions[i].Id == id) {
                return i;
            }
        }
        return -1;
    }

    private void OnDefinitionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();
    private void OnPreferencesChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh() {
        var positions = _preferences.Order.Distinct().Select((id, index) => (id, index))
            .ToDictionary(entry => entry.id, entry => entry.index);
        var ordered = _registry.Definitions.OrderBy(d => positions.TryGetValue(d.Id, out var index) ? index : int.MaxValue)
            .ThenBy(d => d.IsAutomatic).ToArray();

        for (int i = 0; i < ordered.Length; i++) {
            var definition = ordered[i];
            int currentIndex = IndexOf(definition.Id);
            if (currentIndex < 0) {
                _orderedDefinitions.Insert(i, definition);
                continue;
            }
            if (currentIndex != i) {
                _orderedDefinitions.Move(currentIndex, i);
            }
            if (_orderedDefinitions[i] != definition) {
                _orderedDefinitions[i] = definition;
            }
        }
        while (_orderedDefinitions.Count > ordered.Length) {
            _orderedDefinitions.RemoveAt(_orderedDefinitions.Count - 1);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() {
        ((INotifyCollectionChanged)_registry.Definitions).CollectionChanged -= OnDefinitionsChanged;
        _preferences.Changed -= OnPreferencesChanged;
    }
}

public sealed class CurationTagRow {
    internal CurationTagRow(IReadOnlyList<PeakSpotTagDefinition> visibleTags, IReadOnlyList<PeakSpotTagDefinition> popupTags, int hiddenAppliedCount) {
        VisibleTags = visibleTags;
        PopupTags = popupTags;
        HiddenAppliedCount = hiddenAppliedCount;
    }

    public IReadOnlyList<PeakSpotTagDefinition> VisibleTags { get; }
    public IReadOnlyList<PeakSpotTagDefinition> PopupTags { get; }
    public int HiddenAppliedCount { get; }
}
