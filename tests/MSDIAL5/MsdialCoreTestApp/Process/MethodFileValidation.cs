using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.App.MsdialConsole.Process;

/// <summary>
/// The validate command: read a method file as a processing command reads it, apply every check by
/// which that command refuses to start before it reads raw data or an annotation library, and say
/// whether the run would start.
/// </summary>
/// <remarks>
/// NOTHING HERE DECIDES WHAT A KEY MEANS. The keys are read by the processing commands' own readers,
/// which write the same key record a run writes, and the refusals are the processing commands' own
/// checks (<see cref="LcmsProcess.ReadMethod"/>, <see cref="GcmsProcess.MissingMspLibrary"/>, the
/// readers' contradicting-line checks), so this cannot drift from the run as a hand-written schema
/// would. What this adds is only the summary, the exit code, and a check that each file the method
/// file names exists.
///
/// What it cannot check: anything that depends on the raw data or the analysis file list (a missing
/// raw file, an analysis CSV, the GC-MS RI dictionaries of each file, Blank interpolation on replaced
/// analytical orders) or on the content of an annotation library (an empty or unreadable MSP, the
/// mass recalibration's need for a library with MS/MS spectra).
/// </remarks>
internal static class MethodFileValidation
{
    /// <summary>The run would start, and every key took effect or was left blank.</summary>
    public const int WouldStart = 0;

    /// <summary>The run would start, but a key had no effect or a file the method file names is missing.</summary>
    public const int WouldStartWithWarnings = 1;

    /// <summary>The run would be refused, or the method file could not be checked.</summary>
    public const int WouldBeRefused = 2;

    /// <summary>The modes validate accepts: the processing commands, and msn for molecular networking.</summary>
    public static IReadOnlyList<string> Modes { get; } = new[] { "gcms", "lcms", "dims", "imms", "lcimms", "msn" };

    /// <summary>
    /// The text printed after the validate command's standard help.
    /// </summary>
    public static string HelpNotes { get; } = string.Join(Environment.NewLine, new[] {
        "What is checked:",
        "  The method file is read by the same reader the processing command uses, and the",
        "  key record (msdial-method-file-keys.v1) is written as a run writes it: beside the",
        "  method file as <name>.keys.json, or to --output. Then every check by which the",
        "  command refuses to start is applied, as long as it needs neither the raw data nor",
        "  an annotation library, and each file the method file names is checked to exist.",
        "  For lcms this includes the RT correction library, the automatic RT correction",
        "  anchor library and the MSP annotator settings table, which the run reads first.",
        "  No raw data and no MSP, LBM or text library is read.",
        "",
        "Exit codes:",
        "  0  the run would start, and every key took effect or was left blank",
        "  1  the run would start, but a key had no effect (unrecognised, not applicable",
        "     in this mode, or a value that could not be read) or a named file is missing",
        "  2  the run would be refused, or the method file or command line could not be used",
        "",
        "Not checked: whatever depends on the raw data or on the content of a library.",
        "",
    });

    /// <summary>
    /// Validate <paramref name="methodFile"/> for <paramref name="mode"/>, writing the key record
    /// to <paramref name="keysOutput"/> or, when null, beside the method file.
    /// </summary>
    /// <returns><see cref="WouldStart"/>, <see cref="WouldStartWithWarnings"/> or <see cref="WouldBeRefused"/>.</returns>
    public static int Validate(string mode, string methodFile, string? keysOutput) {
        mode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (!Modes.Contains(mode)) {
            Console.Error.WriteLine($"Unknown mode '{mode}'. Use one of: {string.Join(", ", Modes)}.");
            return WouldBeRefused;
        }
        var methodPath = Path.GetFullPath(methodFile);
        if (!File.Exists(methodPath)) {
            Console.Error.WriteLine($"Method file does not exist: {methodPath}");
            return WouldBeRefused;
        }
        string? recordPath = null;
        if (keysOutput is not null) {
            if (mode == "msn") {
                Console.Error.WriteLine("--output: a molecular-networking method file has no key record.");
                return WouldBeRefused;
            }
            recordPath = Path.GetFullPath(keysOutput);
            if (string.Equals(recordPath, methodPath, StringComparison.OrdinalIgnoreCase)) {
                Console.Error.WriteLine("--output names the method file itself; give another file for the key record.");
                return WouldBeRefused;
            }
            var directory = Path.GetDirectoryName(recordPath);
            if (!string.IsNullOrEmpty(directory)) {
                Directory.CreateDirectory(directory);
            }
        }

        Console.WriteLine($"Validating '{Path.GetFileName(methodPath)}' as a method file for the '{mode}' command. No raw data and no annotation library is read.");
        var record = new MethodFileKeyRecord(recordPath);
        var missingFiles = new List<string>();
        string? refusal;
        try {
            refusal = Check(mode, methodPath, record, missingFiles);
        }
        catch (Exception ex) {
            // Whatever the reader throws stops the processing command before it starts: lines that
            // contradict each other (FormatException), unusable networking values
            // (MethodFileException), a file that cannot be read.
            refusal = ex.Message;
        }

        Summarise(mode, record, recordPath is not null);
        var warnings = record.Unrecognised.Count + record.Unusable.Count + record.NotApplicable.Count + missingFiles.Count;
        if (record.IsRead && record.WrittenTo is null) {
            Console.WriteLine("Key record: NOT written (see the message above).");
            warnings++;
        }
        if (missingFiles.Count > 0) {
            Console.WriteLine("Files the method file names that do not exist:");
            foreach (var missing in missingFiles) {
                Console.WriteLine($"  {missing}");
            }
        }

        if (refusal is not null) {
            Console.WriteLine($"Result: the {mode} run would be REFUSED: {refusal}");
            Console.WriteLine($"Exit code {WouldBeRefused}.");
            return WouldBeRefused;
        }
        if (warnings > 0) {
            Console.WriteLine($"Result: the {mode} run would start, with {warnings} warning(s) listed above. Exit code {WouldStartWithWarnings}.");
            return WouldStartWithWarnings;
        }
        Console.WriteLine($"Result: the {mode} run would start. Exit code {WouldStart}.");
        return WouldStart;
    }

    /// <summary>
    /// Read the method file for one mode and return why the run would be refused, or null; the
    /// files it names that do not exist are added to <paramref name="missingFiles"/>.
    /// </summary>
    private static string? Check(string mode, string methodFile, MethodFileKeyRecord record, List<string> missingFiles) {
        switch (mode) {
            case "lcms": {
                var method = LcmsProcess.ReadMethod(methodFile, record, out var refusal);
                if (method is null) {
                    return refusal;
                }
                AddMissing(ConfigParser.FilePaths(method.Parameter), missingFiles);
                AddMissingAnnotatorFiles(method, missingFiles);
                return null;
            }
            case "gcms": {
                var param = ConfigParser.ReadForGcms(methodFile, record);
                // The run checks these after it has listed the analysis files, and then refuses.
                var refusal = GcmsProcess.MissingMspLibrary(param) ?? GcmsProcess.MissingRiDictionaryMap(param);
                if (refusal is not null) {
                    return refusal;
                }
                AddMissing(ConfigParser.FilePaths(param), missingFiles);
                return null;
            }
            case "dims":
                AddMissing(ConfigParser.FilePaths(ConfigParser.ReadForDimsParameter(methodFile, out _, record)), missingFiles);
                return null;
            case "imms":
                AddMissing(ConfigParser.FilePaths(ConfigParser.ReadForImmsParameter(methodFile, record)), missingFiles);
                return null;
            case "lcimms":
                AddMissing(ConfigParser.FilePaths(ConfigParser.ReadForLcImMsParameter(methodFile, record)), missingFiles);
                return null;
            case "msn":
                ConfigParser.ReadForMoleculerNetworkingParameter(methodFile);
                return null;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
        }
    }

    private static void AddMissing(IEnumerable<(string Key, string Path)> files, List<string> missingFiles) {
        foreach (var (key, path) in files) {
            if (!File.Exists(path)) {
                missingFiles.Add($"{key}: {path}");
            }
        }
    }

    /// <summary>
    /// The LC-MS annotator settings tables and the libraries their rows name. The MSP table was
    /// read by <see cref="LcmsProcess.ReadMethod"/>; the text table is read here only to list its
    /// libraries, as the run reads it later and never refuses on it.
    /// </summary>
    private static void AddMissingAnnotatorFiles(LcmsProcess.Method method, List<string> missingFiles) {
        var textMethodFile = method.TextMethodFile;
        if (ConfigParser.MspAnnotatorSettingsFile(textMethodFile) is { } mspTable && !File.Exists(mspTable)) {
            missingFiles.Add($"MSP annotator settings file path: {mspTable}");
        }
        AddMissing(method.MspAnnotatorSettings.Select(setting => ($"MSP annotator {setting.AnnotatorId}", setting.MspFilePath)), missingFiles);
        if (ConfigParser.TextAnnotatorSettingsFile(textMethodFile) is { } textTable) {
            if (!File.Exists(textTable)) {
                missingFiles.Add($"Text annotator settings file path: {textTable}");
            }
            else {
                var settings = ConfigParser.ReadTextAnnotatorSettings(textMethodFile, method.Parameter);
                AddMissing(settings.Select(setting => ($"Text annotator {setting.AnnotatorId}", setting.TextDbFilePath)), missingFiles);
            }
        }
    }

    private static void Summarise(string mode, MethodFileKeyRecord record, bool recordPathGiven) {
        if (mode == "msn") {
            Console.WriteLine("Molecular networking: only the networking keys are judged; no key record is written.");
            return;
        }
        if (!record.IsRead) {
            // A binary parameter file, or a text file that could not be read at all.
            Console.WriteLine("No key record: the method was not read as a text method file.");
            return;
        }
        Console.WriteLine(
            $"Keys: {record.Applied.Count} applied, {record.Unrecognised.Count} unrecognised, {record.Unusable.Count} unusable, "
            + $"{record.Blank.Count} blank, {record.Repeated.Count} repeated, {record.NotApplicable.Count} not applicable, {record.Overridden.Count} overridden.");
        List("Unrecognised, NO EFFECT", record.Unrecognised);
        List("Value could not be read, the default applies", record.Unusable);
        List("Not applicable in this mode, NO EFFECT", record.NotApplicable);
        List("Written on several lines, the last usable line applies", record.Repeated);
        List("Applied, then replaced by another setting", record.Overridden);
        if (record.WrittenTo is { } written) {
            Console.WriteLine($"Key record: {written}{(recordPathGiven ? string.Empty : " (beside the method file, where a run writes it)")}");
        }
    }

    private static void List(string title, IReadOnlyList<string> entries) {
        if (entries.Count == 0) {
            return;
        }
        Console.WriteLine($"{title}:");
        foreach (var entry in entries) {
            Console.WriteLine($"  {entry}");
        }
    }
}
