using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// Reads the method report MassHunter stores in AcqData/AcqMethod.xml of an Agilent .d folder,
/// and the LC gradient from the pump method XML in the AcqData/*.m folder.
/// </summary>
internal static class AgilentConditionsReader
{
    public static bool CanRead(string path) {
        return Directory.Exists(path) && File.Exists(Path.Combine(path, "AcqData", "AcqMethod.xml"));
    }

    public static (AcquisitionConditions Lc, AcquisitionConditions Ms) Read(string path) {
        var acqData = Path.Combine(path, "AcqData");
        var report = XDocument.Load(Path.Combine(acqData, "AcqMethod.xml")).Root ?? throw new InvalidDataException("AcqMethod.xml is empty.");
        var methodName = report.Descendants().FirstOrDefault(e => e.Name.LocalName == "MethodName")?.Value;

        var lcSections = new List<ConditionSection>();
        var msSections = new List<ConditionSection>();
        foreach (var embedded in report.Descendants().Where(e => !e.HasElements && e.Value.TrimStart().StartsWith("<", StringComparison.Ordinal))) {
            XElement inner;
            try {
                inner = XElement.Parse(embedded.Value.Trim());
            }
            catch (System.Xml.XmlException) {
                continue;
            }
            if (embedded.Name.LocalName.StartsWith("RC", StringComparison.OrdinalIgnoreCase)) {
                lcSections.AddRange(ParseDeviceReport(inner));
            }
            else {
                msSections.AddRange(ParseSectionInfoReport(inner));
            }
        }

        IReadOnlyList<GradientStep> gradient = Array.Empty<GradientStep>();
        var solvents = new List<ConditionItem>();
        foreach (var methodFolder in Directory.EnumerateDirectories(acqData, "*.m")) {
            foreach (var xml in Directory.EnumerateFiles(methodFolder, "*.xml")) {
                XElement root;
                try {
                    root = XDocument.Load(xml).Root!;
                }
                catch (System.Xml.XmlException) {
                    continue;
                }
                if (root?.Name.LocalName != "PumpMethod") {
                    continue;
                }
                var steps = ParsePumpTimetable(root);
                if (steps.Count > gradient.Count) {
                    gradient = steps;
                    solvents = ParseSolvents(root);
                }
            }
        }
        if (solvents.Count > 0) {
            lcSections.Insert(0, new ConditionSection("Mobile phase", solvents));
        }

        // The report lists every module setting; the ones a methods section reports come first.
        lcSections = lcSections.Select((s, i) => (Section: s, Index: i)).OrderBy(x => LcSectionPriority(x.Section.Name)).ThenBy(x => x.Index).Select(x => x.Section).ToList();
        var lcResult = Deduplicate(lcSections);
        var msResult = Deduplicate(msSections);
        var lcHighlights = new ConditionHighlights(lcResult)
            .AddFile("Method file", methodName)
            .AddGradientEnd(gradient)
            .Add("Flow", s => s.EndsWith("Pump", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("Iso", StringComparison.OrdinalIgnoreCase), "Flow", "mL/min")
            .Add("Column oven", ConditionHighlights.Contains("Left Temperature Control"), "Temperature", "°C")
            .Add("Injection volume", ConditionHighlights.EndsWith("– Injection"), "Injection Volume", "µL")
            .Add("Solvent A", ConditionHighlights.Named("Mobile phase"), "Solvent A")
            .Add("Solvent B", ConditionHighlights.Named("Mobile phase"), "Solvent B")
            .Items;
        var msHighlights = new ConditionHighlights(msResult)
            .AddFile("Method file", methodName)
            .Add("Ion source", ConditionHighlights.Named("Instrument"), "Ion Source")
            .Add("MS1 rate", ConditionHighlights.Contains("Acquisition Mode"), "MS Scan Rate (spectra/sec)", "spectra/s")
            .Add("MS/MS rate", ConditionHighlights.Contains("Acquisition Mode"), "MS/MS Scan Rate (spectra/sec)", "spectra/s")
            .Add("Max precursors per cycle", ConditionHighlights.Named("Precursor Selection"), "Max Precursors Per Cycle")
            .Items;
        var lc = new AcquisitionConditions("Agilent MassHunter method report (AcqMethod.xml)", methodName, lcResult, gradient, highlights: lcHighlights);
        var ms = new AcquisitionConditions("Agilent MassHunter method report (AcqMethod.xml)", methodName, msResult, highlights: msHighlights, eventSettings: EventSettings(msResult));
        return (lc, ms);
    }

    /// <summary>
    /// The m/z ranges and collision energy of the acquisition mode the method uses (MS1 only, or Auto MS/MS),
    /// for the scan events worked out from the spectra.
    /// </summary>
    internal static IReadOnlyList<MsEventSetting> EventSettings(IReadOnlyList<ConditionSection> sections) {
        double? Number(ConditionSection section, string name) {
            var item = section.Items.FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return item is not null && double.TryParse(item.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
        }
        var settings = new List<MsEventSetting>();
        var auto = sections.FirstOrDefault(s => s.Name.StartsWith("Acquisition Mode", StringComparison.OrdinalIgnoreCase) && s.Items.Any(i => i.Name.StartsWith("MS/MS", StringComparison.OrdinalIgnoreCase)));
        if (auto is not null) {
            settings.Add(new MsEventSetting(null, 1, "MS", Number(auto, "MS Min Range (m/z)"), Number(auto, "MS Max Range (m/z)")));
            var energy = Number(auto, "Use Fixed Collision Energies");
            settings.Add(new MsEventSetting(null, 2, "MS/MS", Number(auto, "MS/MS Min Range (m/z)"), Number(auto, "MS/MS Max Range (m/z)"), energy is double e ? ShimadzuLcdConditionsReader.Format(e) : null));
            return settings;
        }
        var ms1 = sections.FirstOrDefault(s => s.Name.Equals("Acquisition Mode MS1", StringComparison.OrdinalIgnoreCase));
        if (ms1 is not null) {
            settings.Add(new MsEventSetting(null, 1, "MS", Number(ms1, "Min Range (m/z)"), Number(ms1, "Max Range (m/z)")));
        }
        return settings;
    }

    internal static int LcSectionPriority(string name) {
        if (name == "Mobile phase") {
            return 0;
        }
        if (name.EndsWith("Pump", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Iso", StringComparison.OrdinalIgnoreCase)
            || name.IndexOf("Temperature Control", StringComparison.OrdinalIgnoreCase) >= 0
            || name.EndsWith("– Injection", StringComparison.OrdinalIgnoreCase)) {
            return 1;
        }
        return 2;
    }

    /// <summary>The LC part of the report: one Section element per parameter, named by its module and parent section.</summary>
    internal static IEnumerable<ConditionSection> ParseDeviceReport(XElement report) {
        var groups = new List<(string Name, List<ConditionItem> Items)>();
        foreach (var section in report.Elements().Where(e => e.Name.LocalName == "Section")) {
            var type = Child(section, "SectionType");
            if (type != "Parameter" && type != "SectionParameter") {
                continue;
            }
            var value = Child(section, "ParameterValue");
            if (string.IsNullOrWhiteSpace(value)) {
                continue;
            }
            var module = Child(section, "ModuleDisplayName");
            var parent = Child(section, "ParentSectionName");
            var groupName = string.IsNullOrEmpty(parent) ? module : module + " – " + parent;
            if (groups.Count == 0 || groups[groups.Count - 1].Name != groupName) {
                groups.Add((groupName, new List<ConditionItem>()));
            }
            groups[groups.Count - 1].Items.Add(new ConditionItem(Child(section, "ParameterName"), value.Trim(), NullIfEmpty(Child(section, "ParameterUnit"))));
        }
        return groups.Select(g => new ConditionSection(g.Name, g.Items));
    }

    /// <summary>The MS part of the report: SectionInfo elements that are either parameters or cells of a table.</summary>
    internal static IEnumerable<ConditionSection> ParseSectionInfoReport(XElement report) {
        var infos = report.Elements().Where(e => e.Name.LocalName == "SectionInfo").ToList();
        var results = new List<ConditionSection>();
        var parameterGroups = new List<(string Name, List<ConditionItem> Items)>();
        foreach (var info in infos.Where(i => Child(i, "SectionType") == "Parameter")) {
            var name = Child(info, "Name");
            var value = Child(info, "Value");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value)) {
                continue;
            }
            var parent = Child(info, "ParentName");
            var groupName = string.IsNullOrEmpty(parent) ? "Instrument" : parent;
            var group = parameterGroups.FirstOrDefault(g => g.Name == groupName);
            if (group.Items is null) {
                group = (groupName, new List<ConditionItem>());
                parameterGroups.Add(group);
            }
            group.Items.Add(new ConditionItem(name, value.Trim()));
        }

        foreach (var table in infos.Where(i => Child(i, "SectionType") == "Table")) {
            var id = Child(table, "ID");
            var cells = infos.Where(i => Child(i, "SectionType") == "Column" && Child(i, "ParentID") == id).ToList();
            if (cells.Count == 0) {
                continue;
            }
            var tableName = Child(table, "Name");
            var context = Child(table, "ParentName");
            var title = string.IsNullOrEmpty(tableName) ? Child(cells[0], "Name") : tableName;
            if (!string.IsNullOrEmpty(context) && context != "QTOF" && !title.Contains(context)) {
                title = context + " – " + title;
            }
            var rows = cells.GroupBy(c => ParseInt(Child(c, "RowIndex"))).OrderBy(g => g.Key).ToList();
            var items = new List<ConditionItem>();
            var columnNames = cells.Select(c => Child(c, "Name")).Distinct().ToList();
            if (columnNames.Count == 2 && columnNames.Contains("Parameter") && columnNames.Contains("Value")) {
                foreach (var row in rows) {
                    var key = row.FirstOrDefault(c => Child(c, "Name") == "Parameter");
                    var value = row.FirstOrDefault(c => Child(c, "Name") == "Value");
                    if (key is not null && value is not null) {
                        items.Add(new ConditionItem(Child(key, "Value"), Child(value, "Value")));
                    }
                }
            }
            else {
                foreach (var row in rows) {
                    var text = string.Join("; ", row.OrderBy(c => ParseInt(Child(c, "ColumnIndex")))
                        .Where(c => !string.IsNullOrWhiteSpace(Child(c, "Value")))
                        .Select(c => columnNames.Count == 1 ? Child(c, "Value") : Child(c, "Name") + " = " + Child(c, "Value")));
                    if (text.Length > 0) {
                        items.Add(new ConditionItem($"Row {row.Key + 1}", text));
                    }
                }
            }
            if (items.Count > 0) {
                results.Add(new ConditionSection(title, items));
            }
        }
        return parameterGroups.Select(g => new ConditionSection(g.Name, g.Items)).Concat(results);
    }

    internal static IReadOnlyList<GradientStep> ParsePumpTimetable(XElement pump) {
        var entries = pump.Elements().FirstOrDefault(e => e.Name.LocalName == "Timetable")?.Elements().Where(e => e.Name.LocalName == "TimetableEntry").ToList();
        if (entries is null || entries.Count == 0) {
            return Array.Empty<GradientStep>();
        }
        var byTime = new SortedDictionary<double, (double? Flow, double? A, double? B, double? C, double? D)>();
        foreach (var entry in entries) {
            if (ParseDouble(Child(entry, "Time")) is not double time) {
                continue;
            }
            byTime.TryGetValue(time, out var step);
            if (ParseDouble(Child(entry, "Flow")) is double flow) {
                step.Flow = flow;
            }
            step.A = ParseDouble(Child(entry, "PercentA")) ?? step.A;
            step.B = ParseDouble(Child(entry, "PercentB")) ?? step.B;
            step.C = ParseDouble(Child(entry, "PercentC")) ?? step.C;
            step.D = ParseDouble(Child(entry, "PercentD")) ?? step.D;
            byTime[time] = step;
        }
        if (byTime.Count == 0 || !byTime.Values.Any(v => v.A.HasValue || v.B.HasValue)) {
            return Array.Empty<GradientStep>();
        }
        var steps = byTime.Select(kv => new GradientStep(kv.Key, kv.Value.Flow, kv.Value.A, kv.Value.B, NullIfZero(kv.Value.C), NullIfZero(kv.Value.D))).ToList();
        if (steps[0].TimeMinutes > 0) {
            var initialFlow = ParseDouble(Child(pump, "Flow"));
            var initial = ParseInitialComposition(pump);
            if (initialFlow.HasValue || initial.Count > 0) {
                initial.TryGetValue("A", out var a);
                initial.TryGetValue("B", out var b);
                initial.TryGetValue("C", out var c);
                initial.TryGetValue("D", out var d);
                steps.Insert(0, new GradientStep(0, initialFlow, a, b, NullIfZero(c), NullIfZero(d)));
            }
        }
        return steps;
    }

    private static Dictionary<string, double?> ParseInitialComposition(XElement pump) {
        var result = new Dictionary<string, double?>();
        foreach (var element in pump.Descendants().Where(e => e.Name.LocalName == "SolventElement")) {
            var channel = Child(element, "Channel").Replace("Channel_", string.Empty);
            if (channel.Length > 0 && Child(element, "Used") != "false") {
                result[channel] = ParseDouble(Child(element, "Percentage"));
            }
        }
        return result;
    }

    private static List<ConditionItem> ParseSolvents(XElement pump) {
        var items = new List<ConditionItem>();
        foreach (var element in pump.Descendants().Where(e => e.Name.LocalName == "SolventElement")) {
            if (Child(element, "Used") == "false") {
                continue;
            }
            var channel = Child(element, "Channel").Replace("Channel_", string.Empty);
            var selected = Child(element, "SelectedSolventChannel");
            var userName = Child(element, selected + "UserName");
            var solvent = element.Elements().FirstOrDefault(e => e.Name.LocalName == selected + "ExtendedSolventType")
                ?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Name")?.Value;
            var name = !string.IsNullOrWhiteSpace(userName) ? userName : solvent;
            if (!string.IsNullOrWhiteSpace(name)) {
                items.Add(new ConditionItem($"Solvent {channel}", name!.Trim()));
            }
        }
        return items;
    }

    private static IReadOnlyList<ConditionSection> Deduplicate(IEnumerable<ConditionSection> sections) {
        var seen = new HashSet<string>();
        var result = new List<ConditionSection>();
        foreach (var section in sections) {
            var key = section.Name + "\n" + string.Join("\n", section.Items.Select(i => i.Name + "=" + i.ValueWithUnit));
            if (seen.Add(key)) {
                result.Add(section);
            }
        }
        return result;
    }

    private static string Child(XElement element, string localName) {
        return element.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value ?? string.Empty;
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static double? NullIfZero(double? value) => value is 0 ? null : value;

    private static double? ParseDouble(string text) {
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static int ParseInt(string text) {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }
}
