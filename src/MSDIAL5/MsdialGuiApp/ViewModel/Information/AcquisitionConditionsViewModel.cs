using CompMs.App.Msdial.Model.Information;
using CompMs.CommonMVVM;
using CompMs.CommonMVVM.Common;
using CompMs.MsdialCore.Acquisition;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace CompMs.App.Msdial.ViewModel.Information;

internal sealed class AcquisitionConditionsViewModel : ViewModelBase, IDialogPropertiesViewModel
{
    // The size of the %B profile drawn beside the gradient table.
    internal const double ProfileWidth = 360;
    internal const double ProfileHeight = 150;

    private readonly AcquisitionConditionsModel _model;

    public AcquisitionConditionsViewModel(AcquisitionConditionsModel model) {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _model.AddTo(Disposables);

        Heading = model.Kind == AcquisitionConditionsKind.Lc ? "LC conditions" : "MS conditions";

        // The model reads on a worker thread and may finish while this constructor runs. Listening for changes
        // before reading the current values means none is missed: a change in between only causes one more read.
        var changed = Observable.Merge(model.PropertyChangedAsObservable().Select(_ => Unit.Default), Observable.Return(Unit.Default));
        IObservable<T> Observe<T>(Func<AcquisitionConditionsModel, T> getter) => changed.Select(_ => getter(model));

        FileName = Observe(m => m.FileName).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        FilePath = Observe(m => m.FilePath).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        IsLoading = Observe(m => m.IsLoading).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsReadingRawData = Observe(m => m.IsReadingRawData).ToReadOnlyReactivePropertySlim().AddTo(Disposables);

        var conditions = Observe(m => m.Conditions).DistinctUntilChanged();
        Source = conditions.Select(c => c?.Source ?? string.Empty).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        MethodName = conditions.Select(c => c?.MethodName ?? string.Empty).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        var both = Observe(m => (m.Conditions, m.RawData)).DistinctUntilChanged();
        Notes = both.Select(x => (IReadOnlyList<string>)(x.Conditions?.Notes ?? Array.Empty<string>()).Concat(x.RawData?.Errors ?? Array.Empty<string>()).ToArray())
            .ToReadOnlyReactivePropertySlim(Array.Empty<string>())
            .AddTo(Disposables);
        Highlights = both.Select(x => BuildHighlights(x.Conditions, x.RawData)).ToReadOnlyReactivePropertySlim(Array.Empty<HighlightTile>()).AddTo(Disposables);
        TimeTicks = conditions.Select(c => c?.Gradient.Count > 0 ? AcquisitionDisplay.Ticks(0, c.Gradient.Max(s => s.TimeMinutes), ProfileWidth) : Array.Empty<AxisTick>())
            .ToReadOnlyReactivePropertySlim(Array.Empty<AxisTick>())
            .AddTo(Disposables);

        var cycle = Observe(m => m.RawData?.Cycle).DistinctUntilChanged();
        HasCycle = cycle.Select(c => c is { Events.Count: > 0 }).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        CycleBlocks = cycle.Select(AcquisitionDisplay.CycleBlocks).ToReadOnlyReactivePropertySlim(Array.Empty<CycleBlock>()).AddTo(Disposables);
        CycleCaption = cycle.Select(DescribeDrawnCycle).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        CycleFacts = cycle.Select(BuildCycleFacts).ToReadOnlyReactivePropertySlim(Array.Empty<HighlightTile>()).AddTo(Disposables);
        EventRows = cycle.Select(AcquisitionDisplay.EventRows).ToReadOnlyReactivePropertySlim(Array.Empty<EventRow>()).AddTo(Disposables);
        var ranges = cycle.Select(c => (Bars: AcquisitionDisplay.RangeBars(c, out var start, out var end), Start: start, End: end));
        RangeBars = ranges.Select(r => r.Bars).ToReadOnlyReactivePropertySlim(Array.Empty<RangeBar>()).AddTo(Disposables);
        HasEstimatedTime = cycle.Select(c => c?.Events.Any(e => e.IsTimeEstimated) ?? false).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasRangeBars = RangeBars.Select(b => b.Count > 0).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        RangeTicks = ranges.Select(r => AcquisitionDisplay.Ticks(r.Start, r.End, AcquisitionDisplay.RangeWidth)).ToReadOnlyReactivePropertySlim(Array.Empty<AxisTick>()).AddTo(Disposables);
        Gradient = conditions.Select(c => ToTable(c?.Gradient)).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasGradient = conditions.Select(c => c?.Gradient.Count > 0).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        BProfile = conditions.Select(c => ToProfile(c?.Gradient)).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        ProfileEndTime = conditions.Select(c => c?.Gradient.Count > 0 ? FormatNumber(c.Gradient.Max(s => s.TimeMinutes)) + " min" : string.Empty).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        Sections = both
            .Select(x => BuildSections(x.Conditions, x.RawData))
            .ToReadOnlyReactivePropertySlim(Array.Empty<ConditionSection>())
            .AddTo(Disposables);
        HasSource = Source.Select(s => !string.IsNullOrEmpty(s)).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasMethodName = MethodName.Select(s => !string.IsNullOrEmpty(s)).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasSummary = Highlights.CombineLatest(HasSource, (h, s) => h.Count > 0 || s).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasMethodDetails = Sections.CombineLatest(HasMethodName, (s, m) => s.Count > 0 || m).ToReadOnlyReactivePropertySlim().AddTo(Disposables);

        CopyCommand = new ReactiveCommand().WithSubscribe(() => SetClipboard(FormatAll())).AddTo(Disposables);
        CopyGradientCommand = HasGradient.ToReactiveCommand().WithSubscribe(() => {
            if (_model.Conditions is { } c) {
                SetClipboard(AcquisitionConditionsReader.FormatGradient(c.Gradient));
            }
        }).AddTo(Disposables);
    }

    public string Heading { get; }
    public ReadOnlyReactivePropertySlim<string> FileName { get; }
    public ReadOnlyReactivePropertySlim<string> FilePath { get; }
    public ReadOnlyReactivePropertySlim<bool> IsLoading { get; }
    public ReadOnlyReactivePropertySlim<bool> IsReadingRawData { get; }
    public ReadOnlyReactivePropertySlim<string> Source { get; }
    public ReadOnlyReactivePropertySlim<string> MethodName { get; }
    public ReadOnlyReactivePropertySlim<bool> HasSource { get; }
    public ReadOnlyReactivePropertySlim<bool> HasMethodName { get; }
    public ReadOnlyReactivePropertySlim<bool> HasSummary { get; }
    public ReadOnlyReactivePropertySlim<bool> HasMethodDetails { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<string>> Notes { get; }
    public ReadOnlyReactivePropertySlim<DataView?> Gradient { get; }
    public ReadOnlyReactivePropertySlim<bool> HasGradient { get; }
    public ReadOnlyReactivePropertySlim<PointCollection?> BProfile { get; }
    public ReadOnlyReactivePropertySlim<string> ProfileEndTime { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<ConditionSection>> Sections { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<HighlightTile>> Highlights { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<AxisTick>> TimeTicks { get; }

    public ReadOnlyReactivePropertySlim<bool> HasCycle { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<CycleBlock>> CycleBlocks { get; }
    public ReadOnlyReactivePropertySlim<string> CycleCaption { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<HighlightTile>> CycleFacts { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<EventRow>> EventRows { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<RangeBar>> RangeBars { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<AxisTick>> RangeTicks { get; }
    public ReadOnlyReactivePropertySlim<bool> HasRangeBars { get; }
    public ReadOnlyReactivePropertySlim<bool> HasEstimatedTime { get; }

    public double CycleWidth => AcquisitionDisplay.CycleWidth;
    public double RangeWidth => AcquisitionDisplay.RangeWidth;

    public ReactiveCommand CopyCommand { get; }
    public ReactiveCommand CopyGradientCommand { get; }

    string? IDialogPropertiesViewModel.Title => Heading;
    double? IDialogPropertiesViewModel.Width => 820;
    double? IDialogPropertiesViewModel.Height => 860;

    private static IReadOnlyList<ConditionSection> BuildSections(AcquisitionConditions? conditions, RawDataConditions? rawData) {
        var sections = new List<ConditionSection>();
        if (rawData?.Summary is { Items.Count: > 0 } summary) {
            sections.Add(summary);
        }
        if (rawData?.IonSource is { Items.Count: > 0 } ionSource) {
            sections.Add(ionSource);
        }
        sections.AddRange(conditions?.Sections ?? Array.Empty<ConditionSection>());
        return sections;
    }

    /// <summary>
    /// The values a person looks for first. For MS conditions the reader's method files come first, then what the raw data show:
    /// instrument, polarity, acquisition type, cycle time and m/z ranges.
    /// </summary>
    internal static IReadOnlyList<HighlightTile> BuildHighlights(AcquisitionConditions? conditions, RawDataConditions? rawData) {
        var tiles = (conditions?.Highlights ?? Array.Empty<ConditionItem>()).Select(i => new HighlightTile(i.Name, i.ValueWithUnit, i.Detail)).ToList();
        void Add(string label, string? value, string? detail = null) {
            if (!string.IsNullOrWhiteSpace(value) && tiles.All(t => t.Label != label)) {
                tiles.Add(new HighlightTile(label, value!, detail));
            }
        }
        if (rawData is null) {
            return tiles;
        }
        Add("Instrument", rawData.Summary?.Items.FirstOrDefault(i => i.Name == "Model")?.Value);
        Add("Polarity", rawData.Polarity);
        var cycle = rawData.Cycle;
        var acquisition = rawData.AcquisitionType;
        if (cycle is { MaxMs2PerCycle: > 0 } && acquisition == "DDA") {
            acquisition += $" (top {cycle.MaxMs2PerCycle})";
        }
        Add("Acquisition", acquisition);
        if ((cycle?.FullCycleSeconds ?? cycle?.MedianCycleSeconds) is double seconds) {
            Add("Cycle time", AcquisitionDisplay.FormatSeconds(seconds));
        }
        var ms1 = cycle?.Events.FirstOrDefault(e => e.MsLevel <= 1);
        if (ms1 is not null) {
            Add("MS1 m/z range", AcquisitionDisplay.RangeText(ms1));
        }
        var ms2 = cycle?.Events.Where(e => e.MsLevel > 1 && e.ScanCount > 0).ToArray() ?? Array.Empty<MsAcquisitionEvent>();
        if (ms2.Length > 0) {
            var ranges = ms2.Select(AcquisitionDisplay.RangeText).Distinct().ToArray();
            Add("MS/MS m/z range", ranges.Length == 1 ? ranges[0] : string.Join(", ", ranges));
            var energies = ms2.Select(e => e.CollisionEnergy).Where(e => !string.IsNullOrEmpty(e)).Distinct().ToArray();
            if (energies.Length > 0) {
                Add("Collision energy", string.Join(", ", energies.Take(3)) + " eV" + (energies.Length > 3 ? ", ..." : string.Empty));
            }
        }
        return tiles;
    }

    private static IReadOnlyList<HighlightTile> BuildCycleFacts(MsAcquisitionCycle? cycle) {
        var facts = new List<HighlightTile>();
        if (cycle is null) {
            return facts;
        }
        if (cycle.FullCycleSeconds is double full) {
            facts.Add(new HighlightTile($"Cycle time ({cycle.MaxMs2PerCycle} MS/MS)", AcquisitionDisplay.FormatSeconds(full)));
        }
        if (cycle.Ms1OnlyCycleSeconds is double ms1Only) {
            facts.Add(new HighlightTile("Cycle time (MS1 only)", AcquisitionDisplay.FormatSeconds(ms1Only)));
        }
        if (cycle.MedianCycleSeconds is double median) {
            facts.Add(new HighlightTile("Cycle time (median)", AcquisitionDisplay.FormatSeconds(median)));
        }
        if (cycle.Ms2ScanCount > 0) {
            facts.Add(new HighlightTile("MS/MS per cycle", $"{cycle.MeanMs2PerCycle.ToString("0.0", CultureInfo.InvariantCulture)} (max {cycle.MaxMs2PerCycle})"));
        }
        facts.Add(new HighlightTile("Number of spectra", $"MS1 {cycle.Ms1ScanCount:N0}, MS/MS {cycle.Ms2ScanCount:N0}"));
        return facts;
    }

    private static string DescribeDrawnCycle(MsAcquisitionCycle? cycle) {
        return AcquisitionDisplay.DescribeCycle(cycle);
    }

    /// <summary>
    /// The gradient as a table with only the columns that have values. The column names are plain words
    /// because the DataGrid builds its bindings from them; the view gives them their headers.
    /// </summary>
    internal static DataView? ToTable(IReadOnlyList<GradientStep>? gradient) {
        if (gradient is null || gradient.Count == 0) {
            return null;
        }
        var columns = new List<(string Name, Func<GradientStep, double?> Value)> { ("Time", s => s.TimeMinutes) };
        if (gradient.Any(s => s.FlowMlPerMin.HasValue)) {
            columns.Add(("Flow", s => s.FlowMlPerMin));
        }
        if (gradient.Any(s => s.PercentA.HasValue)) {
            columns.Add(("A", s => s.PercentA));
        }
        if (gradient.Any(s => s.PercentB.HasValue)) {
            columns.Add(("B", s => s.PercentB));
        }
        if (gradient.Any(s => s.PercentC.HasValue)) {
            columns.Add(("C", s => s.PercentC));
        }
        if (gradient.Any(s => s.PercentD.HasValue)) {
            columns.Add(("D", s => s.PercentD));
        }
        var table = new DataTable("Gradient") { Locale = CultureInfo.InvariantCulture };
        foreach (var column in columns) {
            table.Columns.Add(column.Name, typeof(string));
        }
        foreach (var step in gradient) {
            table.Rows.Add(columns.Select(c => c.Value(step) is double v ? (object)FormatNumber(v) : string.Empty).ToArray());
        }
        return table.DefaultView;
    }

    /// <summary>The %B over time scaled to the profile area, joined by straight lines as the pumps change composition linearly between steps.</summary>
    internal static PointCollection? ToProfile(IReadOnlyList<GradientStep>? gradient) {
        var points = gradient?.Where(s => s.PercentB.HasValue).Select(s => (s.TimeMinutes, B: s.PercentB!.Value)).ToList();
        if (points is null || points.Count == 0) {
            return null;
        }
        var end = Math.Max(points.Max(p => p.TimeMinutes), 1e-6);
        var result = new PointCollection(points.Select(p => new Point(p.TimeMinutes / end * ProfileWidth, ProfileHeight - Math.Max(0, Math.Min(100, p.B)) / 100 * ProfileHeight)));
        if (points[0].TimeMinutes > 0) {
            result.Insert(0, new Point(0, result[0].Y));
        }
        result.Freeze();
        return result;
    }

    internal string FormatAll() {
        var builder = new StringBuilder();
        builder.AppendLine($"{Heading}: {FileName.Value}");
        if (!string.IsNullOrEmpty(MethodName.Value)) {
            builder.AppendLine($"Method: {MethodName.Value}");
        }
        builder.AppendLine($"Source: {Source.Value}");
        if (Highlights.Value.Count > 0) {
            builder.AppendLine();
            builder.AppendLine("[Overview]");
            foreach (var tile in Highlights.Value) {
                builder.AppendLine($"{tile.Label}\t{tile.Value}");
            }
        }
        if (EventRows.Value.Count > 0) {
            builder.AppendLine();
            builder.AppendLine("[Scan events]");
            builder.AppendLine("Event\tType\tm/z range\tCE (eV)\tTime/scan (ms)\tScans");
            foreach (var row in EventRows.Value) {
                builder.AppendLine($"{row.Number}\t{row.Kind}\t{row.Range}\t{row.CollisionEnergy}\t{row.TimePerScan}\t{row.Scans}");
            }
            foreach (var fact in CycleFacts.Value) {
                builder.AppendLine($"{fact.Label}\t{fact.Value}");
            }
        }
        if (_model.Conditions is { Gradient.Count: > 0 } c) {
            builder.AppendLine();
            builder.AppendLine("[Gradient]");
            builder.Append(AcquisitionConditionsReader.FormatGradient(c.Gradient));
        }
        foreach (var section in Sections.Value) {
            builder.AppendLine();
            builder.AppendLine($"[{section.Name}]");
            foreach (var item in section.Items) {
                builder.AppendLine($"{item.Name}\t{item.ValueWithUnit}");
            }
        }
        foreach (var note in Notes.Value) {
            builder.AppendLine();
            builder.AppendLine("Note: " + note);
        }
        return builder.ToString();
    }

    private static void SetClipboard(string text) {
        try {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.COMException) {
            // Another program holds the clipboard; copying again works once it lets go.
        }
    }

    private static string FormatNumber(double value) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);
}
