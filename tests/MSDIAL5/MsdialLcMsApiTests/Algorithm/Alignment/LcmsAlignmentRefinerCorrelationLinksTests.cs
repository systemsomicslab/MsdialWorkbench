using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.Enum;
using CompMs.Common.Mathematics.Basic;
using CompMs.Common.Utility;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests
{
    /// <summary>
    /// The ion-abundance correlation links of <see cref="LcmsAlignmentRefiner"/> against a verbatim copy of the
    /// sequential implementation they replaced (<see cref="Oracle"/>): the same coefficients bit for bit, and the same
    /// per-spot correlation lists, peak links and IsLinked flags at every thread count.
    /// </summary>
    [TestClass]
    public class LcmsAlignmentRefinerCorrelationLinksTests
    {
        private const float RtMargin = 0.06f; // LcmsAlignmentRefiner.SetLinks
        private static readonly int[] ThreadCounts = { 1, 2, 16 };

        [DataTestMethod]
        [DataRow(10)]
        [DataRow(11)]
        [DataRow(57)]
        [DataRow(300)]
        public void CoefficientIsBitIdenticalToBasicMathematics(int fileCount) {
            var random = new Random(7919 * fileCount);
            var arrays = SampleArrays(random, fileCount);
            var profiles = arrays.Select(array => new LcmsAlignmentRefiner.HeightProfile(array)).ToArray();
            var compared = 0;
            for (int i = 0; i < arrays.Count; i++) {
                for (int j = 0; j < arrays.Count; j++) {
                    var expected = BasicMathematics.Coefficient(arrays[i], arrays[j]);
                    var actual = LcmsAlignmentRefiner.HeightProfile.Coefficient(profiles[i], profiles[j]);
                    if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(actual)) {
                        Assert.Fail($"F = {fileCount}, arrays {i} ({Describe(arrays[i])}) and {j} ({Describe(arrays[j])}): expected {expected:R} (0x{BitConverter.DoubleToInt64Bits(expected):X16}), actual {actual:R} (0x{BitConverter.DoubleToInt64Bits(actual):X16})");
                    }
                    compared++;
                }
            }
            Assert.AreEqual(arrays.Count * arrays.Count, compared);
        }

        [TestMethod]
        public void CoefficientSamplesCoverTheSpecialValues() {
            // Guards the sample set itself: each kind of special value must occur in at least one coefficient.
            var random = new Random(1);
            var arrays = SampleArrays(random, 57);
            var results = arrays.SelectMany(x => arrays.Select(y => BasicMathematics.Coefficient(x, y))).ToList();
            Assert.IsTrue(results.Any(double.IsNaN), "no NaN coefficient");
            Assert.IsTrue(results.Any(r => r == 0), "no zero coefficient");
            Assert.IsTrue(results.Any(r => r >= 0.95 && r < 1), "no coefficient in [0.95, 1)");
            Assert.IsTrue(results.Any(r => r > 0 && r < 0.95), "no coefficient in (0, 0.95)");
            Assert.IsTrue(arrays.Any(a => a.Any(double.IsInfinity)), "no infinity in the inputs");
            Assert.IsTrue(arrays.Any(a => a.Any(v => v != 0 && Math.Abs(v) < 2.2250738585072014E-308)), "no subnormal in the inputs");
        }

        [DataTestMethod]
        [DataRow(10, 1500, 11)]
        [DataRow(11, 1500, 12)]
        [DataRow(57, 1200, 13)]
        [DataRow(300, 400, 14)]
        public void PassMatchesOracleAtEveryThreadCount(int fileCount, int spotCount, int seed) {
            var expected = BuildSpots(seed, spotCount, fileCount);
            Oracle.AssignLinksByIonAbundanceCorrelations(expected, RtMargin);
            AssertNotVacuous(expected);

            foreach (var threads in ThreadCounts) {
                var actual = BuildSpots(seed, spotCount, fileCount);
                LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(actual, RtMargin, threads);
                AssertSameLinks(expected, actual, $"F = {fileCount}, threads = {threads}");
            }
        }

        [TestMethod]
        public void PassCoversBoundariesTiesAndIsotopes() {
            // Guards the spot builder: candidates exactly at rt +/- margin, equal retention times, and isotopes in both roles.
            var spots = BuildSpots(11, 1500, 10);
            var sorted = spots.OrderBy(s => s.TimesCenter.Value).ToList();
            int atUpper = 0, atLower = 0, ties = 0;
            for (int k = 0; k < sorted.Count; k++) {
                var rt = sorted[k].TimesCenter.Value;
                for (int i = 0; i < sorted.Count; i++) {
                    if (i == k) continue;
                    var other = sorted[i].TimesCenter.Value;
                    if (other == rt + RtMargin) atUpper++;
                    if (other == rt - RtMargin) atLower++;
                    if (other == rt) ties++;
                }
            }
            Assert.IsTrue(atUpper > 0, "no candidate exactly at rt + margin");
            Assert.IsTrue(atLower > 0, "no candidate exactly at rt - margin");
            Assert.IsTrue(ties > 0, "no equal retention times");
            Assert.IsTrue(spots.Count(s => s.PeakCharacter.IsotopeWeightNumber > 0) > 0, "no isotope spots");
        }

        [TestMethod]
        public void PassWithDuplicateAlignmentIdsMatchesOracle() {
            const int seed = 21, spotCount = 800, fileCount = 12;
            Func<List<AlignmentSpotProperty>> build = () => {
                var spots = BuildSpots(seed, spotCount, fileCount);
                for (int i = 0; i + 1 < spots.Count; i += 37) {
                    spots[i + 1].AlignmentID = spots[i].AlignmentID; // the self test is by ID
                }
                return spots;
            };
            var expected = build();
            Oracle.AssignLinksByIonAbundanceCorrelations(expected, RtMargin);
            AssertNotVacuous(expected);
            foreach (var threads in ThreadCounts) {
                var actual = build();
                LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(actual, RtMargin, threads);
                AssertSameLinks(expected, actual, $"threads = {threads}");
            }
        }

        [TestMethod]
        public void PassWithSharedPeakCharacterMatchesOracle() {
            // Two spots sharing the objects the pass writes: the pass must fall back to one thread, in spot order.
            const int seed = 22, spotCount = 600, fileCount = 12;
            Func<List<AlignmentSpotProperty>> build = () => {
                var spots = BuildSpots(seed, spotCount, fileCount);
                var sorted = spots.OrderBy(s => s.TimesCenter.Value).ToList();
                for (int i = 0; i + 1 < sorted.Count; i += 5) {
                    sorted[i + 1].PeakCharacter = sorted[i].PeakCharacter;
                }
                return spots;
            };
            var expected = build();
            Oracle.AssignLinksByIonAbundanceCorrelations(expected, RtMargin);
            AssertNotVacuous(expected);
            foreach (var threads in ThreadCounts) {
                var actual = build();
                LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(actual, RtMargin, threads);
                AssertSameLinks(expected, actual, $"threads = {threads}");
            }
        }

        [DataTestMethod]
        [DataRow(9)]
        [DataRow(3)]
        [DataRow(1)]
        public void NineFilesOrFewerChangeNothing(int fileCount) {
            var expected = BuildSpots(31, 500, fileCount);
            Oracle.AssignLinksByIonAbundanceCorrelations(expected, RtMargin);
            foreach (var threads in ThreadCounts) {
                var actual = BuildSpots(31, 500, fileCount);
                var pristine = BuildSpots(31, 500, fileCount);
                LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(actual, RtMargin, threads);
                AssertSameLinks(expected, actual, $"F = {fileCount}, threads = {threads}");
                AssertSameLinks(pristine, actual, $"F = {fileCount}, threads = {threads}, untouched");
            }
        }

        [TestMethod]
        public void EmptyAndNullInputsDoNothing() {
            foreach (var threads in ThreadCounts) {
                LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(null, RtMargin, threads);
                LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(new List<AlignmentSpotProperty>(), RtMargin, threads);
                var noPeaks = new List<AlignmentSpotProperty> { new AlignmentSpotProperty { TimesCenter = new ChromXs(1d), AlignedPeakProperties = null } };
                LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(noPeaks, RtMargin, threads);
                Assert.AreEqual(0, noPeaks[0].AlignmentSpotVariableCorrelations.Count);
            }
        }

        [TestMethod]
        public void NullPeakCellThrowsNullReferenceException() {
            Func<List<AlignmentSpotProperty>> build = () => {
                var spots = BuildSpots(41, 400, 12);
                spots[123].AlignedPeakProperties[5] = null;
                return spots;
            };
            AssertSameException<NullReferenceException>(build);
        }

        [TestMethod]
        public void NullPeakCharacterThrowsNullReferenceException() {
            Func<List<AlignmentSpotProperty>> build = () => {
                var spots = BuildSpots(42, 400, 12);
                spots[77].PeakCharacter = null;
                return spots;
            };
            AssertSameException<NullReferenceException>(build);
        }

        [TestMethod]
        public void ShorterHeightListThrowsLikeOracle() {
            // Unequal lengths take BasicMathematics.Coefficient itself: a longer outer array reads past a shorter one.
            Func<List<AlignmentSpotProperty>> build = () => {
                var spots = BuildSpots(43, 400, 12);
                var victim = spots.OrderBy(s => s.TimesCenter.Value).Skip(200).First(s => s.PeakCharacter.IsotopeWeightNumber <= 0);
                victim.AlignedPeakProperties.RemoveAt(victim.AlignedPeakProperties.Count - 1);
                return spots;
            };
            AssertSameException<IndexOutOfRangeException>(build);
        }

        [TestMethod]
        public void NullHeightListThrowsLikeOracle() {
            // A null list throws NullReferenceException where the spot is the outer one and ArgumentNullException where
            // it is a candidate: whichever the sequential pass meets first.
            var seen = new HashSet<Type>();
            foreach (var position in new[] { 0, 50, 150, 250, 350 }) {
                Func<List<AlignmentSpotProperty>> build = () => {
                    var spots = BuildSpots(44, 400, 12);
                    var victim = spots.Skip(1).OrderBy(s => s.TimesCenter.Value).Skip(position).First(s => s.PeakCharacter.IsotopeWeightNumber <= 0);
                    victim.AlignedPeakProperties = null;
                    return spots;
                };
                seen.Add(AssertSameException<Exception>(build));
            }
            Assert.IsTrue(seen.Contains(typeof(NullReferenceException)), "no position made the outer spot throw");
            Assert.IsTrue(seen.Contains(typeof(ArgumentNullException)), "no position made a candidate throw");
        }

        [TestMethod]
        public void EarliestFailureInRetentionTimeOrderWins() {
            foreach (var nullCellFirst in new[] { true, false }) {
                Func<List<AlignmentSpotProperty>> build = () => {
                    var spots = BuildSpots(45, 600, 12);
                    var sorted = spots.OrderBy(s => s.TimesCenter.Value).Where(s => s.PeakCharacter.IsotopeWeightNumber <= 0).ToList();
                    var early = sorted[100];
                    var late = sorted[sorted.Count - 100];
                    var nullCell = nullCellFirst ? early : late;
                    var shortened = nullCellFirst ? late : early;
                    nullCell.AlignedPeakProperties[3] = null;
                    shortened.AlignedPeakProperties.RemoveAt(shortened.AlignedPeakProperties.Count - 1);
                    return spots;
                };
                if (nullCellFirst) {
                    AssertSameException<NullReferenceException>(build);
                }
                else {
                    AssertSameException<IndexOutOfRangeException>(build);
                }
            }
        }

        [TestMethod]
        public void RefineGivesTheSameLinksAtOneAndSixteenThreads() {
            var results = new[] { 1, 2, 16 }.Select(threads => {
                var spots = BuildSpots(51, 300, 12, distinctMasses: true);
                var parameter = new MsdialLcmsParameter
                {
                    NumThreads = threads,
                    OnlyReportTopHitInMspSearch = false,
                    OnlyReportTopHitInTextDBSearch = false,
                    FileID_AnalysisFileType = Enumerable.Range(0, 12).ToDictionary(i => i, _ => AnalysisFileType.Sample),
                    FileID_ClassName = Enumerable.Range(0, 12).ToDictionary(i => i, i => i % 2 == 0 ? "A" : "B"),
                    RetentionTimeAlignmentTolerance = 0.05f,
                    Ms1AlignmentTolerance = 0.015f,
                    IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = false,
                };
                var refiner = new LcmsAlignmentRefiner(parameter, new IupacDatabase(), new FacadeMatchResultEvaluator(), null);
                return refiner.Refine(spots).Item1;
            }).ToList();
            Assert.IsTrue(results[0].Sum(s => s.AlignmentSpotVariableCorrelations.Count) > 0, "Refine made no correlation links");
            AssertSameLinks(results[0], results[1], "Refine, 1 against 2 threads");
            AssertSameLinks(results[0], results[2], "Refine, 1 against 16 threads");
        }

        private static Type AssertSameException<TException>(Func<List<AlignmentSpotProperty>> build) where TException : Exception {
            Type? expectedType = null;
            try {
                Oracle.AssignLinksByIonAbundanceCorrelations(build(), RtMargin);
            }
            catch (Exception ex) {
                expectedType = ex.GetType();
            }
            Assert.IsNotNull(expectedType, "the oracle did not throw");
            Assert.IsTrue(typeof(TException).IsAssignableFrom(expectedType), $"oracle threw {expectedType}");
            foreach (var threads in ThreadCounts) {
                Type? actualType = null;
                try {
                    LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(build(), RtMargin, threads);
                }
                catch (Exception ex) {
                    actualType = ex.GetType();
                }
                Assert.AreEqual(expectedType, actualType, $"threads = {threads}");
            }
            return expectedType;
        }

        private static void AssertNotVacuous(List<AlignmentSpotProperty> spots) {
            Assert.IsTrue(spots.Sum(s => s.AlignmentSpotVariableCorrelations.Count) >= 50, "the oracle made too few links for a meaningful comparison");
            Assert.IsTrue(spots.Count(s => s.AlignmentSpotVariableCorrelations.Count > 1) >= 10, "too few spots with several links");
        }

        private static void AssertSameLinks(IReadOnlyList<AlignmentSpotProperty> expected, IReadOnlyList<AlignmentSpotProperty> actual, string context) {
            Assert.AreEqual(expected.Count, actual.Count, context);
            for (int k = 0; k < expected.Count; k++) {
                var e = expected[k];
                var a = actual[k];
                var where = $"{context}, spot {k} (ID {e.AlignmentID})";
                Assert.AreEqual(e.AlignmentID, a.AlignmentID, where);
                CollectionAssert.AreEqual(
                    e.AlignmentSpotVariableCorrelations.Select(c => c.CorrelateAlignmentID).ToList(),
                    a.AlignmentSpotVariableCorrelations.Select(c => c.CorrelateAlignmentID).ToList(),
                    $"{where}: correlated IDs");
                CollectionAssert.AreEqual(
                    e.AlignmentSpotVariableCorrelations.Select(c => FloatBits(c.CorrelationScore)).ToList(),
                    a.AlignmentSpotVariableCorrelations.Select(c => FloatBits(c.CorrelationScore)).ToList(),
                    $"{where}: correlation score bits");
                Assert.AreEqual(e.PeakCharacter is null, a.PeakCharacter is null, where);
                if (e.PeakCharacter is null) continue;
                Assert.AreEqual(e.PeakCharacter.IsLinked, a.PeakCharacter.IsLinked, $"{where}: IsLinked");
                CollectionAssert.AreEqual(
                    e.PeakCharacter.PeakLinks.Select(l => (l.LinkedPeakID, l.Character)).ToList(),
                    a.PeakCharacter.PeakLinks.Select(l => (l.LinkedPeakID, l.Character)).ToList(),
                    $"{where}: peak links");
            }
        }

        /// <summary>
        /// A deterministic spot list. Retention times mix a coarse grid (ties), a uniform draw, and values exactly at
        /// another spot's rt +/- margin as the pass computes it (double + float). Heights mix families of correlated
        /// profiles (so many pairs pass 0.95), exact multiples, noise, zeros, constants and repeated values. About one
        /// spot in six is an isotope; some spots already carry links.
        /// </summary>
        private static List<AlignmentSpotProperty> BuildSpots(int seed, int spotCount, int fileCount, bool distinctMasses = false) {
            var random = new Random(seed);
            var families = Enumerable.Range(0, 12).Select(_ => Enumerable.Range(0, fileCount).Select(__ => Math.Exp(random.NextDouble() * 8)).ToArray()).ToArray();
            var spots = new List<AlignmentSpotProperty>(spotCount);
            for (int id = 0; id < spotCount; id++) {
                double rt;
                var rtKind = random.Next(5);
                if (rtKind <= 1 || spots.Count == 0) {
                    rt = 1.0 + random.Next(120) * 0.0125;
                }
                else if (rtKind == 2) {
                    var anchor = spots[random.Next(spots.Count)].TimesCenter.Value;
                    rt = random.Next(2) == 0 ? anchor + RtMargin : anchor - RtMargin;
                }
                else {
                    rt = 1.0 + random.NextDouble() * 1.5;
                }

                var heights = new double[fileCount];
                var family = families[random.Next(families.Length)];
                switch (random.Next(8)) {
                    case 0: // exact multiple of a family
                        var factor = Math.Exp(random.NextDouble() * 4);
                        for (int f = 0; f < fileCount; f++) heights[f] = family[f] * factor;
                        break;
                    case 1: // pure noise
                        for (int f = 0; f < fileCount; f++) heights[f] = random.NextDouble() * 1e5;
                        break;
                    case 2: // zeros, constants and repeated values
                        var constant = random.Next(3) == 0 ? 0d : Math.Round(random.NextDouble() * 1e4, 1);
                        for (int f = 0; f < fileCount; f++) heights[f] = random.Next(4) == 0 ? constant * 2 : constant;
                        if (random.Next(2) == 0) for (int f = 0; f < fileCount; f++) heights[f] = constant;
                        break;
                    default: // a family with a little noise: mostly r >= 0.95
                        var scale = Math.Exp(random.NextDouble() * 4);
                        var noise = random.NextDouble() * 0.3;
                        for (int f = 0; f < fileCount; f++) heights[f] = family[f] * scale * (1 + noise * (random.NextDouble() - 0.5));
                        break;
                }

                var character = new IonFeatureCharacter { IsotopeWeightNumber = random.Next(6) == 0 ? random.Next(1, 3) : (random.Next(4) == 0 ? -1 : 0) };
                if (random.Next(10) == 0) {
                    character.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = random.Next(spotCount), Character = PeakLinkFeatureEnum.Isotope });
                    character.IsLinked = true;
                }
                var spot = new AlignmentSpotProperty
                {
                    MasterAlignmentID = id,
                    AlignmentID = id,
                    MassCenter = distinctMasses ? 100 + id : 100 + random.NextDouble(),
                    TimesCenter = new ChromXs(rt),
                    PeakCharacter = character,
                    FeatureFilterStatus = new FeatureFilterStatus { IsBlankFiltered = false },
                    AlignedPeakProperties = heights.Select((h, f) => new AlignmentChromPeakFeature { FileID = f, MasterPeakID = id, PeakID = id, PeakHeightTop = h, ChromXsTop = new ChromXs(rt) }).ToList(),
                };
                spot.HeightAverage = (float)heights.Average();
                if (distinctMasses) spot.PeakCharacter.IsotopeWeightNumber = 0;
                spots.Add(spot);
            }
            return spots;
        }

        /// <summary>Arrays for the coefficient test: ordinary heights, correlated and anticorrelated pairs, and edge values.</summary>
        private static List<double[]> SampleArrays(Random random, int n) {
            double[] Make(Func<int, double> value) => Enumerable.Range(0, n).Select(value).ToArray();
            var baseline = Make(_ => Math.Exp(random.NextDouble() * 10));
            var arrays = new List<double[]>
            {
                baseline,
                Make(i => baseline[i] * 3.7),
                Make(i => baseline[i] * (1 + 0.05 * (random.NextDouble() - 0.5))),
                Make(i => baseline[i] * (1 + 0.4 * (random.NextDouble() - 0.5))),
                Make(i => 1e7 - baseline[i]),
                Make(_ => random.NextDouble() * 1e6),
                Make(_ => random.NextDouble()),
                Make(_ => -random.NextDouble() * 1e3),
                Make(_ => 0d),
                Make(_ => 1234.5),
                Make(_ => 0.1),
                Make(_ => 1e-300),
                Make(i => i % 3 == 0 ? 7d : 2d),
                Make(i => i == n / 2 ? 1e5 : 0d),
                Make(i => i < n / 2 ? 10d : 20d),
                Make(_ => Math.Round(random.NextDouble() * 4)),
                Make(_ => random.NextDouble() * 1e300),
                Make(_ => 1e308),
                Make(i => i % 2 == 0 ? 1e308 : -1e308),
                Make(_ => random.NextDouble() * 1e-300),
                Make(_ => double.Epsilon * random.Next(1, 1000)),
                Make(i => i % 2 == 0 ? double.Epsilon : 0d),
                Make(i => i % 2 == 0 ? 1e300 : 1e-300),
                Make(i => i == 3 ? double.NaN : baseline[i]),
                Make(i => i == 0 ? double.PositiveInfinity : baseline[i]),
                Make(i => i == n - 1 ? double.NegativeInfinity : baseline[i]),
                Make(i => i == 1 ? double.PositiveInfinity : i == 2 ? double.NegativeInfinity : 1d),
                Make(_ => double.NaN),
                Make(_ => double.PositiveInfinity),
            };
            for (int extra = 0; extra < 24; extra++) {
                var scale = Math.Pow(10, random.Next(-5, 12));
                var noise = random.NextDouble();
                arrays.Add(Make(i => baseline[i] * scale * (1 + noise * (random.NextDouble() - 0.5))));
            }
            return arrays;
        }

        private static string Describe(double[] array) => $"length {array.Length}, first {array[0]:R}";

        // BitConverter.SingleToInt32Bits is not in .NET Framework; this file also runs there.
        private static int FloatBits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);

        /// <summary>
        /// Verbatim copy of LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations and
        /// AlignmentSpotVariableCorrelationSearcher at origin/master 3dd53d4c9, the reference the parallel pass must
        /// reproduce.
        /// </summary>
        private static class Oracle
        {
            public static void AssignLinksByIonAbundanceCorrelations(List<AlignmentSpotProperty> alignSpots, float rtMargin) {
                if (alignSpots == null || alignSpots.Count == 0) return;
                if (alignSpots[0].AlignedPeakProperties == null || alignSpots[0].AlignedPeakProperties.Count == 0) return;

                if (alignSpots[0].AlignedPeakProperties.Count > 9) {
                    alignSpots = alignSpots.OrderBy(n => n.TimesCenter.Value).ToList();
                    foreach (var spot in alignSpots) {
                        if (spot.PeakCharacter.IsotopeWeightNumber > 0) continue;
                        var spotRt = spot.TimesCenter.Value;
                        var startScanIndex = SearchCollection.LowerBound(
                            alignSpots,
                            new AlignmentSpotProperty { TimesCenter = new ChromXs(spotRt - rtMargin - 0.01f) },
                            (a, b) => a.TimesCenter.Value.CompareTo(b.TimesCenter.Value)
                            );

                        var searchedSpots = new List<AlignmentSpotProperty>();

                        for (int i = startScanIndex; i < alignSpots.Count; i++) {
                            if (spot.AlignmentID == alignSpots[i].AlignmentID) continue;
                            if (alignSpots[i].TimesCenter.Value < spotRt - rtMargin) continue;
                            if (alignSpots[i].PeakCharacter.IsotopeWeightNumber > 0) continue;
                            if (alignSpots[i].TimesCenter.Value > spotRt + rtMargin) break;

                            searchedSpots.Add(alignSpots[i]);
                        }

                        AlignmentSpotVariableCorrelationSearcher(spot, searchedSpots);
                    }
                }
            }

            private static void AlignmentSpotVariableCorrelationSearcher(AlignmentSpotProperty spot, List<AlignmentSpotProperty> searchedSpots)
            {
                var sampleCount = spot.AlignedPeakProperties.Count;
                var spotPeaks = spot.AlignedPeakProperties;
                var peaks = spotPeaks.Select(peak => peak.PeakHeightTop).ToArray();

                foreach (var searchSpot in searchedSpots) {

                    var searchedSpotPeaks = searchSpot.AlignedPeakProperties;
                    var correlation = BasicMathematics.Coefficient(peaks, searchedSpotPeaks.Select(peak => peak.PeakHeightTop).ToArray());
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
        }
    }
}
