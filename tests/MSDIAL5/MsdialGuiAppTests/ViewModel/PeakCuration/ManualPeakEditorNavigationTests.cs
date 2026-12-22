using CompMs.CommonMVVM;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.App.Msdial.ViewModel.PeakCuration.Tests;

/// <summary>
/// Moving between the samples of one alignment spot in the Manual peak editor: the order, the first and
/// last samples, unsaved edits, and samples that cannot be written.
/// </summary>
[TestClass]
public class ManualPeakEditorNavigationTests
{
    private sealed class FakeEdit : BindableBase, IManualPeakEdit
    {
        public FakeEdit(string row, bool canWrite) {
            Row = row;
            CanWrite = canWrite;
        }

        public string Row { get; }
        public bool CanWrite { get; }
        public int Writes { get; private set; }

        public bool IsEdited {
            get => _isEdited;
            set => SetProperty(ref _isEdited, value);
        }
        private bool _isEdited;

        public bool Write() {
            if (!IsEdited || !CanWrite) {
                return false;
            }
            Writes++;
            IsEdited = false;
            return true;
        }
    }

    private sealed class Harness
    {
        public Harness(string[] rows, int start, params string[] readOnly) {
            Navigation = new ManualPeakEditorNavigation<string>(rows, start, row => {
                var edit = new FakeEdit(row, !readOnly.Contains(row));
                Opened.Add(edit);
                return edit;
            }, () => {
                Asked++;
                return Answer;
            });
        }

        public ManualPeakEditorNavigation<string> Navigation { get; }
        public List<FakeEdit> Opened { get; } = new List<FakeEdit>();
        public UnsavedEditChoice Answer { get; set; } = UnsavedEditChoice.Stay;
        public int Asked { get; private set; }
        public FakeEdit Edit => (FakeEdit)Navigation.Edit;
    }

    private static readonly string[] Rows = { "c", "a", "b" };

    [TestMethod]
    public void OpensOnTheChosenSampleAndWalksTheGivenOrder() {
        var h = new Harness(Rows, 1);

        Assert.AreEqual("a", h.Navigation.Current.Row);
        Assert.AreEqual("a", h.Edit.Row);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, h.Navigation.Samples.Select(s => s.Number).ToArray());

        Assert.IsTrue(h.Navigation.Next());
        Assert.AreEqual("b", h.Edit.Row);
        Assert.IsTrue(h.Navigation.Back());
        Assert.IsTrue(h.Navigation.Back());
        Assert.AreEqual("c", h.Navigation.Current.Row);
        Assert.AreEqual(0, h.Navigation.CurrentIndex);
    }

    [TestMethod]
    public void BackIsUnavailableOnTheFirstSampleAndNextOnTheLast() {
        var h = new Harness(Rows, 0);
        Assert.IsFalse(h.Navigation.CanGoBack);
        Assert.IsTrue(h.Navigation.CanGoNext);
        Assert.IsFalse(h.Navigation.Back());
        Assert.AreEqual(0, h.Navigation.CurrentIndex);

        h.Navigation.MoveTo(2);
        Assert.IsTrue(h.Navigation.CanGoBack);
        Assert.IsFalse(h.Navigation.CanGoNext);
        Assert.IsTrue(h.Navigation.IsLast);
        Assert.IsFalse(h.Navigation.Next());
        Assert.AreEqual(2, h.Navigation.CurrentIndex);
    }

    [TestMethod]
    public void MovingWithoutAnUnsavedEditDoesNotAsk() {
        var h = new Harness(Rows, 0);
        Assert.IsTrue(h.Navigation.Next());
        Assert.AreEqual(0, h.Asked);
    }

    [TestMethod]
    public void MovingWithAnUnsavedEditAsksAndStays() {
        var h = new Harness(Rows, 0) { Answer = UnsavedEditChoice.Stay };
        var first = h.Edit;
        first.IsEdited = true;

        Assert.IsFalse(h.Navigation.Next());
        Assert.AreEqual(1, h.Asked);
        Assert.AreSame(first, h.Edit, "the edit is kept");
        Assert.IsTrue(first.IsEdited);
        Assert.AreEqual(0, first.Writes);
    }

    [TestMethod]
    public void MovingWithAnUnsavedEditCanUpdateThenMove() {
        var h = new Harness(Rows, 0) { Answer = UnsavedEditChoice.UpdateAndMove };
        var first = h.Edit;
        first.IsEdited = true;

        Assert.IsTrue(h.Navigation.MoveTo(2));
        Assert.AreEqual(1, first.Writes);
        Assert.AreEqual("b", h.Navigation.Current.Row);
        Assert.IsTrue(h.Navigation.AnyWritten);
    }

    [TestMethod]
    public void MovingWithAnUnsavedEditCanDiscardThenMove() {
        var h = new Harness(Rows, 0) { Answer = UnsavedEditChoice.DiscardAndMove };
        var first = h.Edit;
        first.IsEdited = true;

        Assert.IsTrue(h.Navigation.Next());
        Assert.AreEqual(0, first.Writes);
        Assert.IsFalse(h.Navigation.AnyWritten);
        Assert.IsFalse(h.Navigation.Samples[0].HasUnsavedEdit, "the discarded edit is gone");

        h.Navigation.Back();
        Assert.AreNotSame(first, h.Edit, "coming back opens the sample afresh");
        Assert.IsFalse(h.Edit.IsEdited);
    }

    [TestMethod]
    public void TheCurrentSampleShowsItsUnsavedEdit() {
        var h = new Harness(Rows, 1);
        Assert.IsFalse(h.Navigation.Current.HasUnsavedEdit);
        Assert.IsFalse(h.Navigation.HasUnsavedEdit);

        h.Edit.IsEdited = true;
        Assert.IsTrue(h.Navigation.Current.HasUnsavedEdit);
        Assert.IsTrue(h.Navigation.HasUnsavedEdit);
        Assert.IsFalse(h.Navigation.Samples[0].HasUnsavedEdit);

        Assert.IsTrue(h.Navigation.Update());
        Assert.IsFalse(h.Navigation.Current.HasUnsavedEdit);
        Assert.AreEqual("a", h.Navigation.Current.Row, "Update stays on the sample");
    }

    [TestMethod]
    public void UpdateWithoutAnEditWritesNothing() {
        var h = new Harness(Rows, 0);
        Assert.IsFalse(h.Navigation.Update());
        Assert.IsFalse(h.Navigation.AnyWritten);
    }

    [TestMethod]
    public void UpdateAndNextWritesWithoutAskingAndMoves() {
        var h = new Harness(Rows, 0);
        var first = h.Edit;
        first.IsEdited = true;

        Assert.AreEqual(UpdateAndNextResult.Moved, h.Navigation.UpdateAndNext());
        Assert.AreEqual(0, h.Asked);
        Assert.AreEqual(1, first.Writes);
        Assert.AreEqual(1, h.Navigation.CurrentIndex);
    }

    [TestMethod]
    public void UpdateAndNextOnAnUntouchedSampleJustMoves() {
        var h = new Harness(Rows, 0);
        var first = h.Edit;

        Assert.AreEqual(UpdateAndNextResult.Moved, h.Navigation.UpdateAndNext());
        Assert.AreEqual(0, first.Writes);
        Assert.IsFalse(h.Navigation.AnyWritten);
        Assert.AreEqual(1, h.Navigation.CurrentIndex);
    }

    [TestMethod]
    public void UpdateAndNextOnTheLastSampleWritesAndStays() {
        var h = new Harness(Rows, 2);
        var last = h.Edit;
        last.IsEdited = true;

        Assert.AreEqual(UpdateAndNextResult.StayedOnLast, h.Navigation.UpdateAndNext());
        Assert.AreEqual(1, last.Writes);
        Assert.AreSame(last, h.Edit);
        Assert.AreEqual(2, h.Navigation.CurrentIndex);
    }

    [TestMethod]
    public void ASampleThatCannotBeWrittenCanBeViewedAndPassedThrough() {
        var h = new Harness(Rows, 0, "a");
        h.Navigation.Next();
        Assert.AreEqual("a", h.Navigation.Current.Row);
        Assert.IsFalse(h.Navigation.CanUpdate);

        h.Edit.IsEdited = true;
        Assert.IsFalse(h.Navigation.HasUnsavedEdit, "a change that can never be written is not an unsaved edit");
        Assert.IsTrue(h.Navigation.Next());
        Assert.AreEqual(0, h.Asked);
        Assert.IsFalse(h.Navigation.AnyWritten);
    }

    [TestMethod]
    public void MovingToTheCurrentSampleDoesNothing() {
        var h = new Harness(Rows, 1);
        h.Edit.IsEdited = true;
        var edit = h.Edit;

        Assert.IsFalse(h.Navigation.MoveTo(1));
        Assert.AreEqual(0, h.Asked);
        Assert.AreSame(edit, h.Edit);
    }

    [TestMethod]
    public void ReportsWhichPropertiesChangedOnAMove() {
        var h = new Harness(Rows, 0);
        var changed = new List<string?>();
        h.Navigation.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        h.Navigation.Next();

        CollectionAssert.IsSubsetOf(
            new[] { nameof(h.Navigation.Current), nameof(h.Navigation.Edit), nameof(h.Navigation.CurrentIndex), nameof(h.Navigation.CanGoBack), nameof(h.Navigation.CanGoNext), nameof(h.Navigation.CanUpdate) },
            changed);
    }
}
