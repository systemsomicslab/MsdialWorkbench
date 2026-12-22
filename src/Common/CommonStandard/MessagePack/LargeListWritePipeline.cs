using MessagePack;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.Common.MessagePack {
    /// <summary>
    /// Writes several lists, one after another, each with exactly the bytes and the stream calls of
    /// <see cref="LargeListMessagePack.Serialize{T}(Stream, IReadOnlyList{T}, IFormatterResolver)"/>, while one
    /// background thread serializes and LZ4-compresses the chunks ahead of the writing thread.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The calling thread does every write, in the order the serial method makes them; only the serialization and the
    /// compression move. When the stream does work of its own on each write (a zip entry deflates), that work runs on
    /// the calling thread while the next chunks are prepared, and the next list's first chunk can be ready when its
    /// stream is opened.
    /// </para>
    /// <para>
    /// Memory: the chunks handed over and not yet written (compressed) are held to <c>queueBytes</c>; a single chunk
    /// larger than that is still handed over alone. The background thread holds one more chunk while it waits, and the
    /// one chunk buffer of the serial method (reused for every list). <see cref="LargeListMessagePack.OffsetCutoff"/>
    /// is read once, when the pipeline is made.
    /// </para>
    /// <para>
    /// Errors: an exception thrown while serializing or compressing surfaces, with its original type and stack, from
    /// the <see cref="WriteNext"/> that reaches it, after the chunks made before it have been written, so the stream
    /// holds what the serial method leaves. When a write fails, or the pipeline is disposed before every list is
    /// written, the background thread stops at its next item or hand-over, and <see cref="Dispose"/> returns only after
    /// it has ended.
    /// </para>
    /// </remarks>
    public sealed class LargeListWritePipeline<T> : IDisposable {
        private readonly object _gate = new object();
        // A null entry ends a list.
        private readonly Queue<LargeListChunk?> _queue = new Queue<LargeListChunk?>();
        private readonly long _queueBytes;
        private readonly int _count;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly Task _producer;
        // Handed over and not yet written: queued, or being written.
        private long _pendingBytes;
        private bool _produced;
        private ExceptionDispatchInfo? _error;
        private int _started;
        private bool _disposed;
        // For the stage timing: one per list, or null.
        private readonly LargeListSerializeTimes?[] _times;

        /// <param name="lists">The lists, in the order <see cref="WriteNext"/> writes them; a null list is written as nil.</param>
        /// <param name="resolver">The resolver <see cref="LargeListMessagePack.Serialize{T}(Stream, IReadOnlyList{T}, IFormatterResolver)"/> would be given.</param>
        /// <param name="queueBytes">The most compressed bytes handed over and not yet written.</param>
        public LargeListWritePipeline(IEnumerable<IReadOnlyList<T>?> lists, IFormatterResolver resolver, long queueBytes) : this(lists, resolver, queueBytes, null) {
        }

        /// <param name="times">For the stage timing: one timing record per list (or null), filled by both threads.</param>
        public LargeListWritePipeline(IEnumerable<IReadOnlyList<T>?> lists, IFormatterResolver resolver, long queueBytes, IReadOnlyList<LargeListSerializeTimes?>? times) {
            if (lists is null) {
                throw new ArgumentNullException(nameof(lists));
            }
            if (resolver is null) {
                throw new ArgumentNullException(nameof(resolver));
            }
            if (queueBytes <= 0) {
                throw new ArgumentOutOfRangeException(nameof(queueBytes), queueBytes, "The queue must hold at least one byte.");
            }
            var snapshot = lists.ToArray();
            _count = snapshot.Length;
            _times = new LargeListSerializeTimes?[_count];
            for (var i = 0; i < _count && times is not null && i < times.Count; i++) {
                _times[i] = times[i];
            }
            var timesSnapshot = _times;
            _queueBytes = queueBytes;
            var offsetCutoff = LargeListMessagePack.OffsetCutoff;
            var token = _stop.Token;
            _producer = Task.Factory.StartNew(() => Produce(snapshot, timesSnapshot, resolver, offsetCutoff, token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        /// <summary>The number of lists.</summary>
        public int Count => _count;

        /// <summary>Writes the next list to <paramref name="stream"/>, as the serial method would.</summary>
        public void WriteNext(Stream stream) {
            if (_disposed) {
                throw new ObjectDisposedException(nameof(LargeListWritePipeline<T>));
            }
            if (stream is null) {
                throw new ArgumentNullException(nameof(stream));
            }
            if (_started >= _count) {
                throw new InvalidOperationException("Every list has been written.");
            }
            var times = _times[_started];
            _started++;
            while (true) {
                LargeListChunk? chunk;
                var waitStart = times is null ? 0L : System.Diagnostics.Stopwatch.GetTimestamp();
                lock (_gate) {
                    while (_queue.Count == 0 && !_produced) {
                        Monitor.Wait(_gate);
                    }
                    times?.AddWait(System.Diagnostics.Stopwatch.GetTimestamp() - waitStart);
                    if (_queue.Count == 0) {
                        _error?.Throw();
                        throw new InvalidOperationException("The list ended before it was written.");
                    }
                    chunk = _queue.Dequeue();
                }
                if (chunk is null) {
                    return;
                }
                var writeStart = times is null ? 0L : System.Diagnostics.Stopwatch.GetTimestamp();
                try {
                    chunk.WriteTo(stream);
                    times?.AddWrite(System.Diagnostics.Stopwatch.GetTimestamp() - writeStart);
                }
                finally {
                    lock (_gate) {
                        _pendingBytes -= chunk.Length;
                        Monitor.PulseAll(_gate);
                    }
                }
            }
        }

        private void Produce(IReadOnlyList<T>?[] lists, LargeListSerializeTimes?[] times, IFormatterResolver resolver, int offsetCutoff, CancellationToken token) {
            ExceptionDispatchInfo? error = null;
            try {
                var buffer = new LargeListMessagePack.GrowableBuffer();
                for (var k = 0; k < lists.Length; k++) {
                    foreach (var chunk in LargeListMessagePack.SerializeChunks(lists[k], resolver, buffer, offsetCutoff, token, times[k])) {
                        Add(chunk, token);
                    }
                    Add(null, token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) {
                // Stopped by Dispose: nothing is waiting for the rest.
            }
            catch (Exception ex) {
                error = ExceptionDispatchInfo.Capture(ex);
            }
            finally {
                lock (_gate) {
                    _error = error;
                    _produced = true;
                    Monitor.PulseAll(_gate);
                }
            }
        }

        private void Add(LargeListChunk? chunk, CancellationToken token) {
            var length = chunk?.Length ?? 0;
            lock (_gate) {
                while (!token.IsCancellationRequested && _pendingBytes > 0 && _pendingBytes + length > _queueBytes) {
                    Monitor.Wait(_gate);
                }
                token.ThrowIfCancellationRequested();
                _queue.Enqueue(chunk);
                _pendingBytes += length;
                Monitor.PulseAll(_gate);
            }
        }

        /// <summary>Stops the background thread if it is still working, and returns when it has ended.</summary>
        public void Dispose() {
            if (_disposed) {
                return;
            }
            _disposed = true;
            lock (_gate) {
                _stop.Cancel();
                Monitor.PulseAll(_gate);
            }
            // Produce catches every exception, so the task never faults.
            _producer.Wait();
            _stop.Dispose();
            lock (_gate) {
                _queue.Clear();
                _pendingBytes = 0;
            }
        }
    }
}
