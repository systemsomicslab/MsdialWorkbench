using System;
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.Chart;

/// <summary>
/// A line of text that, when it does not fit, gives up its start rather than its end: "…lowCE_NEG_2". For names that
/// share a long start and differ at the end, such as the analysis files of one batch.
/// </summary>
public sealed class LeadingTrimmedText : FrameworkElement
{
    public const string Ellipsis = "…";

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(LeadingTrimmedText),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(LeadingTrimmedText),
        new FrameworkPropertyMetadata(SystemColors.ControlTextBrush, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(typeof(LeadingTrimmedText),
        new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(LeadingTrimmedText),
        new FrameworkPropertyMetadata(SystemFonts.MessageFontSize, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Brush Foreground {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public FontFamily FontFamily {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    /// <summary>The text as drawn in the width it was given: the whole of it, or its end after an ellipsis.</summary>
    public string DisplayedText => Fit(Text ?? string.Empty, RenderSize.Width);

    protected override Size MeasureOverride(Size availableSize) {
        var whole = Format(Text ?? string.Empty);
        return new Size(Math.Min(whole.WidthIncludingTrailingWhitespace, availableSize.Width), whole.Height);
    }

    protected override void OnRender(DrawingContext drawingContext) {
        drawingContext.DrawText(Format(DisplayedText), new Point(0, 0));
    }

    private string Fit(string text, double width) {
        if (Format(text).WidthIncludingTrailingWhitespace <= width) {
            return text;
        }
        // The longest end that fits after the ellipsis; at least the ellipsis.
        int low = 0, high = text.Length;
        while (low < high) {
            var keep = (low + high + 1) / 2;
            if (Format(Ellipsis + text.Substring(text.Length - keep)).WidthIncludingTrailingWhitespace <= width) {
                low = keep;
            }
            else {
                high = keep - 1;
            }
        }
        return Ellipsis + text.Substring(text.Length - low);
    }

    private FormattedText Format(string text) {
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), FontSize, Foreground,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
}
