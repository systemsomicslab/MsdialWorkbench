using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;

namespace CompMs.MsdialCore.Algorithm.Alignment
{
    /// <summary>
    /// The candidates of the link scans of <see cref="AlignmentRefiner"/>: the positions of the spots of one list
    /// whose aligned peak in a given analysis file has a given <see cref="AlignmentChromPeakFeature.PeakID"/>, in
    /// ascending list position. It replaces the scan of the whole list for each link, and nothing else.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Every position with the key is returned, in list order, not just the first: the scans skip some matches
    /// (<c>continue</c>) and stop at the first one they accept (<c>break</c>), and both stay with the caller.</item>
    /// <item>A file is indexed when it is first asked for, so only the files the scans actually use cost memory. The
    /// index of a file is a head array of size maxPeakID + 1 and a next array of size spots, both of int: about
    /// (spots + peaks of the file) x 4 bytes, so files x (spots + peaks) x 4 bytes at worst. It lives as long as this
    /// object, which a scan creates and drops (one per pass).</item>
    /// <item>The positions are those of the list when the file is indexed, and the PeakIDs those read then. The list
    /// must not be reordered (sorted, reversed, added to) and no PeakID changed while this object is used: a pass that
    /// re-sorts the list needs a new index. The link scans write only links, IsLinked and adduct types.</item>
    /// <item>Keys the index does not hold give exactly the old result by the old linear scan in list order, which
    /// evaluates <c>spots[p].AlignedPeakProperties[fileId].PeakID == peakId</c> lazily: negative keys (-1 and -2 mark
    /// cells without a detected peak, and the old scan matches them), keys above the largest indexed PeakID, and every
    /// key of a file that cannot be indexed (a spot without that file's cell: the old scan throws its exception at
    /// the same point).</item>
    /// </list>
    /// </remarks>
    internal sealed class AlignedPeakIdIndex
    {
        private readonly List<AlignmentSpotProperty> _spots;
        private readonly Dictionary<int, FileIndex?> _files = new Dictionary<int, FileIndex?>();

        /// <param name="spots">The list the scan enumerates. Nothing is read until <see cref="Find"/> is called (a null
        /// list fails in the scan itself, as before).</param>
        public AlignedPeakIdIndex(List<AlignmentSpotProperty> spots) {
            _spots = spots;
        }

        /// <summary>The number of files indexed so far (for tests).</summary>
        internal int IndexedFileCount {
            get {
                var count = 0;
                foreach (var index in _files.Values) {
                    if (index != null) count++;
                }
                return count;
            }
        }

        /// <summary>The number of files asked for so far, indexed or not (for tests).</summary>
        internal int RequestedFileCount => _files.Count;

        /// <summary>
        /// Every position p, ascending, at which <c>spots[p].AlignedPeakProperties[fileId].PeakID == peakId</c>.
        /// </summary>
        public Positions Find(int fileId, int peakId) {
            if (!_files.TryGetValue(fileId, out var index)) {
                index = FileIndex.TryBuild(_spots, fileId);
                _files.Add(fileId, index);
            }
            if (index != null && peakId >= 0 && peakId < index.Head.Length) {
                return new Positions(index.Head[peakId], index.Next);
            }
            return new Positions(_spots, fileId, peakId);
        }

        /// <summary>
        /// The positions of one key: a chain through the index, or the old linear scan. Enumerate it with foreach.
        /// </summary>
        public struct Positions
        {
            private readonly int[]? _next;
            private readonly int _first;
            private readonly List<AlignmentSpotProperty>? _spots;
            private readonly int _fileId;
            private readonly int _peakId;
            private bool _started;

            internal Positions(int first, int[] next) {
                _first = first;
                _next = next;
                _spots = null;
                _fileId = 0;
                _peakId = 0;
                _started = false;
                Current = -1;
            }

            internal Positions(List<AlignmentSpotProperty> spots, int fileId, int peakId) {
                _first = -1;
                _next = null;
                _spots = spots;
                _fileId = fileId;
                _peakId = peakId;
                _started = false;
                Current = -1;
            }

            /// <summary>True when the positions come from the linear scan (for tests).</summary>
            internal bool IsLinearScan => _spots != null;

            public int Current { get; private set; }

            public Positions GetEnumerator() => this;

            public bool MoveNext() {
                if (_spots != null) {
                    // The old scan: the same expression, position by position, evaluated only when asked for.
                    for (var p = Current + 1; p < _spots.Count; p++) {
                        if (_spots[p].AlignedPeakProperties[_fileId].PeakID == _peakId) {
                            Current = p;
                            return true;
                        }
                    }
                    Current = _spots.Count;
                    return false;
                }
                var next = _started ? (Current >= 0 ? _next![Current] : -1) : _first;
                _started = true;
                Current = next;
                return next >= 0;
            }
        }

        private sealed class FileIndex
        {
            private FileIndex(int[] head, int[] next) {
                Head = head;
                Next = next;
            }

            /// <summary>Head[k]: the lowest position whose PeakID is k, or -1.</summary>
            public int[] Head { get; }

            /// <summary>Next[p]: the next higher position with the PeakID of position p, or -1.</summary>
            public int[] Next { get; }

            /// <summary>
            /// The index of one file, or null when some spot has no cell for it (or reading the cells fails for any
            /// other reason); then every key of that file is found by the old linear scan, which fails where it
            /// failed before.
            /// </summary>
            public static FileIndex? TryBuild(List<AlignmentSpotProperty> spots, int fileId) {
                try {
                    var count = spots.Count;
                    var keys = new int[count];
                    var max = -1;
                    for (var p = 0; p < count; p++) {
                        var cells = spots[p].AlignedPeakProperties;
                        if (cells is null || fileId < 0 || fileId >= cells.Count) return null;
                        var cell = cells[fileId];
                        if (cell is null) return null;
                        var key = cell.PeakID;
                        keys[p] = key;
                        if (key > max) max = key;
                    }
                    // PeakIDs are sequential per file, so max is about the file's peak count. A larger key is left out
                    // of the head array (bounded by the list size) and found by the linear scan.
                    var size = (int)Math.Min((long)max + 1, Math.Max(4L * count, 1L << 20));
                    var head = new int[size];
                    for (var k = 0; k < size; k++) {
                        head[k] = -1;
                    }
                    // Filled from the last position to the first, so each chain runs in ascending position. The keys
                    // array becomes the next array: keys[p] is read before next[p] is written.
                    var next = keys;
                    for (var p = count - 1; p >= 0; p--) {
                        var key = keys[p];
                        if (key >= 0 && key < size) {
                            next[p] = head[key];
                            head[key] = p;
                        }
                        else {
                            next[p] = -1;
                        }
                    }
                    return new FileIndex(head, next);
                }
                catch (Exception) {
                    return null;
                }
            }
        }
    }
}
