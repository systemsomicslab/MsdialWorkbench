using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// The LC or MS conditions a raw data file was acquired with, as far as the file records them.
/// </summary>
public sealed class AcquisitionConditions
{
    public AcquisitionConditions(
        string source,
        string? methodName,
        IReadOnlyList<ConditionSection> sections,
        IReadOnlyList<GradientStep>? gradient = null,
        IReadOnlyList<string>? notes = null,
        IReadOnlyList<ConditionItem>? highlights = null,
        IReadOnlyList<MsEventSetting>? eventSettings = null) {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        MethodName = methodName;
        Sections = sections ?? Array.Empty<ConditionSection>();
        Gradient = gradient ?? Array.Empty<GradientStep>();
        Notes = notes ?? Array.Empty<string>();
        Highlights = highlights ?? Array.Empty<ConditionItem>();
        EventSettings = eventSettings ?? Array.Empty<MsEventSetting>();
    }

    /// <summary>Where the values were read from, for example "Shimadzu LabSolutions method stored in the .lcd file".</summary>
    public string Source { get; }

    /// <summary>The name or path of the acquisition method, when the file records it.</summary>
    public string? MethodName { get; }

    public IReadOnlyList<ConditionSection> Sections { get; }

    /// <summary>The LC gradient time table. Empty for MS conditions and when no table was found.</summary>
    public IReadOnlyList<GradientStep> Gradient { get; }

    /// <summary>Things the person should know about the values, such as what could not be read.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>The few values a person looks for first, such as the method file, flow and column temperature, taken from <see cref="Sections"/>.</summary>
    public IReadOnlyList<ConditionItem> Highlights { get; }

    /// <summary>The scan events the MS method sets, when the method file records them (Agilent). Empty otherwise.</summary>
    public IReadOnlyList<MsEventSetting> EventSettings { get; }

    public bool IsEmpty => Gradient.Count == 0 && Sections.All(s => s.Items.Count == 0);

    /// <summary>Nothing read and nothing to say, for a file whose format has no method reader.</summary>
    public static AcquisitionConditions None { get; } = new AcquisitionConditions(string.Empty, null, Array.Empty<ConditionSection>());

    public static AcquisitionConditions Unavailable(string reason) {
        return new AcquisitionConditions(string.Empty, null, Array.Empty<ConditionSection>(), notes: new[] { reason });
    }
}

public sealed class ConditionSection
{
    public ConditionSection(string name, IReadOnlyList<ConditionItem> items) {
        Name = name ?? string.Empty;
        Items = items ?? Array.Empty<ConditionItem>();
    }

    public string Name { get; }
    public IReadOnlyList<ConditionItem> Items { get; }
}

public sealed class ConditionItem
{
    public ConditionItem(string name, string value, string? unit = null, string? detail = null) {
        Name = name ?? string.Empty;
        Value = value ?? string.Empty;
        Unit = unit;
        Detail = detail;
    }

    public string Name { get; }
    public string Value { get; }
    public string? Unit { get; }

    /// <summary>More about the value, such as the full path of a method file whose name is the value.</summary>
    public string? Detail { get; }

    public string ValueWithUnit => string.IsNullOrEmpty(Unit) ? Value : Value + " " + Unit;
}

/// <summary>
/// One row of an LC gradient time table. A value is null when the row does not set it.
/// </summary>
public sealed class GradientStep
{
    public GradientStep(double timeMinutes, double? flowMlPerMin = null, double? percentA = null, double? percentB = null, double? percentC = null, double? percentD = null) {
        TimeMinutes = timeMinutes;
        FlowMlPerMin = flowMlPerMin;
        PercentA = percentA;
        PercentB = percentB;
        PercentC = percentC;
        PercentD = percentD;
    }

    public double TimeMinutes { get; }
    public double? FlowMlPerMin { get; }
    public double? PercentA { get; }
    public double? PercentB { get; }
    public double? PercentC { get; }
    public double? PercentD { get; }
}
