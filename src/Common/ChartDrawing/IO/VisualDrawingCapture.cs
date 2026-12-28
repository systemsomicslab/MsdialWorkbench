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
    /// Returns a frozen drawing that renders like <c>RenderTargetBitmap.Render(visual)</c>
    /// (sharper where a shape is filled with a VisualBrush, see <see cref="TryInlineBrushFill"/>),
    /// or null when the tree uses something a drawing cannot reproduce (effects, 3D, media, ...).
    /// Must be called on the visual's thread.
    /// </summary>
    public static Drawing? TryCapture(Visual visual) {
        try {
            var drawing = Walk(visual, inlineBrushFills: true);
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
            ReplaceVisualBrushes(copy, inlineBrushFills: false);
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

    private static DrawingGroup Walk(Visual visual, bool inlineBrushFills) {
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
            group.OpacityMask = ConvertBrush(mask.CloneCurrentValue(), inlineBrushFills);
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
            ReplaceVisualBrushes(copy, inlineBrushFills);
            group.Children.Add(copy);
        }

        var count = VisualTreeHelper.GetChildrenCount(visual);
        for (int i = 0; i < count; i++) {
            if (VisualTreeHelper.GetChild(visual, i) is not Visual child) {
                throw new NotSupportedException("Visual3D is not captured.");
            }
            group.Children.Add(Walk(child, inlineBrushFills));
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
    private static void ReplaceVisualBrushes(Drawing drawing, bool inlineBrushFills) {
        if (drawing.IsFrozen) {
            return;
        }
        switch (drawing) {
            case DrawingGroup group:
                group.OpacityMask = ConvertBrush(group.OpacityMask, inlineBrushFills);
                for (int i = 0; i < group.Children.Count; i++) {
                    if (inlineBrushFills && TryInlineBrushFill(group.Children[i]) is Drawing inlined) {
                        group.Children[i] = inlined;
                    }
                    else {
                        ReplaceVisualBrushes(group.Children[i], inlineBrushFills);
                    }
                }
                break;
            case GeometryDrawing geometry:
                geometry.Brush = ConvertBrush(geometry.Brush, inlineBrushFills);
                if (geometry.Pen is { IsFrozen: false } pen) {
                    pen.Brush = ConvertBrush(pen.Brush, inlineBrushFills);
                }
                break;
            case GlyphRunDrawing glyphs:
                glyphs.ForegroundBrush = ConvertBrush(glyphs.ForegroundBrush, inlineBrushFills);
                break;
        }
    }

    // A shape filled with a VisualBrush is how SetBackgroundConverter and HeaderConverter draw the chart.
    // A brush is rasterized through an intermediate bitmap, which blurs the chart at high dpi.
    // Instead, draw the visual's content directly, placed as the brush would place it and clipped to the shape
    // and the brush's tile. The result matches the brush at 96 dpi and stays sharp at higher dpi.
    private static Drawing? TryInlineBrushFill(Drawing drawing) {
        if (drawing is not GeometryDrawing { Pen: null, Geometry: { } geometry, Brush: VisualBrush { Visual: { } visual, TileMode: TileMode.None } brush }
            || !IsIdentity(brush.Transform) || !IsIdentity(brush.RelativeTransform)) {
            return null;
        }
        var content = Walk(visual, inlineBrushFills: true);
        var contentBounds = content.Bounds;
        var targetBounds = geometry.Bounds;
        if (contentBounds.IsEmpty || targetBounds.IsEmpty) {
            return null;
        }
        var viewbox = brush.ViewboxUnits == BrushMappingMode.RelativeToBoundingBox ? Scale(brush.Viewbox, contentBounds) : brush.Viewbox;
        var viewport = brush.ViewportUnits == BrushMappingMode.RelativeToBoundingBox ? Scale(brush.Viewport, targetBounds) : brush.Viewport;
        if (!(viewbox.Width > 0d && viewbox.Height > 0d && viewport.Width > 0d && viewport.Height > 0d)) {
            return null;
        }

        var placed = new DrawingGroup { Transform = new MatrixTransform(MapViewbox(viewbox, viewport, brush)) };
        placed.Children.Add(content);
        var tile = new DrawingGroup { ClipGeometry = new RectangleGeometry(viewport) };
        tile.Children.Add(placed);
        var result = new DrawingGroup { ClipGeometry = geometry };
        if (brush.Opacity != 1d) {
            result.Opacity = brush.Opacity;
        }
        result.Children.Add(tile);
        return result;
    }

    private static bool IsIdentity(Transform? transform) => transform is null || transform.Value.IsIdentity;

    private static Rect Scale(Rect relative, Rect bounds) {
        return new Rect(
            bounds.X + relative.X * bounds.Width,
            bounds.Y + relative.Y * bounds.Height,
            relative.Width * bounds.Width,
            relative.Height * bounds.Height);
    }

    // TileBrush placement: stretch the viewbox into the viewport, then align it.
    private static Matrix MapViewbox(Rect viewbox, Rect viewport, TileBrush brush) {
        double scaleX = viewport.Width / viewbox.Width, scaleY = viewport.Height / viewbox.Height;
        switch (brush.Stretch) {
            case Stretch.None:
                scaleX = scaleY = 1d;
                break;
            case Stretch.Uniform:
                scaleX = scaleY = Math.Min(scaleX, scaleY);
                break;
            case Stretch.UniformToFill:
                scaleX = scaleY = Math.Max(scaleX, scaleY);
                break;
        }
        var width = viewbox.Width * scaleX;
        var height = viewbox.Height * scaleY;
        var x = viewport.X + brush.AlignmentX switch
        {
            AlignmentX.Left => 0d,
            AlignmentX.Right => viewport.Width - width,
            _ => (viewport.Width - width) / 2d,
        };
        var y = viewport.Y + brush.AlignmentY switch
        {
            AlignmentY.Top => 0d,
            AlignmentY.Bottom => viewport.Height - height,
            _ => (viewport.Height - height) / 2d,
        };
        var matrix = Matrix.Identity;
        matrix.Translate(-viewbox.X, -viewbox.Y);
        matrix.Scale(scaleX, scaleY);
        matrix.Translate(x, y);
        return matrix;
    }

    private static Brush? ConvertBrush(Brush? brush, bool inlineBrushFills) {
        switch (brush) {
            case VisualBrush visualBrush:
                var drawingBrush = new DrawingBrush(visualBrush.Visual is null ? null : Walk(visualBrush.Visual, inlineBrushFills))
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
                ReplaceVisualBrushes(nested.Drawing, inlineBrushFills);
                return nested;
            default:
                return brush;
        }
    }
}
