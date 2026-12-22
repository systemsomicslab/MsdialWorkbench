using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment;

/// <summary>
/// Each file's MS1 scan times, taken by the per-file processing from the spectra it has read, so
/// that the automatic alignment RT correction of the same run need not read the file's raw data
/// again when it is given no user anchor (Automatic mode): its MS1 scan times are then all
/// <see cref="AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile"/> takes from it.
/// </summary>
/// <remarks>
/// <para>
/// The times are kept in memory for one run, one double per MS1 scan per file, and nothing is
/// written. They are taken from the provider the file's peaks were picked from, after the mass
/// recalibration decision: a recalibration moves m/z, not scan times, and the provider reads the
/// file as one made for the correction later would (the same factory, the same file state).
/// </para>
/// <para>
/// A file is read as before when there are user anchors to detect, when no times were taken for
/// it (a correction in a later session, as the GUI's can be), or when its raw data is no longer at
/// the path the times were taken from, so that a correction that would have failed on reading it
/// fails as it did.
/// </para>
/// </remarks>
public sealed class AutomaticRtCorrectionMs1ScanTimes {
    private readonly ConcurrentDictionary<int, Entry> _entries = new();

    /// <summary>The number of files whose times are kept.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Keeps <paramref name="file"/>'s MS1 scan times of <paramref name="ionMode"/>'s polarity,
    /// as <see cref="Ms1CycleProfile.FromSpectra"/> selects them, from the spectra
    /// <paramref name="provider"/> has read. Safe to call from the per-file workers at once.
    /// </summary>
    public void Capture(AnalysisFileBean file, IDataProvider provider, IonMode ionMode) {
        if (file is null) throw new ArgumentNullException(nameof(file));
        if (provider is null) throw new ArgumentNullException(nameof(provider));
        var times = Ms1CycleProfile.ScanTimes(provider.LoadMsSpectrums(), ionMode).ToArray();
        _entries[file.AnalysisFileId] = new Entry(file, file.AnalysisFilePath, ionMode, times);
    }

    /// <summary>
    /// What <see cref="AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile"/> would read from
    /// <paramref name="file"/> given <paramref name="anchors"/>, from the kept times; null when the
    /// file must be read instead: there are anchors, no times were kept for this file (this
    /// object, its path, the parameter's ion mode), or its raw data is no longer there.
    /// </summary>
    public AutomaticRtCorrectionRawFileReading? TryRead(AnalysisFileBean file, ParameterBase parameter, IReadOnlyList<MoleculeMsReference> anchors) {
        if (file is null) throw new ArgumentNullException(nameof(file));
        if (parameter is null) throw new ArgumentNullException(nameof(parameter));
        if (anchors is null) throw new ArgumentNullException(nameof(anchors));
        if (anchors.Count != 0
            || !_entries.TryGetValue(file.AnalysisFileId, out var entry)
            || !ReferenceEquals(entry.File, file)
            || !string.Equals(entry.Path, file.AnalysisFilePath, StringComparison.Ordinal)
            || entry.IonMode != parameter.IonMode
            || !(File.Exists(entry.Path) || Directory.Exists(entry.Path))) {
            return null;
        }
        return AutomaticAlignmentRtCorrectionWorkflow.ReadingWithoutAnchors(entry.Times);
    }

    private sealed class Entry {
        public Entry(AnalysisFileBean file, string path, IonMode ionMode, double[] times) {
            File = file;
            Path = path;
            IonMode = ionMode;
            Times = times;
        }

        public AnalysisFileBean File { get; }
        public string Path { get; }
        public IonMode IonMode { get; }
        public double[] Times { get; }
    }
}
