using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Utility.Tests;

/// <summary>
/// The prefetcher behind the alignment's raw-spectra prefetch, with fake loads: items come out in order whatever order
/// the loads finish in, no more than the depth is loaded ahead and nothing before the first item is loaded, the memory
/// rules hold, a failure surfaces at its own item with its own type, and disposing cancels and waits for what runs.
/// </summary>
[TestClass()]
public class OrderedPrefetcherTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [TestMethod()]
    public void ItemsAreHandedOutInOrderWhateverOrderTheLoadsFinishIn() {
        const int count = 8;
        // Later items load faster, so they finish before the earlier ones they were started after.
        using var prefetcher = new OrderedPrefetcher<string>(count, (i, _) => {
            Thread.Sleep((count - i) * 15);
            return "item " + i;
        }, _ => 1, new PrefetchSettings(4, () => long.MaxValue, false));

        var taken = Enumerable.Range(0, count).Select(i => prefetcher.Take(i)).ToList();

        CollectionAssert.AreEqual(Enumerable.Range(0, count).Select(i => "item " + i).ToList(), taken);
    }

    [TestMethod()]
    public void NothingIsLoadedAheadUntilTheFirstItemHasBeenLoaded() {
        var loads = new Loads(6);
        using var prefetcher = new OrderedPrefetcher<string>(6, loads.Load, _ => 1, new PrefetchSettings(3, () => long.MaxValue, false));
        loads.Hold(0);

        var first = Task.Run(() => prefetcher.Take(0));
        Assert.IsTrue(loads.WaitStarted(0, Patience));
        Thread.Sleep(200);
        CollectionAssert.AreEqual(new[] { 0 }, loads.Started(), "Only the first item loads until it is loaded.");

        loads.Release(0);
        Assert.AreEqual("item 0", first.Result);
        Assert.AreEqual(3, prefetcher.Ahead, "Once the first item is loaded, the depth is filled.");
        Assert.AreEqual(3, prefetcher.AllowedDepth);
    }

    [TestMethod()]
    public void NoMoreThanTheDepthIsLoadedAheadOfTheItemInHand() {
        const int count = 12, depth = 2;
        var inHand = -1;
        var violations = new ConcurrentBag<string>();
        var running = 0;
        var mostRunning = 0;
        using var prefetcher = new OrderedPrefetcher<string>(count, (i, _) => {
            // The item in hand only moves forward, so a load started within the bound is still within it when it runs.
            if (i > Volatile.Read(ref inHand) + depth) {
                violations.Add($"item {i} loaded while item {Volatile.Read(ref inHand)} was in hand");
            }
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref mostRunning, now);
            Thread.Sleep(20);
            Interlocked.Decrement(ref running);
            return "item " + i;
        }, _ => 1, new PrefetchSettings(depth, () => long.MaxValue, false));

        for (var i = 0; i < count; i++) {
            Volatile.Write(ref inHand, i);
            Assert.AreEqual("item " + i, prefetcher.Take(i));
            Assert.IsTrue(prefetcher.Ahead <= depth, $"{prefetcher.Ahead} loads ahead of item {i}.");
            Assert.AreEqual(Math.Min(depth, count - 1 - i), prefetcher.Ahead, "The depth is kept full while items remain.");
            Thread.Sleep(30); // the consumer's work on the item
        }

        Assert.AreEqual(0, violations.Count, string.Join("; ", violations));
        Assert.IsTrue(mostRunning <= depth + 1, $"{mostRunning} loads ran at once; at most the item in hand and {depth} ahead may.");
    }

    [TestMethod()]
    public void ALoadAheadStartsOnlyIfItFitsInHalfTheAvailableMemory() {
        long available = 250;
        using var prefetcher = new OrderedPrefetcher<string>(10, (i, _) => "item " + i, _ => 100, new PrefetchSettings(5, () => Interlocked.Read(ref available), false));

        prefetcher.Take(0);
        Assert.AreEqual(1, prefetcher.Ahead, "1 x 100 fits in 125 bytes, 2 x 100 does not.");

        Interlocked.Exchange(ref available, 1000);
        prefetcher.Take(1);
        Assert.AreEqual(5, prefetcher.Ahead, "With 500 bytes, all five fit.");

        Interlocked.Exchange(ref available, 0);
        prefetcher.Take(2);
        Assert.AreEqual(4, prefetcher.Ahead, "Loads already started are kept, but none is started without memory.");
    }

    [TestMethod()]
    public void TheMemoryRuleUsesTheLargestItemLoadedSoFar() {
        var sizes = new long[] { 100, 400, 100, 100, 100, 100, 100, 100 };
        using var prefetcher = new OrderedPrefetcher<string>(sizes.Length, (i, _) => i.ToString(), item => sizes[int.Parse(item)], new PrefetchSettings(2, () => 1000, false));

        prefetcher.Take(0);
        Assert.AreEqual(2, prefetcher.Ahead, "At 100 bytes an item, two fit in 500.");
        prefetcher.Take(1);
        Assert.AreEqual(2, prefetcher.Ahead, "Item 3 was started before item 1's 400 bytes were known.");
        prefetcher.Take(2);
        // Item 2 is 100 bytes, but the rule uses the largest so far: two loads of 400 bytes do not fit in 500.
        Assert.AreEqual(1, prefetcher.Ahead);
    }

    [TestMethod()]
    public void AHostWithoutAMemoryQueryKeepsAtMostOneLoadAhead() {
        foreach (var query in new Func<long?>?[] { null, () => null, () => throw new InvalidOperationException("no query") }) {
            using var prefetcher = new OrderedPrefetcher<string>(6, (i, _) => "item " + i, _ => 1, new PrefetchSettings(4, query, false));

            for (var i = 0; i < 4; i++) {
                prefetcher.Take(i);
                Assert.AreEqual(1, prefetcher.Ahead);
            }
            Assert.AreEqual(1, prefetcher.AllowedDepth);
        }
    }

    [TestMethod()]
    public void AnInteractiveHostKeepsOneLoadAheadWithoutThreeTimesTheFirstItemFree() {
        long available = 290; // under 3 x 100 when the first item is loaded
        using var gui = new OrderedPrefetcher<string>(8, (i, _) => "item " + i, _ => 100, new PrefetchSettings(4, () => Interlocked.Read(ref available), interactiveHost: true));
        gui.Take(0);
        Interlocked.Exchange(ref available, 1_000_000);
        gui.Take(1);
        gui.Take(2);
        Assert.AreEqual(1, gui.AllowedDepth, "The interactive cap is set by the memory free when the first item was loaded.");
        Assert.AreEqual(1, gui.Ahead);

        available = 290;
        using var console = new OrderedPrefetcher<string>(8, (i, _) => "item " + i, _ => 100, new PrefetchSettings(4, () => Interlocked.Read(ref available), interactiveHost: false));
        console.Take(0);
        Interlocked.Exchange(ref available, 1_000_000);
        console.Take(1);
        Assert.AreEqual(4, console.AllowedDepth);
        Assert.AreEqual(4, console.Ahead);

        available = 300; // exactly 3 x 100
        using var ample = new OrderedPrefetcher<string>(8, (i, _) => "item " + i, _ => 100, new PrefetchSettings(4, () => Interlocked.Read(ref available), interactiveHost: true));
        ample.Take(0);
        Assert.AreEqual(4, ample.AllowedDepth);
    }

    [TestMethod()]
    public void ALoadThatThrowsIsRethrownWithItsOwnTypeWhenItsItemIsTaken() {
        using var prefetcher = new OrderedPrefetcher<string>(6, (i, _) => i == 3 ? throw new LoadFailedException(i) : "item " + i, _ => 1, new PrefetchSettings(4, () => long.MaxValue, false));

        Assert.AreEqual("item 0", prefetcher.Take(0));
        Assert.AreEqual("item 1", prefetcher.Take(1));
        Assert.AreEqual("item 2", prefetcher.Take(2));
        var thrown = Assert.ThrowsException<LoadFailedException>(() => prefetcher.Take(3));
        Assert.AreEqual(3, thrown.Index);
        StringAssert.Contains(thrown.StackTrace, nameof(ALoadThatThrowsIsRethrownWithItsOwnTypeWhenItsItemIsTaken), "The load's own stack is kept.");
    }

    [TestMethod()]
    public void AnAggregateExceptionFromALoadIsRethrownAsItself() {
        // The GUI's provider wraps a failed decode in an AggregateException (Task.Result); it must reach the consumer as it would have without the prefetch.
        using var prefetcher = new OrderedPrefetcher<string>(3, (i, _) => i == 1 ? throw new AggregateException(new System.IO.FileLoadException("failed")) : "item " + i, _ => 1, new PrefetchSettings(2, () => long.MaxValue, false));

        prefetcher.Take(0);
        var thrown = Assert.ThrowsException<AggregateException>(() => prefetcher.Take(1));
        Assert.IsInstanceOfType(thrown.InnerException, typeof(System.IO.FileLoadException));
        Assert.AreEqual(1, thrown.InnerExceptions.Count);
    }

    [TestMethod()]
    public void ANullLoadIsHandedOutAndNothingIsLoadedAheadBeyondIt() {
        var loads = new Loads(8) { NullAt = 2 };
        using var thirdStarted = new ManualResetEventSlim();
        using var prefetcher = new OrderedPrefetcher<string>(8, (i, token) => {
            if (i == 2) {
                thirdStarted.Wait(Patience); // the null must come after item 3 was started, not race its start
            }
            if (i == 3) {
                thirdStarted.Set();
            }
            return loads.Load(i, token);
        }, _ => 1, new PrefetchSettings(3, () => long.MaxValue, false));

        prefetcher.Take(0);
        Assert.IsTrue(loads.WaitFinished(2, Patience));
        Thread.Sleep(200); // the load returns, and its null is noted, just after it signals
        prefetcher.Take(1);
        Assert.IsTrue(prefetcher.Ahead <= 2, "Item 4 is beyond the failed item 2 and is not started.");
        CollectionAssert.DoesNotContain(loads.Started(), 4);
        Assert.IsNull(prefetcher.Take(2));
        Assert.AreEqual(1, prefetcher.Ahead, "Only item 3, started before the failure was known, is ahead.");
        // An item the consumer still takes after the failure is loaded on demand.
        Assert.AreEqual("item 3", prefetcher.Take(3));
        Assert.AreEqual("item 4", prefetcher.Take(4));
        Assert.AreEqual(0, prefetcher.Ahead);
    }

    [TestMethod()]
    public void DisposeCancelsTheLoadsStillRunningAndWaitsForThem() {
        var finished = new ConcurrentBag<(int Index, bool SawCancellation)>();
        var started = 0;
        var prefetcher = new OrderedPrefetcher<string>(5, (i, token) => {
            Interlocked.Increment(ref started);
            if (i > 0) {
                // A load that would run for a long time unless it is cancelled.
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                Thread.Sleep(100); // and still takes a moment to stop
            }
            finished.Add((i, token.IsCancellationRequested));
            return "item " + i;
        }, _ => 1, new PrefetchSettings(3, () => long.MaxValue, false));

        Assert.AreEqual("item 0", prefetcher.Take(0));
        Assert.AreEqual(3, prefetcher.Ahead);
        // A load cancelled before its thread ran it never runs; wait until all three run, to see them cut short.
        Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref started) == 4, Patience));
        var stopwatch = Stopwatch.StartNew();
        prefetcher.Dispose();
        stopwatch.Stop();

        Assert.AreEqual(4, finished.Count, "Every load that was started has finished when Dispose returns.");
        Assert.IsTrue(finished.Where(f => f.Index > 0).All(f => f.SawCancellation));
        Assert.IsTrue(stopwatch.Elapsed < TimeSpan.FromSeconds(20), "The token cut the loads short.");
        Assert.ThrowsException<ObjectDisposedException>(() => prefetcher.Take(1));
    }

    [TestMethod()]
    public void WhenTheConsumerFailsTheLoadsAreFinishedBeforeItsCleanupRuns() {
        var running = 0;
        var runningAtCleanup = -1;
        try {
            using var prefetcher = new OrderedPrefetcher<string>(6, (i, token) => {
                Interlocked.Increment(ref running);
                try {
                    if (i > 0) {
                        token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                    }
                    return "item " + i;
                }
                finally {
                    Interlocked.Decrement(ref running);
                }
            }, _ => 1, new PrefetchSettings(3, () => long.MaxValue, false));
            try {
                prefetcher.Take(0);
                throw new InvalidOperationException("The consumer failed on item 0.");
            }
            finally {
                prefetcher.Dispose();
                runningAtCleanup = Volatile.Read(ref running);
            }
        }
        catch (InvalidOperationException) {
        }

        Assert.AreEqual(0, runningAtCleanup);
    }

    [TestMethod()]
    public void AnItemSkippedOverIsDroppedNotHandedOut() {
        using var prefetcher = new OrderedPrefetcher<string>(4, (i, _) => "item " + i, _ => 1, new PrefetchSettings(2, () => long.MaxValue, false));

        Assert.AreEqual("item 0", prefetcher.Take(0));
        Assert.AreEqual("item 2", prefetcher.Take(2));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => prefetcher.Take(1));
        Assert.AreEqual("item 3", prefetcher.Take(3));
    }

    [TestMethod()]
    public void DepthZeroLoadsEachItemOnlyWhenItIsTaken() {
        var loads = new Loads(4);
        using var prefetcher = new OrderedPrefetcher<string>(4, loads.Load, _ => 1, PrefetchSettings.Off);

        for (var i = 0; i < 4; i++) {
            Assert.AreEqual("item " + i, prefetcher.Take(i));
            Assert.AreEqual(0, prefetcher.Ahead);
            CollectionAssert.AreEqual(Enumerable.Range(0, i + 1).ToList(), loads.Started());
        }
    }

    [TestMethod()]
    public void SettingsDepthIsBoundedByTheItemsAfterTheFirstAndByTheMemoryQuery() {
        Assert.AreEqual(0, new PrefetchSettings(3, () => 1, false).DepthFor(1));
        Assert.AreEqual(2, new PrefetchSettings(3, () => 1, false).DepthFor(3));
        Assert.AreEqual(3, new PrefetchSettings(3, () => 1, false).DepthFor(10));
        Assert.AreEqual(1, new PrefetchSettings(3, null, false).DepthFor(10));
        Assert.AreEqual(0, new PrefetchSettings(-2, () => 1, false).DepthFor(10));
        Assert.AreEqual(0, PrefetchSettings.Off.DepthFor(10));
    }

    private static void InterlockedMax(ref int target, int value) {
        var current = Volatile.Read(ref target);
        while (value > current) {
            var seen = Interlocked.CompareExchange(ref target, value, current);
            if (seen == current) {
                return;
            }
            current = seen;
        }
    }

    private sealed class LoadFailedException : Exception
    {
        public LoadFailedException(int index) : base($"Item {index} could not be loaded.") {
            Index = index;
        }

        public int Index { get; }
    }

    /// <summary>Fake loads that record which items were started and finished, can be held at a gate, and can return null.</summary>
    private sealed class Loads
    {
        private readonly ManualResetEventSlim[] _gates;
        private readonly ManualResetEventSlim[] _started;
        private readonly ManualResetEventSlim[] _finished;
        private readonly List<int> _order = new List<int>();

        public Loads(int count) {
            _gates = Enumerable.Range(0, count).Select(_ => new ManualResetEventSlim(true)).ToArray();
            _started = Enumerable.Range(0, count).Select(_ => new ManualResetEventSlim(false)).ToArray();
            _finished = Enumerable.Range(0, count).Select(_ => new ManualResetEventSlim(false)).ToArray();
        }

        public int? NullAt { get; set; }

        public string? Load(int index, CancellationToken token) {
            lock (_order) {
                _order.Add(index);
            }
            _started[index].Set();
            _gates[index].Wait(token);
            _finished[index].Set();
            return index == NullAt ? null : "item " + index;
        }

        public void Hold(int index) => _gates[index].Reset();
        public void Release(int index) => _gates[index].Set();
        public bool WaitStarted(int index, TimeSpan timeout) => _started[index].Wait(timeout);
        public bool WaitFinished(int index, TimeSpan timeout) => _finished[index].Wait(timeout);

        public List<int> Started() {
            lock (_order) {
                return _order.OrderBy(i => i).ToList();
            }
        }
    }
}
