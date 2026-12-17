using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace CompMs.App.Msdial.Model.Table;

internal sealed class CurationTagPresentationPreferences {
    private static readonly Lazy<CurationTagPresentationPreferences> ApplicationPreferences = new(Load);
    private readonly Action<string>? _save;
    private readonly HashSet<int> _pinned;
    private List<int> _order;

    public CurationTagPresentationPreferences(string? saved = null, Action<string>? save = null) {
        _save = save;
        var sections = saved?.Split(';');
        _pinned = sections is { Length: 2 } ? new HashSet<int>(ParseIds(sections[0])) : [PeakSpotTag.CONFIRMED.Id];
        _order = sections is { Length: 2 } ? ParseIds(sections[1]).Distinct().ToList() : [];
    }

    public static CurationTagPresentationPreferences Default => ApplicationPreferences.Value;
    public IReadOnlyList<int> Order => _order;
    public event EventHandler<EventArgs>? Changed;

    public bool IsPinned(int id) => _pinned.Contains(id);

    public void SetPinned(int id, bool pinned) {
        if (pinned ? _pinned.Add(id) : _pinned.Remove(id)) {
            Save();
        }
    }

    public void SetOrder(IReadOnlyList<int> order) {
        // Keep IDs from other projects in the personal preferences for when those projects reopen.
        var currentProjectIds = new HashSet<int>(order);
        var remaining = new Queue<int>(order);
        var updated = _order.Select(id => currentProjectIds.Contains(id) ? remaining.Dequeue() : id).ToList();
        updated.AddRange(remaining);
        _order = updated;
        Save();
    }

    private void Save() {
        _save?.Invoke(FormatIds(_pinned.OrderBy(id => id)) + ";" + FormatIds(_order));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static IEnumerable<int> ParseIds(string value) {
        foreach (var token in value.Split(',')) {
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0) {
                yield return id;
            }
        }
    }

    private static string FormatIds(IEnumerable<int> ids) => string.Join(",", ids.Select(id => id.ToString(CultureInfo.InvariantCulture)));

    private static CurationTagPresentationPreferences Load() {
        string? saved = null;
        try {
            saved = Properties.Settings.Default.CurationTagPresentation;
        }
        catch (ConfigurationErrorsException error) {
            Trace.TraceWarning(error.Message);
        }

        return new CurationTagPresentationPreferences(saved, value => {
            try {
                Properties.Settings.Default.CurationTagPresentation = value;
                Properties.Settings.Default.Save();
            }
            catch (ConfigurationErrorsException error) {
                Trace.TraceWarning(error.Message);
            }
        });
    }
}
