using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace CompMs.App.Msdial.View.Table;

/// <summary>
/// Reads and writes the value of a DataGrid cell as text, through the clipboard binding of its column, as a copy and a paste do.
/// </summary>
internal static class DataGridCellValues
{
    private static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(object), typeof(DataGridCellValues),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault) { DefaultUpdateSourceTrigger = UpdateSourceTrigger.Explicit, });

    /// <summary>The value of the cell as text: empty when it has none, null when its column has no clipboard binding.</summary>
    public static string? Get(object item, DataGridColumn column) {
        if (column.ClipboardContentBinding is not BindingBase binding) {
            return null;
        }
        var host = new FrameworkElement { DataContext = item, };
        BindingOperations.SetBinding(host, ValueProperty, binding);
        return host.GetValue(ValueProperty)?.ToString() ?? string.Empty;
    }

    /// <summary>
    /// Writes the text to the cell. False when the row did not take it: the column has no clipboard binding, or the text is not a value of its type (e.g. a word in a number column)
    /// or its converter turns it down (e.g. a color name that does not exist).
    /// A value the row takes but marks as invalid, as a file name with a character a file name cannot have, is written and shown as an error in its cell.
    /// </summary>
    public static bool Set(object item, DataGridColumn column, string text) {
        if (column.ClipboardContentBinding is not BindingBase binding || binding is Binding { Mode: BindingMode.OneWay or BindingMode.OneTime }) {
            return false;
        }
        var host = new FrameworkElement { DataContext = item, };
        var expression = BindingOperations.SetBinding(host, ValueProperty, binding);
        if (binding is Binding { Converter: IValueConverter converter } single && expression is BindingExpression singleExpression
            && !ConvertsBack(converter, single, singleExpression, text)) {
            return false;
        }
        host.SetCurrentValue(ValueProperty, text);
        expression.UpdateSource();
        foreach (var error in Validation.GetErrors(host)) {
            // The row's own validation says what is wrong with a value it took; any other error means the value never reached the row.
            if (error.RuleInError is not DataErrorValidationRule and not NotifyDataErrorValidationRule) {
                return false;
            }
        }
        return true;
    }

    // A converter can turn a value down by returning Binding.DoNothing, and then the binding leaves the row as it is without an error.
    // Ask the converter first, so such a value is reported like any other value the cell cannot take.
    private static bool ConvertsBack(IValueConverter converter, Binding binding, BindingExpression expression, string text) {
        var targetType = expression.ResolvedSource is object source && expression.ResolvedSourcePropertyName is string name
            ? TypeDescriptor.GetProperties(source)[name]?.PropertyType ?? typeof(object)
            : typeof(object);
        try {
            var value = converter.ConvertBack(text, targetType, binding.ConverterParameter, binding.ConverterCulture ?? CultureInfo.CurrentCulture);
            return value != Binding.DoNothing && value != DependencyProperty.UnsetValue;
        }
        catch (Exception) {
            return false;
        }
    }
}
