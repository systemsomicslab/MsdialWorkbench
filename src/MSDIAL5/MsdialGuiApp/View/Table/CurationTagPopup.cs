using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CompMs.App.Msdial.View.Table;

public sealed class CurationTagPopup : Popup {
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e) {
        if (IsOverPlacementTarget(e)) {
            // Keep capture until release so the toggle does not also receive this click.
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e) {
        if (IsOverPlacementTarget(e)) {
            e.Handled = true;
            SetCurrentValue(IsOpenProperty, false);
            return;
        }

        base.OnPreviewMouseLeftButtonUp(e);
    }

    private bool IsOverPlacementTarget(MouseButtonEventArgs e) =>
        IsOpen && Child is { IsMouseOver: false } && PlacementTarget is FrameworkElement target &&
        new Rect(target.RenderSize).Contains(e.GetPosition(target));
}