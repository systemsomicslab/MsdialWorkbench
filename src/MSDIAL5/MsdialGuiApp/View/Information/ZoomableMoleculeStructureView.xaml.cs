using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CompMs.App.Msdial.View.Information;

/// <summary>
/// Structure display with wheel/button zooming, drag panning, and a fit reset.
/// The zoom level is kept while the bound compound changes so that molecules
/// stay on a common scale until the user resets it.
/// </summary>
public partial class ZoomableMoleculeStructureView : UserControl
{
    internal const double MinZoom = 1.0;
    internal const double MaxZoom = 8.0;
    private const double WheelStep = 1.1;
    private const double ButtonStep = 1.25;

    private bool _isDragging;
    private Point _dragOrigin;
    private Vector _translateOrigin;

    public ZoomableMoleculeStructureView() {
        InitializeComponent();
        // Re-clamp the pan offset when the viewport changes size (e.g. the window is resized while zoomed in).
        ViewportGrid.SizeChanged += (_, _) => ApplyClampedTranslate();
    }

    /// <summary>Clamps <paramref name="scale"/> into the supported zoom range.</summary>
    internal static double ClampScale(double scale) => Math.Max(MinZoom, Math.Min(MaxZoom, scale));

    /// <summary>
    /// Computes the pan offset for a zoom step around <paramref name="cursor"/> (viewport
    /// coordinates) such that the structure point under the cursor stays stationary:
    /// display = local * scale + translate.
    /// </summary>
    internal static Vector TranslateAfterZoom(double currentScale, double nextScale, Vector translate, Point cursor) {
        var ratio = nextScale / currentScale;
        return new Vector(cursor.X * (1 - ratio) + translate.X * ratio, cursor.Y * (1 - ratio) + translate.Y * ratio);
    }

    /// <summary>
    /// Size of the structure after being uniformly fitted into the viewport at zoom 1; null
    /// when the structure is unknown or the viewport is empty.
    /// </summary>
    internal static Size? FittedSize(Size? sourceSize, Size viewport) {
        if (sourceSize is null || sourceSize.Value.Width <= 0 || sourceSize.Value.Height <= 0
            || viewport.Width <= 0 || viewport.Height <= 0) {
            return null;
        }
        var source = sourceSize.Value;
        var fit = Math.Min(viewport.Width / source.Width, viewport.Height / source.Height);
        return new Size(source.Width * fit, source.Height * fit);
    }

    /// <summary>
    /// Clamps the pan offset so the structure stays reachable in the viewport. At fit zoom
    /// the offset is zero because the Image control centers the fitted structure itself.
    /// Uniform fitting centers the structure in the layout box, so after scaling about the
    /// viewport origin the content spans [s*(vp-b)/2 + t, s*(vp+b)/2 + t] on each axis;
    /// the offset must keep that span inside the viewport.
    /// </summary>
    internal static Vector ClampTranslateToViewport(double scale, Vector translate, Size viewport, Size? fitted) {
        if (scale <= MinZoom || viewport.Width <= 0 || viewport.Height <= 0) {
            return default;
        }
        var fittedWidth = fitted?.Width ?? viewport.Width;
        var fittedHeight = fitted?.Height ?? viewport.Height;
        var loX = Math.Min(viewport.Width - scale * (viewport.Width + fittedWidth) / 2, -scale * (viewport.Width - fittedWidth) / 2);
        var hiX = Math.Max(viewport.Width - scale * (viewport.Width + fittedWidth) / 2, -scale * (viewport.Width - fittedWidth) / 2);
        var loY = Math.Min(viewport.Height - scale * (viewport.Height + fittedHeight) / 2, -scale * (viewport.Height - fittedHeight) / 2);
        var hiY = Math.Max(viewport.Height - scale * (viewport.Height + fittedHeight) / 2, -scale * (viewport.Height - fittedHeight) / 2);
        return new Vector(Math.Max(loX, Math.Min(hiX, translate.X)), Math.Max(loY, Math.Min(hiY, translate.Y)));
    }

    /// <summary>Centers the (possibly zoomed) structure in the viewport, keeping the zoom level.</summary>
    internal static Vector CenteredTranslate(double scale, Size viewport) {
        if (scale <= MinZoom || viewport.Width <= 0 || viewport.Height <= 0) {
            return default;
        }
        // Uniform fitting already centers the structure in the layout box; zooming about the
        // viewport origin moves its center to scale * viewport / 2, so this offset re-centers it.
        return new Vector(viewport.Width * (1 - scale) / 2, viewport.Height * (1 - scale) / 2);
    }

    private Size? SourceSize {
        get {
            if (StructureImage.Source is DrawingImage { Drawing: { } drawing }) {
                var bounds = drawing.Bounds;
                return new Size(bounds.Width, bounds.Height);
            }
            return StructureImage.Source is BitmapSource bitmap ? new Size(bitmap.Width, bitmap.Height) : null;
        }
    }

    private Size? FittedStructureSize => SourceSize is { } source ? FittedSize(source, ViewportGrid.RenderSize) : null;

    private void ApplyClampedTranslate() {
        var translate = ClampTranslateToViewport(ZoomScale.ScaleX, new Vector(ZoomTranslate.X, ZoomTranslate.Y), ViewportGrid.RenderSize, FittedStructureSize);
        ZoomTranslate.X = translate.X;
        ZoomTranslate.Y = translate.Y;
    }

    private void ZoomAt(Point position, double factor) {
        var current = ZoomScale.ScaleX;
        var next = ClampScale(current * factor);
        if (next == current) {
            return;
        }
        var translate = TranslateAfterZoom(current, next, new Vector(ZoomTranslate.X, ZoomTranslate.Y), position);
        ZoomScale.ScaleX = next;
        ZoomScale.ScaleY = next;
        ZoomTranslate.X = translate.X;
        ZoomTranslate.Y = translate.Y;
        ApplyClampedTranslate();
    }

    private void ResetToFit() {
        ZoomScale.ScaleX = MinZoom;
        ZoomScale.ScaleY = MinZoom;
        ZoomTranslate.X = 0;
        ZoomTranslate.Y = 0;
    }

    private void CenterStructureInViewport() {
        var translate = CenteredTranslate(ZoomScale.ScaleX, ViewportGrid.RenderSize);
        ZoomTranslate.X = translate.X;
        ZoomTranslate.Y = translate.Y;
    }

    private void ViewportGrid_MouseWheel(object sender, MouseWheelEventArgs e) {
        e.Handled = true;
        ZoomAt(e.GetPosition(ViewportGrid), e.Delta > 0 ? WheelStep : 1 / WheelStep);
    }

    private void ZoomInButton_Click(object sender, RoutedEventArgs e) {
        ZoomAt(new Point(ViewportGrid.RenderSize.Width / 2, ViewportGrid.RenderSize.Height / 2), ButtonStep);
    }

    private void ZoomOutButton_Click(object sender, RoutedEventArgs e) {
        ZoomAt(new Point(ViewportGrid.RenderSize.Width / 2, ViewportGrid.RenderSize.Height / 2), 1 / ButtonStep);
    }

    private void FitButton_Click(object sender, RoutedEventArgs e) {
        ResetToFit();
    }

    private void ViewportGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) {
        if (e.ClickCount == 2) {
            _isDragging = false;
            ViewportGrid.ReleaseMouseCapture();
            ResetToFit();
            return;
        }
        if (ZoomScale.ScaleX <= MinZoom) {
            return;
        }
        _isDragging = true;
        _dragOrigin = e.GetPosition(ViewportGrid);
        _translateOrigin = new Vector(ZoomTranslate.X, ZoomTranslate.Y);
        ViewportGrid.CaptureMouse();
    }

    private void ViewportGrid_MouseMove(object sender, MouseEventArgs e) {
        if (!_isDragging) {
            return;
        }
        var position = e.GetPosition(ViewportGrid);
        ZoomTranslate.X = _translateOrigin.X + (position.X - _dragOrigin.X);
        ZoomTranslate.Y = _translateOrigin.Y + (position.Y - _dragOrigin.Y);
        ApplyClampedTranslate();
    }

    private void ViewportGrid_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) {
        if (!_isDragging) {
            return;
        }
        _isDragging = false;
        ViewportGrid.ReleaseMouseCapture();
    }

    private void ViewportGrid_LostMouseCapture(object sender, MouseEventArgs e) {
        _isDragging = false;
    }

    private void StructureImage_TargetUpdated(object sender, DataTransferEventArgs e) {
        // Keep the zoom level across compound switches, but center the new structure.
        CenterStructureInViewport();
    }
}
