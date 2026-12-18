using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using System.Windows.Threading;

namespace CompMs.App.Msdial.Model.Search.Tests;

/// <summary>
/// A filter change refreshes every peak spot view at once, except a view in an edit transaction (refreshing it throws):
/// that view is refreshed once, after its edit ends and the UI dispatcher has run.
/// </summary>
[TestClass]
public class PeakSpotNavigatorModelTests
{
    // An editable row, so the view supports both CommitEdit and CancelEdit as it does for the peak spot table.
    private sealed class Row : IEditableObject
    {
        public Row(int value) => Value = value;
        public int Value { get; }
        public void BeginEdit() { }
        public void CancelEdit() { }
        public void EndEdit() { }
    }

    // A view over rows 0..9 whose filter keeps the values below a threshold that the test moves,
    // so a refresh shows in what the view contains and in its Reset notifications.
    private sealed class FilteredView
    {
        public FilteredView() {
            Items = new ObservableCollection<Row>(Enumerable.Range(0, 10).Select(i => new Row(i)));
            View = new ListCollectionView(Items) { Filter = o => Error is null ? ((Row)o).Value < Threshold : throw Error };
            ((INotifyCollectionChanged)View).CollectionChanged += (s, e) => {
                if (e.Action == NotifyCollectionChangedAction.Reset) {
                    Refreshes++;
                }
            };
        }

        public ObservableCollection<Row> Items { get; }
        public ListCollectionView View { get; }
        public int Threshold { get; set; } = 10;
        // When set, the filter throws it, so refreshing the view fails.
        public Exception? Error { get; set; }
        public int Refreshes { get; private set; }
        public int[] Contents => View.Cast<Row>().Select(row => row.Value).ToArray();
    }

    private static PeakSpotNavigatorModel CreateNavigator(params FilteredView[] views) => CreateNavigator(null!, views);

    private static PeakSpotNavigatorModel CreateNavigator(PeakSpotTagSearchQueryBuilderModel tagFilter, params FilteredView[] views) {
        var navigator = new PeakSpotNavigatorModel(new object(), Array.Empty<ValueFilterModel>(), Array.Empty<KeywordFilterModel>(), null!, tagFilter);
        foreach (var view in views) {
            navigator.PeakSpotsCollection.Add(view.View);
        }
        return navigator;
    }

    // Runs the dispatcher until it is idle, and returns the exceptions its operations threw.
    private static List<Exception> RunDispatcher() {
        var errors = new List<Exception>();
        DispatcherUnhandledExceptionEventHandler onError = (s, e) => { errors.Add(e.Exception); e.Handled = true; };
        Dispatcher.CurrentDispatcher.UnhandledException += onError;
        try {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
        finally {
            Dispatcher.CurrentDispatcher.UnhandledException -= onError;
        }
        return errors;
    }

    [TestMethod]
    public void AViewNotInEditIsRefreshedImmediately() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.Threshold = 3;
        navigator.RefreshCollectionViews();

        Assert.AreEqual(1, spots.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, spots.Contents);
    }

    [TestMethod]
    public void AViewInEditIsRefreshedOnceAfterTheEditIsCommitted() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.View.EditItem(spots.Items[1]);
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();

        Assert.AreEqual(0, spots.Refreshes);

        spots.View.CommitEdit();
        RunDispatcher();

        Assert.AreEqual(1, spots.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, spots.Contents);
    }

    [TestMethod]
    public void AViewInEditIsRefreshedOnceAfterTheEditIsCancelled() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.View.EditItem(spots.Items[1]);
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();

        Assert.AreEqual(0, spots.Refreshes);

        spots.View.CancelEdit();
        RunDispatcher();

        Assert.AreEqual(1, spots.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, spots.Contents);
    }

    [TestMethod]
    public void AViewAddingANewItemWaitsLikeAViewEditingOne() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.View.AddNewItem(new Row(10));
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();

        Assert.AreEqual(0, spots.Refreshes);

        spots.View.CommitNew();
        RunDispatcher();

        Assert.AreEqual(1, spots.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, spots.Contents);
    }

    [TestMethod]
    public void SeveralRequestsDuringOneEditLeadToOneRefresh() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.View.EditItem(spots.Items[1]);
        spots.Threshold = 5;
        navigator.RefreshCollectionViews();
        spots.Threshold = 4;
        navigator.RefreshCollectionViews();
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();
        spots.View.CommitEdit();
        RunDispatcher();

        Assert.AreEqual(1, spots.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, spots.Contents);
    }

    [TestMethod]
    public void AnotherViewIsRefreshedImmediatelyWhileOneWaits() {
        var edited = new FilteredView();
        var other = new FilteredView();
        var navigator = CreateNavigator(edited, other);

        edited.View.EditItem(edited.Items[1]);
        edited.Threshold = 3;
        other.Threshold = 3;
        navigator.RefreshCollectionViews();

        Assert.AreEqual(0, edited.Refreshes);
        Assert.AreEqual(1, other.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, other.Contents);

        edited.View.CommitEdit();
        RunDispatcher();

        Assert.AreEqual(1, edited.Refreshes);
        Assert.AreEqual(1, other.Refreshes);
    }

    [TestMethod]
    public void AViewRemovedWhileWaitingIsNotRefreshedWhenItsEditEnds() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.View.EditItem(spots.Items[1]);
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();
        navigator.PeakSpotsCollection.Remove(spots.View);
        spots.View.CommitEdit();
        RunDispatcher();

        Assert.AreEqual(0, spots.Refreshes);
        Assert.AreEqual(10, spots.Contents.Length);
    }

    [TestMethod]
    public void AViewRemovedAfterItsEditEndedButBeforeTheDispatcherRanIsNotRefreshed() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.View.EditItem(spots.Items[1]);
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();
        spots.View.CommitEdit();
        navigator.PeakSpotsCollection.Remove(spots.View);
        RunDispatcher();

        Assert.AreEqual(0, spots.Refreshes);
    }

    [TestMethod]
    public void DisposingTheNavigatorDropsEveryWaitingRefresh() {
        var first = new FilteredView();
        var second = new FilteredView();
        var navigator = CreateNavigator(first, second);

        first.View.EditItem(first.Items[1]);
        second.View.EditItem(second.Items[1]);
        navigator.RefreshCollectionViews();
        navigator.Dispose();
        first.View.CommitEdit();
        second.View.CancelEdit();
        RunDispatcher();

        Assert.AreEqual(0, first.Refreshes);
        Assert.AreEqual(0, second.Refreshes);
    }

    [TestMethod]
    public void ANewEditBegunBeforeTheDispatcherRanMakesTheRefreshWaitForThatEdit() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.View.EditItem(spots.Items[1]);
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();
        spots.View.CommitEdit();
        spots.View.EditItem(spots.Items[2]);
        RunDispatcher();

        Assert.AreEqual(0, spots.Refreshes);

        spots.View.CommitEdit();
        RunDispatcher();

        Assert.AreEqual(1, spots.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, spots.Contents);
    }

    [TestMethod]
    public void ARequestAfterTheEditEndedButBeforeTheDispatcherRanRefreshesOnce() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);

        spots.View.EditItem(spots.Items[1]);
        spots.Threshold = 4;
        navigator.RefreshCollectionViews();
        spots.View.CommitEdit();
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();

        // The refresh already posted for the ended edit does it: refreshing now could run inside the end of the row commit.
        Assert.AreEqual(0, spots.Refreshes);

        RunDispatcher();

        Assert.AreEqual(1, spots.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, spots.Contents);
    }

    [TestMethod]
    public void AViewThatFailsToRefreshDoesNotStopTheOthersAndItsErrorReachesTheDispatcher() {
        var failing = new FilteredView();
        var other = new FilteredView();
        var navigator = CreateNavigator(failing, other);
        var error = new InvalidOperationException("filter failed");
        failing.Error = error;

        other.Threshold = 3;
        navigator.RefreshCollectionViews();

        Assert.AreEqual(1, other.Refreshes);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, other.Contents);
        var errors = RunDispatcher();
        CollectionAssert.AreEqual(new Exception[] { error }, errors);
    }

    [TestMethod]
    public void EveryViewThatFailsToRefreshIsReported() {
        var first = new FilteredView();
        var second = new FilteredView();
        var navigator = CreateNavigator(first, second);
        var firstError = new InvalidOperationException("first filter failed");
        var secondError = new InvalidOperationException("second filter failed");
        first.Error = firstError;
        second.Error = secondError;

        navigator.RefreshCollectionViews();
        var errors = RunDispatcher();

        CollectionAssert.AreEquivalent(new Exception[] { firstError, secondError }, errors);
    }

    [TestMethod]
    public void AHeldRefreshThatFailsIsReportedAndTheNextRequestRefreshesAgain() {
        var spots = new FilteredView();
        var navigator = CreateNavigator(spots);
        var error = new InvalidOperationException("filter failed");

        spots.View.EditItem(spots.Items[1]);
        navigator.RefreshCollectionViews();
        spots.View.CommitEdit();
        // Set only now: committing the edit runs the filter on the edited row.
        spots.Error = error;
        var errors = RunDispatcher();

        CollectionAssert.AreEqual(new Exception[] { error }, errors);

        spots.Error = null;
        spots.Threshold = 3;
        navigator.RefreshCollectionViews();

        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, spots.Contents);
    }

    // Live filtering on the tags costs a binding per spot on every refresh, so it is on only while a tag condition is set.
    [TestMethod]
    public void TagLiveFilteringIsOnOnlyWhileATagConditionIsSet() {
        var spots = new FilteredView();
        var tagFilter = new PeakSpotTagSearchQueryBuilderModel();
        tagFilter.ConfigureLiveFiltering(spots.View);
        var navigator = CreateNavigator(tagFilter, spots);

        Assert.AreEqual(false, spots.View.IsLiveFiltering);

        tagFilter.SetCondition(PeakSpotTag.CONFIRMED, PeakSpotTagFilterCondition.Include);
        navigator.RefreshCollectionViews();

        Assert.AreEqual(true, spots.View.IsLiveFiltering);
        Assert.AreEqual(1, spots.Refreshes);

        tagFilter.Reset();
        navigator.RefreshCollectionViews();

        Assert.AreEqual(false, spots.View.IsLiveFiltering);
        Assert.AreEqual(2, spots.Refreshes);
    }

    // Switching live filtering rebuilds the view, which throws during an edit, so it waits for the edit like the refresh.
    [TestMethod]
    public void TagLiveFilteringIsSwitchedAfterAnEditEnds() {
        var spots = new FilteredView();
        var tagFilter = new PeakSpotTagSearchQueryBuilderModel();
        tagFilter.ConfigureLiveFiltering(spots.View);
        var navigator = CreateNavigator(tagFilter, spots);

        spots.View.EditItem(spots.Items[1]);
        tagFilter.SetCondition(PeakSpotTag.CONFIRMED, PeakSpotTagFilterCondition.Exclude);
        navigator.RefreshCollectionViews();

        Assert.AreEqual(false, spots.View.IsLiveFiltering);

        spots.View.CommitEdit();
        var errors = RunDispatcher();

        Assert.AreEqual(0, errors.Count, string.Join(" ---- ", errors));
        Assert.AreEqual(true, spots.View.IsLiveFiltering);
        Assert.AreEqual(1, spots.Refreshes);
    }
}
