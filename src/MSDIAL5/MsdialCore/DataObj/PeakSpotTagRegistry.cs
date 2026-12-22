using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Xml;

namespace CompMs.MsdialCore.DataObj;

public sealed class PeakSpotTagRegistry {
    internal const int MinCustomId = 1000;
    private readonly ObservableCollection<PeakSpotTagDefinition> _definitions;
    private readonly object _gate = new();

    public PeakSpotTagRegistry(IEnumerable<PeakSpotTagDefinition>? savedDefinitions = null) {
        var saved = savedDefinitions?.Where(d => d is not null && IsValidId(d.Id) && !string.IsNullOrWhiteSpace(d.Label))
            .GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First()) ?? new Dictionary<int, PeakSpotTagDefinition>();
        _definitions = new ObservableCollection<PeakSpotTagDefinition>(PeakSpotTag.AllTypes().Select(tag =>
            saved.TryGetValue(tag.Id, out var definition) ? definition : new PeakSpotTagDefinition(tag.Id, tag.Label, DefaultGlyph(tag))));
        foreach (var custom in saved.Values.Where(d => d.Id >= MinCustomId)) {
            _definitions.Add(custom);
        }
        Definitions = new ReadOnlyObservableCollection<PeakSpotTagDefinition>(_definitions);
    }

    // Observe changes on the owning UI thread. Use Snapshot() from result and project writers.
    public ReadOnlyObservableCollection<PeakSpotTagDefinition> Definitions { get; }

    public PeakSpotTagDefinition Create(string label, string glyph) {
        label = ValidateLabel(label);
        lock (_gate) {
            int id;
            do {
                // Leave space for built-ins and avoid predictable reuse between projects.
                id = BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0) & int.MaxValue;
            } while (id < MinCustomId || Find(id) is not null);

            var definition = new PeakSpotTagDefinition(id, label, NormalizeGlyph(label, glyph));
            _definitions.Add(definition);
            return definition;
        }
    }

    public bool UpdateDisplay(int id, string label, string glyph) {
        label = ValidateLabel(label);
        lock (_gate) {
            var definition = Find(id);
            if (definition is null) {
                return false;
            }
            glyph = NormalizeGlyph(label, glyph, definition);
            if (label != definition.Label || glyph != definition.Glyph) {
                _definitions[_definitions.IndexOf(definition)] = new PeakSpotTagDefinition(id, label, glyph);
            }
            return true;
        }
    }

    public PeakSpotTagDefinition? Find(int id) {
        lock (_gate) {
            return _definitions.FirstOrDefault(d => d.Id == id);
        }
    }

    public PeakSpotTagDefinition[] Snapshot() {
        lock (_gate) {
            return _definitions.ToArray();
        }
    }

    internal static bool IsValidId(int id) => id >= MinCustomId || PeakSpotTag.GetById(id) is not null;

    private static string ValidateLabel(string label) {
        if (string.IsNullOrWhiteSpace(label)) {
            throw new ArgumentException("Enter a tag name.", nameof(label));
        }
        return ValidateXmlText(label, nameof(label));
    }

    private static string NormalizeGlyph(string label, string glyph, PeakSpotTagDefinition? previous = null) {
        if (string.IsNullOrWhiteSpace(glyph)) {
            return DefaultGlyph(label);
        }
        glyph = ValidateXmlText(glyph, nameof(glyph));
        var usesAutomaticDefault = previous is { IsAutomatic: true } && glyph == DefaultGlyph(previous.Tag);
        if (glyph != previous?.Glyph && !usesAutomaticDefault && StringInfo.ParseCombiningCharacters(glyph).Length != 1) {
            throw new ArgumentException("Enter one character for the glyph.", nameof(glyph));
        }
        return glyph;
    }

    private static string ValidateXmlText(string value, string parameter) {
        try {
            return XmlConvert.VerifyXmlChars(value.Trim());
        }
        catch (XmlException ex) {
            throw new ArgumentException("Tag text contains an unsupported character.", parameter, ex);
        }
    }

    public static string DefaultGlyph(PeakSpotTag tag) {
        if (tag.Equals(PeakSpotTag.SUSPECTED_IN_SOURCE_FRAGMENT)) {
            return "IF";
        }
        if (tag.IsAutomatic) {
            return "RT";
        }
        if (tag.Equals(PeakSpotTag.CONFIRMED)) {
            return "+";
        }
        if (tag.Equals(PeakSpotTag.MISANNOTATION)) {
            return "M";
        }
        return DefaultGlyph(tag.Label);
    }

    internal static string DefaultGlyph(string label) => StringInfo.GetNextTextElement(label);
}
