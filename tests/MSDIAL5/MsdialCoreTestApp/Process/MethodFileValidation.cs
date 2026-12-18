using CompMs.App.MsdialConsole.Parser;
using CompMs.Common.Extension;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.App.MsdialConsole.Process;

/// <summary>
/// The validate command: read a method file as a processing command reads it, apply every check by
/// which that command refuses to run that the method file and the existence of the files it names
/// decide, and say whether the run would start.
/// </summary>
/// <remarks>
/// NOTHING HERE DECIDES WHAT A KEY MEANS. The keys are read by the processing commands' own readers,
/// which fill the same key record a run writes, and the refusals are the processing commands' own
/// checks (<see cref="LcmsProcess.ReadMethod"/>, <see cref="LcmsProcess.RefusalAfterTheAnalysisFiles"/>,
/// <see cref="GcmsProcess.MissingMspLibrary"/>, the readers' contradicting-line checks), so this cannot
/// drift from the run as a hand-written schema would. What this adds is only the summary, the exit
/// code, and a check that each file the method file names exists (for lcms, each one the run reads).
///
/// NOTHING IS WRITTEN BESIDE THE METHOD FILE. A run leaves its key record there, tied to the method
/// file by its hash, and in a repository reanalysis that record is kept as the run's provenance;
/// validating the file afterwards, in an audit say, must not replace it. The record is written only
/// to --output.
///
/// What it cannot check: anything that depends on the raw data or the analysis file list (a missing
/// raw file, an analysis CSV, the GC-MS RI dictionaries of each file, Blank interpolation on replaced
/// analytical orders) or on the content of a library (an empty or unreadable MSP, an MSP or LBM
/// library without MS/MS spectra for the mass recalibration, what an RT correction peak selection
/// file holds).
/// </remarks>
internal static class MethodFileValidation
{
    /// <summary>The run would start, and every key took effect or was left blank.</summary>
    public const int WouldStart = 0;

    /// <summary>
    /// The run would start, but a key had no effect, a file the method file names is missing, or
    /// the key record could not be written to --output.
    /// </summary>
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
        "  The method file is read by the same reader the processing command uses, and what",
        "  happened to each key is summarised. With --output the key record",
        "  (msdial-method-file-keys.v1) is also written to that file, as a run writes it.",
        "  Nothing is written beside the method file, so a <name>.keys.json a run left",
        "  there is kept. Then every check by which the command refuses to run is applied,",
        "  as long as it needs neither the raw data nor the content of a library, and each",
        "  file the method file names is checked to exist (for lcms, each one the run",
        "  reads). For lcms the RT correction library, the automatic RT correction anchor",
        "  library and the MSP annotator settings table are read, as the run reads them",
        "  first. No raw data and no MSP, LBM or text library is read.",
        "",
        "  Some of these refusals the lcms run makes only after it has listed the analysis",
        "  files: an RT correction peak selection file that does not exist, with Execute RT",
        "  correction True; mass recalibration, or the annotation mass accuracy preview,",
        "  when no MSP or LBM file the method file names exists.",
        "",
        "Exit codes:",
        "  0  the run would start, and every key took effect or was left blank",
        "  1  the run would start, but a key had no effect (unrecognised, not applicable",
        "     in this mode, or a value that could not be read), a named file is missing,",
        "     or the key record could not be written to --output",
        "  2  the run would be refused, or the method file or command line could not be used",
        "",
        "Not checked: whatever depends on the raw data, the analysis file list or the",
        "content of a library.",
        "",
    });

    /// <summary>
    /// Validate <paramref name="methodFile"/> for <paramref name="mode"/>, writing the key record
    /// to <paramref name="keysOutput"/> when one is given, and nowhere otherwise.
    /// </summary>
    /// <returns><see cref="WouldStart"/>, <see cref="WouldStartWithWarnings"/> or <see cref="WouldBeRefused"/>.</returns>
    public static int Validate(string mode, string methodFile, string? keysOutput) {
        // Spelled as the processing commands are, which the command line matches exactly.
        mode ??= string.Empty;
        if (!Modes.Contains(mode, StringComparer.Ordinal)) {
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
        }

        Console.WriteLine($"Validating '{Path.GetFileName(methodPath)}' as a method file for the '{mode}' command. No raw data and no annotation library is read.");
        var record = new MethodFileKeyRecord(recordPath);
        var missingFiles = new List<string>();
        string? refusal = null;
        string? failure = null;
        try {
            refusal = Check(mode, methodPath, record, missingFiles);
        }
        catch (Exception ex) when (ex is FormatException or MethodFileException or IOException or InvalidDataException or UnauthorizedAccessException) {
            // What the readers throw stops the processing command before it starts: lines that
            // contradict each other (FormatException), unusable networking values
            // (MethodFileException), a file that cannot be read.
            refusal = ex.Message;
        }
        catch (Exception ex) {
            // Anything else may be a fault of this command as much as of the method file, so it is
            // not presented as the run's refusal.
            failure = $"{ex.GetType().Name}: {ex.Message}";
        }
        // Only to --output, and also for a file the run would refuse; never beside the method file.
        record.Write();

        Summarise(mode, record, recordPath is not null);
        var warnings = record.Unrecognised.Count + record.Unusable.Count + record.NotApplicable.Count + missingFiles.Count;
        if (record.IsRead && recordPath is not null && record.WrittenTo is null) {
            Console.WriteLine("Key record: NOT written to --output (see the message above).");
            warnings++;
        }
        if (missingFiles.Count > 0) {
            Console.WriteLine("Files the method file names that do not exist:");
            foreach (var missing in missingFiles) {
                Console.WriteLine($"  {missing}");
            }
        }

        if (failure is not null) {
            Console.WriteLine($"Result: the method file could not be checked: {failure}");
            Console.WriteLine($"Exit code {WouldBeRefused}.");
            return WouldBeRefused;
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
                AddMissing(LcmsFilesTheRunReads(method), missingFiles);
                return LcmsProcess.RefusalAfterTheAnalysisFiles(method);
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
    /// The keys of the files an LC-MS run reads only with its annotation libraries
    /// (CommonProcess.ParseLibraries), which the RT correction and MS2 mass accuracy previews never do.
    /// </summary>
    private static readonly HashSet<string> AnnotationLibraryKeys = new(StringComparer.Ordinal) {
        "MSP file path",
        "LBM file path",
        "Text DB file path",
        "Isotope text DB file path",
        "Compounds library file path for target detection",
    };

    /// <summary>
    /// The keys of the RT correction files. An LC-MS run that reads one of them refuses to run when
    /// it does not exist (<see cref="LcmsProcess.ReadMethod"/>,
    /// <see cref="LcmsProcess.RefusalAfterTheAnalysisFiles"/>), and otherwise does not read it.
    /// </summary>
    private static readonly HashSet<string> RtCorrectionFileKeys = new(StringComparer.Ordinal) {
        "Compounds library file path for RT correction",
        "RT correction peak selection file path",
        "Automatic RT correction anchor library file path",
    };

    /// <summary>
    /// The files the method file names that an LC-MS run reads, with the key that names each.
    /// </summary>
    /// <remarks>
    /// The RT correction files are left out: a missing one is a refusal when the run reads it, and
    /// has no effect when it does not. The annotation libraries and their settings tables are left
    /// out when a preview reads no library, and 'MSP file path' and 'Text DB file path' when a row
    /// of the matching settings table names a library, because the run then reads the table's
    /// libraries instead (<see cref="CommonProcess.EffectiveMspSettings"/>). The MSP table was read
    /// by <see cref="LcmsProcess.ReadMethod"/>; the text table is read here only to list its
    /// libraries, as the run reads it later and never refuses on it.
    /// </remarks>
    private static IEnumerable<(string Key, string Path)> LcmsFilesTheRunReads(LcmsProcess.Method method) {
        var readsLibraries = !method.AutomaticRtCorrectionPreviewOnly && !method.Ms2MassAccuracyPreviewOnly;
        var textMethodFile = method.TextMethodFile;
        var mspTable = readsLibraries ? ConfigParser.MspAnnotatorSettingsFile(textMethodFile) : null;
        var textTable = readsLibraries ? ConfigParser.TextAnnotatorSettingsFile(textMethodFile) : null;
        var textSettings = textTable is not null && File.Exists(textTable)
            ? ConfigParser.ReadTextAnnotatorSettings(textMethodFile, method.Parameter)
            : new List<TextAnnotatorSetting>();
        var mspFileReplaced = method.MspAnnotatorSettings.Any(setting => !setting.MspFilePath.IsEmptyOrNull());
        var textFileReplaced = textSettings.Any(setting => !setting.TextDbFilePath.IsEmptyOrNull());

        foreach (var (key, path) in ConfigParser.FilePaths(method.Parameter)) {
            if (RtCorrectionFileKeys.Contains(key)
                || (!readsLibraries && AnnotationLibraryKeys.Contains(key))
                || (key == "MSP file path" && mspFileReplaced)
                || (key == "Text DB file path" && textFileReplaced)) {
                continue;
            }
            yield return (key, path);
        }
        if (mspTable is not null) {
            yield return ("MSP annotator settings file path", mspTable);
        }
        foreach (var setting in method.MspAnnotatorSettings.Where(setting => !setting.MspFilePath.IsEmptyOrNull())) {
            yield return ($"MSP annotator {setting.AnnotatorId}", setting.MspFilePath);
        }
        if (textTable is not null) {
            yield return ("Text annotator settings file path", textTable);
        }
        foreach (var setting in textSettings.Where(setting => !setting.TextDbFilePath.IsEmptyOrNull())) {
            yield return ($"Text annotator {setting.AnnotatorId}", setting.TextDbFilePath);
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
        List("Not applicable, NO EFFECT", record.NotApplicable);
        List("Written on several lines, the last usable line applies", record.Repeated);
        List("Applied, then replaced by another setting", record.Overridden);
        if (record.WrittenTo is null) {
            // Without a record file, the reader's messages point here for the names.
            List("Left blank, the default applies", record.Blank);
        }
        if (record.WrittenTo is { } written) {
            Console.WriteLine($"Key record: {written}");
        }
        else if (!recordPathGiven) {
            Console.WriteLine("Key record: not written; give --output to write it. Nothing is written beside the method file.");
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
