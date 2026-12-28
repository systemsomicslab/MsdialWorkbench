using CompMs.Graphics.Behavior;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace MsdialGuiAppTests.View.Core;

[TestClass]
public sealed class MovableItemsControlTests
{
    [TestMethod]
    public void ClickingInlineSampleNamesDoesNotStartATabDragOrThrow() {
        Exception? failure = null;
        var thread = new Thread(() => {
            try {
                var sampleName = new Run("Sample 1: TIC");
                var header = new Run("Peaks");
                var tabs = new TabControl();
                tabs.Items.Add(new TabItem { Header = new TextBlock(header), Content = new Expander { Header = new TextBlock(sampleName) } });
                MovableItemsControlBehavior.SetCollection(tabs, new object());
                MovableItemsControlBehavior.SetCallback(tabs, (_, _, _, _) => Assert.Fail("A sample click must not rearrange tabs."));
                tabs.Measure(new Size(400, 300));
                tabs.Arrange(new Rect(0, 0, 400, 300));
                tabs.UpdateLayout();
                var dragging = typeof(MovableItemsControlBehavior).GetField("_draggingData", BindingFlags.NonPublic | BindingFlags.Static)!;
                header.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                });
                Assert.IsNotNull(dragging.GetValue(null), "The tab header must remain available for layout dragging.");
                tabs.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
                // A routed event can originate from a Run, which is not a FrameworkElement.
                var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                };
                sampleName.RaiseEvent(click);
                Assert.IsNull(dragging.GetValue(null));
                tabs.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
            }
            catch (Exception error) {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)), "Dock click regression timed out.");
        if (failure is not null) {
            Assert.Fail(failure.ToString());
        }
    }

    [STATestMethod]
    public void PreviewMouseDownAndDropIgnoreNullOrNonDependencyObjectOriginalSource() {
        var tabs = new TabControl();
        var collection = new object();
        MovableItemsControlBehavior.SetCollection(tabs, collection);
        var dropIndex = int.MinValue;
        MovableItemsControlBehavior.SetCallback(tabs, (_, _, _, index) => dropIndex = index);

        var mouseDown = typeof(MovableItemsControlBehavior).GetMethod("OnPreviewMouseLeftButtonDown", BindingFlags.NonPublic | BindingFlags.Static)!;
        var drop = typeof(MovableItemsControlBehavior).GetMethod("OnDrop", BindingFlags.NonPublic | BindingFlags.Static)!;
        var draggingField = typeof(MovableItemsControlBehavior).GetField("_draggingData", BindingFlags.NonPublic | BindingFlags.Static)!;
        var dragType = typeof(MovableItemsControlBehavior).GetNestedType("DragDropObject", BindingFlags.NonPublic)!;

        // Freshly constructed MouseButtonEventArgs has OriginalSource == null.
        var mouseArgs = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) {
            RoutedEvent = Mouse.PreviewMouseDownEvent,
        };
        mouseDown.Invoke(null, new object[] { tabs, mouseArgs });
        Assert.IsNull(draggingField.GetValue(null));

        var dragData = Activator.CreateInstance(dragType)!;
        dragType.GetProperty("IsDroppable")!.SetValue(dragData, true);
        dragType.GetProperty("SourceCollection")!.SetValue(dragData, collection);
        dragType.GetProperty("SourceIndex")!.SetValue(dragData, 0);
        draggingField.SetValue(null, dragData);
        try {
            var dropArgs = (DragEventArgs)FormatterServices.GetUninitializedObject(typeof(DragEventArgs));
            dropArgs.RoutedEvent = UIElement.DropEvent;
            drop.Invoke(null, new object[] { tabs, dropArgs });
            Assert.AreEqual(-1, dropIndex);
            Assert.IsTrue(dropArgs.Handled);
        }
        finally {
            draggingField.SetValue(null, null);
        }
    }
}
