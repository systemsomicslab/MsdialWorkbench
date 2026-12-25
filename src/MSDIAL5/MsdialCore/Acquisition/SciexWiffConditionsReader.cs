using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// Reads the conditions SCIEX OS and Analyst store in a .wiff file. SCIEX OS writes one beside each .wiff2 file.
/// The LC method comes from the sample's acquisition log, which records the LC device method as text.
/// </summary>
internal static class SciexWiffConditionsReader
{
    internal const string LogStream = "SampleSubtree/Sample1/Log";
    internal const string MethodFileInfoStream = "MethodSubtree/Method1/AcqMethodFileInfoStm";
    internal const string Wiff2MethodInfoStream = "MethodSubtree/Method1/Wiff2MethodInfo";

    private static readonly Regex IonSourceParameterPath = new Regex(@"^MethodSubtree/Method1/DeviceMethod\d+/Period\d+/Experiment(\d+)/IonSourceParamsTable/Parameter(\d+)/ParameterData$", RegexOptions.IgnoreCase);

    public static (AcquisitionConditions Lc, AcquisitionConditions Ms) Read(CompoundFile file) {
        var records = file.TryReadStream(LogStream, out var log) ? ParseLog(log) : Array.Empty<LogRecord>();
        var methodName = ReadMethodName(file);
        return (BuildLc(records, methodName), BuildMs(file, records, methodName));
    }

    private static string? ReadMethodName(CompoundFile file) {
        if (file.TryReadStream(MethodFileInfoStream, out var info) && FindLengthPrefixedText(info, 16) is string path) {
            return path;
        }
        if (file.TryReadStream(Wiff2MethodInfoStream, out var wiff2) && FindLengthPrefixedText(wiff2, 16) is string name) {
            return name;
        }
        return null;
    }

    private static AcquisitionConditions BuildLc(IReadOnlyList<LogRecord> records, string? methodName) {
        var sections = new List<ConditionSection>();
        IReadOnlyList<GradientStep> gradient = Array.Empty<GradientStep>();
        var devices = new List<ConditionItem>();
        foreach (var record in records) {
            if (record.IsDeviceIdentity) {
                if (!record.Title.Equals("Mass Spectrometer", StringComparison.OrdinalIgnoreCase)) {
                    devices.Add(new ConditionItem(record.Title, record.Items.FirstOrDefault()?.Value ?? string.Empty));
                }
                continue;
            }
            if (record.Table is not null) {
                // "Binary Gradient - Method - Gradient - Gradient - Table-", with the "Table-" suffix removed by ParseRecord.
                if (gradient.Count == 0 && record.Title.IndexOf("Method - Gradient", StringComparison.OrdinalIgnoreCase) >= 0) {
                    gradient = ToGradient(record.Table);
                }
                continue;
            }
            var include = record.Title.IndexOf("- Method", StringComparison.OrdinalIgnoreCase) >= 0
                || record.Title.EndsWith("Start of Acquisition", StringComparison.OrdinalIgnoreCase)
                || record.Title.EndsWith("End of Acquisition", StringComparison.OrdinalIgnoreCase)
                || record.Title.Equals("Injection Volume", StringComparison.OrdinalIgnoreCase);
            if (include && record.Items.Count > 0) {
                var items = record.Title.Equals("Injection Volume", StringComparison.OrdinalIgnoreCase)
                    // SCIEX OS logs the injection volume without its unit, which is always µL.
                    ? record.Items.Select(i => string.IsNullOrEmpty(i.Unit) ? new ConditionItem(i.Name, i.Value, "µL") : i).ToArray()
                    : record.Items;
                sections.Add(new ConditionSection(Regex.Replace(record.Title, @"\s{2,}", " "), items));
            }
        }
        // The log lists every device setting; the ones a methods section reports come first.
        sections = sections.Select((s, i) => (Section: s, Index: i)).OrderBy(x => LcSectionPriority(x.Section.Name)).ThenBy(x => x.Index).Select(x => x.Section).ToList();
        if (devices.Count > 0) {
            sections.Add(new ConditionSection("LC devices", devices));
        }
        var notes = new List<string>();
        if (records.Count == 0) {
            notes.Add("The .wiff file has no acquisition log, so the LC method could not be read.");
        }
        var highlights = new ConditionHighlights(sections)
            .AddFile("Method file", methodName)
            .Add("Run time", ConditionHighlights.EndsWith("Gradient - Method - General"), "Stop time", "min")
            .AddGradientEnd(gradient)
            .Add("Flow", ConditionHighlights.EndsWith("Gradient - Method - General"), "Flow", "mL/min")
            .Add("Column oven", ConditionHighlights.EndsWith("Column Oven - Method - General"), "Oven temperature", "°C")
            .Add("Injection volume", ConditionHighlights.Named("Injection Volume"), "Injection Volume", "µL")
            .Add("Autosampler", ConditionHighlights.EndsWith("Autosampler - Method - Injection settings"), "Cooler temperature", "°C")
            .Items;
        return new AcquisitionConditions("SCIEX acquisition log in the .wiff file", methodName, sections, gradient, notes, highlights);
    }

    internal static int LcSectionPriority(string name) {
        if (name.Equals("Injection Volume", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Gradient - Method - General", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Column Oven - Method - General", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Autosampler - Method - Injection settings", StringComparison.OrdinalIgnoreCase)) {
            return 0;
        }
        if (name.EndsWith("Start of Acquisition", StringComparison.OrdinalIgnoreCase) || name.EndsWith("End of Acquisition", StringComparison.OrdinalIgnoreCase)) {
            return 1;
        }
        return 2;
    }

    private static AcquisitionConditions BuildMs(CompoundFile file, IReadOnlyList<LogRecord> records, string? methodName) {
        var sections = new List<ConditionSection>();
        var instrument = records.FirstOrDefault(r => r.IsDeviceIdentity && r.Title.Equals("Mass Spectrometer", StringComparison.OrdinalIgnoreCase));
        if (instrument is not null) {
            sections.Add(new ConditionSection("Instrument", instrument.Items.Where(i => i.Value.Length > 0).ToArray()));
        }

        var parameters = new List<(int Experiment, int Index, IonSourceParameter Parameter)>();
        foreach (var path in file.StreamPaths()) {
            var match = IonSourceParameterPath.Match(path);
            if (!match.Success || !file.TryReadStream(path, out var data)) {
                continue;
            }
            if (ParseIonSourceParameter(data) is IonSourceParameter parameter) {
                parameters.Add((int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), parameter));
            }
        }
        if (parameters.Count > 0) {
            var first = parameters.Min(p => p.Experiment);
            var items = parameters.Where(p => p.Experiment == first)
                .OrderBy(p => p.Index)
                .Select(p => new ConditionItem(
                    DescribeIonSourceParameter(p.Parameter.Name),
                    p.Parameter.Start == p.Parameter.Stop ? ShimadzuLcdConditionsReader.Format(p.Parameter.Start) : $"{ShimadzuLcdConditionsReader.Format(p.Parameter.Start)} → {ShimadzuLcdConditionsReader.Format(p.Parameter.Stop)}",
                    IonSourceParameterUnit(p.Parameter.Name)))
                .ToArray();
            sections.Add(new ConditionSection("Ion source", items));
        }
        var notes = new[] { "The scan events and cycle times come from the spectra. Their m/z ranges are the lowest and highest m/z seen, as the .wiff file does not record the method's ranges in a readable form; IDA criteria are not shown." };
        var highlights = new ConditionHighlights(sections).AddFile("Method file", methodName).Items;
        return new AcquisitionConditions("SCIEX acquisition method in the .wiff file", methodName, sections, notes: notes, highlights: highlights);
    }

    // The units SCIEX OS shows these parameters in. CAD gas is a setting without a unit.
    private static string? IonSourceParameterUnit(string name) {
        switch (name.ToUpperInvariant()) {
            case "CUR":
            case "GS1":
            case "GS2":
                return "psi";
            case "IS":
            case "ISVF":
            case "CXP":
                return "V";
            case "TEM":
                return "°C";
            default:
                return null;
        }
    }

    private static string DescribeIonSourceParameter(string name) {
        switch (name.ToUpperInvariant()) {
            case "CUR": return "Curtain gas (CUR)";
            case "GS1": return "Ion source gas 1 (GS1)";
            case "GS2": return "Ion source gas 2 (GS2)";
            case "IS": return "IonSpray voltage (IS)";
            case "ISVF": return "IonSpray voltage floating (ISVF)";
            case "TEM": return "Source temperature (TEM)";
            case "CAD": return "CAD gas (CAD)";
            case "CXP": return "Collision cell exit potential (CXP)";
            default: return name;
        }
    }

    internal sealed class IonSourceParameter
    {
        public IonSourceParameter(string name, double start, double stop) {
            Name = name;
            Start = start;
            Stop = stop;
        }

        public string Name { get; }
        public double Start { get; }
        public double Stop { get; }
    }

    /// <summary>A parameter record holds a length-prefixed UTF-16 name followed by its start and stop values as float32.</summary>
    internal static IonSourceParameter? ParseIonSourceParameter(byte[] data) {
        for (int offset = 16; offset + 2 <= data.Length; offset += 2) {
            int length = BitConverter.ToUInt16(data, offset);
            if (length < 2 || length > 32 || length % 2 != 0 || offset + 2 + length + 8 > data.Length) {
                continue;
            }
            var name = Encoding.Unicode.GetString(data, offset + 2, length);
            if (!name.All(c => char.IsLetterOrDigit(c) || c == '_')) {
                continue;
            }
            var start = BitConverter.ToSingle(data, offset + 2 + length);
            var stop = BitConverter.ToSingle(data, offset + 2 + length + 4);
            if (float.IsNaN(start) || float.IsNaN(stop) || float.IsInfinity(start) || float.IsInfinity(stop)) {
                continue;
            }
            return new IonSourceParameter(name, Math.Round(start, 4), Math.Round(stop, 4));
        }
        return null;
    }

    /// <summary>Finds the first length-prefixed UTF-16 text of at least two characters.</summary>
    internal static string? FindLengthPrefixedText(byte[] data, int from) {
        for (int offset = from; offset + 2 <= data.Length; offset++) {
            int length = BitConverter.ToUInt16(data, offset);
            if (length < 4 || length % 2 != 0 || offset + 2 + length > data.Length) {
                continue;
            }
            var text = Encoding.Unicode.GetString(data, offset + 2, length);
            if (text.All(c => c >= ' ' && c != '�' && !char.IsControl(c) && !char.IsSurrogate(c)) && text.Any(char.IsLetter)) {
                return text;
            }
        }
        return null;
    }

    internal sealed class LogRecord
    {
        public LogRecord(string title, IReadOnlyList<ConditionItem> items, IReadOnlyList<IReadOnlyList<string>>? table, bool isDeviceIdentity) {
            Title = title;
            Items = items;
            Table = table;
            IsDeviceIdentity = isDeviceIdentity;
        }

        public string Title { get; }
        public IReadOnlyList<ConditionItem> Items { get; }

        /// <summary>The rows of a "- Table-" record, the first row being the column headers.</summary>
        public IReadOnlyList<IReadOnlyList<string>>? Table { get; }

        /// <summary>Records such as "Mass Spectrometer: ZenoTOF 7600+ system,Firmware Version: ..." that name a device.</summary>
        public bool IsDeviceIdentity { get; }
    }

    /// <summary>
    /// The log is a sequence of records, each a 32-bit type 8, a 16-bit byte length and that many bytes of UTF-16 text ending in CRLF.
    /// </summary>
    internal static IReadOnlyList<LogRecord> ParseLog(byte[] data) {
        var records = new List<LogRecord>();
        int position = 0;
        while (position + 6 <= data.Length) {
            if (data[position] == 8 && data[position + 1] == 0 && data[position + 2] == 0 && data[position + 3] == 0) {
                int length = BitConverter.ToUInt16(data, position + 4);
                int end = position + 6 + length;
                if (length >= 4 && length % 2 == 0 && end <= data.Length
                    && data[end - 4] == '\r' && data[end - 3] == 0 && data[end - 2] == '\n' && data[end - 1] == 0) {
                    var text = Encoding.Unicode.GetString(data, position + 6, length);
                    if (ParseRecord(text) is LogRecord record) {
                        records.Add(record);
                    }
                    position = end;
                    continue;
                }
            }
            position++;
        }
        return records;
    }

    internal static LogRecord? ParseRecord(string text) {
        text = text.TrimEnd('\r', '\n');
        var separator = text.IndexOf(": ,", StringComparison.Ordinal);
        if (separator < 0) {
            // A device identity record: "Kind: name,Key: value,...".
            var fields = SplitFields(text);
            if (fields.Count == 0) {
                return null;
            }
            var items = fields.Select(SplitKeyValue).Where(kv => kv is not null).Select(kv => kv!).ToList();
            if (items.Count == 0) {
                return null;
            }
            return new LogRecord(items[0].Name, items, null, isDeviceIdentity: true);
        }

        var title = text.Substring(0, separator).Trim();
        var body = text.Substring(separator + 3);
        if (title.EndsWith("Table-", StringComparison.OrdinalIgnoreCase)) {
            var rows = body.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(row => (IReadOnlyList<string>)row.TrimEnd('\t', ' ').Split('\t').Select(cell => cell.Trim()).ToArray())
                .Where(row => row.Count > 0 && row.Any(cell => cell.Length > 0))
                .ToArray();
            return new LogRecord(title.Substring(0, title.Length - "Table-".Length).TrimEnd(' ', '-'), Array.Empty<ConditionItem>(), rows, isDeviceIdentity: false);
        }
        var values = SplitFields(body).Select(SplitKeyValue).Where(kv => kv is not null).Select(kv => kv!).ToArray();
        return new LogRecord(title, values, null, isDeviceIdentity: false);
    }

    private static List<string> SplitFields(string body) {
        return body.Split(',').Select(f => f.Trim()).Where(f => f.Length > 0).ToList();
    }

    private static readonly Regex KeyWithUnit = new Regex(@"^(?<name>.*?)\s*\((?<unit>[^()]*)\)\s*$");

    internal static ConditionItem? SplitKeyValue(string field) {
        var colon = field.IndexOf(" : ", StringComparison.Ordinal);
        var width = 3;
        if (colon < 0) {
            colon = field.IndexOf(": ", StringComparison.Ordinal);
            width = 2;
        }
        if (colon < 0) {
            return null;
        }
        var key = field.Substring(0, colon).Trim();
        var value = field.Substring(colon + width).Trim();
        var match = KeyWithUnit.Match(key);
        if (match.Success && match.Groups["name"].Value.Length > 0) {
            return new ConditionItem(match.Groups["name"].Value, value, match.Groups["unit"].Value);
        }
        return new ConditionItem(key, value);
    }

    internal static IReadOnlyList<GradientStep> ToGradient(IReadOnlyList<IReadOnlyList<string>> table) {
        if (table.Count < 2) {
            return Array.Empty<GradientStep>();
        }
        var header = table[0];
        int Find(params string[] prefixes) {
            for (int i = 0; i < header.Count; i++) {
                if (prefixes.Any(p => header[i].StartsWith(p, StringComparison.OrdinalIgnoreCase))) {
                    return i;
                }
            }
            return -1;
        }
        var time = Find("Time");
        if (time < 0) {
            return Array.Empty<GradientStep>();
        }
        var flow = Find("Flow");
        var a = Find("A.Conc", "A Conc", "%A");
        var b = Find("B.Conc", "B Conc", "%B");
        var c = Find("C.Conc", "C Conc", "%C");
        var d = Find("D.Conc", "D Conc", "%D");
        double? Cell(IReadOnlyList<string> row, int index) {
            return index >= 0 && index < row.Count && double.TryParse(row[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
        var steps = new List<GradientStep>();
        foreach (var row in table.Skip(1)) {
            if (Cell(row, time) is not double t) {
                continue;
            }
            var pb = Cell(row, b);
            var pa = Cell(row, a) ?? (a < 0 && c < 0 && d < 0 && pb.HasValue ? 100 - pb : null);
            steps.Add(new GradientStep(t, Cell(row, flow), pa, pb, Cell(row, c), Cell(row, d)));
        }
        return steps;
    }
}
