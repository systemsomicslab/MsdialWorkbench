using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CompMs.App.MsdialConsole.Parser;

/// <summary>
/// What one reading of a text method file said about its keys, and where the caller writes it.
/// </summary>
/// <remarks>
/// The reader only fills the record; it never writes it. The caller decides when, by calling
/// <see cref="Write"/>. A processing command uses <see cref="ForRun"/>, whose record goes beside
/// the method file, as it always has. The validate command passes the file it was asked to write,
/// or none: never beside the method file, where it would replace the record of the run that last
/// read that file, which is kept as that run's provenance. The lists are filled from the same
/// reading, before any refusal the reader raises, so they are complete even when the run would be
/// refused.
/// </remarks>
internal sealed class MethodFileKeyRecord
{
    /// <param name="path">The file <see cref="Write"/> writes to, or null to write none.</param>
    public MethodFileKeyRecord(string? path) {
        Path = path;
    }

    private MethodFileKeyRecord() {
        IsRunRecord = true;
    }

    /// <summary>A processing command's record, which <see cref="Write"/> puts beside the method file.</summary>
    internal static MethodFileKeyRecord ForRun() => new MethodFileKeyRecord();

    /// <summary>True for a processing command's record (<see cref="ForRun"/>).</summary>
    internal bool IsRunRecord { get; }

    /// <summary>The file to write the record to, or null to write none; unused for a run's record.</summary>
    public string? Path { get; }

    /// <summary>True once a text method file was read; false for a binary parameter file, which has no keys.</summary>
    public bool IsRead { get; private set; }

    /// <summary>The file the record was written to; null until <see cref="Write"/> wrote one.</summary>
    public string? WrittenTo { get; private set; }

    public IReadOnlyList<string> Applied { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> Unrecognised { get; private set; } = Array.Empty<string>();

    /// <summary>"key: value" for each line whose value could not be read.</summary>
    public IReadOnlyList<string> Unusable { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> Blank { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> NotApplicable { get; private set; } = Array.Empty<string>();

    /// <summary>The keys written on more than one line.</summary>
    public IReadOnlyList<string> Repeated { get; private set; } = Array.Empty<string>();

    /// <summary>"key: reason" for each applied key another setting replaces.</summary>
    public IReadOnlyList<string> Overridden { get; private set; } = Array.Empty<string>();

    private string? _methodFile;
    private string? _content;

    internal void Fill(
        string methodFile,
        string content,
        IReadOnlyList<string> applied,
        IReadOnlyList<string> unrecognised,
        IReadOnlyList<string> unusable,
        IReadOnlyList<string> blank,
        IReadOnlyList<string> notApplicable,
        IReadOnlyList<string> repeated,
        IReadOnlyList<string> overridden) {
        IsRead = true;
        _methodFile = methodFile;
        _content = content;
        Applied = applied;
        Unrecognised = unrecognised;
        Unusable = unusable;
        Blank = blank;
        NotApplicable = notApplicable;
        Repeated = repeated;
        Overridden = overridden;
    }

    /// <summary>
    /// Write the record as it was read: a run's beside the method file, as
    /// <c>&lt;name&gt;.keys.json</c>; any other to <see cref="Path"/>, whose folder is created.
    /// </summary>
    /// <remarks>
    /// Nothing is written when no text method file was read, or when the record has no
    /// <see cref="Path"/> and is not a run's. A failure to write is reported and never stops the
    /// run: the record describes the run, it does not perform it. Returns the file written, or null.
    /// </remarks>
    internal string? Write() {
        if (!IsRead || _methodFile is null || _content is null) {
            return null;
        }
        try {
            string target;
            if (IsRunRecord) {
                var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(_methodFile));
                if (string.IsNullOrEmpty(directory)) {
                    return null;
                }
                target = System.IO.Path.Combine(directory, System.IO.Path.GetFileNameWithoutExtension(_methodFile) + ".keys.json");
            }
            else if (Path is null) {
                return null;
            }
            else {
                target = Path;
                if (System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(target)) is { Length: > 0 } targetDirectory) {
                    Directory.CreateDirectory(targetDirectory);
                }
            }
            File.WriteAllText(target, _content, new UTF8Encoding(false));
            WrittenTo = target;
            return target;
        }
        catch (Exception error) {
            Console.WriteLine($"Method file key record could not be written: {error.Message}");
            return null;
        }
    }
}
