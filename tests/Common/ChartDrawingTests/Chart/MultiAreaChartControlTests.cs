using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Behavior;
using CompMs.Graphics.Core.Base;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CompMs.Graphics.Chart.Tests;

[TestClass]
public class MultiAreaChartControlTests
{
    [STATestMethod]
    public void ItemsDataType_SetterWritesItemsDataTypePropertyWithoutOverwritingItemsProperty() {
        var control = new MultiAreaChartControl {
            ItemsProperty = nameof(AreaSeries.Points),
            ItemsDataType = typeof(AreaPoint),
        };

        Assert.AreEqual(nameof(AreaSeries.Points), control.ItemsProperty);
        Assert.AreEqual(typeof(AreaPoint), control.ItemsDataType);
    }

    [STATestMethod]
    public void CloseToZeroFalse_RendersValueTypeSeriesClosedToLocalBaseline() {
        var series = new AreaSeries(new[] {
            new AreaPoint(2d, 50d),
            new AreaPoint(3d, 90d),
            new AreaPoint(4d, 50d),
        });
        var chart = CreateChart(new[] { series }, new ContinuousAxisManager<double>(new AxisRange(0d, 10d)));
        chart.CloseToZero = false;

        var geometries = RenderGeometries(chart);
        Assert.AreEqual(1, geometries.Count);
        var baselineY = chart.VerticalAxis.TranslateToRenderPoint(chart.VerticalAxis.TranslateToAxisValue(50d), chart.FlippedY, chart.ActualHeight);
        var zeroY = chart.VerticalAxis.TranslateToRenderPoint(chart.VerticalAxis.TranslateToAxisValue(0d), chart.FlippedY, chart.ActualHeight);
        var bounds = geometries[0].Geometry.Bounds;
        Assert.AreEqual(baselineY, bounds.Bottom, 0.5d);
        Assert.IsTrue(bounds.Bottom < zeroY - 50d);
    }

    [STATestMethod]
    public void CloseToZeroFalse_CullsOffScreenPolygonsButKeepsWideSpanningPolygon() {
        var offScreen = new AreaSeries(new[] {
            new AreaPoint(0d, 10d),
            new AreaPoint(1d, 50d),
            new AreaPoint(2d, 10d),
        });
        var inView = new AreaSeries(new[] {
            new AreaPoint(4.5d, 10d),
            new AreaPoint(5d, 50d),
            new AreaPoint(5.5d, 10d),
        });
        var spanning = new AreaSeries(new[] {
            new AreaPoint(1d, 10d),
            new AreaPoint(5d, 80d),
            new AreaPoint(9d, 10d),
        });

        using var axis = new ContinuousAxisManager<double>(new AxisRange(0d, 10d));
        axis.Focus(new AxisRange(4d, 6d));

        var offChart = CreateChart(new[] { offScreen }, axis, disableAutoRecalc: true);
        offChart.CloseToZero = false;
        Assert.AreEqual(0, RenderGeometries(offChart).Count);

        var inChart = CreateChart(new[] { inView }, axis, disableAutoRecalc: true);
        inChart.CloseToZero = false;
        Assert.AreEqual(1, RenderGeometries(inChart).Count);

        var spanChart = CreateChart(new[] { spanning }, axis, disableAutoRecalc: true);
        spanChart.CloseToZero = false;
        Assert.AreEqual(1, RenderGeometries(spanChart).Count);
    }

    [STATestMethod]
    public void CloseToZeroFalse_SkipsDegeneratePolygonsWithFewerThanThreePoints() {
        var lineOnly = new AreaSeries(new[] {
            new AreaPoint(4.5d, 10d),
            new AreaPoint(5.5d, 50d),
        });
        var chart = CreateChart(new[] { lineOnly }, new ContinuousAxisManager<double>(new AxisRange(0d, 10d)));
        chart.CloseToZero = false;

        Assert.AreEqual(0, RenderGeometries(chart).Count);
    }

    private static MultiAreaChartControl CreateChart(AreaSeries[] series, ContinuousAxisManager<double> hAxis, bool disableAutoRecalc = false) {
        var chart = new MultiAreaChartControl {
            CollectionDataType = typeof(AreaSeries),
            ItemsProperty = nameof(AreaSeries.Points),
            ItemsDataType = typeof(AreaPoint),
            HorizontalProperty = nameof(AreaPoint.X),
            VerticalProperty = nameof(AreaPoint.Y),
            FlippedY = true,
            VerticalAxis = new ContinuousAxisManager<double>(new AxisRange(0d, 100d)),
        };
        if (disableAutoRecalc) {
            AxisRangeRecalculationBehavior.SetIsEnabled(chart, false);
        }
        chart.HorizontalAxis = hAxis;
        chart.ItemsSources = series;
        return chart;
    }

    private static List<GeometryDrawing> RenderGeometries(MultiAreaChartControl chart, double width = 400d, double height = 200d) {
        chart.Measure(new Size(width, height));
        chart.Arrange(new Rect(0d, 0d, width, height));
        chart.UpdateLayout();
        new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96d, 96d, PixelFormats.Pbgra32).Render(chart);
        var drawing = VisualTreeHelper.GetDrawing(chart);
        return drawing is null ? new List<GeometryDrawing>() : GeometryDrawings(drawing).ToList();
    }

    private static IEnumerable<GeometryDrawing> GeometryDrawings(Drawing drawing) {
        if (drawing is GeometryDrawing geometry) {
            yield return geometry;
        }
        else if (drawing is DrawingGroup group) {
            foreach (var child in group.Children.SelectMany(GeometryDrawings)) {
                yield return child;
            }
        }
    }

    private readonly struct AreaPoint(double x, double y)
    {
        public double X { get; } = x;
        public double Y { get; } = y;
    }

    private sealed class AreaSeries(AreaPoint[] points)
    {
        public AreaPoint[] Points { get; } = points;
    }
}
