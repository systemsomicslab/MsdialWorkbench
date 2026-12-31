using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.Graphics.Base;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Chart.Tests;

[TestClass]
public class PeakTableBarChartTests
{
    [TestMethod]
    public void ARealizedCellDrawsClassColorsInOrderAndReleasesRecycledRows() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            using var first = new AlignmentSpotPropertyModel(new AlignmentSpotProperty { MasterAlignmentID = 1 });
            using var second = new AlignmentSpotPropertyModel(new AlignmentSpotProperty { MasterAlignmentID = 2 });
            using var singleClass = new AlignmentSpotPropertyModel(new AlignmentSpotProperty { MasterAlignmentID = 3 });
            var low = new FileClassPropertyModel("Low", Colors.Blue, 1);
            var high = new FileClassPropertyModel("High", Colors.Red, 0);
            using var fileClasses = new FileClassPropertiesModel(new ObservableCollection<FileClassPropertyModel> { low, high });
            using var loader = new TrackingLoader();
            var chart = new PeakTableBarChart {
                DataContext = first,
                BarItemsLoader = Observable.Return<IBarItemsLoader>(loader),
                FileClasses = fileClasses,
                ClassBrush = new TestBrushMapper(),
            };
            var root = new Grid { Width = 200, Height = 50 };
            using var host = new HwndSource(new HwndSourceParameters("Peak table chart test") {
                Width = 400,
                Height = 100,
                WindowStyle = unchecked((int)0x80000000), // Hidden WS_POPUP.
            });
            host.RootVisual = root;
            root.Children.Add(chart);
            Draw();

            Assert.AreEqual(8d, chart.GetBarAt(new Point(50, 10))?.Height);
            Assert.IsNull(chart.GetBarAt(new Point(150, 10)));
            Assert.AreEqual(4d, chart.GetBarAt(new Point(150, 35))?.Height);
            Assert.AreEqual(Colors.Red, PixelAt(50, 10));
            Assert.AreEqual(Colors.Blue, PixelAt(150, 35));

            var gap = new Point(150, 10);
            var bar = new Point(50, 10);
            ToolTipService.SetInitialShowDelay(chart, 0);
            chart.UpdateHoveredBar(gap);
            chart.UpdateHoveredBar(bar);
            var toolTip = (ToolTip)chart.ToolTip;
            toolTip.Visibility = Visibility.Collapsed;
            Draw();
            Assert.IsTrue(toolTip.IsOpen, "Moving from the gap onto a bar must start the tooltip timer.");
            Assert.AreEqual("Class: High    Height: 8", toolTip.Content);
            chart.UpdateHoveredBar(gap);
            Assert.IsFalse(toolTip.IsOpen);
            chart.UpdateHoveredBar(bar);
            chart.UpdateHoveredBar(gap);
            Draw();
            Assert.IsFalse(toolTip.IsOpen, "Leaving a bar must cancel a pending tooltip.");

            low.Order = -1;
            Draw();
            Assert.AreEqual("High", chart.GetBarAt(new Point(150, 35))?.Class);
            Assert.AreEqual("Low", chart.GetBarAt(new Point(50, 35))?.Class);

            chart.DataContext = second;
            Draw();
            Assert.AreEqual(0, loader.Active(1));
            Assert.AreEqual(16d, chart.GetBarAt(new Point(150, 10))?.Height);

            loader.Loading.OnNext(true);
            Draw();
            Assert.IsTrue(chart.DesiredSize.Height > 1);
            loader.Loading.OnNext(false);
            Draw();
            Assert.AreEqual(1d, chart.DesiredSize.Height);

            root.Children.Remove(chart);
            Draw();
            Assert.AreEqual(0, loader.Active(2));
            Assert.IsNull(chart.GetBarAt(new Point(150, 10)));

            root.Children.Add(chart);
            Draw();
            Assert.AreEqual(16d, chart.GetBarAt(new Point(150, 10))?.Height);
            chart.DataContext = null;
            Draw();
            Assert.AreEqual(0, loader.Active(2));
            Assert.IsNull(chart.GetBarAt(new Point(150, 10)));
            Assert.AreEqual(Colors.WhiteSmoke, PixelAt(150, 10));

            chart.DataContext = singleClass;
            Draw();
            Assert.AreEqual(Colors.Red, PixelAt(8, 10), "One class uses the usual single-bar width.");
            root.Children.Remove(chart);
            Draw();
            Assert.AreEqual(0, loader.Active(3));

            void Draw() {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                root.UpdateLayout();
            }

            // Reads the chart's drawing rather than captured pixels: a bitmap capture comes back
            // empty while the Windows session is locked or disconnected.
            Color PixelAt(int x, int y) => ColorAt(VisualTreeHelper.GetDrawing(chart), new Point(x + .5, y + .5)) ?? Colors.Transparent;
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static Color? ColorAt(Drawing? drawing, Point point) {
        switch (drawing) {
            case DrawingGroup group:
                if (group.Transform is { } transform && transform.Inverse is { } inverse) {
                    point = inverse.Transform(point);
                }
                if (group.ClipGeometry is { } clip && !clip.FillContains(point)) {
                    return null;
                }
                for (var i = group.Children.Count - 1; i >= 0; i--) {
                    if (ColorAt(group.Children[i], point) is { } color) {
                        return color;
                    }
                }
                return null;
            case GeometryDrawing { Brush: SolidColorBrush brush } geometry when geometry.Geometry.FillContains(point):
                return brush.Color;
            default:
                return null;
        }
    }

    private sealed class TestBrushMapper : BrushMapper<BarItem> {
        public override Brush Map(BarItem key) => key.Class == "High" ? Brushes.Red : Brushes.Blue;
    }

    private sealed class TrackingLoader : IBarItemsLoader, IDisposable {
        private readonly Dictionary<int, int> _active = new();

        public BehaviorSubject<bool> Loading { get; } = new(false);

        public int Active(int id) => _active.TryGetValue(id, out var count) ? count : 0;

        public BarItemCollection LoadBarItemsAsObservable(AlignmentSpotPropertyModel target) {
            var id = target.MasterAlignmentID;
            var items = Observable.Create<List<BarItem>>(observer => {
                _active[id] = Active(id) + 1;
                var bars = new List<BarItem> { new("High", id * 8, 0) };
                if (id != 3) {
                    bars.Insert(0, new BarItem("Low", id * 4, 0));
                }
                observer.OnNext(bars);
                return Disposable.Create(() => _active[id]--);
            });
            return new BarItemCollection(items, Loading);
        }

        public void Dispose() => Loading.Dispose();
    }
}
