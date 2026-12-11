using CompMs.MsdialCore.Algorithm.Annotation.LipidRt;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace CompMs.MsdialCore.DataObj
{
    /// <summary>
    /// The "_tags.xml" file written beside a peak result (.pai2), an alignment result and a spectrum feature result:
    /// the tags of every peak, who set each tag, and the tags a person removed after a tool had set them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The file is the human-readable entry point to the tags: the GUI reloads it, and external tools read and write
    /// tags through it. It looks like this:
    /// <code>
    /// &lt;PeakSpotTags&gt;
    ///   &lt;Definitions&gt;&lt;Tag&gt;&lt;Id&gt;1&lt;/Id&gt;&lt;Label&gt;Confirmed&lt;/Label&gt;&lt;/Tag&gt;...&lt;/Definitions&gt;
    ///   &lt;Peaks&gt;
    ///     &lt;Peak Id="123"&gt;
    ///       &lt;Tag&gt;3&lt;/Tag&gt;                                   (a person's tag: no source)
    ///       &lt;Tag Source="MsdialLipidRtCheck/1.0"&gt;6&lt;/Tag&gt;   (set by a tool)
    ///       &lt;Suppressed Source="User"&gt;1&lt;/Suppressed&gt;       (a person removed a tool's tag; no tool sets it again)
    ///     &lt;/Peak&gt;
    ///   &lt;/Peaks&gt;
    /// &lt;/PeakSpotTags&gt;
    /// </code>
    /// </para>
    /// <para>
    /// Definitions record the result's display labels. An open project uses its current definitions where an ID
    /// is shared. Older versions read the tag IDs they know. When loading a legacy result, a Confirmed tag whose
    /// source identifies the lipid RT check becomes an RT pass and keeps its source.
    /// </para>
    /// <para>
    /// A peak with only suppressions is written too, because the suppression is what stops a tool from setting the tag
    /// again; an older reader sees it as a peak without tags.
    /// </para>
    /// </remarks>
    public static class PeakSpotTagXml
    {
        public const string SourceAttribute = "Source";

        /// <summary>The tag file for the given objects; only objects with a tag or a suppression get a Peak element.</summary>
        public static XElement Create<T>(IEnumerable<T> items, Func<T, int> id, Func<T, PeakSpotTagCollection> tags, PeakSpotTagRegistry? projectTags = null) {
            var definitions = new Dictionary<int, PeakSpotTagDefinition>();
            var seenSnapshots = new HashSet<IReadOnlyDictionary<int, PeakSpotTagDefinition>>();
            var peaksElement = new XElement("Peaks");
            foreach (var item in items) {
                var collection = tags(item);
                if (collection?.ResultDefinitions is { } snapshot && seenSnapshots.Add(snapshot)) {
                    foreach (var definition in snapshot.Values) {
                        definitions[definition.Id] = definition;
                    }
                }
                if (collection is null || !collection.HasEntries()) {
                    continue;
                }
                var peakElement = new XElement("Peak");
                peakElement.SetAttributeValue("Id", id(item));
                foreach (var tag in collection.Selected) {
                    AddUsedDefinition(tag, definitions);
                    var tagElement = new XElement("Tag", tag.Id);
                    var source = collection.GetSource(tag);
                    if (!string.IsNullOrEmpty(source)) {
                        tagElement.SetAttributeValue(SourceAttribute, source);
                    }
                    peakElement.Add(tagElement);
                }
                foreach (var tag in collection.Suppressed) {
                    AddUsedDefinition(tag, definitions);
                    var suppressedElement = new XElement("Suppressed", tag.Id);
                    var source = collection.GetSuppressionSource(tag);
                    if (!string.IsNullOrEmpty(source)) {
                        suppressedElement.SetAttributeValue(SourceAttribute, source);
                    }
                    peakElement.Add(suppressedElement);
                }
                peaksElement.Add(peakElement);
            }
            // Any result-only definition is kept. An open project's definition takes precedence for the same ID.
            foreach (var definition in (projectTags ?? new PeakSpotTagRegistry(definitions.Values)).Snapshot()) {
                definitions[definition.Id] = definition;
            }
            var defsElement = new XElement("Definitions", definitions.Values.OrderBy(d => d.Id).Select(WriteDefinition));
            return new XElement("PeakSpotTags", defsElement, peaksElement);
        }

        private static void AddUsedDefinition(PeakSpotTag tag, Dictionary<int, PeakSpotTagDefinition> definitions) {
            if (tag.Id >= PeakSpotTagRegistry.MinCustomId && !definitions.ContainsKey(tag.Id)) {
                definitions.Add(tag.Id, new PeakSpotTagDefinition(tag.Id, tag.Label, PeakSpotTagRegistry.DefaultGlyph(tag)));
            }
        }

        private static XElement WriteDefinition(PeakSpotTagDefinition definition) {
            var element = new XElement("Tag", new XElement("Id", definition.Id), new XElement("Label", definition.Label));
            if (definition.CanonicalName is null || definition.Glyph != PeakSpotTagRegistry.DefaultGlyph(definition.Tag)) {
                element.Add(new XElement("Glyph", definition.Glyph));
            }
            if (definition.CanonicalName is { } canonicalName && definition.Label != canonicalName) {
                element.Add(new XElement("CanonicalName", canonicalName));
            }
            return element;
        }

        /// <summary>
        /// Sets the tags the file records on the given objects. Objects the file does not name are left as they are, and
        /// a tag without a supported definition is skipped.
        /// </summary>
        public static void Apply<T>(XElement document, IEnumerable<T> items, Func<T, int> id, Func<T, PeakSpotTagCollection> tags, PeakSpotTagRegistry? projectTags = null) {
            var definitions = ReadDefinitions(document);
            var projectDefinitions = projectTags?.Snapshot().ToDictionary(d => d.Id);
            var records = Read(document, value => {
                if (projectDefinitions is not null && projectDefinitions.TryGetValue(value, out var current)) {
                    return current.Tag;
                }
                return definitions.TryGetValue(value, out var saved) ? saved.Tag : PeakSpotTag.GetById(value);
            });
            if (records.Count == 0 && definitions.Count == 0) {
                return;
            }
            foreach (var item in items) {
                var collection = tags(item);
                collection.ResultDefinitions = definitions;
                if (records.TryGetValue(id(item), out var record)) {
                    collection.Set(record.Selected, record.Suppressed);
                }
            }
        }

        private static Dictionary<int, PeakSpotTagDefinition> ReadDefinitions(XElement document) {
            var definitions = new Dictionary<int, PeakSpotTagDefinition>();
            foreach (var element in document.Element("Definitions")?.Elements("Tag") ?? Enumerable.Empty<XElement>()) {
                var label = (string?)element.Element("Label");
                if (!int.TryParse((string?)element.Element("Id"), out var id) || string.IsNullOrWhiteSpace(label) || !PeakSpotTagRegistry.IsValidId(id)) {
                    continue;
                }
                var tag = PeakSpotTag.GetById(id);
                var glyph = (string?)element.Element("Glyph") ?? (tag is null ? PeakSpotTagRegistry.DefaultGlyph(label) : PeakSpotTagRegistry.DefaultGlyph(tag));
                definitions[id] = new PeakSpotTagDefinition(id, label, glyph);
            }
            return definitions;
        }

        internal sealed class Record
        {
            public List<(PeakSpotTag Tag, string Source)> Selected { get; } = new List<(PeakSpotTag, string)>();
            public List<(PeakSpotTag Tag, string Source)> Suppressed { get; } = new List<(PeakSpotTag, string)>();
        }

        private static Dictionary<int, Record> Read(XElement document, Func<int, PeakSpotTag?> resolve) {
            var records = new Dictionary<int, Record>();
            foreach (var peakElement in document.Descendants("Peak")) {
                if (!int.TryParse(peakElement.Attribute("Id")?.Value, out var id)) {
                    continue;
                }
                var record = new Record();
                foreach (var element in peakElement.Elements("Tag")) {
                    if (TryGetTag(element, resolve, out var tag)) {
                        var source = element.Attribute(SourceAttribute)?.Value;
                        if (tag.Id == PeakSpotTag.CONFIRMED.Id && LipidRtTagProtocol.IsOwnSource(source)) {
                            tag = PeakSpotTag.LIPID_RT_CHECK_PASSED;
                        }
                        record.Selected.Add((tag, source));
                    }
                }
                foreach (var element in peakElement.Elements("Suppressed")) {
                    if (TryGetTag(element, resolve, out var tag)) {
                        record.Suppressed.Add((tag, element.Attribute(SourceAttribute)?.Value));
                    }
                }
                records[id] = record;
            }
            return records;
        }

        private static bool TryGetTag(XElement element, Func<int, PeakSpotTag?> resolve, out PeakSpotTag tag) {
            tag = int.TryParse(element.Value, out var value) ? resolve(value) : null;
            return tag != null;
        }
    }
}
