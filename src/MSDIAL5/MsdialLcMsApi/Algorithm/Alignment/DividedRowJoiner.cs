using CompMs.Common.DataObj.Result;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment;

/// <summary>
/// Joins the LC-MS rows of one ion that the alignment divided because its retention time moved between the files.
/// </summary>
/// <remarks>
/// <para>
/// A peak joins a row only within the retention time tolerance of the peak the row was made from, and a peak that no row
/// takes makes a row of its own. An ion whose retention time moves by more than the tolerance therefore gets two rows,
/// each with the peaks of other files. Gap filling then measures the missing files of both, and the refiner keeps one of
/// two close rows and drops the other with its detected peaks. This step runs before gap filling, as the join of split
/// spots does for GC-MS. Without the EI spectrum that GC-MS has for every peak, it rests on the files.
/// </para>
/// <para>
/// Two rows are joined when all of these hold:
/// their m/z values (the means of their detected peaks) differ by at most half the MS1 tolerance;
/// their centres (the mean retention times) lie within half the width of the narrower peak, or so close that the refiner
/// would drop one of them, and never more than twice the retention time tolerance apart. A joined row keeps the centres of
/// its parts, and the nearest two of them count, so that an ion in three equal parts comes together. All parts of a row
/// span at most twice that distance;
/// at most one fifth of the files of the smaller row have a detected peak in the other, because two compounds of one
/// sample are found side by side in the same files;
/// at least one sample class has a file with a peak of the one row only and a file with a peak of the other row only.
/// Files of one class hold the same compounds, so a peak that is at the one place in one file and at the other place in
/// the next one has moved. Without such a class the rows can be two compounds of two sample groups, or one of the blanks;
/// both stand for the monoisotopic ion or both for an isotope, with one charge; and they are not matched to different
/// references.
/// The pair with the fewest shared files, then the closest one, comes first. The row with more detected peaks stays and
/// takes the peaks of the other; of two peaks in one file it keeps the higher one. This repeats until no pair is left.
/// </para>
/// <para>
/// Not covered: when no two files have the same class, nothing is joined. When all files have the same class, two
/// compounds of two sample groups cannot be told from one ion that moved.
/// </para>
/// <para>The result depends on the rows, their order and the classes of the files only. Nothing runs in parallel.</para>
/// </remarks>
internal sealed class DividedRowJoiner
{
    private const double MassToleranceShare = 0.5;
    private const double PeakWidthShare = 0.5;
    private const double MaximumRetentionTolerances = 2d;
    private const double MaximumSpan = 2d;
    private const double MaximumSharedFiles = 0.2;

    private readonly IMatchResultEvaluator<MsScanMatchResult> _evaluator;
    private readonly double _massTolerance;
    private readonly double _closeRetention;
    private readonly double _maximumRetention;
    private readonly int[] _sampleClasses;
    private readonly int _numberOfSampleClasses;

    /// <param name="files">The files in the order in which every row lists its peaks.</param>
    public DividedRowJoiner(AlignmentBaseParameter parameter, IReadOnlyList<AnalysisFileBean> files, IMatchResultEvaluator<MsScanMatchResult> evaluator) {
        _evaluator = evaluator;
        // The file type counts too: the blanks are a class of their own also where no classes are set.
        var classes = files.Select(file => (file.AnalysisFileClass, file.AnalysisFileType)).ToArray();
        var numbers = classes.Distinct().Select((sampleClass, i) => (sampleClass, i)).ToDictionary(pair => pair.sampleClass, pair => pair.i);
        _sampleClasses = classes.Select(sampleClass => numbers[sampleClass]).ToArray();
        _numberOfSampleClasses = numbers.Count;
        _massTolerance = parameter.Ms1AlignmentTolerance * MassToleranceShare;
        // LcmsAlignmentRefiner drops one of two rows of one m/z that are closer than this.
        _closeRetention = Math.Min(parameter.RetentionTimeAlignmentTolerance, 0.1) * 0.5;
        _maximumRetention = parameter.RetentionTimeAlignmentTolerance * MaximumRetentionTolerances;
    }

    /// <summary>How many rows gave their peaks to another one.</summary>
    public int JoinedRows { get; private set; }
    /// <summary>How many detected peaks were left out, because their file has a higher one in the joined row.</summary>
    public int LeftOutPeaks { get; private set; }

    /// <summary>Returns the rows that stay, in their order. The rows that gave their peaks to another one are left out.</summary>
    public List<AlignmentSpotProperty> Join(List<AlignmentSpotProperty> spots) {
        JoinedRows = LeftOutPeaks = 0;
        var rows = spots.Select((spot, i) => new Row(spot, i, _evaluator)).ToArray();
        while (true) {
            var ordered = rows.Where(row => row.Count > 0).OrderBy(row => row.Mass).ThenBy(row => row.Order).ToArray();
            var best = new Candidate?[rows.Length];
            for (var a = 0; a < ordered.Length; a++) {
                for (var b = a + 1; b < ordered.Length && ordered[b].Mass - ordered[a].Mass <= _massTolerance; b++) {
                    if (Compare(ordered[a], ordered[b]) is { } candidate) {
                        KeepBetter(best, ordered[a].Order, candidate);
                        KeepBetter(best, ordered[b].Order, candidate);
                    }
                }
            }

            var joined = false;
            for (var i = 0; i < best.Length; i++) {
                // Each row is the other's best partner. The best pair of all is one, so every round joins a pair if there is any.
                if (best[i] is { } candidate && candidate.First == i && ReferenceEquals(best[candidate.Second], candidate)) {
                    Row first = rows[candidate.First], second = rows[candidate.Second];
                    var (keep, give) = first.Count >= second.Count ? (first, second) : (second, first);
                    LeftOutPeaks += keep.Take(give);
                    JoinedRows++;
                    joined = true;
                }
            }
            if (!joined) {
                return rows.Where(row => !row.IsGiven).Select(row => row.Spot).ToList();
            }
        }
    }

    private Candidate? Compare(Row x, Row y) {
        var limit = Math.Min(_maximumRetention, Math.Max(_closeRetention, Math.Min(x.PeakWidth, y.PeakWidth) * PeakWidthShare));
        var distance = x.DistanceToNearestPart(y);
        if (distance > limit
            || x.SpanWith(y) > limit * MaximumSpan
            || x.IsIsotope != y.IsIsotope
            || x.Charge != y.Charge
            || !x.CanBeSameCompound(y)) {
            return null;
        }
        var (shared, hasMoved) = CompareFiles(x, y);
        return hasMoved && shared <= Math.Min(x.Count, y.Count) * MaximumSharedFiles
            ? new Candidate(Math.Min(x.Order, y.Order), Math.Max(x.Order, y.Order), shared, distance)
            : null;
    }

    /// <summary>
    /// The number of files with a detected peak in both rows, and whether one sample class has a file with a peak of the
    /// first row only and a file with a peak of the second row only.
    /// </summary>
    private (int SharedFiles, bool HasMoved) CompareFiles(Row x, Row y) {
        var shared = 0;
        var hasMoved = false;
        var hasFirst = new bool[_numberOfSampleClasses];
        var hasSecond = new bool[_numberOfSampleClasses];
        for (var i = 0; i < _sampleClasses.Length; i++) {
            var (first, second) = (x.IsDetectedIn(i), y.IsDetectedIn(i));
            if (first && second) {
                shared++;
            }
            else if (first || second) {
                var sampleClass = _sampleClasses[i];
                hasFirst[sampleClass] |= first;
                hasSecond[sampleClass] |= second;
                hasMoved |= hasFirst[sampleClass] && hasSecond[sampleClass];
            }
        }
        return (shared, hasMoved);
    }

    private static void KeepBetter(Candidate?[] best, int row, Candidate candidate) {
        if (best[row] is not { } current || candidate.CompareTo(current) < 0) {
            best[row] = candidate;
        }
    }

    private sealed class Candidate : IComparable<Candidate>
    {
        private readonly (int SharedFiles, double Distance, int First, int Second) _key;

        public Candidate(int first, int second, int sharedFiles, double distance) {
            _key = (sharedFiles, distance, first, second);
        }

        public int First => _key.First;
        public int Second => _key.Second;

        public int CompareTo(Candidate other) => _key.CompareTo(other._key);
    }

    private sealed class Row
    {
        private readonly IMatchResultEvaluator<MsScanMatchResult> _evaluator;
        private readonly HashSet<string> _references = new();
        private readonly List<double> _parts = new();

        public Row(AlignmentSpotProperty spot, int order, IMatchResultEvaluator<MsScanMatchResult> evaluator) {
            Spot = spot;
            Order = order;
            _evaluator = evaluator;
            Summarize();
            if (Count > 0) {
                _parts.Add(Peaks.Where(IsDetected).Average(peak => peak.ChromXsTop.RT.Value));
            }
        }

        public AlignmentSpotProperty Spot { get; }
        /// <summary>The place of the row in the list, which decides every tie.</summary>
        public int Order { get; }
        /// <summary>The number of files with a detected peak.</summary>
        public int Count { get; private set; }
        public double Mass { get; private set; }
        /// <summary>The median width of the detected peaks, from edge to edge.</summary>
        public double PeakWidth { get; private set; }
        public bool IsIsotope { get; private set; }
        public int Charge { get; private set; }
        public bool IsGiven { get; private set; }

        private List<AlignmentChromPeakFeature> Peaks => Spot.AlignedPeakProperties;

        /// <summary>False when the two are matched to different references. A row without a match can be any compound.</summary>
        public bool CanBeSameCompound(Row other) =>
            _references.Count == 0 || other._references.Count == 0 || _references.SetEquals(other._references);

        public double DistanceToNearestPart(Row other) => _parts.Min(x => other._parts.Min(y => Math.Abs(x - y)));

        /// <summary>The distance of the outermost parts of both rows.</summary>
        public double SpanWith(Row other) =>
            Math.Max(_parts.Max(), other._parts.Max()) - Math.Min(_parts.Min(), other._parts.Min());

        public bool IsDetectedIn(int file) => IsDetected(Peaks[file]);

        /// <summary>Takes the peaks of the other row and returns how many detected peaks were left out.</summary>
        public int Take(Row other) {
            var leftOut = 0;
            // Both rows list the same files in the same order.
            for (var i = 0; i < Peaks.Count; i++) {
                if (!IsDetected(other.Peaks[i])) {
                    continue;
                }
                var isDetectedInBoth = IsDetected(Peaks[i]);
                if (isDetectedInBoth) {
                    leftOut++;
                }
                if (!isDetectedInBoth || other.Peaks[i].PeakHeightTop > Peaks[i].PeakHeightTop) {
                    Peaks[i] = other.Peaks[i];
                }
            }
            _references.UnionWith(other._references);
            _parts.AddRange(other._parts);
            other.IsGiven = true;
            other.Count = 0;
            Summarize();
            return leftOut;
        }

        private void Summarize() {
            var detected = Peaks.Where(IsDetected).ToList();
            Count = detected.Count;
            if (Count == 0) {
                return;
            }
            Mass = detected.Average(peak => peak.Mass);
            PeakWidth = Median(detected.Select(peak => peak.ChromXsRight.RT.Value - peak.ChromXsLeft.RT.Value));
            var representative = DataObjConverter.GetRepresentativePeak(detected)!;
            IsIsotope = representative.PeakCharacter.IsotopeWeightNumber > 0;
            Charge = representative.PeakCharacter.Charge;
            if (representative.IsReferenceMatched() || representative.MatchResults.IsReferenceMatched(_evaluator)) {
                // The whole key: a column can separate two compounds that differ in stereochemistry only.
                _references.Add(representative.InChIKey is { Length: >= 14 } key ? key : representative.Name ?? string.Empty);
            }
        }

        private static bool IsDetected(AlignmentChromPeakFeature peak) => peak.PeakID >= 0;

        private static double Median(IEnumerable<double> values) {
            var sorted = values.OrderBy(value => value).ToArray();
            var middle = sorted.Length / 2;
            return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
        }
    }
}
