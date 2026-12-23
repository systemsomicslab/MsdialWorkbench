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
/// would drop one of them, and never more than twice the retention time tolerance apart;
/// at most one fifth of the files of the smaller row have a detected peak in the other, because two compounds are found
/// side by side in the same files;
/// both stand for the monoisotopic ion or both for an isotope; and they are not matched to different references.
/// The pair with the fewest shared files, then the closest one, comes first. The row with more detected peaks stays and
/// takes the peaks of the other; of two peaks in one file it keeps the higher one. This repeats until no pair is left.
/// </para>
/// <para>The result depends on the rows and their order only. Nothing runs in parallel.</para>
/// </remarks>
internal sealed class DividedRowJoiner
{
    private const double MassToleranceShare = 0.5;
    private const double PeakWidthShare = 0.5;
    private const double MaximumRetentionTolerances = 2d;
    private const double MaximumSharedFiles = 0.2;

    private readonly IMatchResultEvaluator<MsScanMatchResult> _evaluator;
    private readonly double _massTolerance;
    private readonly double _closeRetention;
    private readonly double _maximumRetention;

    public DividedRowJoiner(AlignmentBaseParameter parameter, IMatchResultEvaluator<MsScanMatchResult> evaluator) {
        _evaluator = evaluator;
        _massTolerance = parameter.Ms1AlignmentTolerance * MassToleranceShare;
        // LcmsAlignmentRefiner drops one of two rows of one m/z that are closer than this.
        _closeRetention = Math.Min(parameter.RetentionTimeAlignmentTolerance, 0.1) * 0.5;
        _maximumRetention = parameter.RetentionTimeAlignmentTolerance * MaximumRetentionTolerances;
    }

    /// <summary>Returns the rows that stay, in their order. The rows that gave their peaks to another one are left out.</summary>
    public List<AlignmentSpotProperty> Join(List<AlignmentSpotProperty> spots) {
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
                    keep.Take(give);
                    joined = true;
                }
            }
            if (!joined) {
                return rows.Where(row => !row.IsGiven).Select(row => row.Spot).ToList();
            }
        }
    }

    private Candidate? Compare(Row x, Row y) {
        var distance = Math.Abs(x.Retention - y.Retention);
        if (distance > _maximumRetention
            || distance > Math.Max(_closeRetention, Math.Min(x.PeakWidth, y.PeakWidth) * PeakWidthShare)
            || x.IsIsotope != y.IsIsotope
            || !x.CanBeSameCompound(y)) {
            return null;
        }
        var shared = x.CountSharedFiles(y);
        return shared <= Math.Min(x.Count, y.Count) * MaximumSharedFiles
            ? new Candidate(Math.Min(x.Order, y.Order), Math.Max(x.Order, y.Order), shared, distance)
            : null;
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

        public Row(AlignmentSpotProperty spot, int order, IMatchResultEvaluator<MsScanMatchResult> evaluator) {
            Spot = spot;
            Order = order;
            _evaluator = evaluator;
            Summarize();
        }

        public AlignmentSpotProperty Spot { get; }
        /// <summary>The place of the row in the list, which decides every tie.</summary>
        public int Order { get; }
        /// <summary>The number of files with a detected peak.</summary>
        public int Count { get; private set; }
        public double Mass { get; private set; }
        public double Retention { get; private set; }
        /// <summary>The median width of the detected peaks, from edge to edge.</summary>
        public double PeakWidth { get; private set; }
        public bool IsIsotope { get; private set; }
        public bool IsGiven { get; private set; }

        private List<AlignmentChromPeakFeature> Peaks => Spot.AlignedPeakProperties;

        /// <summary>False when the two are matched to different references. A row without a match can be any compound.</summary>
        public bool CanBeSameCompound(Row other) =>
            _references.Count == 0 || other._references.Count == 0 || _references.SetEquals(other._references);

        public int CountSharedFiles(Row other) {
            var shared = 0;
            for (var i = 0; i < Peaks.Count; i++) {
                if (IsDetected(Peaks[i]) && IsDetected(other.Peaks[i])) {
                    shared++;
                }
            }
            return shared;
        }

        public void Take(Row other) {
            // Both rows list the same files in the same order.
            for (var i = 0; i < Peaks.Count; i++) {
                if (IsDetected(other.Peaks[i]) && (!IsDetected(Peaks[i]) || other.Peaks[i].PeakHeightTop > Peaks[i].PeakHeightTop)) {
                    Peaks[i] = other.Peaks[i];
                }
            }
            _references.UnionWith(other._references);
            other.IsGiven = true;
            other.Count = 0;
            Summarize();
        }

        private void Summarize() {
            var detected = Peaks.Where(IsDetected).ToList();
            Count = detected.Count;
            if (Count == 0) {
                return;
            }
            Mass = detected.Average(peak => peak.Mass);
            Retention = detected.Average(peak => peak.ChromXsTop.RT.Value);
            PeakWidth = Median(detected.Select(peak => peak.ChromXsRight.RT.Value - peak.ChromXsLeft.RT.Value));
            var representative = DataObjConverter.GetRepresentativePeak(detected)!;
            IsIsotope = representative.PeakCharacter.IsotopeWeightNumber > 0;
            if (representative.IsReferenceMatched() || representative.MatchResults.IsReferenceMatched(_evaluator)) {
                // The first block of the InChIKey is the same compound under another name or stereochemistry.
                _references.Add(representative.InChIKey is { Length: >= 14 } key ? key.Substring(0, 14) : representative.Name ?? string.Empty);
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
