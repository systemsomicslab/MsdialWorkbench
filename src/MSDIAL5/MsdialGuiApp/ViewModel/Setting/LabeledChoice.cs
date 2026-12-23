using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>A value offered in a list, and the words shown for it.</summary>
public sealed class LabeledChoice<T>
{
    public LabeledChoice(T value, string label) {
        Value = value;
        Label = label;
    }

    public T Value { get; }
    public string Label { get; }

    public override string ToString() => Label;
}

public static class LabeledChoice
{
    public static IReadOnlyList<LabeledChoice<T>> Create<T>(Func<T, string> toLabel, params T[] values) {
        return values.Select(value => new LabeledChoice<T>(value, toLabel(value))).ToArray();
    }
}
