using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.DataObj;

/// <summary>What the peak cleanups took out of one file, for the report of the run.</summary>
public sealed class PeakCleanupSummary
{
    private readonly IReadOnlyDictionary<PeakCleanupKind, int> _removed;

    /// <param name="retained">The number of peaks that stayed.</param>
    /// <param name="tableError">Why the table of the removed peaks could not be written; null when it was.</param>
    public PeakCleanupSummary(string fileName, int retained, IReadOnlyCollection<RemovedPeak> removed, string tablePath, string? tableError) {
        FileName = fileName;
        _removed = removed.GroupBy(peak => peak.Kind).ToDictionary(group => group.Key, group => group.Count());
        Detected = retained + removed.Count;
        TablePath = tablePath;
        TableError = tableError;
    }

    public string FileName { get; }
    public int Detected { get; }
    public string TablePath { get; }
    public string? TableError { get; }

    /// <summary>Such as "120 of 3000 detected peaks removed (tail spikes: 120)".</summary>
    public string Describe() => Describe(new[] { this });

    /// <summary>The same for all files together.</summary>
    public static string Describe(IReadOnlyCollection<PeakCleanupSummary> files) {
        var kinds = files.SelectMany(file => file._removed).GroupBy(pair => pair.Key, pair => pair.Value).OrderBy(group => group.Key)
            .Select(group => (Label: RemovedPeakWriter.Label(group.Key), Count: group.Sum())).ToArray();
        var text = FormattableString.Invariant($"{kinds.Sum(kind => kind.Count)} of {files.Sum(file => file.Detected)} detected peaks removed");
        return kinds.Length == 0 ? text
            : $"{text} ({string.Join(", ", kinds.Select(kind => FormattableString.Invariant($"{kind.Label}: {kind.Count}")))})";
    }
}
