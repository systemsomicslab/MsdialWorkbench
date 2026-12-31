using CompMs.App.Msdial.ViewModel.Search;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Windows.Threading;

namespace CompMs.App.Msdial.ViewModel.Search.Tests;

/// <summary>
/// The peak table filters refresh at once after a pause, and gather the changes that follow quickly into one refresh.
/// </summary>
[TestClass]
public class RefreshRateLimiterTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(150);

    // Runs the dispatcher of this thread for the given time.
    private static void RunDispatcher(TimeSpan duration) {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher.CurrentDispatcher) { Interval = duration, };
        timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    // Runs everything queued on the dispatcher of this thread.
    private static void RunQueued() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    [TestMethod]
    public void TheRequestsOfOnePassAreRefreshedOnceWithoutWaiting() {
        var refreshes = 0;
        using var limiter = new RefreshRateLimiter(() => refreshes++, Interval, Dispatcher.CurrentDispatcher);
        var stopwatch = Stopwatch.StartNew();

        limiter.Request();
        limiter.Request();
        limiter.Request();
        Assert.AreEqual(0, refreshes, "the refresh is posted, so the other changes of this pass are taken by it");
        RunQueued();

        Assert.AreEqual(1, refreshes);
        Assert.IsTrue(stopwatch.Elapsed < Interval, $"took {stopwatch.Elapsed}");
    }

    [TestMethod]
    public void RequestsSoonAfterARefreshAreGatheredIntoOneAtTheEndOfTheInterval() {
        var refreshes = 0;
        using var limiter = new RefreshRateLimiter(() => refreshes++, Interval, Dispatcher.CurrentDispatcher);

        limiter.Request();
        RunQueued();
        limiter.Request();
        limiter.Request();
        RunQueued();

        Assert.AreEqual(1, refreshes, "a request within the interval waits");

        RunDispatcher(Interval + Interval);

        Assert.AreEqual(2, refreshes);
    }

    [TestMethod]
    public void ARequestAfterAPauseIsRefreshedWithoutWaiting() {
        var refreshes = 0;
        using var limiter = new RefreshRateLimiter(() => refreshes++, Interval, Dispatcher.CurrentDispatcher);

        limiter.Request();
        RunQueued();
        RunDispatcher(Interval + Interval);
        limiter.Request();
        RunQueued();

        Assert.AreEqual(2, refreshes);
    }

    [TestMethod]
    public void NothingIsRefreshedAfterDispose() {
        var refreshes = 0;
        var limiter = new RefreshRateLimiter(() => refreshes++, Interval, Dispatcher.CurrentDispatcher);

        limiter.Request();
        limiter.Dispose();
        RunQueued();
        limiter.Request();
        RunQueued();

        Assert.AreEqual(0, refreshes);
    }

    [TestMethod]
    public void RequestNowRefreshesWithoutWaitingForTheInterval() {
        var refreshes = 0;
        using var limiter = new RefreshRateLimiter(() => refreshes++, Interval, Dispatcher.CurrentDispatcher);

        limiter.Request();
        RunQueued();
        limiter.Request();
        limiter.RequestNow();
        RunQueued();

        Assert.AreEqual(2, refreshes, "the click is refreshed at once and takes the waiting request with it");

        RunDispatcher(Interval + Interval);

        Assert.AreEqual(2, refreshes);
    }
}
