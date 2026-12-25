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
    internal const double ProfileWidth = 260;
    internal const double ProfileHeight = 120;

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
        IsReadingSummary = Observe(m => m.IsReadingSummary).ToReadOnlyReactivePropertySlim().AddTo(Disposables);

        var conditions = Observe(m => m.Conditions).DistinctUntilChanged();
        Source = conditions.Select(c => c?.Source ?? string.Empty).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        MethodName = conditions.Select(c => c?.MethodName ?? string.Empty).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        Notes = conditions.Select(c => c?.Notes ?? Array.Empty<string>()).ToReadOnlyReactivePropertySlim(Array.Empty<string>()).AddTo(Disposables);
        Gradient = conditions.Select(c => ToTable(c?.Gradient)).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasGradient = conditions.Select(c => c?.Gradient.Count > 0).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        BProfile = conditions.Select(c => ToProfile(c?.Gradient)).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        ProfileEndTime = conditions.Select(c => c?.Gradient.Count > 0 ? FormatNumber(c.Gradient.Max(s => s.TimeMinutes)) + " min" : string.Empty).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        Sections = Observe(m => (m.Conditions, m.RawDataSummary))
            .DistinctUntilChanged()
            .Select(x => BuildSections(x.Conditions, x.RawDataSummary))
            .ToReadOnlyReactivePropertySlim(Array.Empty<ConditionSection>())
            .AddTo(Disposables);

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
    public ReadOnlyReactivePropertySlim<bool> IsReadingSummary { get; }
    public ReadOnlyReactivePropertySlim<string> Source { get; }
    public ReadOnlyReactivePropertySlim<string> MethodName { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<string>> Notes { get; }
    public ReadOnlyReactivePropertySlim<DataView?> Gradient { get; }
    public ReadOnlyReactivePropertySlim<bool> HasGradient { get; }
    public ReadOnlyReactivePropertySlim<PointCollection?> BProfile { get; }
    public ReadOnlyReactivePropertySlim<string> ProfileEndTime { get; }
    public ReadOnlyReactivePropertySlim<IReadOnlyList<ConditionSection>> Sections { get; }

    public ReactiveCommand CopyCommand { get; }
    public ReactiveCommand CopyGradientCommand { get; }

    string? IDialogPropertiesViewModel.Title => Heading;
    double? IDialogPropertiesViewModel.Width => 760;
    double? IDialogPropertiesViewModel.Height => 720;

    private static IReadOnlyList<ConditionSection> BuildSections(AcquisitionConditions? conditions, ConditionSection? summary) {
        var sections = new List<ConditionSection>();
        if (summary is { Items.Count: > 0 }) {
            sections.Add(summary);
        }
        sections.AddRange(conditions?.Sections ?? Array.Empty<ConditionSection>());
        return sections;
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
