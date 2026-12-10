using System;
using System.Collections.Generic;

namespace CompMs.App.MsdialConsole.Parser;

/// <summary>
/// Where one reading of a text method file writes its key record, and what the record said.
/// </summary>
/// <remarks>
/// A processing command passes none: the record goes beside the method file, as it always has.
/// The validate command passes one, to put the record where it was asked to and to summarise it.
/// The lists are filled from the same reading that wrote the record, before any refusal the
/// reader raises, so they are complete even when the run would be refused.
/// </remarks>
internal sealed class MethodFileKeyRecord
{
    public MethodFileKeyRecord(string? path) {
        Path = path;
    }

    /// <summary>The file to write the record to, or null for &lt;stem&gt;.keys.json beside the method file.</summary>
    public string? Path { get; }

    /// <summary>True once a text method file was read; false for a binary parameter file, which has no keys.</summary>
    public bool IsRead { get; private set; }

    /// <summary>The file the record was written to, or null when it could not be written.</summary>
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
