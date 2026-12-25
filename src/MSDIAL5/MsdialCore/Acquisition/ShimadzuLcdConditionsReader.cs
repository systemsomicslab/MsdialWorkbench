using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// Reads the LC method and the sample information that LabSolutions stores in a Shimadzu .lcd file.
/// </summary>
internal static class ShimadzuLcdConditionsReader
{
    internal const string LcMethodStream = "GUMM_Information/ShimadzuLC.1/GUC.1.METHOD";
    internal const string LcConfigurationStream = "GUMM_Information/ShimadzuLC.1/GUM.CONFIG";
    internal const string FilePropertyStream = "File Property";

    // Event codes of the LC time program. Only the ones checked against LabSolutions' own display are named.
    private const int CodePumpBConcentration = 5;
    private const int CodeTotalFlow = 4;
    private const int CodeStop = 97;

    public static (AcquisitionConditions Lc, AcquisitionConditions Ms) Read(CompoundFile file) {
        var sample = file.TryReadStream(FilePropertyStream, out var property) ? ParseFileProperty(property) : new Dictionary<string, string>();
        sample.TryGetValue("methodfile", out var methodFile);
        return (ReadLc(file, sample, methodFile), ReadMs(sample, methodFile));
    }

    private static AcquisitionConditions ReadLc(CompoundFile file, IReadOnlyDictionary<string, string> sample, string? methodFile) {
        var sections = new List<ConditionSection>();
        var notes = new List<string>();
        IReadOnlyList<GradientStep> gradient = Array.Empty<GradientStep>();

        if (file.TryReadStream(LcMethodStream, out var methodBytes)) {
            var method = ParseLcMethod(DecodeXml(methodBytes));
            gradient = method.Gradient;
            sections.AddRange(method.Sections);
        }
        else {
            notes.Add("This .lcd file has no LC method (LC was not controlled by LabSolutions, or the data were acquired without LC).");
        }

        if (file.TryReadStream(LcConfigurationStream, out var configBytes)) {
            var models = ParseUnitModels(DecodeXml(configBytes));
            if (models.Count > 0) {
                sections.Add(new ConditionSection("LC configuration", models.Select((m, i) => new ConditionItem($"Unit {i + 1}", m)).ToArray()));
            }
        }

        var sampleItems = new List<ConditionItem>();
        AddIfPresent(sampleItems, sample, "smpl_name", "Sample name");
        AddIfPresent(sampleItems, sample, "smpl_type", "Sample type");
        AddIfPresent(sampleItems, sample, "vial_num", "Vial");
        AddIfPresent(sampleItems, sample, "inj_vol", "Injection volume", "µL");
        AddIfPresent(sampleItems, sample, "batchfile", "Batch file");
        if (sampleItems.Count > 0) {
            sections.Add(new ConditionSection("Sample (batch)", sampleItems));
        }
        notes.Add("Time-program events other than B concentration, total flow and stop are listed with their LabSolutions event code.");
        var highlights = new ConditionHighlights(sections)
            .AddFile("Method file", methodFile)
            .Add("Run time", ConditionHighlights.Named("Pump"), "Stop time", "min")
            .AddGradientEnd(gradient)
            .Add("Flow", ConditionHighlights.Named("Pump"), "Initial total flow", "mL/min")
            .Add("Column oven", ConditionHighlights.Named("Column oven"), "Temperature", "°C")
            .Add("Injection volume", ConditionHighlights.Named("Sample (batch)"), "Injection volume", "µL")
            .Add("Autosampler", ConditionHighlights.Named("Autosampler"), "Cooler temperature", "°C")
            .Items;
        return new AcquisitionConditions("Shimadzu LabSolutions method stored in the .lcd file", methodFile, sections, gradient, notes, highlights);
    }

    private static AcquisitionConditions ReadMs(IReadOnlyDictionary<string, string> sample, string? methodFile) {
        var items = new List<ConditionItem>();
        AddIfPresent(items, sample, "methodfile", "Method file");
        AddIfPresent(items, sample, "tunefile", "Tuning file");
        var sections = items.Count > 0 ? new[] { new ConditionSection("LabSolutions files", items) } : Array.Empty<ConditionSection>();
        var notes = new[] { "The MS method of an .lcd file is stored in a binary format that MS-DIAL does not read yet. The scan events come from MS-DIAL's raw data reader and the cycle times from the spectra." };
        sample.TryGetValue("tunefile", out var tuneFile);
        var highlights = new ConditionHighlights(sections).AddFile("Method file", methodFile).AddFile("Tuning file", tuneFile).Items;
        return new AcquisitionConditions("Shimadzu LabSolutions file properties", methodFile, sections, notes: notes, highlights: highlights);
    }

    internal sealed class LcMethod
    {
        public LcMethod(IReadOnlyList<GradientStep> gradient, IReadOnlyList<ConditionSection> sections) {
            Gradient = gradient;
            Sections = sections;
        }

        public IReadOnlyList<GradientStep> Gradient { get; }
        public IReadOnlyList<ConditionSection> Sections { get; }
    }

    internal static LcMethod ParseLcMethod(string xml) {
        var root = XElement.Parse(xml);
        var groups = root.Elements("UP")
            .Where(up => (string?)up.Attribute("UI") is null or "1")
            .GroupBy(up => (string?)up.Attribute("Name") ?? string.Empty)
            .ToDictionary(g => g.Key, g => g.First());

        var pump = groups.TryGetValue("PUMP", out var p) ? ReadValues(p) : new Dictionary<string, Value>();
        var prefix = new[] { "BGE$", "LGE$", "ISO$" }.FirstOrDefault(x => pump.TryGetValue(x + "tflow", out var v) && v.Number is > 0) ?? "BGE$";
        double? initialFlow = pump.TryGetValue(prefix + "tflow", out var flow) ? flow.Number : null;
        double? initialB = pump.TryGetValue(prefix + "bconc", out var bconc) ? bconc.Number : null;

        var sections = new List<ConditionSection>();
        var pumpItems = new List<ConditionItem>();
        if (initialFlow is double f) {
            pumpItems.Add(new ConditionItem("Initial total flow", Format(f), "mL/min"));
        }
        if (initialB is double b) {
            pumpItems.Add(new ConditionItem("Initial B concentration", Format(b), "%"));
        }

        var steps = new List<GradientStep>();
        var otherEvents = new List<ConditionItem>();
        var program = root.Elements("TP").FirstOrDefault(tp => (string?)tp.Attribute("PgN") == "SCL$TIMEPROG")
            ?? root.Elements("TP").FirstOrDefault(tp => (string?)tp.Attribute("UN") == "SCL");
        if (program is not null) {
            var rows = program.Elements("TPLD")
                .Select(row => (
                    Time: ReadTpd(row, "TMPGtime")?.Number,
                    Code: (int?)ReadTpd(row, "TMPGcode")?.Number,
                    Data: ReadTpd(row, "TMPGdata")?.Number))
                .Where(row => row.Time.HasValue && row.Code.HasValue)
                .ToList();
            foreach (var group in rows.GroupBy(row => Math.Round(row.Time!.Value, 4)).OrderBy(g => g.Key)) {
                double? stepFlow = null, stepB = null;
                foreach (var row in group) {
                    switch (row.Code) {
                        case CodePumpBConcentration:
                            stepB = row.Data;
                            break;
                        case CodeTotalFlow:
                            stepFlow = row.Data;
                            break;
                        case CodeStop:
                            pumpItems.Add(new ConditionItem("Stop time", Format(group.Key), "min"));
                            break;
                        default:
                            otherEvents.Add(new ConditionItem($"{Format(group.Key)} min", $"event {row.Code}: {Format(row.Data ?? 0)}"));
                            break;
                    }
                }
                if (stepFlow.HasValue || stepB.HasValue) {
                    steps.Add(new GradientStep(group.Key, stepFlow, stepB.HasValue ? 100 - stepB : null, stepB));
                }
            }
        }
        if (steps.Count > 0 && steps[0].TimeMinutes > 0 && (initialFlow.HasValue || initialB.HasValue)) {
            steps.Insert(0, new GradientStep(0, initialFlow, initialB.HasValue ? 100 - initialB : null, initialB));
        }
        if (pumpItems.Count > 0) {
            sections.Add(new ConditionSection("Pump", pumpItems));
        }

        if (groups.TryGetValue("OVEN", out var ovenGroup)) {
            var oven = ReadValues(ovenGroup);
            var items = new List<ConditionItem>();
            if (oven.TryGetValue("OVEN$ovent", out var t) && t.Number is double temp) {
                items.Add(new ConditionItem("Temperature", Format(temp), "°C"));
            }
            if (oven.TryGetValue("OVEN$tmax", out var tmax) && tmax.Number is double max) {
                items.Add(new ConditionItem("Maximum temperature", Format(max), "°C"));
            }
            if (items.Count > 0) {
                sections.Add(new ConditionSection("Column oven", items));
            }
        }

        if (groups.TryGetValue("SIL", out var silGroup)) {
            var sil = ReadValues(silGroup);
            var items = new List<ConditionItem>();
            if (sil.TryGetValue("SIL$cltemp", out var t) && t.Number is double cooler) {
                items.Add(new ConditionItem("Cooler temperature", Format(cooler), "°C"));
            }
            if (items.Count > 0) {
                sections.Add(new ConditionSection("Autosampler", items));
            }
        }

        if (groups.TryGetValue("MOBILEPHASE", out var phaseGroup)) {
            var items = ReadValues(phaseGroup)
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Value.Text) && kv.Key.StartsWith("mphase", StringComparison.Ordinal))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new ConditionItem("Solvent " + kv.Key.Substring("mphase".Length).Replace("#", " "), kv.Value.Text))
                .ToArray();
            if (items.Length > 0) {
                sections.Add(new ConditionSection("Mobile phase", items));
            }
        }

        if (otherEvents.Count > 0) {
            sections.Add(new ConditionSection("Other time-program events", otherEvents));
        }
        return new LcMethod(steps, sections);
    }

    internal static IReadOnlyList<string> ParseUnitModels(string xml) {
        return XElement.Parse(xml).Descendants("ModelName").Select(e => e.Value.Trim()).Where(v => v.Length > 0).ToArray();
    }

    /// <summary>
    /// The File Property stream holds several XML documents after a 4-byte header.
    /// Text values are written as "@StoX@" followed by the hex of their bytes in the file's code page, numbers as "@FtoX@".
    /// </summary>
    internal static Dictionary<string, string> ParseFileProperty(byte[] data) {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var text = Encoding.GetEncoding(28591).GetString(data);
        var codePage = 932;
        var cp = Regex.Match(text, "<dwCodePage>(\\d+)</dwCodePage>");
        if (cp.Success && int.TryParse(cp.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) {
            codePage = parsed;
        }
        Encoding encoding;
        try {
            encoding = Encoding.GetEncoding(codePage);
        }
        catch (ArgumentException) {
            encoding = Encoding.UTF8;
        }
        catch (NotSupportedException) {
            encoding = Encoding.UTF8;
        }
        foreach (Match m in Regex.Matches(text, "<([A-Za-z_][A-Za-z0-9_.]*)>([^<]*)</\\1>")) {
            var key = m.Groups[1].Value;
            if (result.ContainsKey(key)) {
                continue;
            }
            result[key] = DecodePropertyValue(m.Groups[2].Value, encoding);
        }
        return result;
    }

    internal static string DecodePropertyValue(string raw, Encoding encoding) {
        if (raw.StartsWith("@StoX@", StringComparison.Ordinal)) {
            var hex = raw.Substring(6);
            return TryParseHex(hex, out var bytes) ? encoding.GetString(bytes) : hex;
        }
        if (raw.StartsWith("@FtoX@", StringComparison.Ordinal)) {
            var hex = raw.Substring(6);
            // Eight hex digits are the big-endian bytes of a float; anything shorter has been seen only as a plain number.
            if (hex.Length == 8 && TryParseHex(hex, out var bytes)) {
                Array.Reverse(bytes);
                return Format(BitConverter.ToSingle(bytes, 0));
            }
            return hex;
        }
        return raw;
    }

    private static void AddIfPresent(List<ConditionItem> items, IReadOnlyDictionary<string, string> values, string key, string name, string? unit = null) {
        if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) {
            items.Add(new ConditionItem(name, value.Trim(), unit));
        }
    }

    internal readonly struct Value
    {
        public Value(string text, double? number) {
            Text = text;
            Number = number;
        }

        public string Text { get; }
        public double? Number { get; }
    }

    private static Dictionary<string, Value> ReadValues(XElement group) {
        var result = new Dictionary<string, Value>(StringComparer.Ordinal);
        foreach (var upd in group.Elements("UPD")) {
            var id = (string?)upd.Attribute("ID");
            if (id is null || result.ContainsKey(id)) {
                continue;
            }
            result[id] = ParseValue(upd.Element("Val")?.Value ?? string.Empty, upd.Element("Type")?.Value);
        }
        return result;
    }

    private static Value? ReadTpd(XElement row, string id) {
        var tpd = row.Elements("TPD").FirstOrDefault(e => (string?)e.Attribute("ID") == id);
        return tpd is null ? null : ParseValue(tpd.Element("Val")?.Value ?? string.Empty, tpd.Element("Type")?.Value);
    }

    /// <summary>Type 4 values are little-endian float32 written as hex; integer types are written in decimal.</summary>
    internal static Value ParseValue(string text, string? type) {
        if (type == "4") {
            if (text.Length == 8 && TryParseHex(text, out var bytes)) {
                return new Value(text, Math.Round(BitConverter.ToSingle(bytes, 0), 6));
            }
            return new Value(text, null);
        }
        if (type == "8") {
            return new Value(text, null);
        }
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? new Value(text, number) : new Value(text, null);
    }

    private static bool TryParseHex(string hex, out byte[] bytes) {
        bytes = Array.Empty<byte>();
        if (hex.Length % 2 != 0) {
            return false;
        }
        var result = new byte[hex.Length / 2];
        for (int i = 0; i < result.Length; i++) {
            if (!byte.TryParse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result[i])) {
                return false;
            }
        }
        bytes = result;
        return true;
    }

    internal static string DecodeXml(byte[] data) {
        string text;
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) {
            text = Encoding.Unicode.GetString(data, 2, data.Length - 2);
        }
        else if (data.Length >= 2 && data[0] == '<' && data[1] == 0) {
            text = Encoding.Unicode.GetString(data);
        }
        else {
            text = Encoding.UTF8.GetString(data);
        }
        var start = text.IndexOf('<');
        return (start > 0 ? text.Substring(start) : text).TrimEnd('\0', ' ', '\r', '\n');
    }

    internal static string Format(double value) {
        return Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);
    }
}
