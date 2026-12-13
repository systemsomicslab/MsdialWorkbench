using System;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Utility;

/// <summary>
/// How far an <see cref="OrderedPrefetcher{T}"/> may load ahead of the item in hand, and the memory it may use doing so.
/// </summary>
public sealed class PrefetchSettings
{
    /// <summary>No prefetch: every item is loaded when it is taken.</summary>
    public static PrefetchSettings Off { get; } = new PrefetchSettings(0, null, false);

    /// <summary>A started load ahead must fit, with the loads already ahead, in this share of the available memory.</summary>
    public const double MemoryShare = 0.5;

    /// <summary>The depth when the host cannot tell how much memory is available (no query, or the query failed).</summary>
    public const int DepthWithoutMemoryQuery = 1;

    /// <summary>
    /// An interactive host (the GUI) keeps at most <see cref="InteractiveDepthWithoutHeadroom"/> load ahead unless this
    /// many times the first item's estimated size is available when the first item has been loaded.
    /// </summary>
    public const int InteractiveHeadroom = 3;

    /// <summary>The interactive host's depth without the headroom of <see cref="InteractiveHeadroom"/>.</summary>
    public const int InteractiveDepthWithoutHeadroom = 1;

    /// <param name="depth">The most loads kept ahead of the item in hand; 0 or less turns the prefetch off.</param>
    /// <param name="availableBytes">
    /// The host's query of the available physical memory in bytes, or null when the host has none (then the depth is
    /// at most <see cref="DepthWithoutMemoryQuery"/>). A query that returns null or throws counts as no answer.
    /// </param>
    /// <param name="interactiveHost">Whether the rule of <see cref="InteractiveHeadroom"/> applies.</param>
    public PrefetchSettings(int depth, Func<long?>? availableBytes, bool interactiveHost) {
        Depth = Math.Max(0, depth);
        AvailableBytes = availableBytes;
        InteractiveHost = interactiveHost;
    }

    /// <summary>The most loads kept ahead of the item in hand.</summary>
    public int Depth { get; }

    /// <summary>The host's query of the available physical memory in bytes; null when the host has none.</summary>
    public Func<long?>? AvailableBytes { get; }

    /// <summary>Whether the host is interactive (the GUI), which keeps the depth at 1 without ample memory.</summary>
    public bool InteractiveHost { get; }

    /// <summary>The depth allowed for <paramref name="itemCount"/> items before any is loaded: never more than the items after the first.</summary>
    public int DepthFor(int itemCount) {
        var depth = Math.Min(Depth, Math.Max(0, itemCount - 1));
        return AvailableBytes is null ? Math.Min(depth, DepthWithoutMemoryQuery) : depth;
    }
}

/// <summary>
/// Loads the items of a sequence on background threads ahead of one consumer that takes them in order, and hands each
/// result to the consumer only when it takes that item, in the order of the sequence.
/// </summary>
/// <remarks>
/// <para>
/// Bounds. Nothing is loaded ahead until the first item has been loaded: its estimated size is what the memory rule
/// needs. After that at most <see cref="PrefetchSettings.Depth"/> loads are kept ahead of the item in hand (the one
/// being taken or last taken), and a load ahead is started only if, with the loads already ahead, it fits in
/// <see cref="PrefetchSettings.MemoryShare"/> of the available memory at the largest size estimated so far. A host
/// without a memory query gets a depth of at most <see cref="PrefetchSettings.DepthWithoutMemoryQuery"/>, and an
/// interactive host at most <see cref="PrefetchSettings.InteractiveDepthWithoutHeadroom"/> unless
/// <see cref="PrefetchSettings.InteractiveHeadroom"/> times the first item's size was available after it was loaded.
/// Loads are started only by the consumer's thread, in index order, each on its own long-running thread.
/// </para>
/// <para>
/// Failures. A load that throws is rethrown by <see cref="Take"/> for that item, with its own type and stack (not
/// wrapped in an <see cref="AggregateException"/>), when the consumer reaches it, so items before it are handed out
/// first. A load that returns null is handed out as null: the consumer fails, or not, exactly as it would have on a
/// load of its own. Either way no load is started beyond the failed item; an item the consumer still takes after it
/// is loaded on demand.
/// </para>
/// <para>
/// <see cref="Dispose"/> cancels the token given to the loads that are still running or queued (a queued load is not
/// started, and a load that observes the token may stop early), then waits for every one of them, so none is still
/// running when the consumer goes on to clean up. Their results and exceptions are dropped.
/// </para>
/// </remarks>
public sealed class OrderedPrefetcher<T> : IDisposable where T : class
{
    private readonly Func<int, CancellationToken, T?> _load;
    private readonly Func<T, long> _estimateBytes;
    private readonly PrefetchSettings _settings;
    private readonly Task<T?>?[] _loads;
    private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();
    private int _next;
    private int _depth;
    private bool _sized;
    private long _largestBytes;
    private int _failedAt = int.MaxValue;
    private bool _disposed;

    /// <param name="count">The number of items, indexed from 0.</param>
    /// <param name="load">Loads one item on a background thread; it may observe the token, which is cancelled by <see cref="Dispose"/>.</param>
    /// <param name="estimateBytes">The estimated memory one loaded item holds, from its content (not from collector counters).</param>
    /// <param name="settings">The depth and the memory rule.</param>
    public OrderedPrefetcher(int count, Func<int, CancellationToken, T?> load, Func<T, long> estimateBytes, PrefetchSettings settings) {
        if (count < 0) {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
        _load = load ?? throw new ArgumentNullException(nameof(load));
        _estimateBytes = estimateBytes ?? throw new ArgumentNullException(nameof(estimateBytes));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _loads = new Task<T?>?[count];
    }

    /// <summary>The number of items.</summary>
    public int Count => _loads.Length;

    /// <summary>
    /// The number of loads started for items after the item in hand and not yet taken: the effective depth. Read it
    /// after <see cref="Take"/> to learn how many items were loading or loaded ahead while the consumer works on that item.
    /// </summary>
    public int Ahead {
        get {
            var ahead = 0;
            for (var i = _next; i < _loads.Length; i++) {
                if (_loads[i] is not null) {
                    ahead++;
                }
            }
            return ahead;
        }
    }

    /// <summary>
    /// The depth the bounds allow now: 0 until the first item has been loaded, then the settings' depth with the
    /// rules for a host without a memory query and for an interactive host applied.
    /// </summary>
    public int AllowedDepth => _depth;

    /// <summary>
    /// Takes item <paramref name="index"/>: starts its load if it was not started, waits for it, and returns its result,
    /// or rethrows the load's exception. Indexes must increase from one call to the next; an item skipped over is not
    /// handed out (its load, if started, is waited for and dropped).
    /// </summary>
    public T? Take(int index) {
        if (_disposed) {
            throw new ObjectDisposedException(nameof(OrderedPrefetcher<T>));
        }
        if (index < _next || index >= _loads.Length) {
            throw new ArgumentOutOfRangeException(nameof(index), "Items are taken in increasing order, each at most once.");
        }
        while (_next < index) {
            Drop(_next);
            _next++;
        }

        var load = _loads[index] ?? Start(index);
        TopUp(index);
        T? result;
        try {
            result = load.GetAwaiter().GetResult();
        }
        finally {
            _loads[index] = null;
            _next = index + 1;
        }
        if (result is null) {
            MarkFailed(index);
        }
        else {
            Record(_estimateBytes(result));
        }
        TopUp(index);
        return result;
    }

    /// <summary>Cancels the loads still running or queued and waits for every one of them.</summary>
    public void Dispose() {
        if (_disposed) {
            return;
        }
        _disposed = true;
        _cancellation.Cancel();
        for (var i = 0; i < _loads.Length; i++) {
            Drop(i);
        }
        _cancellation.Dispose();
    }

    private Task<T?> Start(int index) {
        var token = _cancellation.Token;
        var task = Task.Factory.StartNew(() => {
            token.ThrowIfCancellationRequested();
            try {
                var result = _load(index, token);
                if (result is null) {
                    MarkFailed(index);
                }
                return result;
            }
            catch {
                MarkFailed(index);
                throw;
            }
        }, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        _loads[index] = task;
        return task;
    }

    private void TopUp(int inHand) {
        if (!_sized || _cancellation.IsCancellationRequested) {
            return;
        }
        var ahead = 0;
        for (var i = inHand + 1; i < _loads.Length; i++) {
            if (_loads[i] is not null) {
                ahead++;
            }
        }
        var last = Math.Min(_loads.Length - 1, inHand + _depth);
        for (var i = inHand + 1; i <= last; i++) {
            if (_loads[i] is not null) {
                continue;
            }
            if (i > Volatile.Read(ref _failedAt) || !MemoryAllows(ahead + 1)) {
                return;
            }
            Start(i);
            ahead++;
        }
    }

    private bool MemoryAllows(int loadsAhead) {
        var available = QueryAvailable();
        if (available is null) {
            return loadsAhead <= PrefetchSettings.DepthWithoutMemoryQuery;
        }
        return loadsAhead * (double)_largestBytes <= PrefetchSettings.MemoryShare * available.Value;
    }

    private void Record(long bytes) {
        bytes = Math.Max(0, bytes);
        if (_sized) {
            _largestBytes = Math.Max(_largestBytes, bytes);
            return;
        }
        _sized = true;
        _largestBytes = bytes;
        var depth = _settings.DepthFor(_loads.Length);
        var available = QueryAvailable();
        if (available is null) {
            depth = Math.Min(depth, PrefetchSettings.DepthWithoutMemoryQuery);
        }
        if (_settings.InteractiveHost && (available is null || available.Value < PrefetchSettings.InteractiveHeadroom * (double)bytes)) {
            depth = Math.Min(depth, PrefetchSettings.InteractiveDepthWithoutHeadroom);
        }
        _depth = depth;
    }

    private long? QueryAvailable() {
        try {
            return _settings.AvailableBytes?.Invoke();
        }
        catch (Exception) {
            return null;
        }
    }

    private void MarkFailed(int index) {
        var current = Volatile.Read(ref _failedAt);
        while (index < current) {
            var seen = Interlocked.CompareExchange(ref _failedAt, index, current);
            if (seen == current) {
                return;
            }
            current = seen;
        }
    }

    private void Drop(int index) {
        var load = _loads[index];
        if (load is null) {
            return;
        }
        _loads[index] = null;
        try {
            load.Wait();
        }
        catch (Exception) {
            // A load that was never handed out: its result and its failure are not the consumer's.
        }
    }
}
