using System;
using System.Windows;
using System.Windows.Media;

namespace CompMs.Graphics.IO;

/// <summary>
/// Copies what a visual tree draws into a frozen <see cref="Drawing"/>.
/// A frozen drawing can be rasterized on another thread, so the slow software rendering
/// of RenderTargetBitmap does not block the UI thread.
/// </summary>
internal static class VisualDrawingCapture
{
    /// <summary>
    /// Returns a frozen drawing that renders like <c>RenderTargetBitmap.Render(visual)</c>,
    /// or null when the tree uses something a drawing cannot reproduce (effects, 3D, media, ...).
    /// Must be called on the visual's thread.
    /// </summary>
    public static Drawing? TryCapture(Visual visual) {
        try {
            var drawing = Walk(visual);
            if (!drawing.CanFreeze) {
                return null;
            }
            drawing.Freeze();
            return drawing;
        }
        catch (NotSupportedException) {
            return null;
        }
    }

    /// <summary>
    /// Returns a frozen copy of <paramref name="drawing"/> with its current values,
    /// replacing visual brushes as <see cref="TryCapture"/> does, or null when it cannot be frozen.
    /// Must be called on the drawing's thread.
    /// </summary>
    public static Drawing? TryFreezeCopy(Drawing drawing) {
        try {
            var copy = drawing.CloneCurrentValue();
            ReplaceVisualBrushes(copy);
            if (!copy.CanFreeze) {
                return null;
            }
            copy.Freeze();
            return copy;
        }
        catch (NotSupportedException) {
            return null;
        }
    }

    private static DrawingGroup Walk(Visual visual) {
        if (visual is UIElement element && element.Visibility != Visibility.Visible) {
            return new DrawingGroup();
        }
#pragma warning disable CS0618 // BitmapEffect is obsolete, but a visual may still use it.
        if (VisualTreeHelper.GetEffect(visual) is not null || VisualTreeHelper.GetBitmapEffect(visual) is not null) {
            throw new NotSupportedException("Effects are not captured.");
        }
#pragma warning restore CS0618

        var group = new DrawingGroup();

        if (VisualTreeHelper.GetClip(visual) is Geometry clip) {
            group.ClipGeometry = clip.CloneCurrentValue();
        }
        var opacity = VisualTreeHelper.GetOpacity(visual);
        if (opacity != 1d) {
            group.Opacity = opacity;
        }
        if (VisualTreeHelper.GetOpacityMask(visual) is Brush mask) {
            group.OpacityMask = ConvertBrush(mask.CloneCurrentValue());
        }
        if (GetTransform(visual) is Transform transform) {
            group.Transform = transform;
        }
        if (GetGuidelines(visual) is GuidelineSet guidelines) {
            group.GuidelineSet = guidelines;
        }
        var edgeMode = VisualTreeHelper.GetEdgeMode(visual);
        if (edgeMode != EdgeMode.Unspecified) {
            RenderOptions.SetEdgeMode(group, edgeMode);
        }
        var scalingMode = RenderOptions.GetBitmapScalingMode(visual);
        if (scalingMode != BitmapScalingMode.Unspecified) {
            RenderOptions.SetBitmapScalingMode(group, scalingMode);
        }

        if (VisualTreeHelper.GetDrawing(visual) is DrawingGroup content) {
            var copy = content.CloneCurrentValue();
            ReplaceVisualBrushes(copy);
            group.Children.Add(copy);
        }

        var count = VisualTreeHelper.GetChildrenCount(visual);
        for (int i = 0; i < count; i++) {
            if (VisualTreeHelper.GetChild(visual, i) is not Visual child) {
                throw new NotSupportedException("Visual3D is not captured.");
            }
            group.Children.Add(Walk(child));
        }
        return group;
    }

    private static Transform? GetTransform(Visual visual) {
        var transform = VisualTreeHelper.GetTransform(visual);
        var offset = VisualTreeHelper.GetOffset(visual);
        var hasTransform = transform is not null && !transform.Value.IsIdentity;
        var hasOffset = offset.X != 0d || offset.Y != 0d;
        if (!hasTransform && !hasOffset) {
            return null;
        }
        var matrix = hasTransform ? transform!.Value : Matrix.Identity;
        matrix.Translate(offset.X, offset.Y);
        return new MatrixTransform(matrix);
    }

    private static GuidelineSet? GetGuidelines(Visual visual) {
        var xs = VisualTreeHelper.GetXSnappingGuidelines(visual);
        var ys = VisualTreeHelper.GetYSnappingGuidelines(visual);
        if (xs is null && ys is null) {
            return null;
        }
        var guidelines = new GuidelineSet();
        if (xs is not null) {
            guidelines.GuidelinesX = xs.CloneCurrentValue();
        }
        if (ys is not null) {
            guidelines.GuidelinesY = ys.CloneCurrentValue();
        }
        return guidelines;
    }

    // A VisualBrush references a live visual and cannot be frozen.
    // Replace it with a DrawingBrush over a captured copy of that visual.
    // Frozen parts are skipped: they cannot contain a VisualBrush.
    private static void ReplaceVisualBrushes(Drawing drawing) {
        if (drawing.IsFrozen) {
            return;
        }
        switch (drawing) {
            case DrawingGroup group:
                group.OpacityMask = ConvertBrush(group.OpacityMask);
                foreach (var child in group.Children) {
                    ReplaceVisualBrushes(child);
                }
                break;
            case GeometryDrawing geometry:
                geometry.Brush = ConvertBrush(geometry.Brush);
                if (geometry.Pen is { IsFrozen: false } pen) {
                    pen.Brush = ConvertBrush(pen.Brush);
                }
                break;
            case GlyphRunDrawing glyphs:
                glyphs.ForegroundBrush = ConvertBrush(glyphs.ForegroundBrush);
                break;
        }
    }

    private static Brush? ConvertBrush(Brush? brush) {
        switch (brush) {
            case VisualBrush visualBrush:
                var drawingBrush = new DrawingBrush(visualBrush.Visual is null ? null : Walk(visualBrush.Visual))
                {
                    Stretch = visualBrush.Stretch,
                    AlignmentX = visualBrush.AlignmentX,
                    AlignmentY = visualBrush.AlignmentY,
                    Viewbox = visualBrush.Viewbox,
                    ViewboxUnits = visualBrush.ViewboxUnits,
                    Viewport = visualBrush.Viewport,
                    ViewportUnits = visualBrush.ViewportUnits,
                    TileMode = visualBrush.TileMode,
                    Opacity = visualBrush.Opacity,
                    Transform = visualBrush.Transform,
                    RelativeTransform = visualBrush.RelativeTransform,
                };
                return drawingBrush;
            case DrawingBrush { IsFrozen: false } nested when nested.Drawing is not null:
                ReplaceVisualBrushes(nested.Drawing);
                return nested;
            default:
                return brush;
        }
    }
}
