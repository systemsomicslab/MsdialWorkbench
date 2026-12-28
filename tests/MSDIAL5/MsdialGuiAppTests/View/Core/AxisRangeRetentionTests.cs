using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Behavior;
using CompMs.Graphics.Chart;
using CompMs.Graphics.Core.Base;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MsdialGuiAppTests.View.Core;

[TestClass]
public sealed class AxisRangeRetentionTests
{
    [STATestMethod]
    public void ClickingARangeSelectorWithoutAnAxisDoesNotStartASelection() {
        var selector = new RangeSelector();
        selector.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
        });
        Assert.IsNull(selector.SelectedRange);
        Assert.IsFalse(selector.IsMouseCaptured);
    }

    [STATestMethod]
    public void RangeSelectorCleansUpOnLostMouseCaptureGuardsZeroWidthAndCommitsNormalDrag() {
        using var axis = new ContinuousAxisManager<double>(new AxisRange(0, 10));
        var selector = new MouseCaptureRejectingRangeSelector { HorizontalAxis = axis };
        var decorator = new System.Windows.Documents.AdornerDecorator { Child = selector };
        decorator.Measure(new Size(100, 20));
        decorator.Arrange(new Rect(0, 0, 100, 20));
        decorator.UpdateLayout();

        var dragAxisField = typeof(RangeSelector).GetField("dragAxis", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var adornerProp = typeof(RangeSelector).GetProperty("SelectedRangeAdorner", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var initialPointDp = (DependencyProperty)typeof(RangeSelector).GetField("InitialPointProperty", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var initialPointProp = typeof(RangeSelector).GetProperty("InitialPoint", BindingFlags.NonPublic | BindingFlags.Instance)!;

        // 1. If WPF refuses capture, the transient adorner and start point are cleared.
        selector.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
        });
        Assert.IsFalse(selector.IsMouseCaptured);
        Assert.IsNull(dragAxisField.GetValue(selector));
        Assert.IsNull(adornerProp.GetValue(selector));
        Assert.AreEqual(DependencyProperty.UnsetValue, selector.ReadLocalValue(initialPointDp));

        // Seed an active drag to exercise cleanup independently of native mouse capture.
        void SetActiveDrag() {
            var adorner = new CompMs.Graphics.Adorner.RangeSelectAdorner(
                selector, new AxisRange(2, 2), RangeSelector.SelectedColor, false) { IsClipEnabled = true };
            adorner.Attach();
            adornerProp.SetValue(selector, adorner);
            dragAxisField.SetValue(selector, axis);
            initialPointProp.SetValue(selector, new Point(50, 10));
        }

        // 2. Mid-drag LostMouseCapture clears drag state and detaches the temporary adorner.
        SetActiveDrag();
        Assert.IsNotNull(adornerProp.GetValue(selector));

        selector.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) {
            RoutedEvent = UIElement.LostMouseCaptureEvent,
        });
        Assert.IsNull(dragAxisField.GetValue(selector));
        Assert.IsNull(adornerProp.GetValue(selector));
        Assert.IsNull(selector.SelectedRange);

        // 3. MouseMove while collapsed to zero width must not write NaN/Infinity into the adorner.
        SetActiveDrag();
        var activeAdorner = (CompMs.Graphics.Adorner.RangeSelectAdorner)adornerProp.GetValue(selector)!;
        var rangeBeforeMove = activeAdorner.HorizontalRange;
        decorator.Measure(new Size(0, 20));
        decorator.Arrange(new Rect(0, 0, 0, 20));
        decorator.UpdateLayout();
        selector.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) {
            RoutedEvent = UIElement.MouseMoveEvent,
        });
        Assert.IsFalse(double.IsNaN(activeAdorner.HorizontalRange.Minimum.Value) || double.IsInfinity(activeAdorner.HorizontalRange.Minimum.Value));
        Assert.IsFalse(double.IsNaN(activeAdorner.HorizontalRange.Maximum.Value) || double.IsInfinity(activeAdorner.HorizontalRange.Maximum.Value));
        Assert.AreEqual(rangeBeforeMove, activeAdorner.HorizontalRange);

        // 4. Normal MouseLeftButtonUp with drag distance >= minimum commits SelectedRange and keeps adorner attached.
        decorator.Measure(new Size(100, 20));
        decorator.Arrange(new Rect(0, 0, 100, 20));
        decorator.UpdateLayout();
        SetActiveDrag();
        initialPointProp.SetValue(selector, new Point(50, 10));
        selector.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent,
        });
        Assert.IsNull(dragAxisField.GetValue(selector));
        Assert.IsNotNull(selector.SelectedRange);
        Assert.IsNotNull(adornerProp.GetValue(selector));
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AxisBindingAndFirstLayoutRespectRequestedHorizontalRange(bool preserve) {
        Exception? failure = null;
        var thread = new Thread(() => {
            try {
                var parent = new Grid();
                if (preserve) {
                    AxisRangeRecalculationBehavior.SetPreserveHorizontalRange(parent, true);
                }
                var plot = new Border();
                parent.Children.Add(plot);
                using var axis = new ContinuousAxisManager<double>(new AxisRange(0, 10));
                axis.Focus(new AxisRange(2, 4));
                AxisRangeRecalculationBehavior.SetHorizontalAxis(plot, axis);
                Assert.AreEqual(preserve ? 2d : 0d, axis.Range.Minimum.Value);
                parent.Measure(new Size(100, 100));
                parent.Arrange(new Rect(0, 0, 100, 100));
                parent.UpdateLayout();
                Assert.AreEqual(preserve ? 2d : 0d, axis.Range.Minimum.Value);
                Assert.AreEqual(preserve ? 4d : 10d, axis.Range.Maximum.Value);

            }
            catch (Exception error) {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)), "Axis layout timed out.");
        if (failure is not null) {
            Assert.Fail(failure.ToString());
        }
    }

    private sealed class MouseCaptureRejectingRangeSelector : RangeSelector {
        protected override bool CaptureMouseForSelection() => false;
    }
}
