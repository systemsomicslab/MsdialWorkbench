using System;
using System.Collections.Generic;

namespace CompMs.App.MsdialConsole.Parser;

/// <summary>
/// Where one reading of a text method file writes its key record, and what the record said.
/// </summary>
/// <remarks>
/// A processing command passes none: the record goes beside the method file, as it always has.
/// The validate command passes one, to summarise the record and to write it only where it was
/// asked to: never beside the method file, where it would replace the record of the run that
/// last read that file, which is kept as that run's provenance. The lists are filled from the
/// same reading, before any refusal the reader raises, so they are complete even when the run
/// would be refused.
/// </remarks>
internal sealed class MethodFileKeyRecord
{
    public MethodFileKeyRecord(string? path) {
        Path = path;
    }

    // Processing commands defer their provenance record until the analysis files are accepted.
    // Validate continues to use the ordinary record and its explicitly requested output path.
    internal static MethodFileKeyRecord DeferredRun() => new MethodFileKeyRecord(null) { IsDeferredRun = true };
    internal bool IsDeferredRun { get; private set; }
    private Func<string?>? _writeDeferred;
    internal void DeferWrite(Func<string?> write) => _writeDeferred = write;
    internal void WriteDeferred() {
        WrittenTo = _writeDeferred?.Invoke();
        _writeDeferred = null;
    }

    /// <summary>The file to write the record to, or null to write none.</summary>
    public string? Path { get; }

    /// <summary>True once a text method file was read; false for a binary parameter file, which has no keys.</summary>
    public bool IsRead { get; private set; }

    /// <summary>The file the record was written to; null when none was asked for, or when it could not be written.</summary>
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

    internal void Fill(
        string? writtenTo,
        IReadOnlyList<string> applied,
        IReadOnlyList<string> unrecognised,
        IReadOnlyList<string> unusable,
        IReadOnlyList<string> blank,
        IReadOnlyList<string> notApplicable,
        IReadOnlyList<string> repeated,
        IReadOnlyList<string> overridden) {
        IsRead = true;
        WrittenTo = writtenTo;
        Applied = applied;
        Unrecognised = unrecognised;
        Unusable = unusable;
        Blank = blank;
        NotApplicable = notApplicable;
        Repeated = repeated;
        Overridden = overridden;
    }
}
