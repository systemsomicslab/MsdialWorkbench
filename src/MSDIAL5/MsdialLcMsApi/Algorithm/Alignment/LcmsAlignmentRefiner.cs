using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.Mathematics.Basic;
using CompMs.Common.Utility;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment
{
    public class LcmsAlignmentRefiner : AlignmentRefiner
    {
        private IProgress<int>? _progress;
        private readonly bool _skipIonAbundanceCorrelationLinks;

        public LcmsAlignmentRefiner(MsdialLcmsParameter param, IupacDatabase iupac, IMatchResultEvaluator<MsScanMatchResult> evaluator, IProgress<int>? progress, bool skipIonAbundanceCorrelationLinks = false) : base(param, iupac, evaluator) {
            _progress = progress;
            _skipIonAbundanceCorrelationLinks = skipIonAbundanceCorrelationLinks;
        }

        protected override List<AlignmentSpotProperty> GetCleanedSpots(List<AlignmentSpotProperty> alignments) {
            var cSpots = new List<AlignmentSpotProperty>();
            var donelist = new HashSet<int>();
            var cSpotsByMz = new CleanedSpotMzIndex(cSpots, _param.Ms1AlignmentTolerance);

            var reporter = ReportProgress.FromRange(_progress, 80.0, 100.0);
            foreach (var spot in alignments.Where(spot => spot.MspID >= 0 && spot.IsReferenceMatched(evaluator)).OrderByDescending(n => n.MspBasedMatchResult.TotalScore)) {
                TryMergeToMaster(spot, cSpots, donelist, _param, cSpotsByMz);
            }
            reporter.Report(1d, 4d);

            foreach (var spot in alignments.Where(spot => spot.IsReferenceMatched(evaluator)).OrderByDescending(spot => spot.MatchResults.Representative.TotalScore)) {
                TryMergeToMaster(spot, cSpots, donelist, _param, cSpotsByMz);
            }
            reporter.Report(2d, 4d);

            foreach (var spot in alignments.Where(spot => spot.TextDbID >= 0 && spot.IsReferenceMatched(evaluator)).OrderByDescending(n => n.TextDbBasedMatchResult.TotalScore)) {
                TryMergeToMaster(spot, cSpots, donelist, _param, cSpotsByMz);
            }
            reporter.Report(3d, 4d);

            foreach (var spot in alignments.OrderByDescending(n => n.HeightAverage)) {
                if (spot.IsReferenceMatched(evaluator)) continue;
                if (spot.PeakCharacter.IsotopeWeightNumber > 0 && !TracksIsotopeLabels) {
                    RecordRemovedAsIsotope(spot);
                    continue;
                }
                TryMergeToMaster(spot, cSpots, donelist, _param, cSpotsByMz);
            }
            reporter.Report(4d, 4d);

            return cSpots;
        }

        protected override bool RemovesIsotopeSpots => true;

        protected override bool RemovesSpotsOfMostlyIsotopes => true;

        protected override List<int> SetAlignmentID(List<AlignmentSpotProperty> alignments) {
            alignments.Sort((x, y) => x.MassCenter.CompareTo(y.MassCenter));

            var ids = new List<int>(alignments.Count);
            for (int i = 0; i < alignments.Count; i++) {
                ids.Add(alignments[i].MasterAlignmentID);
                alignments[i].MasterAlignmentID = alignments[i].AlignmentID = i;
            }

            return ids;
        }

        protected override void SetLinks(List<AlignmentSpotProperty> alignments) {
            //checking alignment spot variable correlations
            var rtMargin = 0.06F;
            if (!_skipIonAbundanceCorrelationLinks) {
                AssignLinksByIonAbundanceCorrelations(alignments, rtMargin, _param.ProcessBaseParam?.UsableNumThreads ?? 1);
            }

            // assigning peak characters from the identified spots
            AssignLinksByIdentifiedIonFeatures(alignments);

            // assigning peak characters from the representative file information
            alignments.Sort((x, y) => x.HeightAverage.CompareTo(y.HeightAverage));
            alignments.Reverse();
            AssignLinksByRepresentativeIonFeatures(alignments);

            // assign putative group IDs
            alignments.Sort((x, y) => x.AlignmentID.CompareTo(y.AlignmentID));
            AssignPutativePeakgroupIDs(alignments);
        }

        /// <remarks>
        /// An existence test: the spot is dropped if any kept spot lies within the m/z tolerance and half the retention
        /// time tolerance, so the order in which the kept spots are examined does not matter. They are examined from
        /// <paramref name="cSpotsByMz"/>, a superset of those within the m/z tolerance, with the same predicates as
        /// before. <paramref name="cSpots"/> receives the same spots in the same order.
        /// </remarks>
        private static void TryMergeToMaster(AlignmentSpotProperty spot, List<AlignmentSpotProperty> cSpots, HashSet<int> donelist, ParameterBase param, CleanedSpotMzIndex cSpotsByMz) {
            if (donelist.Contains(spot.AlignmentID)) return;
            var spotRt = spot.TimesCenter.Value;
            var spotMz = spot.MassCenter;

            var rtTol = Math.Min(param.RetentionTimeAlignmentTolerance, 0.1);
            var ms1Tol = param.Ms1AlignmentTolerance;
            var ppm = Math.Abs(MolecularFormulaUtility.PpmCalculator(500.00, 500.00 + ms1Tol));
            #region // practical parameter changes
            if (spotMz > 500) {
                ms1Tol = (float)MolecularFormulaUtility.ConvertPpmToMassAccuracy(spotMz, ppm);
            }
            #endregion
            foreach (var cSpot in cSpotsByMz.Candidates(spotMz, ms1Tol)) {
                if (!(Math.Abs(cSpot.MassCenter - spotMz) < ms1Tol)) continue;
                var cSpotRt = cSpot.TimesCenter.Value;
                if (Math.Abs(cSpotRt - spotRt) < rtTol * 0.5) return;
            }
            cSpots.Add(spot);
            cSpotsByMz.Add(spot);
            donelist.Add(spot.AlignmentID);
        }

        /// <summary>
        /// The spots kept so far by <see cref="GetCleanedSpots"/>, bucketed by m/z, so that
        /// <see cref="TryMergeToMaster"/> examines the few kept spots near a spot's m/z instead of all of them. It lives
        /// for one <see cref="GetCleanedSpots"/> call (its four passes), as the kept list does, and receives every spot
        /// added to that list.
        /// </summary>
        /// <remarks>
        /// <see cref="Candidates"/> returns a superset of the kept spots that satisfy
        /// <c>Math.Abs(n.MassCenter - mz) &lt; tolerance</c>, the predicate the caller then applies:
        /// <list type="bullet">
        /// <item>A bucket holds the spots whose m/z / width has that floor; the width is the base tolerance. If the
        /// predicate holds, the exact difference is below the tolerance too (the tolerance is a float, so exactly a
        /// double, and rounding is monotonic), and the spot's bucket lies between floor((mz - tolerance) / width) and
        /// floor((mz + tolerance) / width). One bucket more on each side absorbs the rounding of those quotients,
        /// which is far below one bucket for keys under 2^40.</item>
        /// <item>The tolerance is the caller's, per spot (ppm-based above m/z 500), so the number of buckets grows with
        /// it.</item>
        /// <item>A spot whose m/z is NaN, infinite or too large for a key is kept out of the bucket arithmetic and
        /// returned with every candidate set (a NaN m/z never satisfies the predicate).</item>
        /// <item>A query that cannot be bucketed (a non-finite m/z or tolerance, a tolerance not above zero, a width
        /// not above zero, or more than <see cref="MaxBucketsPerQuery"/> buckets) gets the whole kept list, in list
        /// order: the old scan.</item>
        /// </list>
        /// </remarks>
        internal sealed class CleanedSpotMzIndex
        {
            internal const long MaxBucketsPerQuery = 4096;
            private const double MaxKey = 1099511627776d; // 2^40

            private readonly List<AlignmentSpotProperty> _all;
            private readonly double _width;
            private readonly Dictionary<long, List<AlignmentSpotProperty>> _buckets = new Dictionary<long, List<AlignmentSpotProperty>>();
            private readonly List<AlignmentSpotProperty> _unbucketed = new List<AlignmentSpotProperty>();
            private readonly List<AlignmentSpotProperty> _candidates = new List<AlignmentSpotProperty>();

            /// <param name="all">The kept list; returned whole for a query that cannot be bucketed.</param>
            /// <param name="width">The bucket width (the base m/z tolerance).</param>
            internal CleanedSpotMzIndex(List<AlignmentSpotProperty> all, double width) {
                _all = all;
                _width = width;
            }

            /// <summary>Adds a spot the caller has just added to the kept list.</summary>
            internal void Add(AlignmentSpotProperty spot) {
                if (TryGetKey(spot.MassCenter, out var key)) {
                    if (!_buckets.TryGetValue(key, out var bucket)) {
                        bucket = new List<AlignmentSpotProperty>();
                        _buckets.Add(key, bucket);
                    }
                    bucket.Add(spot);
                }
                else {
                    _unbucketed.Add(spot);
                }
            }

            /// <summary>
            /// A superset of the kept spots n with <c>Math.Abs(n.MassCenter - mz) &lt; tolerance</c>. The list is valid
            /// until the next call or <see cref="Add"/>.
            /// </summary>
            internal List<AlignmentSpotProperty> Candidates(double mz, double tolerance) {
                if (!TryGetRange(mz, tolerance, out var lower, out var upper)) {
                    return _all;
                }
                _candidates.Clear();
                for (var key = lower; key <= upper; key++) {
                    if (_buckets.TryGetValue(key, out var bucket)) {
                        _candidates.AddRange(bucket);
                    }
                }
                _candidates.AddRange(_unbucketed);
                return _candidates;
            }

            private bool TryGetKey(double mz, out long key) {
                key = 0;
                if (!(_width > 0) || double.IsInfinity(_width)) return false;
                var quotient = Math.Floor(mz / _width);
                if (!(quotient > -MaxKey && quotient < MaxKey)) return false; // NaN and infinities too
                key = (long)quotient;
                return true;
            }

            private bool TryGetRange(double mz, double tolerance, out long lower, out long upper) {
                lower = upper = 0;
                if (!(_width > 0) || double.IsInfinity(_width)) return false;
                if (!(tolerance > 0) || double.IsInfinity(tolerance)) return false;
                if (double.IsNaN(mz) || double.IsInfinity(mz)) return false;
                var low = Math.Floor((mz - tolerance) / _width) - 1;
                var high = Math.Floor((mz + tolerance) / _width) + 1;
                if (!(low > -MaxKey && high < MaxKey)) return false;
                if (high - low + 1 > MaxBucketsPerQuery) return false;
                lower = (long)low;
                upper = (long)high;
                return true;
            }
        }

        /// <summary>
        /// Links every spot to the spots within <paramref name="rtMargin"/> of its retention time whose peak heights
        /// across the analysis files correlate with its own (Pearson r &gt;= 0.95). Runs only with more than 9 files.
        /// </summary>
        /// <remarks>
        /// The results are bit-identical to calling <see cref="BasicMathematics.Coefficient"/> on every pair, one spot
        /// after the other, at any <paramref name="numThreads"/>:
        /// <list type="bullet">
        /// <item>The coefficient: see <see cref="HeightProfile"/>.</item>
        /// <item>Each spot writes only its own state: <see cref="AlignmentSpotProperty.AlignmentSpotVariableCorrelations"/>,
        /// and <see cref="IonFeatureCharacter.IsLinked"/> and <see cref="IonFeatureCharacter.PeakLinks"/> of its own
        /// <see cref="AlignmentSpotProperty.PeakCharacter"/> (a new object per spot, made by
        /// <see cref="DataObjConverter.SetRepresentativeProperty"/>). Of the other spots it only reads the retention
        /// time, <see cref="AlignmentSpotProperty.AlignmentID"/>, the isotope weight number and the heights, which
        /// this pass never writes. The candidates are enumerated as before, so each spot's lists receive the same
        /// items in the same order whatever the thread count. If two spots share an object the pass writes, it runs
        /// on one thread.</item>
        /// <item>An exception keeps its type: it is the one the sequential pass throws, that of the earliest spot in
        /// retention-time order.</item>
        /// </list>
        /// The height arrays cost spots x files x 8 bytes and are dropped when the method returns.
        /// </remarks>
        internal static void AssignLinksByIonAbundanceCorrelations(List<AlignmentSpotProperty> alignSpots, float rtMargin, int numThreads) {
            if (alignSpots == null || alignSpots.Count == 0) return;
            if (alignSpots[0].AlignedPeakProperties == null || alignSpots[0].AlignedPeakProperties.Count == 0) return;

            if (alignSpots[0].AlignedPeakProperties.Count > 9) {
                alignSpots = alignSpots.OrderBy(n => n.TimesCenter.Value).ToList();
                var spots = alignSpots;
                var degree = WrittenStateIsPerSpot(spots) ? Math.Max(1, numThreads) : 1;

                var profiles = new HeightProfile?[spots.Count];
                ForEachSpot(spots.Count, degree, () => (object?)null, (k, _) => profiles[k] = HeightProfile.TryBuild(spots[k]));

                ForEachSpot(spots.Count, degree, () => new List<int>(), (k, searchedSpots) => {
                    var spot = spots[k];
                    if (spot.PeakCharacter.IsotopeWeightNumber > 0) return;
                    var spotRt = spot.TimesCenter.Value;
                    var startScanIndex = SearchCollection.LowerBound(
                        spots,
                        new AlignmentSpotProperty { TimesCenter = new ChromXs(spotRt - rtMargin - 0.01f) },
                        (a, b) => a.TimesCenter.Value.CompareTo(b.TimesCenter.Value)
                        );

                    searchedSpots.Clear();

                    for (int i = startScanIndex; i < spots.Count; i++) {
                        if (spot.AlignmentID == spots[i].AlignmentID) continue;
                        if (spots[i].TimesCenter.Value < spotRt - rtMargin) continue;
                        if (spots[i].PeakCharacter.IsotopeWeightNumber > 0) continue;
                        if (spots[i].TimesCenter.Value > spotRt + rtMargin) break;

                        searchedSpots.Add(i);
                    }

                    AlignmentSpotVariableCorrelationSearcher(spot, profiles[k], spots, profiles, searchedSpots);
                });
            }
        }

        private static void AlignmentSpotVariableCorrelationSearcher(AlignmentSpotProperty spot, HeightProfile? spotProfile, List<AlignmentSpotProperty> spots, HeightProfile?[] profiles, List<int> searchedSpots)
        {
            var peaks = spotProfile?.Heights;
            if (peaks is null) {
                // The profile could not be built: build the array as the sequential pass did, which throws its exception.
                var sampleCount = spot.AlignedPeakProperties.Count;
                var spotPeaks = spot.AlignedPeakProperties;
                peaks = spotPeaks.Select(peak => peak.PeakHeightTop).ToArray();
            }

            foreach (var index in searchedSpots) {
                var searchSpot = spots[index];
                var searchProfile = profiles[index];
                double correlation;
                if (spotProfile != null && searchProfile != null && spotProfile.Heights.Length == searchProfile.Heights.Length) {
                    correlation = HeightProfile.Coefficient(spotProfile, searchProfile);
                }
                else {
                    var searchedSpotPeaks = searchProfile?.Heights ?? searchSpot.AlignedPeakProperties.Select(peak => peak.PeakHeightTop).ToArray();
                    correlation = BasicMathematics.Coefficient(peaks, searchedSpotPeaks);
                }
                if (correlation >= 0.95) {
                    spot.AlignmentSpotVariableCorrelations.Add(
                        new AlignmentSpotVariableCorrelation() {
                            CorrelateAlignmentID = searchSpot.AlignmentID,
                            CorrelationScore = (float)correlation
                        });
                    spot.PeakCharacter.IsLinked = true;
                    spot.PeakCharacter.PeakLinks.Add(new LinkedPeakFeature() {
                        LinkedPeakID = searchSpot.AlignmentID,
                        Character = PeakLinkFeatureEnum.CorrelSimilar
                    });
                }
            }

            if (spot.AlignmentSpotVariableCorrelations.Count > 1)
                spot.AlignmentSpotVariableCorrelations = spot.AlignmentSpotVariableCorrelations.OrderBy(n => n.CorrelateAlignmentID).ToList();
        }

        /// <summary>
        /// One spot's heights across the files, in file order, with the parts of the Pearson coefficient that depend
        /// on that spot alone.
        /// </summary>
        /// <remarks>
        /// <see cref="BasicMathematics.Coefficient"/> keeps seven accumulators. Its loops are shared between the two
        /// arrays, but each accumulator receives only its own terms, in index order: sum1 and sum2 the values,
        /// sqrt1 and sqrt2 <c>Math.Pow(x[i] - mean, 2)</c>, covariance <c>(x[i] - mean1) * (y[i] - mean2)</c>.
        /// So the sum, the mean and the sum of squares of one array are the same doubles whichever array it is paired
        /// with. They are computed here once, by the same loops (the same <c>Math.Pow(..., 2)</c>, never x * x), and
        /// <see cref="Coefficient"/> accumulates only the covariance, in index order, and returns Coefficient's
        /// final expression. Every double operation is the same operation on the same operands in the same order;
        /// .NET evaluates double arithmetic in IEEE binary64 (SSE2 scalar instructions on x64: the GUI is x64 and the
        /// Console is AnyCPU without Prefer32Bit), never reassociates or vectorises a floating-point sum, and does
        /// not contract a * b + c into a fused multiply-add. There is no SIMD, no Math.FusedMultiplyAdd and no split
        /// accumulator here, and none may be added.
        /// </remarks>
        internal sealed class HeightProfile
        {
            internal HeightProfile(double[] heights) {
                Heights = heights;
                double sum = 0;
                for (int i = 0; i < heights.Length; i++) {
                    sum += heights[i];
                }
                var mean = (double)(sum / heights.Length);
                double sumOfSquares = 0;
                for (int i = 0; i < heights.Length; i++) {
                    sumOfSquares += Math.Pow(heights[i] - mean, 2);
                }
                Mean = mean;
                SumOfSquares = sumOfSquares;
            }

            public double[] Heights { get; }
            public double Mean { get; }
            public double SumOfSquares { get; }

            /// <summary>
            /// The profile of a spot the pass reads, or null for an isotope spot (never read) and for a spot whose
            /// heights cannot be read. In the latter case the pass rebuilds the array where the sequential pass built
            /// it, so the exception surfaces there, with its type.
            /// </summary>
            public static HeightProfile? TryBuild(AlignmentSpotProperty spot) {
                try {
                    if (spot.PeakCharacter.IsotopeWeightNumber > 0) return null;
                    return new HeightProfile(spot.AlignedPeakProperties.Select(peak => peak.PeakHeightTop).ToArray());
                }
                catch (Exception) {
                    return null;
                }
            }

            /// <summary>
            /// <see cref="BasicMathematics.Coefficient"/>(<paramref name="x"/>.Heights, <paramref name="y"/>.Heights),
            /// bit for bit, for arrays of equal length.
            /// </summary>
            public static double Coefficient(HeightProfile x, HeightProfile y) {
                var array1 = x.Heights;
                var array2 = y.Heights;
                var mean1 = x.Mean;
                var mean2 = y.Mean;
                double covariance = 0;
                for (int i = 0; i < array1.Length; i++) {
                    covariance += (array1[i] - mean1) * (array2[i] - mean2);
                }
                var sqrt1 = x.SumOfSquares;
                var sqrt2 = y.SumOfSquares;
                if (sqrt1 == 0 || sqrt2 == 0)
                    return 0;
                else
                    return (double)(covariance / Math.Sqrt(sqrt1 * sqrt2));
            }
        }

        /// <summary>
        /// True if no two spots share an object the correlation pass writes: the spot, its correlation list, its
        /// peak character and that character's link list.
        /// </summary>
        private static bool WrittenStateIsPerSpot(List<AlignmentSpotProperty> spots) {
            var written = new HashSet<object>(ReferenceComparer.Instance);
            foreach (var spot in spots) {
                if (!written.Add(spot)) return false;
                if (spot.AlignmentSpotVariableCorrelations is object && !written.Add(spot.AlignmentSpotVariableCorrelations)) return false;
                var character = spot.PeakCharacter;
                if (character is object) {
                    if (!written.Add(character)) return false;
                    if (character.PeakLinks is object && !written.Add(character.PeakLinks)) return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Runs <paramref name="body"/> for every index from 0 to <paramref name="count"/> - 1: on the calling thread in
        /// index order when <paramref name="degree"/> is 1, otherwise on at most <paramref name="degree"/> threads.
        /// In parallel, the exception of the lowest failing index is rethrown with its original type (never an
        /// AggregateException), so callers see what the sequential loop would have thrown.
        /// </summary>
        private static void ForEachSpot<TLocal>(int count, int degree, Func<TLocal> localInit, Action<int, TLocal> body) {
            if (degree <= 1) {
                var local = localInit();
                for (int k = 0; k < count; k++) {
                    body(k, local);
                }
                return;
            }

            var failures = new ExceptionDispatchInfo?[count];
            Parallel.For(
                0, count,
                new ParallelOptions { MaxDegreeOfParallelism = degree },
                localInit,
                (k, state, local) => {
                    try {
                        body(k, local);
                    }
                    catch (Exception ex) {
                        failures[k] = ExceptionDispatchInfo.Capture(ex);
                        // Indices below k still run, so the lowest failure is known when the loop ends.
                        state.Break();
                    }
                    return local;
                },
                _ => { });
            foreach (var failure in failures) {
                failure?.Throw();
            }
        }

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static ReferenceComparer Instance { get; } = new ReferenceComparer();

            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);

            int IEqualityComparer<object>.GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
