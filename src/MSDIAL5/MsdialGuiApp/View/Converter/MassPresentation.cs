using CompMs.App.Msdial.Utility;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace CompMs.App.Msdial.View.Converter;

public static class MassPresentation
{
    // Inherit within one view only; detached views receive their own dataset setting.
    public static readonly DependencyProperty IsNominalProperty = DependencyProperty.RegisterAttached(
        "IsNominal", typeof(bool?), typeof(MassPresentation),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static bool? GetIsNominal(DependencyObject element) => (bool?)element.GetValue(IsNominalProperty);
    public static void SetIsNominal(DependencyObject element, bool? value) => element.SetValue(IsNominalProperty, value);

    internal static Binding OwnerBinding() => new() {
        Path = new PropertyPath("(0)", IsNominalProperty), RelativeSource = RelativeSource.Self, Mode = BindingMode.OneWay,
    };
}

[MarkupExtensionReturnType(typeof(object))]
public sealed class MassBindingExtension : MarkupExtension
{
    public MassBindingExtension() { }
    public MassBindingExtension(PropertyPath path) => Path = path;

    [ConstructorArgument("path")]
    public PropertyPath? Path { get; set; }
    public string Format { get; set; } = "G";
    public string Prefix { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) {
        var binding = new MultiBinding { Mode = BindingMode.OneWay, Converter = new MassTextConverter(Format, Prefix) };
        binding.Bindings.Add(new Binding { Path = Path, Mode = BindingMode.OneWay });
        binding.Bindings.Add(MassPresentation.OwnerBinding());
        return binding.ProvideValue(serviceProvider);
    }

    private sealed class MassTextConverter(string format, string prefix) : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            values.Length > 1 && values[0] is double mass
                ? prefix + MassDisplayFormat.Format(mass, values[1] as bool?, format, culture)
                : string.Empty;
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException("Mass presentation does not write rounded text back to data.");
    }
}

[MarkupExtensionReturnType(typeof(object))]
public sealed class MassLabelFormatExtension : MarkupExtension
{
    public string Accurate { get; set; } = "F4";
    public string? Property { get; set; }
    public override object ProvideValue(IServiceProvider serviceProvider) {
        if (Property is not null) {
            var conditional = new MultiBinding { Mode = BindingMode.OneWay, Converter = new SelectedLabelFormatConverter(Accurate) };
            conditional.Bindings.Add(MassPresentation.OwnerBinding());
            conditional.Bindings.Add(new Binding(Property));
            return conditional.ProvideValue(serviceProvider);
        }
        var binding = MassPresentation.OwnerBinding();
        binding.Converter = new LabelFormatConverter();
        binding.ConverterParameter = Accurate;
        return binding.ProvideValue(serviceProvider);
    }
    private sealed class SelectedLabelFormatConverter(string accurate) : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) {
            var property = values.Length > 1 ? values[1] as string : null;
            var mass = property is "Mass" or "MassCenter" or "QuantMass" || property?.EndsWith(".Mass", StringComparison.Ordinal) == true;
            return values.Length > 0 && values[0] is true && mass ? "0.#" : accurate;
        }
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
    private sealed class LabelFormatConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is true ? "0.#" : parameter;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
