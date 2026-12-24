using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq.Expressions;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>
/// The text of a box for a number. A text that is no number is an error of the property, so the page can count it. A number
/// property bound to the box would refuse it, too, but only the box would know.
/// </summary>
internal static class NumberBoxExtensions
{
    /// <param name="check">What is wrong with a number, or null; without it every number is taken.</param>
    public static ReactiveProperty<string> ToNumberBox<TModel>(this TModel model, Expression<Func<TModel, double>> number, Func<double, string?>? check = null) where TModel : INotifyPropertyChanged {
        var stored = number.Compile();
        return model.ToReactivePropertyAsSynchronized(number, Write, text => Read(text, stored(model)) ?? stored(model), ignoreValidationErrorValue: true)
            .SetValidateNotifyError(text => Read(text, stored(model)) is { } value ? check?.Invoke(value) : "Enter a number.");
    }

    private static string Write(double value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The text has 15 digits. The stored number can have more, and the text of the largest numbers cannot be read back. So
    /// the text of the stored number is that number.
    /// </summary>
    private static double? Read(string? text, double stored) {
        if (text == Write(stored)) {
            return stored;
        }
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && !double.IsNaN(value) && !double.IsInfinity(value) ? value : null;
    }
}
