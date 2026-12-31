using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// The LC conditions of a raw data file as numbers, for code that computes with them, such as retention time
/// prediction. Values the file does not record are null.
/// </summary>
/// <remarks>
/// Read one with <see cref="AcquisitionConditionsReader.ReadLcMethod(string)"/>.
/// </remarks>
public sealed class LcMethod
{
    public LcMethod(
        LcGradient gradient,
        double? flowMlPerMin = null,
        double? columnTemperatureCelsius = null,
        double? runTimeMinutes = null,
        double? injectionVolumeMicroliters = null,
        string? solventA = null,
        string? solventB = null,
        string? methodFile = null) {
        Gradient = gradient ?? throw new ArgumentNullException(nameof(gradient));
        FlowMlPerMin = flowMlPerMin;
        ColumnTemperatureCelsius = columnTemperatureCelsius;
        RunTimeMinutes = runTimeMinutes;
        InjectionVolumeMicroliters = injectionVolumeMicroliters;
        SolventA = solventA;
        SolventB = solventB;
        MethodFile = methodFile;
    }

    public LcGradient Gradient { get; }

    /// <summary>The flow at the start of the run, in mL/min.</summary>
    public double? FlowMlPerMin { get; }
    public double? ColumnTemperatureCelsius { get; }
    public double? RunTimeMinutes { get; }
    public double? InjectionVolumeMicroliters { get; }
    public string? SolventA { get; }
    public string? SolventB { get; }

    /// <summary>The full path of the LC method file, as the file records it.</summary>
    public string? MethodFile { get; }

    /// <summary>The LC method in <paramref name="lc"/>, or null when it holds neither a gradient nor any of the values.</summary>
    public static LcMethod? From(AcquisitionConditions? lc) {
        if (lc is null) {
            return null;
        }
        var items = lc.Highlights;
        ConditionItem? Find(string label) => items.FirstOrDefault(i => string.Equals(i.Name, label, StringComparison.OrdinalIgnoreCase));
        string? Text(string label) => Find(label) is { Value: { Length: > 0 } value } ? value : null;

        var method = new LcMethod(
            new LcGradient(lc.Gradient),
            Number(Find("Flow"), ("mL/min", 1), ("µL/min", 0.001), ("uL/min", 0.001)),
            Number(Find("Column oven"), ("°C", 1), ("C", 1)),
            Number(Find("Run time"), ("min", 1), ("s", 1d / 60)),
            Number(Find("Injection volume"), ("µL", 1), ("uL", 1), ("mL", 1000)),
            Text("Solvent A"),
            Text("Solvent B"),
            Find("Method file") is { } file ? file.Detail ?? file.Value : null);
        var empty = method.Gradient.Steps.Count == 0
            && method.FlowMlPerMin is null && method.ColumnTemperatureCelsius is null && method.RunTimeMinutes is null;
        return empty ? null : method;
    }

    // A value with no unit is taken to be in the first unit.
    private static double? Number(ConditionItem? item, params (string Unit, double Factor)[] units) {
        if (item is null || !double.TryParse(item.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) {
            return null;
        }
        if (string.IsNullOrEmpty(item.Unit)) {
            return value;
        }
        foreach (var (unit, factor) in units) {
            if (string.Equals(item.Unit!.Trim(), unit, StringComparison.OrdinalIgnoreCase)) {
                return value * factor;
            }
        }
        return null;
    }
}

/// <summary>
/// An LC gradient time table, with the composition and flow at any time of the run.
/// </summary>
/// <remarks>
/// A row that does not set a value keeps the value from before it, and values change linearly from one row
/// that sets them to the next, as LabSolutions, SCIEX OS and MassHunter run their time tables.
/// Before the first row the first value holds; after the last row the last value holds.
/// </remarks>
public sealed class LcGradient
{
    public LcGradient(IReadOnlyList<GradientStep>? steps) {
        Steps = (steps ?? Array.Empty<GradientStep>()).OrderBy(s => s.TimeMinutes).ToArray();
        PercentA = Profile(s => s.PercentA ?? (s.PercentB is double b && s.PercentC is null && s.PercentD is null ? 100 - b : null));
        PercentB = Profile(s => s.PercentB ?? (s.PercentA is double a && s.PercentC is null && s.PercentD is null ? 100 - a : null));
        PercentC = Profile(s => s.PercentC);
        PercentD = Profile(s => s.PercentD);
        Flow = Profile(s => s.FlowMlPerMin);
    }

    /// <summary>The rows of the time table in time order.</summary>
    public IReadOnlyList<GradientStep> Steps { get; }

    /// <summary>The corners of %A over time; empty when the table never sets it. In a binary gradient %A is 100 - %B.</summary>
    public IReadOnlyList<GradientPoint> PercentA { get; }

    /// <summary>The corners of %B over time; empty when the table never sets it. In a binary gradient %B is 100 - %A.</summary>
    public IReadOnlyList<GradientPoint> PercentB { get; }
    public IReadOnlyList<GradientPoint> PercentC { get; }
    public IReadOnlyList<GradientPoint> PercentD { get; }

    /// <summary>The corners of the flow (mL/min) over time; empty when the table never sets it.</summary>
    public IReadOnlyList<GradientPoint> Flow { get; }

    /// <summary>The time of the last row, in minutes; 0 for an empty table.</summary>
    public double EndTimeMinutes => Steps.Count > 0 ? Steps[Steps.Count - 1].TimeMinutes : 0;

    public double? PercentAAt(double minutes) => ValueAt(PercentA, minutes);
    public double? PercentBAt(double minutes) => ValueAt(PercentB, minutes);
    public double? PercentCAt(double minutes) => ValueAt(PercentC, minutes);
    public double? PercentDAt(double minutes) => ValueAt(PercentD, minutes);
    public double? FlowAt(double minutes) => ValueAt(Flow, minutes);

    /// <summary>
    /// The value of a profile such as <see cref="PercentB"/> at <paramref name="minutes"/>, interpolated
    /// linearly between its corners; null when the profile is empty.
    /// </summary>
    public static double? ValueAt(IReadOnlyList<GradientPoint> profile, double minutes) {
        if (profile is null || profile.Count == 0) {
            return null;
        }
        if (minutes <= profile[0].TimeMinutes) {
            return profile[0].Value;
        }
        for (var i = 1; i < profile.Count; i++) {
            var next = profile[i];
            if (minutes <= next.TimeMinutes) {
                var previous = profile[i - 1];
                var span = next.TimeMinutes - previous.TimeMinutes;
                return span <= 0 ? next.Value : previous.Value + (next.Value - previous.Value) * (minutes - previous.TimeMinutes) / span;
            }
        }
        return profile[profile.Count - 1].Value;
    }

    private IReadOnlyList<GradientPoint> Profile(Func<GradientStep, double?> select) {
        var points = new List<GradientPoint>();
        foreach (var step in Steps) {
            if (select(step) is double value) {
                points.Add(new GradientPoint(step.TimeMinutes, value));
            }
        }
        // Hold the last value to the end of the table.
        if (points.Count > 0 && points[points.Count - 1].TimeMinutes < EndTimeMinutes) {
            points.Add(new GradientPoint(EndTimeMinutes, points[points.Count - 1].Value));
        }
        return points;
    }
}

/// <summary>A value of an LC gradient at a time of the run.</summary>
public readonly struct GradientPoint
{
    public GradientPoint(double timeMinutes, double value) {
        TimeMinutes = timeMinutes;
        Value = value;
    }

    public double TimeMinutes { get; }
    public double Value { get; }

    public override string ToString() => $"{TimeMinutes.ToString(CultureInfo.InvariantCulture)} min: {Value.ToString(CultureInfo.InvariantCulture)}";
}
