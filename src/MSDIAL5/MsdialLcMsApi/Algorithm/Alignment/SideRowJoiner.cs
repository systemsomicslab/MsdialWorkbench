using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment;

/// <summary>
/// Joins the rows that <see cref="LcmsPeakJoiner"/> opened beside another row again, when they are not two ions.
/// </summary>
/// <remarks>
/// <para>
/// A file with two peaks close to each other can open a second row beside the first one. It holds a second ion when the
/// files show both peaks side by side. But one file with a split peak opens such a row too. Then the peaks of the other
/// files, which show one peak each, are divided over the two rows, because the retention time moves between the files.
/// </para>
/// <para>
/// So a side row stays only when at least two thirds of the files of the smaller row have a peak in both rows. It does
/// not stay either when it is so close to the other row that <see cref="LcmsAlignmentRefiner"/> would drop one of the
/// two with its peaks. The row with more peaks takes the peaks of the other one. Of two peaks of one file it keeps the
/// higher one. A row of isotopes and a row of monoisotopic ions are never joined.
/// </para>
/// <para>
/// Every join is between a side row and another row. A side row between two rows can take both of them, one after the
/// other. Rows with no side row beside them are left to <see cref="DividedRowJoiner"/>, when it is switched on.
/// </para>
/// </remarks>
public sealed class SideRowJoiner
{
    private const double MinimumShareOfFilesWithBoth = 2d / 3d;

    private readonly double _mzTolerance;
    private readonly double _rtTolerance;
    private readonly double _rtOfOneRow;
    private readonly Row?[] _rows;
    private readonly List<Row> _sideRows = [];

    /// <param name="masters">The peaks the rows were made from, in the order of their m/z. Row i belongs to master i.</param>
    /// <param name="sideMasters">Those that opened a row beside another one.</param>
    /// <param name="parameter">The tolerances of the alignment.</param>
    public SideRowJoiner(IReadOnlyList<ChromatogramPeakFeature> masters, ICollection<ChromatogramPeakFeature> sideMasters, AlignmentBaseParameter parameter) {
        _mzTolerance = parameter.Ms1AlignmentTolerance;
        _rtTolerance = parameter.RetentionTimeAlignmentTolerance;
        // As in LcmsAlignmentRefiner, which keeps one of two rows that are closer than this.
        _rtOfOneRow = Math.Min(_rtTolerance, 0.1) * 0.5;
        _rows = new Row?[masters.Count];
        for (var i = 0; i < masters.Count; i++) {
            if (sideMasters.Contains(masters[i])) {
                _sideRows.Add(_rows[i] ??= new Row(i));
                AddNeighbors(masters, i, -1);
                AddNeighbors(masters, i, 1);
            }
        }
    }

    // The peaks of a row lie within the tolerance of its master. So two rows whose centers agree within the tolerance have
    // masters that agree within three times the tolerance. The peaks of all other rows are not needed.
    private void AddNeighbors(IReadOnlyList<ChromatogramPeakFeature> masters, int side, int step) {
        for (var i = side + step; i >= 0 && i < masters.Count && Math.Abs(masters[i].PrecursorMz - masters[side].PrecursorMz) <= _mzTolerance * 3; i += step) {
            if (Math.Abs(masters[i].ChromXs.RT.Value - masters[side].ChromXs.RT.Value) <= _rtTolerance * 3) {
                _rows[i] ??= new Row(i);
            }
        }
    }

    /// <summary>False when no row was opened beside another one, so that there is nothing to do.</summary>
    public bool HasSideRows => _sideRows.Count > 0;

    /// <summary>Whether the peaks of row <paramref name="row"/> are needed.</summary>
    public bool IsNeeded(int row) => _rows[row] is not null;

    /// <summary>Tells which peak of a file is in a row.</summary>
    public void Add(int row, int file, double mz, double rt, double height, bool isIsotope) {
        _rows[row]?.Add(file, new Peak(mz, rt, height, isIsotope));
    }

    /// <summary>For every row the row that has its peaks in the end. A row that stays has its own number.</summary>
    public int[] Join() {
        var target = Enumerable.Range(0, _rows.Length).ToArray();
        var ordered = _rows.OfType<Row>().Where(row => row.Count > 0).OrderBy(row => row.Mz).ThenBy(row => row.Number).ToArray();
        for (var i = 0; i < ordered.Length; i++) {
            ordered[i].Place = i;
            ordered[i].FirstMz = ordered[i].Mz;
        }
        var sideRows = _sideRows.Where(row => row.Count > 0).OrderBy(row => row.Count).ThenBy(row => row.Number).ToArray();
        bool isJoined;
        do {
            isJoined = false;
            foreach (var side in sideRows) {
                if (side.Count > 0 && FindPartOfSameIon(side, ordered) is { } other) {
                    var (keep, give) = other.Count >= side.Count ? (other, side) : (side, other);
                    keep.Take(give);
                    target[give.Number] = keep.Number;
                    isJoined = true;
                }
            }
        } while (isJoined);

        for (var i = 0; i < target.Length; i++) {
            while (target[target[i]] != target[i]) {
                target[i] = target[target[i]];
            }
        }
        return target;
    }

    private Row? FindPartOfSameIon(Row side, Row[] ordered) {
        Row? best = null;
        (double Share, double Distance, int Number) bestKey = default;
        foreach (var other in Neighbors(side, ordered)) {
            if (other.Count == 0 || other.IsIsotope != side.IsIsotope || Math.Abs(side.Mz - other.Mz) > _mzTolerance) {
                continue;
            }
            var distance = Math.Abs(side.Rt - other.Rt);
            if (distance > _rtTolerance) {
                continue;
            }
            var share = (double)side.CountFilesWithBoth(other) / Math.Min(side.Count, other.Count);
            if (share >= MinimumShareOfFilesWithBoth && distance >= _rtOfOneRow) {
                continue;
            }
            var key = (share, distance, other.Number);
            if (best is null || key.CompareTo(bestKey) < 0) {
                (best, bestKey) = (other, key);
            }
        }
        return best;
    }

    // The rows are in the order of the m/z they had at first. It moves by less than the tolerance when rows are joined.
    private IEnumerable<Row> Neighbors(Row side, Row[] ordered) {
        for (var i = side.Place - 1; i >= 0 && side.FirstMz - ordered[i].FirstMz <= _mzTolerance * 2; i--) {
            yield return ordered[i];
        }
        for (var i = side.Place + 1; i < ordered.Length && ordered[i].FirstMz - side.FirstMz <= _mzTolerance * 2; i++) {
            yield return ordered[i];
        }
    }

    private readonly struct Peak
    {
        public Peak(double mz, double rt, double height, bool isIsotope) {
            Mz = mz;
            Rt = rt;
            Height = height;
            IsIsotope = isIsotope;
        }

        public double Mz { get; }
        public double Rt { get; }
        public double Height { get; }
        public bool IsIsotope { get; }
    }

    private sealed class Row
    {
        private readonly Dictionary<int, Peak> _peaks = new();
        private double? _mz, _rt;

        public Row(int number) {
            Number = number;
        }

        public int Number { get; }
        public int Place { get; set; }
        public int Count => _peaks.Count;
        /// <summary>The mean m/z of the peaks.</summary>
        public double Mz => _mz ??= _peaks.Values.Average(peak => peak.Mz);
        /// <summary>The mean retention time of the peaks.</summary>
        public double Rt => _rt ??= _peaks.Values.Average(peak => peak.Rt);
        /// <summary>True when most of the peaks are isotopes of another ion.</summary>
        public bool IsIsotope => _peaks.Values.Count(peak => peak.IsIsotope) * 2 > _peaks.Count;
        /// <summary>The mean m/z before any row was joined.</summary>
        public double FirstMz { get; set; }

        public void Add(int file, Peak peak) {
            _peaks[file] = peak;
        }

        public int CountFilesWithBoth(Row other) => _peaks.Keys.Count(other._peaks.ContainsKey);

        public void Take(Row other) {
            foreach (var pair in other._peaks) {
                if (!_peaks.TryGetValue(pair.Key, out var peak) || pair.Value.Height > peak.Height) {
                    _peaks[pair.Key] = pair.Value;
                }
            }
            other._peaks.Clear();
            (_mz, _rt) = (null, null);
        }
    }
}
