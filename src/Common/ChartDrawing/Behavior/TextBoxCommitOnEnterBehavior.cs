using CompMs.Graphics.Base;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace CompMs.Graphics.Behavior
{
    /// <summary>
    /// Commits a text box's text to its source when Enter is pressed.
    /// </summary>
    /// <remarks>
    /// A TextBox binding updates its source only when the box loses focus, so a value typed into a filter box
    /// took effect only after clicking elsewhere. With this behavior Enter applies it too, and the text is selected
    /// so the next value can be typed over it.
    /// </remarks>
    public static class TextBoxCommitOnEnterBehavior
    {
        public static readonly DependencyProperty IsEnabledProperty =
            DependencyProperty.RegisterAttached(
                "IsEnabled", typeof(bool), typeof(TextBoxCommitOnEnterBehavior),
                new PropertyMetadata(BooleanBoxes.FalseBox, OnIsEnabledChanged));

        public static bool GetIsEnabled(DependencyObject d) =>
            (bool)d.GetValue(IsEnabledProperty);

        public static void SetIsEnabled(DependencyObject d, bool value) =>
            d.SetValue(IsEnabledProperty, BooleanBoxes.Box(value));

        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
            if (d is TextBox textBox) {
                if ((bool)e.OldValue) {
                    textBox.PreviewKeyDown -= OnPreviewKeyDown;
                }
                if ((bool)e.NewValue) {
                    textBox.PreviewKeyDown += OnPreviewKeyDown;
                }
            }
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e) {
            if (e.Key != Key.Enter || !(sender is TextBox textBox) || textBox.AcceptsReturn) {
                return;
            }
            BindingOperations.GetBindingExpressionBase(textBox, TextBox.TextProperty)?.UpdateSource();
            textBox.SelectAll();
            e.Handled = true;
        }
    }
}
