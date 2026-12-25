using CompMs.MsdialCore.Acquisition;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media;

namespace CompMs.App.Msdial.ViewModel.Information;

/// <summary>One of the values shown first, as a tile: a label, the value and, on hover, more about it.</summary>
internal sealed class HighlightTile
{
    public HighlightTile(string label, string value, string? detail = null) {
        Label = label;
        Value = value;
        Detail = detail;
    }

    public string Label { get; }
    public string Value { get; }
    public string? Detail { get; }
}

/// <summary>A tick on a chart axis, at <see cref="X"/> in drawing units.</summary>
internal sealed class AxisTick
{
    public AxisTick(double x, string label) {
        X = x;
        Label = label;
    }

    public double X { get; }
    public string Label { get; }
}

/// <summary>One scan event drawn in the acquisition cycle, as wide as the time it takes.</summary>
internal sealed class CycleBlock
{
    public CycleBlock(double x, double width, Brush fill, string label, string toolTip) {
        X = x;
        Width = width;
        Fill = fill;
        Label = label;
        ToolTip = toolTip;
    }

    public double X { get; }
    public double Width { get; }
    public Brush Fill { get; }

    /// <summary>The text inside the block; empty when the block is too narrow for it.</summary>
    public string Label { get; }
    public string ToolTip { get; }
}

/// <summary>A row of the scan event table.</summary>
internal sealed class EventRow
{
    public EventRow(string number, string kind, string range, string collisionEnergy, string timePerScan, string scans, Brush fill) {
        Number = number;
        Kind = kind;
        Range = range;
        CollisionEnergy = collisionEnergy;
        TimePerScan = timePerScan;
        Scans = scans;
        Fill = fill;
    }

    public string Number { get; }
    public string Kind { get; }
    public string Range { get; }
    public string CollisionEnergy { get; }
    public string TimePerScan { get; }
    public string Scans { get; }
    public Brush Fill { get; }
}

/// <summary>The m/z range of one or more scan events, drawn as a bar along a shared m/z axis.</summary>
internal sealed class RangeBar
{
    public RangeBar(string label, string range, double x, double width, Brush fill, bool isObserved) {
        Label = label;
        Range = range;
        X = x;
        Width = width;
        Fill = fill;
        IsObserved = isObserved;
    }

    public string Label { get; }
    public string Range { get; }
    public double X { get; }
    public double Width { get; }
    public Brush Fill { get; }
    public bool IsObserved { get; }
}

/// <summary>
/// Lays out what the acquisition windows draw: the gradient axis, the acquisition cycle and the m/z ranges.
/// </summary>
internal static class AcquisitionDisplay
{
    internal const double CycleWidth = 640;
    internal const double RangeWidth = 420;

    public static readonly Brush Ms1Brush = Frozen(Color.FromRgb(0x3B, 0x6F, 0xB6));
    public static readonly Brush Ms2Brush = Frozen(Color.FromRgb(0x1A, 0x9E, 0x8F));
    public static readonly Brush GapBrush = Frozen(Color.FromRgb(0xB8, 0xBE, 0xC8));

    /// <summary>Ticks every 1, 2, 5, 10… units, chosen so that about five fit between 0 and <paramref name="end"/>.</summary>
    public static IReadOnlyList<AxisTick> Ticks(double start, double end, double width, string? suffix = null) {
        if (!(end > start) || width <= 0) {
            return Array.Empty<AxisTick>();
        }
        var step = NiceStep(end - start, 5);
        var first = Math.Ceiling(start / step - 1e-9) * step;
        var ticks = new List<AxisTick>();
        for (var value = first; value <= end + step * 1e-6; value += step) {
            ticks.Add(new AxisTick((value - start) / (end - start) * width, Format(value) + suffix));
        }
        return ticks;
    }

    /// <summary>The step of 1, 2, 2.5 or 5 times a power of ten that divides <paramref name="span"/> into closest to <paramref name="count"/> parts.</summary>
    internal static double NiceStep(double span, int count) {
        if (!(span > 0)) {
            return 1;
        }
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(span / count)));
        return new[] { 1, 2, 2.5, 5, 10, 20 }
            .Select(f => f * magnitude)
            .OrderBy(step => Math.Abs(span / step - count))
            .First();
    }

    /// <summary>
    /// The events of one cycle that runs every MS/MS scan, each as wide as its time per scan, and then the time
    /// the cycle takes beyond its scans (precursor selection, switching) as a grey block.
    /// </summary>
    public static IReadOnlyList<CycleBlock> CycleBlocks(MsAcquisitionCycle? cycle) {
        var events = CycleEvents(cycle);
        var scans = events.Sum(e => e.SecondsPerScan!.Value);
        var gap = CycleGapSeconds(cycle) ?? 0;
        var total = scans + gap;
        if (total <= 0) {
            return Array.Empty<CycleBlock>();
        }
        var blocks = new List<CycleBlock>();
        var x = 0d;
        foreach (var e in events) {
            var width = e.SecondsPerScan!.Value / total * CycleWidth;
            var label = e.MsLevel <= 1 ? "MS1" : e.Number.ToString(CultureInfo.InvariantCulture);
            if (width < 7 * label.Length + 4) {
                label = width >= 12 && e.MsLevel > 1 ? e.Number.ToString(CultureInfo.InvariantCulture) : string.Empty;
                if (width < 7 * label.Length + 4) {
                    label = string.Empty;
                }
            }
            blocks.Add(new CycleBlock(x, Math.Max(width - 1, 0.5), e.MsLevel <= 1 ? Ms1Brush : Ms2Brush, label, Describe(e)));
            x += width;
        }
        if (gap > 0) {
            var width = gap / total * CycleWidth;
            blocks.Add(new CycleBlock(x, Math.Max(width - 1, 0.5), GapBrush, width >= 40 ? FormatSeconds(gap) : string.Empty,
                $"Between scans: {FormatSeconds(gap)}\nThe cycle takes this much longer than its scans, for precursor selection and switching."));
        }
        return blocks;
    }

    /// <summary>How long the drawn cycle takes: its scans and the time between them.</summary>
    public static double? CycleSeconds(MsAcquisitionCycle? cycle) {
        var events = CycleEvents(cycle);
        return events.Count > 0 ? events.Sum(e => e.SecondsPerScan!.Value) + (CycleGapSeconds(cycle) ?? 0) : null;
    }

    /// <summary>
    /// How much longer the full cycle takes than its scans, when that is more than a few percent: the time the
    /// instrument spends picking precursors and switching between scans.
    /// </summary>
    public static double? CycleGapSeconds(MsAcquisitionCycle? cycle) {
        if (cycle?.FullCycleSeconds is not double full) {
            return null;
        }
        var events = CycleEvents(cycle);
        if (!events.Any(e => e.MsLevel > 1)) {
            return null;
        }
        var gap = full - events.Sum(e => e.SecondsPerScan!.Value);
        return gap > Math.Max(0.02, full * 0.05) ? gap : null;
    }

    /// <summary>The drawn cycle in words, such as "MS1 203 ms + 3 × MS/MS 105 ms + 300 ms between scans ≈ 823 ms".</summary>
    public static string DescribeCycle(MsAcquisitionCycle? cycle) {
        var events = CycleEvents(cycle);
        if (events.Count == 0 || CycleSeconds(cycle) is not double total) {
            return string.Empty;
        }
        var parts = new List<string>();
        foreach (var level in events.GroupBy(e => e.MsLevel <= 1)) {
            var times = level.Select(e => e.SecondsPerScan!.Value).ToArray();
            var name = level.Key ? "MS1" : "MS/MS";
            var same = times.Max() - times.Min() <= 0.005;
            parts.Add(times.Length == 1 ? $"{name} {FormatSeconds(times[0])}"
                : same ? $"{times.Length} × {name} {FormatSeconds(times[0])}"
                : $"{times.Length} × {name} ({FormatSeconds(times.Sum())} in all)");
        }
        if (CycleGapSeconds(cycle) is double gap) {
            parts.Add($"{FormatSeconds(gap)} between scans");
        }
        return string.Join(" + ", parts) + $" ≈ {FormatSeconds(total)}";
    }

    private static IReadOnlyList<MsAcquisitionEvent> CycleEvents(MsAcquisitionCycle? cycle) {
        return cycle?.Events.Where(e => e.ScanCount > 0 && e.SecondsPerScan > 0).OrderBy(e => e.Number).ToArray() ?? Array.Empty<MsAcquisitionEvent>();
    }

    public static IReadOnlyList<EventRow> EventRows(MsAcquisitionCycle? cycle) {
        if (cycle is null) {
            return Array.Empty<EventRow>();
        }
        return cycle.Events.Select(e => new EventRow(
                e.Number.ToString(CultureInfo.InvariantCulture),
                e.Kind + (string.IsNullOrEmpty(e.ScanType) ? string.Empty : $" ({e.ScanType})"),
                RangeText(e),
                string.IsNullOrEmpty(e.CollisionEnergy) ? "–" : e.CollisionEnergy + " eV",
                e.SecondsPerScan is double s ? FormatSeconds(s) + (e.IsTimeEstimated ? " *" : string.Empty) : "–",
                e.ScanCount.ToString("N0", CultureInfo.InvariantCulture),
                e.MsLevel <= 1 ? Ms1Brush : Ms2Brush))
            .ToArray();
    }

    /// <summary>The m/z ranges, one bar for each run of consecutive events that share a range, on an axis from <paramref name="axisStart"/>.</summary>
    public static IReadOnlyList<RangeBar> RangeBars(MsAcquisitionCycle? cycle, out double axisStart, out double axisEnd) {
        axisStart = 0;
        axisEnd = 0;
        var events = cycle?.Events.Where(e => e.LowMz.HasValue && e.HighMz.HasValue && e.HighMz > e.LowMz).OrderBy(e => e.Number).ToArray();
        if (events is null || events.Length == 0) {
            return Array.Empty<RangeBar>();
        }
        var step = NiceStep(events.Max(e => e.HighMz!.Value) - events.Min(e => e.LowMz!.Value), 5);
        axisStart = Math.Floor(events.Min(e => e.LowMz!.Value) / step) * step;
        axisEnd = Math.Ceiling(events.Max(e => e.HighMz!.Value) / step) * step;
        var span = Math.Max(axisEnd - axisStart, 1e-6);

        var groups = new List<List<MsAcquisitionEvent>>();
        foreach (var e in events) {
            var last = groups.LastOrDefault();
            if (last is not null && SameRange(last[0], e)) {
                last.Add(e);
            }
            else {
                groups.Add(new List<MsAcquisitionEvent> { e });
            }
        }
        var bars = new List<RangeBar>();
        foreach (var group in groups) {
            var first = group[0];
            var numbers = group.Count == 1 ? $"event {first.Number}" : $"events {first.Number}–{group[group.Count - 1].Number}";
            var x = (first.LowMz!.Value - axisStart) / span * RangeWidth;
            var width = (first.HighMz!.Value - first.LowMz.Value) / span * RangeWidth;
            bars.Add(new RangeBar($"{first.Kind} · {numbers}", RangeText(first), x, Math.Max(width, 1), first.MsLevel <= 1 ? Ms1Brush : Ms2Brush, first.IsRangeObserved));
        }
        return bars;
    }

    private static bool SameRange(MsAcquisitionEvent a, MsAcquisitionEvent b) {
        if (a.MsLevel != b.MsLevel || a.IsRangeObserved != b.IsRangeObserved) {
            return false;
        }
        // Ranges seen in the spectra differ a little from event to event, so those are compared to the nearest 50.
        var tolerance = a.IsRangeObserved ? 50 : 1e-6;
        return Math.Abs(a.LowMz!.Value - b.LowMz!.Value) <= tolerance && Math.Abs(a.HighMz!.Value - b.HighMz!.Value) <= tolerance;
    }

    public static string RangeText(MsAcquisitionEvent e) {
        if (e.LowMz is not double low || e.HighMz is not double high) {
            return "–";
        }
        return e.IsRangeObserved
            ? $"m/z {Math.Floor(low).ToString(CultureInfo.InvariantCulture)}–{Math.Ceiling(high).ToString(CultureInfo.InvariantCulture)} (seen in the data)"
            : $"m/z {Format(low)}–{Format(high)}";
    }

    private static string Describe(MsAcquisitionEvent e) {
        var parts = new List<string> { $"Event {e.Number}: {e.Kind}", RangeText(e) };
        if (!string.IsNullOrEmpty(e.CollisionEnergy)) {
            parts.Add($"CE {e.CollisionEnergy} eV");
        }
        if (e.SecondsPerScan is double s) {
            parts.Add(FormatSeconds(s) + " per scan");
        }
        parts.Add($"{e.ScanCount:N0} scans");
        return string.Join("\n", parts);
    }

    public static string FormatSeconds(double seconds) {
        return seconds < 1
            ? (seconds * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms"
            : seconds.ToString("0.##", CultureInfo.InvariantCulture) + " s";
    }

    public static string Format(double value) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);

    private static Brush Frozen(Color color) {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
