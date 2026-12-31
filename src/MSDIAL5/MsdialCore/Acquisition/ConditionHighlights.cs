using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// Builds the short list of values a window shows first, by picking them out of the sections a reader made.
/// </summary>
internal sealed class ConditionHighlights
{
    private readonly IReadOnlyList<ConditionSection> _sections;
    private readonly List<ConditionItem> _items = new List<ConditionItem>();

    public ConditionHighlights(IReadOnlyList<ConditionSection> sections) {
        _sections = sections;
    }

    public IReadOnlyList<ConditionItem> Items => _items;

    /// <summary>Adds the method file by its name; the full path goes in the item's detail.</summary>
    public ConditionHighlights AddFile(string label, string? path) {
        if (!string.IsNullOrWhiteSpace(path)) {
            var name = FileName(path!);
            _items.Add(new ConditionItem(label, name, detail: name == path!.Trim() ? null : path.Trim()));
        }
        return this;
    }

    /// <summary>Adds the first item named <paramref name="itemName"/> in a section whose name <paramref name="sectionName"/> accepts.</summary>
    public ConditionHighlights Add(string label, Func<string, bool> sectionName, string itemName, string? defaultUnit = null) {
        var item = _sections.Where(s => sectionName(s.Name))
            .SelectMany(s => s.Items)
            .FirstOrDefault(i => i.Name.Equals(itemName, StringComparison.OrdinalIgnoreCase) && i.Value.Length > 0);
        if (item is not null && _items.All(i => i.Name != label)) {
            _items.Add(new ConditionItem(label, item.Value, item.Unit ?? defaultUnit));
        }
        return this;
    }

    public ConditionHighlights Add(string label, string value, string? unit = null) {
        if (!string.IsNullOrWhiteSpace(value) && _items.All(i => i.Name != label)) {
            _items.Add(new ConditionItem(label, value, unit));
        }
        return this;
    }

    /// <summary>The gradient's last time, for a method that records no run time.</summary>
    public ConditionHighlights AddGradientEnd(IReadOnlyList<GradientStep> gradient) {
        if (gradient.Count > 0 && _items.All(i => i.Name != "Run time")) {
            Add("Gradient length", ShimadzuLcdConditionsReader.Format(gradient.Max(s => s.TimeMinutes)), "min");
        }
        return this;
    }

    /// <summary>The last part of a Windows or POSIX path, whichever separator the file recorded.</summary>
    public static string FileName(string path) {
        var trimmed = path.Trim().TrimEnd('\\', '/');
        var index = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return index >= 0 ? trimmed.Substring(index + 1) : trimmed;
    }

    public static Func<string, bool> Named(string name) => s => s.Equals(name, StringComparison.OrdinalIgnoreCase);
    public static Func<string, bool> EndsWith(string end) => s => s.EndsWith(end, StringComparison.OrdinalIgnoreCase);
    public static Func<string, bool> Contains(string part) => s => s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
}
