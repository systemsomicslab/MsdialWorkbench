using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// The LC and MS conditions read from one raw data file.
/// </summary>
public sealed class AcquisitionConditionsResult
{
    public AcquisitionConditionsResult(string filePath, AcquisitionConditions lc, AcquisitionConditions ms) {
        FilePath = filePath;
        Lc = lc;
        Ms = ms;
    }

    public string FilePath { get; }
    public AcquisitionConditions Lc { get; }
    public AcquisitionConditions Ms { get; }

    /// <summary>The LC method as numbers, or null when <see cref="Lc"/> holds none.</summary>
    public LcMethod? LcMethod {
        get {
            if (!_lcMethodRead) {
                _lcMethod = CompMs.MsdialCore.Acquisition.LcMethod.From(Lc);
                _lcMethodRead = true;
            }
            return _lcMethod;
        }
    }
    private LcMethod? _lcMethod;
    private bool _lcMethodRead;
}

/// <summary>
/// Reads the acquisition conditions stored in vendor raw data files without the vendors' libraries:
/// Shimadzu .lcd, SCIEX .wiff (and the .wiff beside a .wiff2) and Agilent .d.
/// Results are kept per file until the file changes, so asking again is cheap.
/// </summary>
public sealed class AcquisitionConditionsReader
{
    public static AcquisitionConditionsReader Shared { get; } = new AcquisitionConditionsReader();

    private readonly ConcurrentDictionary<string, (DateTime Stamp, AcquisitionConditionsResult Result)> _cache = new ConcurrentDictionary<string, (DateTime, AcquisitionConditionsResult)>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The LC method of the raw data file at <paramref name="path"/> as numbers (gradient, flow, column temperature),
    /// or null when the file records none or its format has no reader. Results are cached like <see cref="Read(string)"/>.
    /// </summary>
    public LcMethod? ReadLcMethod(string path) {
        return CanReadMethod(path) ? Read(path).LcMethod : null;
    }

    /// <summary>
    /// Whether the format of <paramref name="path"/> has a method reader: Shimadzu .lcd, SCIEX .wiff/.wiff2 and Agilent .d.
    /// Looks at the name only, so it is cheap enough for a command's CanExecute.
    /// </summary>
    public static bool CanReadMethod(string? path) {
        if (string.IsNullOrEmpty(path)) {
            return false;
        }
        var extension = Path.GetExtension(path!.TrimEnd('\\', '/')).ToLowerInvariant();
        return extension == ".lcd" || extension == ".wiff" || extension == ".wiff2" || extension == ".d";
    }

    public AcquisitionConditionsResult Read(string path) {
        if (string.IsNullOrEmpty(path)) {
            var empty = AcquisitionConditions.Unavailable("The analysis file has no raw data path.");
            return new AcquisitionConditionsResult(path ?? string.Empty, empty, empty);
        }
        var stamp = GetStamp(path);
        if (_cache.TryGetValue(path, out var cached) && cached.Stamp == stamp) {
            return cached.Result;
        }
        var result = ReadCore(path);
        _cache[path] = (stamp, result);
        return result;
    }

    private static DateTime GetStamp(string path) {
        try {
            if (File.Exists(path)) {
                return File.GetLastWriteTimeUtc(path);
            }
            if (Directory.Exists(path)) {
                var method = Path.Combine(path, "AcqData", "AcqMethod.xml");
                return File.Exists(method) ? File.GetLastWriteTimeUtc(method) : Directory.GetLastWriteTimeUtc(path);
            }
        }
        catch (IOException) {
        }
        catch (UnauthorizedAccessException) {
        }
        return DateTime.MinValue;
    }

    internal static AcquisitionConditionsResult ReadCore(string path) {
        try {
            var (lc, ms) = ReadByFormat(path);
            return new AcquisitionConditionsResult(path, lc, ms);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Xml.XmlException || ex is FormatException || ex is ArgumentException) {
            var failed = AcquisitionConditions.Unavailable($"The acquisition conditions could not be read from {Path.GetFileName(path)}: {ex.Message}");
            return new AcquisitionConditionsResult(path, failed, failed);
        }
    }

    private static (AcquisitionConditions Lc, AcquisitionConditions Ms) ReadByFormat(string path) {
        if (Directory.Exists(path)) {
            if (AgilentConditionsReader.CanRead(path)) {
                return AgilentConditionsReader.Read(path);
            }
            return Unsupported(path);
        }
        if (!File.Exists(path)) {
            var missing = AcquisitionConditions.Unavailable($"The raw data file was not found: {path}");
            return (missing, missing);
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        switch (extension) {
            case ".lcd":
                using (var file = CompoundFile.Open(path)) {
                    return ShimadzuLcdConditionsReader.Read(file);
                }
            case ".wiff":
                using (var file = CompoundFile.Open(path)) {
                    return SciexWiffConditionsReader.Read(file);
                }
            case ".wiff2": {
                    var wiff = Path.ChangeExtension(path, ".wiff");
                    if (!File.Exists(wiff) || !CompoundFile.HasSignature(wiff)) {
                        var missing = AcquisitionConditions.Unavailable($"SCIEX OS stores the method in a .wiff file beside the .wiff2 file, and {Path.GetFileName(wiff)} was not found.");
                        return (missing, missing);
                    }
                    using var file = CompoundFile.Open(wiff);
                    return SciexWiffConditionsReader.Read(file);
                }
            default:
                return Unsupported(path);
        }
    }

    private static (AcquisitionConditions, AcquisitionConditions) Unsupported(string path) {
        var kind = Directory.Exists(path) ? "this kind of data folder" : $"{Path.GetExtension(path)} files";
        // The MS window still shows what the spectra tell; there is nothing to say about the method.
        return (AcquisitionConditions.Unavailable($"Method settings are not read from {kind}."), AcquisitionConditions.None);
    }

    /// <summary>Formats a gradient table as tab-separated text, for pasting into a methods section or a spreadsheet.</summary>
    public static string FormatGradient(IReadOnlyList<GradientStep> gradient) {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine("Time (min)\tFlow (mL/min)\tA (%)\tB (%)\tC (%)\tD (%)");
        foreach (var step in gradient) {
            builder.Append(ShimadzuLcdConditionsReader.Format(step.TimeMinutes)).Append('\t')
                .Append(Format(step.FlowMlPerMin)).Append('\t')
                .Append(Format(step.PercentA)).Append('\t')
                .Append(Format(step.PercentB)).Append('\t')
                .Append(Format(step.PercentC)).Append('\t')
                .Append(Format(step.PercentD)).AppendLine();
        }
        return builder.ToString();
    }

    private static string Format(double? value) => value is double v ? ShimadzuLcdConditionsReader.Format(v) : string.Empty;
}
