using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// A scan event as the MS method sets it: its m/z range and collision energy.
/// </summary>
public sealed class MsEventSetting
{
    /// <param name="id">The event's number in the method, or null for a setting every event of <paramref name="msLevel"/> shares.</param>
    public MsEventSetting(int? id, int msLevel, string? name = null, double? lowMz = null, double? highMz = null, string? collisionEnergy = null) {
        Id = id;
        MsLevel = msLevel;
        Name = name;
        LowMz = lowMz;
        HighMz = highMz;
        CollisionEnergy = collisionEnergy;
    }

    public int? Id { get; }
    public int MsLevel { get; }
    public string? Name { get; }
    public double? LowMz { get; }
    public double? HighMz { get; }
    public string? CollisionEnergy { get; }
}

/// <summary>
/// What one spectrum's header says, as much as the cycle analysis needs.
/// </summary>
public readonly struct ScanRecord
{
    public ScanRecord(double timeMinutes, int msLevel, int experimentId = 0, double collisionEnergy = 0, double lowestMz = 0, double highestMz = 0, double scanWindowLowMz = 0, double scanWindowHighMz = 0) {
        TimeMinutes = timeMinutes;
        MsLevel = msLevel;
        ExperimentId = experimentId;
        CollisionEnergy = collisionEnergy;
        LowestMz = lowestMz;
        HighestMz = highestMz;
        ScanWindowLowMz = scanWindowLowMz;
        ScanWindowHighMz = scanWindowHighMz;
    }

    public double TimeMinutes { get; }
    public int MsLevel { get; }
    public int ExperimentId { get; }
    public double CollisionEnergy { get; }
    public double LowestMz { get; }
    public double HighestMz { get; }

    /// <summary>The scan range the method set, when the reader gives it (0 otherwise).</summary>
    public double ScanWindowLowMz { get; }
    public double ScanWindowHighMz { get; }
}

/// <summary>
/// One scan event of the acquisition cycle, with its settings and what the data show of it.
/// </summary>
public sealed class MsAcquisitionEvent
{
    public MsAcquisitionEvent(int number, int msLevel, string? scanType, double? lowMz, double? highMz, bool isRangeObserved, string? collisionEnergy, double? secondsPerScan, int scanCount, bool isTimeEstimated = false) {
        Number = number;
        MsLevel = msLevel;
        ScanType = scanType;
        LowMz = lowMz;
        HighMz = highMz;
        IsRangeObserved = isRangeObserved;
        CollisionEnergy = collisionEnergy;
        SecondsPerScan = secondsPerScan;
        ScanCount = scanCount;
        IsTimeEstimated = isTimeEstimated;
    }

    /// <summary>The event's position in the cycle, from 1.</summary>
    public int Number { get; }
    public int MsLevel { get; }

    /// <summary>The vendor's name for the scan, such as TOFMSMS, when the file gives one.</summary>
    public string? ScanType { get; }
    public double? LowMz { get; }
    public double? HighMz { get; }

    /// <summary>True when the m/z range is the lowest and highest m/z seen in the spectra, because the method's range was not available.</summary>
    public bool IsRangeObserved { get; }
    public string? CollisionEnergy { get; }

    /// <summary>
    /// The median time from the start of one of this event's scans to the start of the next scan of the same level:
    /// MS1 to MS1, or MS/MS to MS/MS. The step from the last MS/MS back to MS1 also holds the instrument's
    /// precursor selection and switching time, so it is not counted here.
    /// </summary>
    public double? SecondsPerScan { get; }
    public int ScanCount { get; }

    /// <summary>True when this event is never followed by a scan of its level, so its time is that of the other MS/MS events.</summary>
    public bool IsTimeEstimated { get; }

    public string Kind => MsLevel <= 1 ? "MS1" : "MS/MS";
}

/// <summary>
/// The acquisition cycle the spectra show: the scan events and how long one cycle takes.
/// </summary>
public sealed class MsAcquisitionCycle
{
    public MsAcquisitionCycle(
        IReadOnlyList<MsAcquisitionEvent> events,
        double? medianCycleSeconds,
        double? fullCycleSeconds,
        double? ms1OnlyCycleSeconds,
        int maxMs2PerCycle,
        double meanMs2PerCycle,
        int ms1ScanCount,
        int ms2ScanCount) {
        Events = events;
        MedianCycleSeconds = medianCycleSeconds;
        FullCycleSeconds = fullCycleSeconds;
        Ms1OnlyCycleSeconds = ms1OnlyCycleSeconds;
        MaxMs2PerCycle = maxMs2PerCycle;
        MeanMs2PerCycle = meanMs2PerCycle;
        Ms1ScanCount = ms1ScanCount;
        Ms2ScanCount = ms2ScanCount;
    }

    public IReadOnlyList<MsAcquisitionEvent> Events { get; }

    /// <summary>The median time between the starts of consecutive MS1 scans.</summary>
    public double? MedianCycleSeconds { get; }

    /// <summary>The median cycle time of the cycles that ran the most MS/MS scans, which is the longest a cycle gets.</summary>
    public double? FullCycleSeconds { get; }

    /// <summary>The median cycle time of the cycles without MS/MS scans.</summary>
    public double? Ms1OnlyCycleSeconds { get; }
    public int MaxMs2PerCycle { get; }
    public double MeanMs2PerCycle { get; }
    public int Ms1ScanCount { get; }
    public int Ms2ScanCount { get; }
}

/// <summary>
/// Works out the scan events and the cycle time from the order and start times of the spectra.
/// </summary>
public static class MsAcquisitionCycleAnalyzer
{
    public static MsAcquisitionCycle? Analyze(IReadOnlyList<ScanRecord> scans, IReadOnlyList<MsEventSetting>? settings = null) {
        if (scans is null || scans.Count == 0) {
            return null;
        }
        settings ??= Array.Empty<MsEventSetting>();
        var ordered = scans.OrderBy(s => s.TimeMinutes).ToArray();

        // SCIEX numbers each scan with its experiment. Other vendors' readers do not, so an event is
        // its place in the cycle: the MS1 scan is event 1 and the k-th MS/MS scan after it is event k + 1.
        var byExperiment = ordered.Any(s => s.ExperimentId != 0);
        var keys = new int[ordered.Length];
        var position = 0;
        for (var i = 0; i < ordered.Length; i++) {
            if (byExperiment) {
                keys[i] = ordered[i].ExperimentId;
            }
            else {
                position = ordered[i].MsLevel <= 1 ? 1 : position + 1;
                keys[i] = Math.Max(position, 1);
            }
        }
        // Events are shown from 1. Experiment numbers start from 0, places in the cycle from 1.
        var numberOffset = byExperiment ? 1 : 0;
        var settingOffset = !byExperiment && settings.Any(s => s.Id == 0) ? 1 : 0;

        var events = new List<MsAcquisitionEvent>();
        var groups = Enumerable.Range(0, ordered.Length).GroupBy(i => keys[i]).ToDictionary(g => g.Key, g => g.ToArray());
        var settingKeys = settings.Where(s => s.Id.HasValue).Select(s => s.Id!.Value + settingOffset);
        foreach (var key in groups.Keys.Concat(settingKeys).Distinct().OrderBy(k => k)) {
            groups.TryGetValue(key, out var indices);
            indices ??= Array.Empty<int>();
            var msLevel = indices.Length > 0 ? ordered[indices[0]].MsLevel : 0;
            var setting = settings.FirstOrDefault(s => s.Id.HasValue && s.Id.Value + settingOffset == key)
                ?? settings.FirstOrDefault(s => !s.Id.HasValue && s.MsLevel == msLevel);
            if (msLevel == 0) {
                msLevel = setting?.MsLevel ?? 0;
            }
            if (msLevel == 0) {
                continue;
            }

            double? low = setting?.LowMz, high = setting?.HighMz;
            var observed = false;
            if ((low is null || high is null) && indices.Length > 0) {
                var windows = indices.Where(i => ordered[i].ScanWindowLowMz > 0 && ordered[i].ScanWindowHighMz > ordered[i].ScanWindowLowMz).ToArray();
                if (windows.Length > 0) {
                    low ??= windows.Min(i => ordered[i].ScanWindowLowMz);
                    high ??= windows.Max(i => ordered[i].ScanWindowHighMz);
                }
            }
            if ((low is null || high is null) && indices.Length > 0) {
                var lows = indices.Select(i => ordered[i].LowestMz).Where(v => v > 0).ToArray();
                var highs = indices.Select(i => ordered[i].HighestMz).Where(v => v > 0).ToArray();
                if (lows.Length > 0 && highs.Length > 0) {
                    low ??= lows.Min();
                    high ??= highs.Max();
                    observed = true;
                }
            }

            var energy = setting?.CollisionEnergy;
            if (string.IsNullOrEmpty(energy) && msLevel > 1) {
                var energies = indices.Select(i => ordered[i].CollisionEnergy).Where(e => e > 0).Distinct().OrderBy(e => e).ToArray();
                if (energies.Length > 0) {
                    energy = string.Join(", ", energies.Take(3).Select(Format)) + (energies.Length > 3 ? ", …" : string.Empty);
                }
            }

            var time = Median(SameLevelSteps(ordered, indices));
            var estimated = false;
            if (time is null && msLevel > 1 && indices.Length > 0) {
                // The last MS/MS event of a cycle is always followed by MS1; it takes as long as the other MS/MS events.
                time = Median(SameLevelSteps(ordered, Enumerable.Range(0, ordered.Length).Where(i => ordered[i].MsLevel > 1)));
                estimated = time.HasValue;
            }
            time ??= Median(Steps(ordered, indices));
            events.Add(new MsAcquisitionEvent(key + numberOffset, msLevel, setting?.Name, low, high, observed, energy, time, indices.Length, estimated));
        }

        var ms1 = Enumerable.Range(0, ordered.Length).Where(i => ordered[i].MsLevel <= 1).ToArray();
        var cycles = new List<(double Seconds, int Ms2)>();
        for (var k = 0; k + 1 < ms1.Length; k++) {
            var seconds = (ordered[ms1[k + 1]].TimeMinutes - ordered[ms1[k]].TimeMinutes) * 60;
            if (seconds > 0) {
                cycles.Add((seconds, ms1[k + 1] - ms1[k] - 1));
            }
        }
        var maxMs2 = cycles.Count > 0 ? cycles.Max(c => c.Ms2) : 0;
        return new MsAcquisitionCycle(
            events,
            Median(cycles.Select(c => c.Seconds).ToArray()),
            maxMs2 > 0 ? Median(cycles.Where(c => c.Ms2 == maxMs2).Select(c => c.Seconds).ToArray()) : null,
            Median(cycles.Where(c => c.Ms2 == 0).Select(c => c.Seconds).ToArray()),
            maxMs2,
            cycles.Count > 0 ? cycles.Average(c => c.Ms2) : 0,
            ms1.Length,
            ordered.Length - ms1.Length);
    }

    private static double[] SameLevelSteps(IReadOnlyList<ScanRecord> scans, IEnumerable<int> indices) {
        return indices.Where(i => i + 1 < scans.Count && (scans[i].MsLevel <= 1) == (scans[i + 1].MsLevel <= 1))
            .Select(i => (scans[i + 1].TimeMinutes - scans[i].TimeMinutes) * 60)
            .Where(d => d > 0)
            .ToArray();
    }

    private static double[] Steps(IReadOnlyList<ScanRecord> scans, IEnumerable<int> indices) {
        return indices.Where(i => i + 1 < scans.Count)
            .Select(i => (scans[i + 1].TimeMinutes - scans[i].TimeMinutes) * 60)
            .Where(d => d > 0)
            .ToArray();
    }

    internal static double? Median(IReadOnlyList<double> values) {
        if (values.Count == 0) {
            return null;
        }
        var sorted = values.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
