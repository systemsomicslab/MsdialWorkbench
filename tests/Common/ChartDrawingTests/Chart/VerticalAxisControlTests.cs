using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Core.Base;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CompMs.Graphics.Chart.Tests;

[TestClass]
public class VerticalAxisControlTests
{
    private const double Width = 40d;

    [STATestMethod]
    public void ByDefaultTheTicksStartAtTheRightEdge() {
        var bounds = TickAndLabelBounds(new VerticalAxisControl());

        Assert.IsTrue(bounds.Length > 0);
        Assert.IsTrue(bounds.All(b => b.Right <= Width + 1 && b.Right >= Width - 1), string.Join("; ", bounds));
    }

    [STATestMethod]
    public void OnTheRightSideTheTicksStartAtTheLeftEdgeAndTheLabelsFollow() {
        var bounds = TickAndLabelBounds(new VerticalAxisControl { IsRightSide = true });

        Assert.IsTrue(bounds.Length > 0);
        Assert.IsTrue(bounds.All(b => b.Left <= 1 && b.Right <= Width + 1), string.Join("; ", bounds));
        // Labels sit right of the ticks, so some drawing reaches past the long tick.
        Assert.IsTrue(bounds.Any(b => b.Right > 10), string.Join("; ", bounds));
    }

    private static Rect[] TickAndLabelBounds(VerticalAxisControl axis) {
        axis.VerticalAxis = new ContinuousAxisManager<double>(new AxisRange(0d, 100d));
        axis.Measure(new Size(Width, 200d));
        axis.Arrange(new Rect(0d, 0d, Width, 200d));
        axis.UpdateLayout();
        new RenderTargetBitmap((int)Width, 200, 96d, 96d, PixelFormats.Pbgra32).Render(axis);
        return Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(axis))
            .Select(i => VisualTreeHelper.GetChild(axis, i))
            .OfType<DrawingVisual>()
            .Select(v => v.ContentBounds)
            .Where(b => !b.IsEmpty)
            .ToArray();
    }
}
