using CompMs.App.Msdial.Utility.Tests;
using CompMs.Common.DataObj;
using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Chart;
using CompMs.MsdialCore.Algorithm;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;

namespace MsdialGuiAppTests.View.Core;

[TestClass]
public sealed class FoundationRegressionTests
{
    [TestMethod]
    public async Task BaseDataProviderLoadAsyncHonorsCancellationTokenWhileDecoding() {
        var pending = new TaskCompletionSource<RawMeasurement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new PendingMeasurementProvider(pending.Task);
        using var cts = new CancellationTokenSource();
        var loadAll = provider.LoadMsSpectrumsAsync(cts.Token);
        var loadMs1 = provider.LoadMs1SpectrumsAsync(cts.Token);
        cts.Cancel();

        await Assert.ThrowsExceptionAsync<OperationCanceledException>(() => loadAll);
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(() => loadMs1);
        pending.TrySetResult(new RawMeasurement { SpectrumList = new List<RawSpectrum>() });
        var loaded = await provider.LoadMs1SpectrumsAsync(default);
        Assert.AreEqual(0, loaded.Count);
    }

    [TestMethod]
    public async Task ScatterControlPreservesExactSelectedItemAcrossPreLayoutItemsSourceChange() {
        TestApplication.Ensure();
        await Application.Current.Dispatcher.InvokeAsync(() => {
            var itemA = new ScatterPointItem(2d);
            var itemB = new ScatterPointItem(8d);
            var scatter = new ScatterControl {
                HorizontalAxis = new ContinuousAxisManager<double>(0d, 10d),
                VerticalAxis = ConstantAxisManager.Instance,
                HorizontalPropertyName = nameof(ScatterPointItem.X),
                VerticalPropertyName = nameof(ScatterPointItem.X),
                SelectedItem = itemB,
                ItemsSource = new[] { itemA, itemB },
            };
            // Measure and render after pre-layout selection; SelectedPoint must track itemB (X=8), not itemA (X=2).
            scatter.Measure(new Size(100, 16));
            scatter.Arrange(new Rect(0, 0, 100, 16));
            scatter.UpdateLayout();
            var expectedX = scatter.HorizontalAxis.TranslateToRenderPoint(8d, scatter.FlippedX, scatter.ActualWidth);
            Assert.IsNotNull(scatter.SelectedPoint);
            Assert.AreEqual(expectedX, scatter.SelectedPoint.Value.X, 1d,
                "SelectedPoint must stay anchored to the exact selected item even when selected before layout.");
        }).Task;
    }

    [TestMethod]
    public async Task ScatterControlHandlesEmptyCollectionAfterClearWithoutThrowing() {
        TestApplication.Ensure();
        await Application.Current.Dispatcher.InvokeAsync(() => {
            var items = new ObservableCollection<ScatterPointItem> { new(2d) };
            var scatter = new ScatterControl {
                HorizontalAxis = new ContinuousAxisManager<double>(0d, 10d),
                VerticalAxis = ConstantAxisManager.Instance,
                HorizontalPropertyName = nameof(ScatterPointItem.X),
                VerticalPropertyName = nameof(ScatterPointItem.X),
                ItemsSource = items,
            };
            scatter.Measure(new Size(100, 16));
            scatter.Arrange(new Rect(0, 0, 100, 16));
            scatter.UpdateLayout();

            items.Clear();
            scatter.SelectedItem = new ScatterPointItem(5d);

            Assert.IsNull(scatter.SelectedPoint);
        }).Task;
    }

    [TestMethod]
    public async Task ScatterControlClearsSelectionWhenCollectionViewRejectsForeignItem() {
        TestApplication.Ensure();
        await Application.Current.Dispatcher.InvokeAsync(() => {
            var itemA = new ScatterPointItem(2d);
            var itemB = new ScatterPointItem(8d);
            var scatter = new ScatterControl {
                HorizontalAxis = new ContinuousAxisManager<double>(0d, 10d),
                VerticalAxis = ConstantAxisManager.Instance,
                HorizontalPropertyName = nameof(ScatterPointItem.X),
                VerticalPropertyName = nameof(ScatterPointItem.X),
                ItemsSource = new[] { itemA, itemB },
            };
            scatter.Measure(new Size(100, 16));
            scatter.Arrange(new Rect(0, 0, 100, 16));
            scatter.UpdateLayout();

            scatter.SelectedItem = itemA;
            Assert.IsNotNull(scatter.SelectedPoint);

            scatter.SelectedItem = new ScatterPointItem(5d);
            Assert.IsNull(scatter.SelectedItem);
            Assert.IsNull(scatter.SelectedPoint);

            scatter.SelectedItem = itemB;
            Assert.IsNotNull(scatter.SelectedPoint);

            scatter.SelectedItem = "foreign";
            Assert.IsNull(scatter.SelectedItem);
            Assert.IsNull(scatter.SelectedPoint);
        }).Task;
    }

    [TestMethod]
    public async Task ScatterControlSettingSelectedItemToNullClearsCollectionViewCurrentItem() {
        TestApplication.Ensure();
        await Application.Current.Dispatcher.InvokeAsync(() => {
            var itemA = new ScatterPointItem(2d);
            var itemB = new ScatterPointItem(8d);
            var items = new[] { itemA, itemB };
            var scatter = new ScatterControl {
                HorizontalAxis = new ContinuousAxisManager<double>(0d, 10d),
                VerticalAxis = ConstantAxisManager.Instance,
                HorizontalPropertyName = nameof(ScatterPointItem.X),
                VerticalPropertyName = nameof(ScatterPointItem.X),
                ItemsSource = items,
            };
            scatter.Measure(new Size(100, 16));
            scatter.Arrange(new Rect(0, 0, 100, 16));
            scatter.UpdateLayout();

            var view = CollectionViewSource.GetDefaultView(items);
            scatter.SelectedItem = itemB;
            Assert.AreSame(itemB, view.CurrentItem);
            Assert.IsNotNull(scatter.SelectedPoint);

            scatter.SelectedItem = null;
            Assert.IsNull(view.CurrentItem);
            Assert.IsNull(scatter.SelectedPoint);
        }).Task;
    }

    [TestMethod]
    public async Task ScatterControlDoesNotSelectANearestPointAfterConsecutiveForeignItems() {
        TestApplication.Ensure();
        await Application.Current.Dispatcher.InvokeAsync(() => {
            var itemA = new ScatterPointItem(2d);
            var itemB = new ScatterPointItem(8d);
            var scatter = new ScatterControl {
                HorizontalAxis = new ContinuousAxisManager<double>(0d, 10d),
                VerticalAxis = ConstantAxisManager.Instance,
                HorizontalPropertyName = nameof(ScatterPointItem.X),
                VerticalPropertyName = nameof(ScatterPointItem.X),
                ItemsSource = new[] { itemA, itemB },
            };
            scatter.Measure(new Size(100, 16));
            scatter.Arrange(new Rect(0, 0, 100, 16));
            scatter.UpdateLayout();

            scatter.SelectedItem = new ScatterPointItem(5d);
            Assert.IsNull(scatter.SelectedItem);
            Assert.IsNull(scatter.SelectedPoint);

            scatter.SelectedItem = new ScatterPointItem(7d);
            Assert.IsNull(scatter.SelectedItem);
            Assert.IsNull(scatter.SelectedPoint,
                "A second rejected item must not leave a highlight on the nearest real point.");
        }).Task;
    }

    [TestMethod]
    public async Task ScatterControlUpdatesSelectedPointAfterCollectionChangeAndZoom() {
        TestApplication.Ensure();
        await Application.Current.Dispatcher.InvokeAsync(() => {
            var itemA = new ScatterPointItem(2d);
            var itemB = new ScatterPointItem(8d);
            var items = new ObservableCollection<ScatterPointItem> { itemA, itemB };
            var axis = new ContinuousAxisManager<double>(0d, 10d);
            var scatter = new ScatterControl {
                HorizontalAxis = axis,
                VerticalAxis = ConstantAxisManager.Instance,
                HorizontalPropertyName = nameof(ScatterPointItem.X),
                VerticalPropertyName = nameof(ScatterPointItem.X),
                ItemsSource = items,
                SelectedItem = itemB,
            };
            scatter.Measure(new Size(100, 16));
            scatter.Arrange(new Rect(0, 0, 100, 16));
            scatter.UpdateLayout();

            items.Add(new ScatterPointItem(5d));
            axis.UpdateInitialRange(new CompMs.Graphics.Core.Base.AxisRange(0d, 20d));
            axis.Recalculate(scatter.ActualWidth);
            axis.Reset();
            scatter.UpdateLayout();

            var expectedX = axis.TranslateToRenderPoint(8d, scatter.FlippedX, scatter.ActualWidth);
            Assert.IsNotNull(scatter.SelectedPoint);
            Assert.AreEqual(expectedX, scatter.SelectedPoint.Value.X, 1d,
                "SelectedPoint must follow the refreshed visual after collection changes and axis updates.");

            scatter.FocusedItem = itemA;
            scatter.FocusedPoint = new Point(1, 1);
            items.Clear();
            Assert.IsNull(scatter.SelectedPoint);
            Assert.IsNull(scatter.FocusedItem);
            Assert.IsNull(scatter.FocusedPoint);
        }).Task;
    }

    private sealed class PendingMeasurementProvider(Task<RawMeasurement> measurementTask) : BaseDataProvider(measurementTask) { }

    public sealed class ScatterPointItem(double x)
    {
        public double X { get; } = x;
    }
}
