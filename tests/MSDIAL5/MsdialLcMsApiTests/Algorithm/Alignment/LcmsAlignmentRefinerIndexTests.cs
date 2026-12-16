using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests
{
    /// <summary>
    /// The cleanup of <see cref="LcmsAlignmentRefiner"/>, whose existence test now examines the kept spots through an
    /// m/z bucket index, against a verbatim copy of the cleanup it replaced (<see cref="OracleRefiner"/>); and the
    /// whole <see cref="AlignmentRefiner.Refine"/> against an oracle refiner made of the old cleanup and the old link
    /// scans, so that the index of the representative pass is seen to follow the re-sort in SetLinks.
    /// </summary>
    [TestClass]
    public class LcmsAlignmentRefinerIndexTests
    {
        // (seed, spots, MS1 tolerance, RT tolerance); the RT tolerance is capped at 0.1 by the cleanup.
        public static IEnumerable<object[]> CleanupShapes => new[]
        {
            new object[] { 1, 400, 0.015f, 0.05f },
            new object[] { 2, 2000, 0.015f, 0.1f },
            new object[] { 3, 3000, 0.01f, 0.2f },
            new object[] { 4, 1500, 0.005f, 0.075f },
            new object[] { 5, 2500, 0.025f, 0.03f },
            new object[] { 6, 1200, 0.3f, 0.1f },
            new object[] { 7, 2000, 0.015f, 0.0625f },
        };

        [DataTestMethod]
        [DynamicData(nameof(CleanupShapes))]
        public void CleanedSpotsMatchTheOracle(int seed, int spotCount, float ms1Tolerance, float rtTolerance) {
            var param = Parameter(ms1Tolerance, rtTolerance, fileCount: 3);
            var spots = BuildSpots(seed, spotCount, 3, param);

            var oracleProgress = new ProgressRecorder();
            var oracle = new OracleRefiner(param, oracleProgress);
            var expected = oracle.Clean(spots.ToList());
            var expectedRemoved = oracle.RemovedAsIsotopes();

            var actualProgress = new ProgressRecorder();
            var refiner = new TestableRefiner(param, actualProgress);
            var actual = refiner.Clean(spots.ToList());
            var actualRemoved = refiner.RemovedAsIsotopes();

            AssertSameReferences(expected, actual, "cleaned spots");
            AssertSameReferences(expectedRemoved, actualRemoved, "removed isotopes");
            CollectionAssert.AreEqual(oracleProgress.Values, actualProgress.Values, "progress");

            // Guards the data: spots were merged in every pass, isotopes removed, and NaN m/z spots kept.
            var merged = spots.Count - expected.Count - expectedRemoved.Count;
            Assert.IsTrue(merged > spotCount / 20, $"only {merged} spots merged");
            Assert.IsTrue(expectedRemoved.Count > 0, "no isotope removed");
            Assert.IsTrue(expected.Count(s => s.IsReferenceMatched(Evaluator.Instance)) > 0, "no reference-matched spot kept");
            Assert.IsTrue(expected.Any(s => s.MassCenter > 500) && expected.Any(s => s.MassCenter < 500), "one side of m/z 500 only");
            Assert.IsTrue(expected.Any(s => double.IsNaN(s.MassCenter)), "no NaN m/z spot kept");
        }

        [TestMethod]
        public void TheDataExerciseTheExactBoundaries() {
            // Guards the builder: the same cleanup with '<=' in place of '<' (m/z or retention time) must give a
            // different result, so pairs exactly at the tolerance (both sides of m/z 500) and exactly at half the
            // retention-time tolerance occur and decide.
            // Half of 0.0625 is a short binary fraction, so on the 1/64 retention-time grid the differences are exact.
            foreach (var (seed, spotCount, ms1Tolerance, rtTolerance) in new[] { (7, 2000, 0.015f, 0.0625f), (8, 3000, 0.005f, 0.0625f) }) {
                var param = Parameter(ms1Tolerance, rtTolerance, fileCount: 3);
                var spots = BuildSpots(seed, spotCount, 3, param);
                var expected = new OracleRefiner(param, null).Clean(spots.ToList());
                var inclusiveMz = new BoundaryVariantRefiner(param, inclusiveMz: true, inclusiveRt: false).Clean(spots.ToList());
                var inclusiveRt = new BoundaryVariantRefiner(param, inclusiveMz: false, inclusiveRt: true).Clean(spots.ToList());
                Assert.IsFalse(expected.SequenceEqual(inclusiveMz), $"seed {seed}: the m/z boundary never decided");
                Assert.IsFalse(expected.SequenceEqual(inclusiveRt), $"seed {seed}: the retention-time boundary never decided");

                var lowSide = 0; var highSide = 0;
                var ppm = Math.Abs(MolecularFormulaUtility.PpmCalculator(500.00, 500.00 + ms1Tolerance));
                for (int i = 0; i < spots.Count; i++) {
                    var mz = spots[i].MassCenter;
                    var tolerance = mz > 500 ? (float)MolecularFormulaUtility.ConvertPpmToMassAccuracy(mz, ppm) : ms1Tolerance;
                    if (spots.Any(other => Math.Abs(other.MassCenter - mz) == tolerance)) {
                        if (mz > 500) highSide++; else lowSide++;
                    }
                }
                Assert.IsTrue(lowSide > 0 && highSide > 0, $"seed {seed}: pairs exactly at the tolerance: {lowSide} at or below m/z 500, {highSide} above");
            }
        }

        [TestMethod]
        public void CandidatesAreASupersetOfTheMatchingSpots() {
            var random = new Random(11);
            foreach (var width in new[] { 0.015, 0.005, 0.3, 1e-6 }) {
                var kept = new List<AlignmentSpotProperty>();
                var index = new LcmsAlignmentRefiner.CleanedSpotMzIndex(kept, width);
                for (int i = 0; i < 3000; i++) {
                    var spot = new AlignmentSpotProperty { MassCenter = SampleMz(random, kept, width), TimesCenter = new ChromXs(1d), };
                    kept.Add(spot);
                    index.Add(spot);
                }
                foreach (var _ in Enumerable.Range(0, 3000)) {
                    var mz = SampleMz(random, kept, width);
                    var tolerance = (float)(width * Math.Pow(2, random.Next(-2, 6)) * (random.Next(4) == 0 ? 1 : random.NextDouble() * 2));
                    var candidates = new HashSet<AlignmentSpotProperty>(index.Candidates(mz, tolerance));
                    foreach (var spot in kept) {
                        if (Math.Abs(spot.MassCenter - mz) < tolerance) {
                            Assert.IsTrue(candidates.Contains(spot), $"width {width}, query {mz:R} +/- {tolerance:R}: {spot.MassCenter:R} missing");
                        }
                    }
                }
            }
        }

        [TestMethod]
        public void QueriesThatCannotBeBucketedGetTheWholeKeptList() {
            var kept = new List<AlignmentSpotProperty>();
            var index = new LcmsAlignmentRefiner.CleanedSpotMzIndex(kept, 0.015);
            foreach (var mz in new[] { 100d, 100.01, 600d, double.NaN, double.PositiveInfinity, 1e20 }) {
                var spot = new AlignmentSpotProperty { MassCenter = mz, TimesCenter = new ChromXs(1d), };
                kept.Add(spot);
                index.Add(spot);
            }
            Assert.AreSame(kept, index.Candidates(double.NaN, 0.015));
            Assert.AreSame(kept, index.Candidates(double.PositiveInfinity, 0.015));
            Assert.AreSame(kept, index.Candidates(100, double.PositiveInfinity));
            Assert.AreSame(kept, index.Candidates(100, double.NaN));
            Assert.AreSame(kept, index.Candidates(100, 0));
            Assert.AreSame(kept, index.Candidates(100, -1));
            Assert.AreSame(kept, index.Candidates(1e20, 0.015));
            Assert.AreSame(kept, index.Candidates(100, 0.015 * LcmsAlignmentRefiner.CleanedSpotMzIndex.MaxBucketsPerQuery));
            Assert.AreSame(kept, new LcmsAlignmentRefiner.CleanedSpotMzIndex(kept, 0).Candidates(100, 0.015));
            Assert.AreSame(kept, new LcmsAlignmentRefiner.CleanedSpotMzIndex(kept, double.NaN).Candidates(100, 0.015));

            // A bucketed query gets its buckets plus the spots kept out of the bucket arithmetic (NaN, infinite, huge).
            var candidates = index.Candidates(100, 0.015);
            Assert.AreNotSame(kept, candidates);
            CollectionAssert.AreEquivalent(new[] { kept[0], kept[1], kept[3], kept[4], kept[5] }, candidates);
        }

        // --- the whole refinement ---

        public static IEnumerable<object[]> RefineShapes => new[]
        {
            new object[] { 21, 1500, 4, 0.015f, 0.1f },
            new object[] { 22, 2500, 9, 0.01f, 0.05f },
            new object[] { 23, 1200, 1, 0.015f, 0.1f },
            new object[] { 24, 1000, 12, 0.015f, 0.1f },
        };

        [DataTestMethod]
        [DynamicData(nameof(RefineShapes))]
        public void RefineMatchesTheOracle(int seed, int spotCount, int fileCount, float ms1Tolerance, float rtTolerance) {
            var param = Parameter(ms1Tolerance, rtTolerance, fileCount);
            var expectedSpots = BuildSpots(seed, spotCount, fileCount, param);
            var actualSpots = BuildSpots(seed, spotCount, fileCount, param);

            var oracle = new OracleRefiner(param, null);
            var (expected, expectedIds) = oracle.Refine(expectedSpots);
            var refiner = new LcmsAlignmentRefiner(param, new IupacDatabase(), Evaluator.Instance, null);
            var (actual, actualIds) = refiner.Refine(actualSpots);

            CollectionAssert.AreEqual(expectedIds, actualIds, "ids");
            AssertSame(Snapshot(expected), Snapshot(actual), $"seed {seed}");
            AssertSame(Snapshot(oracle.RemovedIsotopeSpots!), Snapshot(refiner.RemovedIsotopeSpots!), $"seed {seed}: removed isotopes");

            // Guards the data: links of every kind the scans write, and adducts set by them.
            var links = expected.SelectMany(s => s.PeakCharacter.PeakLinks).ToList();
            Assert.IsTrue(links.Count(l => l.Character == PeakLinkFeatureEnum.Adduct) > 10, "few adduct links");
            Assert.IsTrue(links.Count(l => l.Character == PeakLinkFeatureEnum.ChromSimilar || l.Character == PeakLinkFeatureEnum.FoundInUpperMsMs) > 10, "few other links");
            Assert.IsTrue(oracle.RemovedIsotopeSpots!.Count > 0, "no isotope removed");
        }

        // --- helpers ---

        private static MsdialLcmsParameter Parameter(float ms1Tolerance, float rtTolerance, int fileCount) {
            return new MsdialLcmsParameter
            {
                Ms1AlignmentTolerance = ms1Tolerance,
                RetentionTimeAlignmentTolerance = rtTolerance,
                OnlyReportTopHitInMspSearch = false,
                OnlyReportTopHitInTextDBSearch = false,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = false,
                FileID_AnalysisFileType = Enumerable.Range(0, fileCount).ToDictionary(f => f, _ => AnalysisFileType.Sample),
                FileID_ClassName = Enumerable.Range(0, fileCount).ToDictionary(f => f, _ => "A"),
                IonMode = IonMode.Positive,
            };
        }

        private static double SampleMz(Random random, List<AlignmentSpotProperty> kept, double width) {
            switch (random.Next(6)) {
                case 0 when kept.Count > 0:
                    var other = kept[random.Next(kept.Count)].MassCenter;
                    return double.IsNaN(other) || double.IsInfinity(other) ? 300 : other + (random.Next(3) - 1) * width * random.Next(4);
                case 1: return Math.Round(100 + random.NextDouble() * 1500, 2);
                case 2: return -random.NextDouble() * 10;
                default: return 50 + random.NextDouble() * 2000;
            }
        }

        private static void AssertSameReferences(List<AlignmentSpotProperty> expected, List<AlignmentSpotProperty> actual, string context) {
            Assert.AreEqual(expected.Count, actual.Count, $"{context}: count");
            for (int i = 0; i < expected.Count; i++) {
                if (!ReferenceEquals(expected[i], actual[i])) {
                    Assert.Fail($"{context}: position {i}: expected spot {expected[i].MasterAlignmentID}, actual spot {actual[i].MasterAlignmentID}");
                }
            }
        }

        private static List<string> Snapshot(List<AlignmentSpotProperty> spots) {
            return spots.Select(spot =>
                $"{spot.AlignmentID}|{spot.MasterAlignmentID}|{spot.AdductType?.AdductIonName}|{spot.PeakCharacter.AdductType?.AdductIonName}|{spot.PeakCharacter.Charge}|{spot.PeakCharacter.IsLinked}|{spot.PeakCharacter.PeakGroupID}|"
                + string.Join(",", spot.PeakCharacter.PeakLinks.Select(link => $"{link.LinkedPeakID}:{link.Character}"))).ToList();
        }

        private static List<string> Snapshot(IReadOnlyList<RemovedIsotopeSpot> spots) {
            return spots.Select(spot => string.Join("|", new object?[]
            {
                spot.Mz.ToString("R", CultureInfo.InvariantCulture), spot.Time.ToString("R", CultureInfo.InvariantCulture), spot.HeightAverage.ToString("R", CultureInfo.InvariantCulture),
                spot.IsotopeWeightNumber, spot.IsotopeParentPeakID, spot.RepresentativeFileID, spot.RepresentativePeakID, spot.RepresentativeHeight, spot.ParentMz, spot.ParentHeight,
            })).ToList();
        }

        private static void AssertSame(List<string> expected, List<string> actual, string context) {
            Assert.AreEqual(expected.Count, actual.Count, $"{context}: count");
            for (int i = 0; i < expected.Count; i++) {
                if (expected[i] != actual[i]) {
                    Assert.Fail($"{context}: position {i} differs: expected '{expected[i]}', actual '{actual[i]}'");
                }
            }
        }

        /// <summary>
        /// A deterministic spot table for the cleanup and the whole refinement:
        /// <list type="bullet">
        /// <item>m/z: uniform over 100-1,200; a 0.5 grid (exact duplicates); around and exactly at 500; partners of an
        /// earlier spot exactly at its tolerance (ppm-based above 500), one ulp inside or outside it; a few NaN,
        /// infinite and huge values.</item>
        /// <item>Retention time: a grid of 1/64 with ties; partners exactly at half the RT tolerance (and one ulp off),
        /// where the difference is exact when half the tolerance is a short binary fraction; a few NaN.</item>
        /// <item>Equal HeightAverage values, equal scores, isotopes (removed in the last pass), duplicate AlignmentIDs,
        /// MSP results (spectrum match or not), text DB results, and results judged by <see cref="Evaluator"/>.</item>
        /// <item>Per file: two or three spots share each PeakID, -1 and -2 cells, links to negative and absent PeakIDs,
        /// isotope links, and adduct names and charges that both pass and fail the adduct conditions.</item>
        /// </list>
        /// </summary>
        private static List<AlignmentSpotProperty> BuildSpots(int seed, int spotCount, int fileCount, ParameterBase param) {
            var random = new Random(seed);
            var baseTolerance = param.Ms1AlignmentTolerance;
            var rtTolerance = Math.Min(param.RetentionTimeAlignmentTolerance, 0.1);
            var ppm = Math.Abs(MolecularFormulaUtility.PpmCalculator(500.00, 500.00 + baseTolerance));
            Func<double, float> toleranceOf = mz => mz > 500 ? (float)MolecularFormulaUtility.ConvertPpmToMassAccuracy(mz, ppm) : baseTolerance;
            var maxPeakId = Math.Max(4, spotCount / 3);

            var spots = new List<AlignmentSpotProperty>(spotCount);
            for (int id = 0; id < spotCount; id++) {
                double mz, rt;
                var partner = spots.Count > 0 ? spots[random.Next(spots.Count)] : null;
                var mzKind = random.Next(20);
                if (partner != null && !double.IsNaN(partner.MassCenter) && !double.IsInfinity(partner.MassCenter) && partner.MassCenter < 1e6 && mzKind < 7) {
                    var tolerance = (double)toleranceOf(partner.MassCenter);
                    var sign = random.Next(2) == 0 ? 1 : -1;
                    mz = partner.MassCenter + sign * (mzKind < 4 ? tolerance : tolerance * random.NextDouble());
                    var ulps = random.Next(3) - 1;
                    if (ulps != 0) mz = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(mz) + ulps);
                    var partnerRt = partner.TimesCenter.Value;
                    if (double.IsNaN(partnerRt)) partnerRt = 5;
                    rt = partnerRt + (random.Next(2) == 0 ? 1 : -1) * (random.Next(3) == 0 ? rtTolerance * 0.5 : rtTolerance * random.NextDouble());
                    if (random.Next(3) == 0) rt = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(rt) + random.Next(3) - 1);
                }
                else {
                    switch (mzKind) {
                        case 7: mz = 500 + (random.Next(9) - 4) * baseTolerance * 0.5; break;
                        case 8: mz = random.Next(4) == 0 ? 500 : 500 + (random.Next(2) == 0 ? 1 : -1) * (double)toleranceOf(500); break;
                        case 9: mz = 100 + random.Next(2200) * 0.5; break;
                        case 10:
                            var special = random.Next(12);
                            mz = special == 0 ? double.NaN : special == 1 ? double.PositiveInfinity : special == 2 ? 1e20 : 100 + random.NextDouble() * 1100;
                            break;
                        default: mz = 100 + random.NextDouble() * 1100; break;
                    }
                    rt = random.Next(40) == 0 ? double.NaN : 1 + random.Next(320) / 64d; // exact binary fractions
                }
                if (random.Next(60) == 0) mz = double.NaN;

                var cells = new List<AlignmentChromPeakFeature>(fileCount);
                for (int f = 0; f < fileCount; f++) {
                    var kind = random.Next(20);
                    var peakId = kind == 0 ? -1 : kind == 1 ? -2 : random.Next(maxPeakId);
                    var character = new IonFeatureCharacter { AdductType = AdductIon.GetAdductIon(AdductNames[random.Next(AdductNames.Length)]), };
                    var linkCount = random.Next(5);
                    for (int l = 0; l < linkCount; l++) {
                        var key = random.Next(14);
                        character.PeakLinks.Add(new LinkedPeakFeature
                        {
                            LinkedPeakID = key == 0 ? -1 : key == 1 ? -2 : key == 2 ? maxPeakId + random.Next(3) : random.Next(maxPeakId),
                            Character = Characters[random.Next(Characters.Length)],
                        });
                    }
                    cells.Add(new AlignmentChromPeakFeature { FileID = f, FileName = $"file{f}", PeakID = peakId, MasterPeakID = peakId, PeakHeightTop = random.Next(8) * 125d, Mass = mz, ChromXsTop = new ChromXs(rt), PeakCharacter = character, });
                }

                var spot = new AlignmentSpotProperty
                {
                    AlignmentID = random.Next(40) == 0 && id > 0 ? random.Next(id) : id, // a few duplicate IDs
                    MasterAlignmentID = id,
                    MassCenter = mz,
                    TimesCenter = new ChromXs(rt),
                    HeightAverage = random.Next(60) * 10f,
                    RepresentativeFileID = random.Next(fileCount),
                    AlignedPeakProperties = cells,
                    PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = random.Next(7) == 0 ? random.Next(1, 3) : 0, IsotopeParentPeakID = random.Next(maxPeakId), },
                    FeatureFilterStatus = new FeatureFilterStatus { IsBlankFiltered = false },
                };
                switch (random.Next(4)) {
                    case 1: spot.SetAdductType(AdductIon.GetAdductIon(AdductNames[random.Next(AdductNames.Length)])); break;
                    case 2: spot.PeakCharacter.AdductType = AdductIon.GetAdductIon(AdductNames[random.Next(AdductNames.Length)]); break;
                }
                if (random.Next(5) == 0) spot.PeakCharacter.Charge = random.Next(1, 3);

                switch (random.Next(10)) {
                    case 0: // MSP result, spectrum match (reference-matched whatever the evaluator says)
                    case 1: // MSP result without spectrum match, judged by the evaluator through MatchResults
                        var msp = new MsScanMatchResult { TotalScore = random.Next(5) * 0.2f, LibraryID = random.Next(50), IsSpectrumMatch = random.Next(2) == 0, Source = SourceType.MspDB, };
                        spot.MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult> { { 0, msp } };
                        spot.MatchResults.AddResult(msp);
                        break;
                    case 2: // text DB result
                        spot.TextDbBasedMatchResult = new MsScanMatchResult { TotalScore = random.Next(5) * 0.2f, LibraryID = random.Next(10), Source = SourceType.TextDB, };
                        break;
                    case 3:
                    case 4: // judged by the evaluator
                        spot.MatchResults.AddResult(new MsScanMatchResult { TotalScore = random.Next(10) * 0.1f, LibraryID = random.Next(50), Source = SourceType.MspDB, });
                        break;
                }
                spots.Add(spot);
            }
            return spots;
        }

        private static readonly string[] AdductNames = { "", "[M+H]+", "[M+Na]+", "[M+NH4]+", "[M+2H]2+", "[M-H]-", "[2M+H]+", };

        private static readonly PeakLinkFeatureEnum[] Characters =
        {
            PeakLinkFeatureEnum.Adduct, PeakLinkFeatureEnum.Adduct, PeakLinkFeatureEnum.Adduct, PeakLinkFeatureEnum.Isotope,
            PeakLinkFeatureEnum.ChromSimilar, PeakLinkFeatureEnum.FoundInUpperMsMs, PeakLinkFeatureEnum.SameFeature,
        };

        private sealed class Evaluator : IMatchResultEvaluator<MsScanMatchResult>
        {
            public static Evaluator Instance { get; } = new Evaluator();

            public bool IsReferenceMatched(MsScanMatchResult result) => result.TotalScore >= 0.5f;
            public bool IsAnnotationSuggested(MsScanMatchResult result) => result.TotalScore >= 0.3f;
            public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) => results.ToList();
            public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) => results.Where(IsReferenceMatched).ToList();
            public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) => results.Argmax(r => r.TotalScore);
        }

        private sealed class ProgressRecorder : IProgress<int>
        {
            public List<int> Values { get; } = new List<int>();
            public void Report(int value) => Values.Add(value);
        }

        private static List<AlignmentSpotProperty> RemovedAsIsotopes(AlignmentRefiner refiner) {
            var field = typeof(AlignmentRefiner).GetField("_removedAsIsotopes", BindingFlags.NonPublic | BindingFlags.Instance);
            return ((List<AlignmentSpotProperty>)field!.GetValue(refiner)!).ToList();
        }

        /// <summary>The cleanup under test.</summary>
        private sealed class TestableRefiner : LcmsAlignmentRefiner
        {
            public TestableRefiner(MsdialLcmsParameter param, IProgress<int>? progress) : base(param, new IupacDatabase(), Evaluator.Instance, progress) { }
            public List<AlignmentSpotProperty> Clean(List<AlignmentSpotProperty> spots) => GetCleanedSpots(spots);
            public List<AlignmentSpotProperty> RemovedAsIsotopes() => LcmsAlignmentRefinerIndexTests.RemovedAsIsotopes(this);
        }

        /// <summary>
        /// Verbatim copies, at origin/master 3dd53d4c9, of LcmsAlignmentRefiner's GetCleanedSpots, TryMergeToMaster,
        /// SetAlignmentID and SetLinks, and of AlignmentRefiner's AssignLinksByIdentifiedIonFeatures and
        /// AssignLinksByRepresentativeIonFeatures: the reference. The correlation pass (more than 9 files only) is
        /// step 1's, proven against its own oracle in LcmsAlignmentRefinerCorrelationLinksTests.
        /// </summary>
        private class OracleRefiner : AlignmentRefiner
        {
            private IProgress<int>? _progress;
            private readonly bool _skipIonAbundanceCorrelationLinks = false;

            public OracleRefiner(MsdialLcmsParameter param, IProgress<int>? progress) : base(param, new IupacDatabase(), Evaluator.Instance) {
                _progress = progress;
            }

            public List<AlignmentSpotProperty> Clean(List<AlignmentSpotProperty> spots) => GetCleanedSpots(spots);
            public List<AlignmentSpotProperty> RemovedAsIsotopes() => LcmsAlignmentRefinerIndexTests.RemovedAsIsotopes(this);

            protected override List<AlignmentSpotProperty> GetCleanedSpots(List<AlignmentSpotProperty> alignments) {
                var cSpots = new List<AlignmentSpotProperty>();
                var donelist = new HashSet<int>();

                var reporter = ReportProgress.FromRange(_progress, 80.0, 100.0);
                foreach (var spot in alignments.Where(spot => spot.MspID >= 0 && spot.IsReferenceMatched(evaluator)).OrderByDescending(n => n.MspBasedMatchResult.TotalScore)) {
                    TryMergeToMaster(spot, cSpots, donelist, _param);
                }
                reporter.Report(1d, 4d);

                foreach (var spot in alignments.Where(spot => spot.IsReferenceMatched(evaluator)).OrderByDescending(spot => spot.MatchResults.Representative.TotalScore)) {
                    TryMergeToMaster(spot, cSpots, donelist, _param);
                }
                reporter.Report(2d, 4d);

                foreach (var spot in alignments.Where(spot => spot.TextDbID >= 0 && spot.IsReferenceMatched(evaluator)).OrderByDescending(n => n.TextDbBasedMatchResult.TotalScore)) {
                    TryMergeToMaster(spot, cSpots, donelist, _param);
                }
                reporter.Report(3d, 4d);

                foreach (var spot in alignments.OrderByDescending(n => n.HeightAverage)) {
                    if (spot.IsReferenceMatched(evaluator)) continue;
                    if (spot.PeakCharacter.IsotopeWeightNumber > 0) {
                        RecordRemovedAsIsotope(spot);
                        continue;
                    }
                    TryMergeToMaster(spot, cSpots, donelist, _param);
                }
                reporter.Report(4d, 4d);

                return cSpots;
            }

            protected override bool RemovesIsotopeSpots => true;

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
                    LcmsAlignmentRefiner.AssignLinksByIonAbundanceCorrelations(alignments, rtMargin, 1);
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

            private static void TryMergeToMaster(AlignmentSpotProperty spot, List<AlignmentSpotProperty> cSpots, HashSet<int> donelist, ParameterBase param) {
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
                foreach (var cSpot in cSpots.Where(n => Math.Abs(n.MassCenter - spotMz) < ms1Tol)) {
                    var cSpotRt = cSpot.TimesCenter.Value;
                    if (Math.Abs(cSpotRt - spotRt) < rtTol * 0.5) return;
                }
                cSpots.Add(spot);
                donelist.Add(spot.AlignmentID);
            }

            protected new void AssignLinksByIdentifiedIonFeatures(List<AlignmentSpotProperty> cSpots) {
                foreach (var cSpot in cSpots) {
                    if (cSpot.IsReferenceMatched(evaluator)) {

                        var repFileID = cSpot.RepresentativeFileID;
                        var repProp = cSpot.AlignedPeakProperties[repFileID];
                        var repLinks = repProp.PeakCharacter.PeakLinks;

                        for (var i = 0; i < repLinks.Count; i++) {
                            var rLink = repLinks[i];
                            var rLinkID = rLink.LinkedPeakID;
                            var rLinkProp = rLink.Character;
                            if (rLinkProp == PeakLinkFeatureEnum.Isotope) continue; // for isotope tracking
                            foreach (var rSpot in cSpots) {
                                if (rSpot.AlignedPeakProperties[repFileID].PeakID == rLinkID) {
                                    if (rLinkProp == PeakLinkFeatureEnum.Adduct) {
                                        if (rSpot.IsReferenceMatched(evaluator)) {
                                            if (cSpot.AdductType.AdductIonName == rSpot.AdductType.AdductIonName)
                                                continue;
                                        }
                                        else {
                                            rSpot.SetAdductType(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                                        }
                                    }
                                    RegisterLinks(cSpot, rSpot, rLinkProp);
                                    break;
                                }
                            }
                        }
                    }
                }
            }

            protected new void AssignLinksByRepresentativeIonFeatures(List<AlignmentSpotProperty> alignments) {
                foreach (var fcSpot in alignments) {

                    var repFileID = fcSpot.RepresentativeFileID;
                    var repIntensity = fcSpot.AlignedPeakProperties[repFileID].PeakHeightTop;
                    var maxIdx = fcSpot.AlignedPeakProperties.Select(peak => peak.PeakHeightTop).Argmax();
                    if (repIntensity < fcSpot.AlignedPeakProperties[maxIdx].PeakHeightTop) repFileID = maxIdx;

                    var repProp = fcSpot.AlignedPeakProperties[repFileID];
                    var repLinks = repProp.PeakCharacter.PeakLinks;
                    foreach (var rLink in repLinks) {
                        var rLinkID = rLink.LinkedPeakID;
                        var rLinkProp = rLink.Character;
                        if (rLinkProp == PeakLinkFeatureEnum.Isotope) continue; // for isotope labeled tracking
                        foreach (var rSpot in alignments) {
                            if (rSpot.AlignedPeakProperties[repFileID].PeakID == rLinkID) {
                                if (rLinkProp == PeakLinkFeatureEnum.Adduct) {
                                    if (rSpot.PeakCharacter.AdductType.HasAdduct) continue;
                                    var adductCharge = AdductIonParser.GetChargeNumber(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType.AdductIonName);
                                    if (rSpot.PeakCharacter.Charge != adductCharge) continue;
                                    adductCharge = AdductIonParser.GetChargeNumber(fcSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType.AdductIonName);
                                    if (fcSpot.PeakCharacter.Charge != adductCharge) continue;

                                    RegisterLinks(fcSpot, rSpot, rLinkProp);
                                    rSpot.SetAdductType(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                                    if (!fcSpot.AdductType.HasAdduct) {
                                        fcSpot.SetAdductType(fcSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                                    }
                                }
                                else {
                                    RegisterLinks(fcSpot, rSpot, rLinkProp);
                                }
                                break;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// The oracle cleanup with '&lt;=' in place of '&lt;' in one predicate: shows that the data put spots exactly at
        /// the boundaries (<see cref="TheDataExerciseTheExactBoundaries"/>).
        /// </summary>
        private sealed class BoundaryVariantRefiner : OracleRefiner
        {
            private readonly bool _inclusiveMz, _inclusiveRt;

            public BoundaryVariantRefiner(MsdialLcmsParameter param, bool inclusiveMz, bool inclusiveRt) : base(param, null) {
                _inclusiveMz = inclusiveMz;
                _inclusiveRt = inclusiveRt;
            }

            protected override List<AlignmentSpotProperty> GetCleanedSpots(List<AlignmentSpotProperty> alignments) {
                var cSpots = new List<AlignmentSpotProperty>();
                var donelist = new HashSet<int>();
                foreach (var spot in alignments.Where(spot => spot.MspID >= 0 && spot.IsReferenceMatched(evaluator)).OrderByDescending(n => n.MspBasedMatchResult.TotalScore)) Merge(spot, cSpots, donelist);
                foreach (var spot in alignments.Where(spot => spot.IsReferenceMatched(evaluator)).OrderByDescending(spot => spot.MatchResults.Representative.TotalScore)) Merge(spot, cSpots, donelist);
                foreach (var spot in alignments.Where(spot => spot.TextDbID >= 0 && spot.IsReferenceMatched(evaluator)).OrderByDescending(n => n.TextDbBasedMatchResult.TotalScore)) Merge(spot, cSpots, donelist);
                foreach (var spot in alignments.OrderByDescending(n => n.HeightAverage)) {
                    if (spot.IsReferenceMatched(evaluator)) continue;
                    if (spot.PeakCharacter.IsotopeWeightNumber > 0) continue;
                    Merge(spot, cSpots, donelist);
                }
                return cSpots;
            }

            private void Merge(AlignmentSpotProperty spot, List<AlignmentSpotProperty> cSpots, HashSet<int> donelist) {
                if (donelist.Contains(spot.AlignmentID)) return;
                var spotRt = spot.TimesCenter.Value;
                var spotMz = spot.MassCenter;
                var rtTol = Math.Min(_param.RetentionTimeAlignmentTolerance, 0.1);
                var ms1Tol = _param.Ms1AlignmentTolerance;
                var ppm = Math.Abs(MolecularFormulaUtility.PpmCalculator(500.00, 500.00 + ms1Tol));
                if (spotMz > 500) {
                    ms1Tol = (float)MolecularFormulaUtility.ConvertPpmToMassAccuracy(spotMz, ppm);
                }
                foreach (var cSpot in cSpots) {
                    var dMz = Math.Abs(cSpot.MassCenter - spotMz);
                    if (!(_inclusiveMz ? dMz <= ms1Tol : dMz < ms1Tol)) continue;
                    var dRt = Math.Abs(cSpot.TimesCenter.Value - spotRt);
                    if (_inclusiveRt ? dRt <= rtTol * 0.5 : dRt < rtTol * 0.5) return;
                }
                cSpots.Add(spot);
                donelist.Add(spot.AlignmentID);
            }
        }
    }
}
