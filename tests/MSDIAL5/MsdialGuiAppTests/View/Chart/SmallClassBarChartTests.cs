using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Converter;
using CompMs.Graphics.Chart;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Chart.Tests;

[TestClass]
public class SmallClassBarChartTests
{
    [TestMethod]
    public void RebindingAndReloadingACellReleasesItsPreviousBarSubscriptions() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            using var first = new AlignmentSpotPropertyModel(new AlignmentSpotProperty { MasterAlignmentID = 1 });
            using var second = new AlignmentSpotPropertyModel(new AlignmentSpotProperty { MasterAlignmentID = 2 });
            using var current = new ReactivePropertySlim<AlignmentSpotPropertyModel?>(first);
            var loader = new TrackingBarItemsLoader();
            var loaders = Observable.Return<IBarItemsLoader>(loader);
            var chart = new SmallClassBarChart();
            chart.SetBinding(FrameworkElement.DataContextProperty, new MultiBinding {
                Converter = new BarItemCollectionToSmallClassBarChartViewModel(),
                Bindings = {
                    new Binding(nameof(current.Value)) { Source = current },
                    new Binding { Source = loaders },
                },
            });
            var root = new Grid();
            using var host = new HwndSource(new HwndSourceParameters("Bar chart test") {
                Width = 200,
                Height = 50,
                WindowStyle = unchecked((int)0x80000000), // Hidden WS_POPUP.
            });
            host.RootVisual = root;
            root.Children.Add(chart);
            Settle();
            var bars = ((Grid)((Border)chart.Content).Child).Children.OfType<BarControl>().Single();
            AssertVisibleSpot(1);

            current.Value = second;
            Settle();
            Assert.AreEqual(0, loader.Active(1), "Rebinding must release the old row's subscriptions.");
            AssertVisibleSpot(2);

            for (var repeat = 0; repeat < 2; repeat++) {
                root.Children.Remove(chart);
                Settle();
                Assert.AreEqual(0, loader.Active(2), "An unloaded chart must release the current row's subscriptions.");
                root.Children.Add(chart);
                Settle();
                AssertVisibleSpot(2);
            }

            current.Value = null;
            Settle();
            Assert.AreEqual(0, loader.Active(2), "A cell without a row must release the last subscriptions.");
            Assert.IsNull(bars.ItemsSource);
            Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(bars), "A cell without a row must clear the old bars.");
            root.Children.Remove(chart);

            void AssertVisibleSpot(int id) {
                Assert.IsTrue(chart.IsLoaded);
                Assert.IsTrue(loader.Active(id) > 0);
                Assert.AreEqual((double)id, bars.ItemsSource.Cast<BarItem>().Single().Height);
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static void Settle() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private sealed class TrackingBarItemsLoader : IBarItemsLoader {
        private readonly Dictionary<int, int> _active = new();

        public int Active(int id) => _active.TryGetValue(id, out var count) ? count : 0;

        public BarItemCollection LoadBarItemsAsObservable(AlignmentSpotPropertyModel target) {
            var id = target.MasterAlignmentID;
            return new BarItemCollection(
                Observe(new List<BarItem> { new BarItem("Sample", id, 0) }),
                Observe(false));

            IObservable<T> Observe<T>(T value) => Observable.Create<T>(observer => {
                _active[id] = Active(id) + 1;
                observer.OnNext(value);
                return Disposable.Create(() => _active[id]--);
            });
        }
    }
}
