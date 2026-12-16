using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm.Alignment.Tests
{
    /// <summary>
    /// The two link scans of <see cref="AlignmentRefiner"/> (identified and representative ion features), whose
    /// candidates now come from an <see cref="AlignedPeakIdIndex"/>, against verbatim copies of the scans they replaced
    /// (<see cref="OracleRefiner"/>). LC-MS and IMMS call these methods; DIMS keeps private copies and is not affected.
    /// </summary>
    [TestClass]
    public class AlignmentRefinerLinkIndexTests
    {
        private static readonly string[] AdductNames = { "", "[M+H]+", "[M+Na]+", "[M+NH4]+", "[M+2H]2+", "[M-H]-", "[M+HCOO]-", "[2M+H]+", };

        private static readonly PeakLinkFeatureEnum[] Characters =
        {
            PeakLinkFeatureEnum.Adduct, PeakLinkFeatureEnum.Adduct, PeakLinkFeatureEnum.Adduct, PeakLinkFeatureEnum.Adduct,
            PeakLinkFeatureEnum.Isotope, PeakLinkFeatureEnum.ChromSimilar, PeakLinkFeatureEnum.FoundInUpperMsMs,
            PeakLinkFeatureEnum.CorrelSimilar, PeakLinkFeatureEnum.SameFeature,
        };

        // (seed, spots, files): one file to twelve; two to four spots share each PeakID in a file.
        public static IEnumerable<object[]> Shapes => new[]
        {
            new object[] { 1, 300, 1 },
            new object[] { 2, 800, 3 },
            new object[] { 3, 1500, 7 },
            new object[] { 4, 1200, 12 },
            new object[] { 5, 2000, 4 },
            new object[] { 6, 600, 30 },
        };

        [DataTestMethod]
        [DynamicData(nameof(Shapes))]
        public void BothPassesInTheLcmsOrderMatchTheOracle(int seed, int spotCount, int fileCount) {
            var expected = BuildSpots(seed, spotCount, fileCount);
            var actual = BuildSpots(seed, spotCount, fileCount);
            var before = Snapshot(expected);
            var peakIds = PeakIds(expected);

            RunBothPasses(expected, new OracleRefiner());
            RunBothPasses(actual, new IndexedRefiner());

            AssertSame(Snapshot(expected), Snapshot(actual), $"seed {seed}");
            AssertNotVacuous(before, Snapshot(expected), expected);
            CollectionAssert.AreEqual(peakIds, PeakIds(expected), "the oracle changed a PeakID");
            CollectionAssert.AreEqual(peakIds, PeakIds(actual), "the indexed scans changed a PeakID");
        }

        [DataTestMethod]
        [DynamicData(nameof(Shapes))]
        public void IdentifiedPassAloneMatchesTheOracle(int seed, int spotCount, int fileCount) {
            var expected = BuildSpots(seed, spotCount, fileCount);
            var actual = BuildSpots(seed, spotCount, fileCount);
            new OracleRefiner().AssignLinksByIdentifiedIonFeatures(expected);
            new IndexedRefiner().Identified(actual);
            AssertSame(Snapshot(expected), Snapshot(actual), $"seed {seed}");
        }

        [DataTestMethod]
        [DynamicData(nameof(Shapes))]
        public void RepresentativePassAloneMatchesTheOracle(int seed, int spotCount, int fileCount) {
            var expected = BuildSpots(seed, spotCount, fileCount);
            var actual = BuildSpots(seed, spotCount, fileCount);
            new OracleRefiner().AssignLinksByRepresentativeIonFeatures(expected);
            new IndexedRefiner().Representative(actual);
            AssertSame(Snapshot(expected), Snapshot(actual), $"seed {seed}");
        }

        [TestMethod]
        public void TheDataExerciseContinueAndTheResort() {
            // Guards the builder: a scan that stopped at the first PeakID match, or an index kept across the re-sort,
            // must give a different result on these data, so the tests above would catch either mistake.
            foreach (var (seed, spotCount, fileCount) in new[] { (3, 1500, 7), (5, 2000, 4) }) {
                var expected = BuildSpots(seed, spotCount, fileCount);
                RunBothPasses(expected, new OracleRefiner());
                var expectedSnapshot = Snapshot(expected);

                var firstMatchOnly = BuildSpots(seed, spotCount, fileCount);
                RunBothPasses(firstMatchOnly, new FirstMatchOnlyRefiner());
                CollectionAssert.AreNotEqual(expectedSnapshot, Snapshot(firstMatchOnly), $"seed {seed}: 'continue' past a rejected match never mattered");

                var stale = BuildSpots(seed, spotCount, fileCount);
                var refiner = new IndexedRefiner();
                refiner.Identified(stale);
                var staleIndex = new AlignedPeakIdIndex(stale);
                for (int f = 0; f < fileCount; f++) {
                    foreach (var _ in staleIndex.Find(f, 0)) { } // builds every file's index on the pre-sort order
                }
                Resort(stale);
                refiner.RepresentativeWith(stale, staleIndex);
                CollectionAssert.AreNotEqual(expectedSnapshot, Snapshot(stale), $"seed {seed}: an index kept across the sort gave the same links");
            }
        }

        [TestMethod]
        public void DuplicateAlignmentIdsMatchTheOracle() {
            Func<List<AlignmentSpotProperty>> build = () => {
                var spots = BuildSpots(17, 900, 5);
                for (int i = 0; i + 1 < spots.Count; i += 29) {
                    spots[i + 1].AlignmentID = spots[i].AlignmentID; // RegisterLinks deduplicates by AlignmentID and character
                }
                return spots;
            };
            var expected = build();
            var actual = build();
            RunBothPasses(expected, new OracleRefiner());
            RunBothPasses(actual, new IndexedRefiner());
            AssertSame(Snapshot(expected), Snapshot(actual), "duplicate IDs");
        }

        [TestMethod]
        public void HugeAndNegativePeakIdsMatchTheOracle() {
            // Cells and links with PeakIDs far above the head array's cap, at int.MaxValue, and negative (unfilled -1,
            // gap-filled -2, and -3, which no cell has): all found by the linear scan, exactly as before.
            Func<List<AlignmentSpotProperty>> build = () => {
                var spots = BuildSpots(23, 700, 4);
                var random = new Random(5);
                for (int k = 0; k < 40; k++) {
                    var spot = spots[random.Next(spots.Count)];
                    var f = random.Next(4);
                    var huge = k % 2 == 0 ? int.MaxValue - random.Next(3) : 50_000_000 + random.Next(3);
                    spot.AlignedPeakProperties[f].PeakID = huge;
                    var linker = spots[random.Next(spots.Count)];
                    linker.RepresentativeFileID = f;
                    linker.AlignedPeakProperties[f].PeakCharacter.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = huge, Character = k % 3 == 0 ? PeakLinkFeatureEnum.ChromSimilar : PeakLinkFeatureEnum.Adduct, });
                    linker.AlignedPeakProperties[f].PeakCharacter.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = -1 - (k % 3), Character = PeakLinkFeatureEnum.FoundInUpperMsMs, });
                }
                return spots;
            };
            var expected = build();
            var actual = build();
            RunBothPasses(expected, new OracleRefiner());
            RunBothPasses(actual, new IndexedRefiner());
            AssertSame(Snapshot(expected), Snapshot(actual), "huge and negative IDs");
            Assert.IsTrue(expected.Any(s => s.AlignedPeakProperties.Any(c => c.PeakID >= 50_000_000)) && expected.Any(s => s.PeakCharacter.IsLinked), "the planted IDs or the links are missing");
        }

        [TestMethod]
        public void AFileWithOnlyUnfilledCellsMatchesTheOracle() {
            // A file whose cells are all unfilled or gap-filled: the index has no non-negative key.
            Func<List<AlignmentSpotProperty>> build = () => {
                var spots = BuildSpots(29, 400, 3);
                var random = new Random(3);
                foreach (var spot in spots) {
                    spot.AlignedPeakProperties[1].PeakID = random.Next(2) == 0 ? -1 : -2;
                }
                return spots;
            };
            var expected = build();
            var actual = build();
            RunBothPasses(expected, new OracleRefiner());
            RunBothPasses(actual, new IndexedRefiner());
            AssertSame(Snapshot(expected), Snapshot(actual), "unfilled file");
        }

        [TestMethod]
        public void MissingCellsThrowWhereTheOldScanThrew() {
            // A spot with too few cells, a null cell, a null cell list, and a faulted cell task, each at several
            // positions: the file cannot be indexed, the old linear scan runs, and the same exception surfaces after the
            // same links were written.
            var faults = new Action<AlignmentSpotProperty, int>[]
            {
                (spot, f) => spot.AlignedPeakProperties = spot.AlignedPeakProperties.Take(f).ToList(),
                (spot, f) => spot.AlignedPeakProperties[f] = null,
                (spot, f) => spot.AlignedPeakProperties = null,
                (spot, f) => spot.AlignedPeakPropertiesTask = Task.FromException<List<AlignmentChromPeakFeature>>(new InvalidOperationException("faulted")),
            };
            var thrown = new HashSet<string>();
            for (int faultIndex = 0; faultIndex < faults.Length; faultIndex++) {
                foreach (var position in new[] { 0, 7, 150, 299 }) {
                    foreach (var pass in new[] { "identified", "representative", "both" }) {
                        Func<List<AlignmentSpotProperty>> build = () => {
                            var spots = BuildSpots(31 + position, 300, 4);
                            faults[faultIndex](spots[position], 3);
                            return spots;
                        };
                        var expected = build();
                        var actual = build();
                        var expectedError = Capture(() => RunPass(pass, expected, new OracleRefiner()));
                        var actualError = Capture(() => RunPass(pass, actual, new IndexedRefiner()));
                        var context = $"fault {faultIndex}, position {position}, pass {pass}";
                        Assert.AreEqual(expectedError?.GetType(), actualError?.GetType(), context);
                        AssertSame(Snapshot(expected), Snapshot(actual), context);
                        if (expectedError != null) thrown.Add(expectedError.GetType().Name);
                    }
                }
            }
            // Guards the test: each kind of failure occurred.
            CollectionAssert.IsSubsetOf(new[] { nameof(ArgumentOutOfRangeException), nameof(NullReferenceException), nameof(AggregateException) }, thrown.ToList(), string.Join(", ", thrown));
        }

        [TestMethod]
        public void FindReturnsEveryPositionInListOrder() {
            foreach (var (seed, spotCount, fileCount) in new[] { (41, 500, 3), (42, 1500, 6) }) {
                var spots = BuildSpots(seed, spotCount, fileCount);
                var random = new Random(seed);
                for (int k = 0; k < 10; k++) {
                    spots[random.Next(spots.Count)].AlignedPeakProperties[random.Next(fileCount)].PeakID = k % 2 == 0 ? int.MaxValue : 9_000_000 + k;
                }
                var index = new AlignedPeakIdIndex(spots);
                var maxKey = spotCount / 3 + 4;
                var keys = Enumerable.Range(-4, maxKey + 8).Concat(new[] { int.MinValue, int.MaxValue, 9_000_000, 9_000_001, 9_000_002 }).ToArray();
                int multiple = 0;
                for (int f = 0; f < fileCount; f++) {
                    foreach (var key in keys) {
                        var expected = Enumerable.Range(0, spots.Count).Where(p => spots[p].AlignedPeakProperties[f].PeakID == key).ToList();
                        var actual = new List<int>();
                        foreach (var p in index.Find(f, key)) actual.Add(p);
                        CollectionAssert.AreEqual(expected, actual, $"file {f}, key {key}");
                        if (expected.Count > 1) multiple++;
                        // The head array covers [0, min(max + 1, max(4 x spots, 2^20))); other keys use the linear scan.
                        var max = spots.Max(s => s.AlignedPeakProperties[f].PeakID);
                        var size = Math.Min((long)max + 1, Math.Max(4L * spots.Count, 1L << 20));
                        Assert.AreEqual(key < 0 || key >= size, index.Find(f, key).IsLinearScan, $"file {f}, key {key}: linear scan");
                    }
                }
                Assert.IsTrue(multiple > 100, "few keys with several positions");
            }
        }

        [TestMethod]
        public void FilesAreIndexedOnlyWhenAskedFor() {
            var spots = BuildSpots(43, 300, 8);
            spots[5].AlignedPeakPropertiesTask = Task.FromException<List<AlignmentChromPeakFeature>>(new InvalidOperationException("never read"));
            var index = new AlignedPeakIdIndex(spots); // reads nothing
            Assert.AreEqual(0, index.RequestedFileCount);
            spots[5].AlignedPeakProperties = BuildSpots(43, 300, 8)[5].AlignedPeakProperties;

            foreach (var _ in index.Find(2, 1)) { }
            foreach (var _ in index.Find(2, 7)) { }
            Assert.AreEqual(1, index.RequestedFileCount);
            Assert.AreEqual(1, index.IndexedFileCount);
            foreach (var _ in index.Find(6, -1)) { }
            Assert.AreEqual(2, index.RequestedFileCount);
            Assert.AreEqual(2, index.IndexedFileCount);
        }

        [TestMethod]
        public void AFileWithAMissingCellIsScannedLinearly() {
            var spots = BuildSpots(44, 300, 4);
            spots[100].AlignedPeakProperties = spots[100].AlignedPeakProperties.Take(2).ToList();
            var index = new AlignedPeakIdIndex(spots);

            var key = spots.Take(100).Select(s => s.AlignedPeakProperties[3].PeakID).First(k => k >= 0);
            Assert.IsTrue(index.Find(3, key).IsLinearScan);
            var seen = new List<int>();
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => { foreach (var p in index.Find(3, key)) seen.Add(p); });
            CollectionAssert.AreEqual(Enumerable.Range(0, 100).Where(p => spots[p].AlignedPeakProperties[3].PeakID == key).ToList(), seen);
            Assert.IsTrue(seen.Count > 0, "no position before the missing cell");
            Assert.AreEqual(0, index.IndexedFileCount);

            // The files every spot has are indexed as usual.
            var key1 = spots.Select(s => s.AlignedPeakProperties[1].PeakID).First(k => k >= 0);
            Assert.IsFalse(index.Find(1, key1).IsLinearScan);
            Assert.AreEqual(1, index.IndexedFileCount);
        }

        // --- the passes ---

        private static void RunBothPasses(List<AlignmentSpotProperty> spots, ILinkScans refiner) {
            // As LcmsAlignmentRefiner.SetLinks and ImmsAlignmentRefiner.SetLinks call them (after the correlation pass):
            // the identified pass on the list in its current order, then the representative pass after the re-sort.
            refiner.Identified(spots);
            Resort(spots);
            refiner.Representative(spots);
        }

        private static void RunPass(string pass, List<AlignmentSpotProperty> spots, ILinkScans refiner) {
            switch (pass) {
                case "identified": refiner.Identified(spots); break;
                case "representative": refiner.Representative(spots); break;
                default: RunBothPasses(spots, refiner); break;
            }
        }

        private static void Resort(List<AlignmentSpotProperty> spots) {
            spots.Sort((x, y) => x.HeightAverage.CompareTo(y.HeightAverage));
            spots.Reverse();
        }

        private static Exception? Capture(Action action) {
            try {
                action();
                return null;
            }
            catch (Exception ex) {
                return ex;
            }
        }

        // --- comparison ---

        /// <summary>Per spot in list order: ID, adduct names, charge, IsLinked and the link sequence.</summary>
        private static List<string> Snapshot(List<AlignmentSpotProperty> spots) {
            return spots.Select(spot =>
                $"{spot.AlignmentID}|{spot.AdductType?.AdductIonName}|{spot.PeakCharacter.AdductType?.AdductIonName}|{spot.PeakCharacter.Charge}|{spot.PeakCharacter.IsLinked}|"
                + string.Join(",", spot.PeakCharacter.PeakLinks.Select(link => $"{link.LinkedPeakID}:{link.Character}"))).ToList();
        }

        private static List<int> PeakIds(List<AlignmentSpotProperty> spots) {
            return spots.OrderBy(spot => spot.MasterAlignmentID).SelectMany(spot => spot.AlignedPeakProperties.Select(cell => cell.PeakID)).ToList();
        }

        private static void AssertSame(List<string> expected, List<string> actual, string context) {
            Assert.AreEqual(expected.Count, actual.Count, $"{context}: spot count");
            for (int i = 0; i < expected.Count; i++) {
                if (expected[i] != actual[i]) {
                    Assert.Fail($"{context}: spot {i} differs: expected '{expected[i]}', actual '{actual[i]}'");
                }
            }
        }

        private static void AssertNotVacuous(List<string> before, List<string> after, List<AlignmentSpotProperty> spots) {
            // 'before' is in build order and 'after' in the re-sorted order: compare by AlignmentID (unique here).
            var beforeById = before.ToDictionary(s => s.Substring(0, s.IndexOf('|')));
            var changed = after.Count(s => beforeById[s.Substring(0, s.IndexOf('|'))] != s);
            Assert.IsTrue(changed > spots.Count / 20, $"only {changed} of {spots.Count} spots changed");
            Assert.IsTrue(spots.Any(s => s.PeakCharacter.PeakLinks.Any(l => l.Character == PeakLinkFeatureEnum.Adduct)), "no adduct link");
            Assert.IsTrue(spots.Any(s => s.PeakCharacter.PeakLinks.Any(l => l.Character != PeakLinkFeatureEnum.Adduct)), "no other link");
        }

        // --- the data ---

        /// <summary>
        /// A deterministic spot table: two to four spots share each PeakID in a file, some cells are unfilled (-1) or
        /// gap-filled (-2), links point to negative and absent PeakIDs as well, isotope links are mixed in, adduct
        /// names and charges are drawn from a small set so that the adduct conditions both accept and reject, heights
        /// and HeightAverage values tie, and about half of the spots are reference-matched (through the score
        /// evaluator, a text DB result, or not at all).
        /// </summary>
        internal static List<AlignmentSpotProperty> BuildSpots(int seed, int spotCount, int fileCount) {
            var random = new Random(seed);
            var maxPeakId = Math.Max(4, spotCount / 3);
            var spots = new List<AlignmentSpotProperty>(spotCount);
            for (int s = 0; s < spotCount; s++) {
                var cells = new List<AlignmentChromPeakFeature>(fileCount);
                for (int f = 0; f < fileCount; f++) {
                    var kind = random.Next(20);
                    var peakId = kind == 0 ? -1 : kind == 1 ? -2 : random.Next(maxPeakId);
                    var character = new IonFeatureCharacter { AdductType = AdductIon.GetAdductIon(AdductNames[random.Next(AdductNames.Length)]), };
                    var linkCount = random.Next(5);
                    for (int l = 0; l < linkCount; l++) {
                        character.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = LinkKey(random, maxPeakId), Character = Characters[random.Next(Characters.Length)], });
                    }
                    cells.Add(new AlignmentChromPeakFeature { FileID = f, PeakID = peakId, MasterPeakID = peakId, PeakHeightTop = random.Next(8) * 125d, PeakCharacter = character, });
                }
                var spot = new AlignmentSpotProperty
                {
                    AlignmentID = s,
                    MasterAlignmentID = s,
                    RepresentativeFileID = random.Next(fileCount),
                    MassCenter = 100 + random.Next(50) * 0.5,
                    HeightAverage = random.Next(12) * 10f,
                    AlignedPeakProperties = cells,
                    PeakCharacter = new IonFeatureCharacter(),
                };
                switch (random.Next(4)) {
                    case 1: spot.SetAdductType(AdductIon.GetAdductIon(AdductNames[random.Next(AdductNames.Length)])); break;
                    case 2: spot.PeakCharacter.AdductType = AdductIon.GetAdductIon(AdductNames[random.Next(AdductNames.Length)]); break; // the character only
                    case 3: spot.SetAdductType(AdductIon.GetAdductIon(AdductNames[random.Next(AdductNames.Length)])); spot.PeakCharacter.Charge = random.Next(1, 3); break;
                }
                if (random.Next(5) == 0) spot.PeakCharacter.Charge = random.Next(1, 3);
                if (random.Next(6) == 0) {
                    spot.PeakCharacter.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = random.Next(spotCount), Character = Characters[random.Next(Characters.Length)], });
                    spot.PeakCharacter.IsLinked = true;
                }
                switch (random.Next(6)) {
                    case 0:
                    case 1: spot.MatchResults.AddResult(new MsScanMatchResult { TotalScore = 0.9f, LibraryID = s, Source = SourceType.MspDB, }); break; // matched by the evaluator
                    case 2: spot.MatchResults.AddResult(new MsScanMatchResult { TotalScore = 0.2f, LibraryID = s, Source = SourceType.MspDB, }); break; // rejected by the evaluator
                    case 3: spot.TextDbBasedMatchResult = new MsScanMatchResult { TotalScore = 0.1f, LibraryID = s, Source = SourceType.TextDB, }; break; // matched (text DB)
                }
                spots.Add(spot);
            }
            return spots;
        }

        private static int LinkKey(Random random, int maxPeakId) {
            switch (random.Next(14)) {
                case 0: return -1;
                case 1: return -2;
                case 2: return -3;
                case 3: return maxPeakId + random.Next(4); // above every PeakID
                default: return random.Next(maxPeakId);
            }
        }

        private sealed class ScoreEvaluator : IMatchResultEvaluator<MsScanMatchResult>
        {
            public static ScoreEvaluator Instance { get; } = new ScoreEvaluator();

            public bool IsReferenceMatched(MsScanMatchResult result) => result.TotalScore >= 0.5f;
            public bool IsAnnotationSuggested(MsScanMatchResult result) => false;
            public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();
            public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();
            public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();
        }

        // --- the refiners ---

        private interface ILinkScans
        {
            void Identified(List<AlignmentSpotProperty> spots);
            void Representative(List<AlignmentSpotProperty> spots);
        }

        private abstract class TestRefinerBase : AlignmentRefiner, ILinkScans
        {
            protected TestRefinerBase() : base(new ParameterBase(), new IupacDatabase(), ScoreEvaluator.Instance) { }
            protected override List<AlignmentSpotProperty> GetCleanedSpots(List<AlignmentSpotProperty> alignments) => alignments;
            protected override void SetLinks(List<AlignmentSpotProperty> alignments) { }
            public abstract void Identified(List<AlignmentSpotProperty> spots);
            public abstract void Representative(List<AlignmentSpotProperty> spots);
        }

        /// <summary>The scans under test.</summary>
        private sealed class IndexedRefiner : TestRefinerBase
        {
            public override void Identified(List<AlignmentSpotProperty> spots) => AssignLinksByIdentifiedIonFeatures(spots);
            public override void Representative(List<AlignmentSpotProperty> spots) => AssignLinksByRepresentativeIonFeatures(spots);

            /// <summary>The representative scan with an index given from outside: the mistake the stale-index guard plants.</summary>
            public void RepresentativeWith(List<AlignmentSpotProperty> alignments, AlignedPeakIdIndex spotsByPeakID) {
                foreach (var fcSpot in alignments) {
                    var repFileID = fcSpot.RepresentativeFileID;
                    var repIntensity = fcSpot.AlignedPeakProperties[repFileID].PeakHeightTop;
                    var maxIdx = fcSpot.AlignedPeakProperties.Select(peak => peak.PeakHeightTop).Argmax();
                    if (repIntensity < fcSpot.AlignedPeakProperties[maxIdx].PeakHeightTop) repFileID = maxIdx;
                    var repLinks = fcSpot.AlignedPeakProperties[repFileID].PeakCharacter.PeakLinks;
                    foreach (var rLink in repLinks) {
                        var rLinkID = rLink.LinkedPeakID;
                        var rLinkProp = rLink.Character;
                        if (rLinkProp == PeakLinkFeatureEnum.Isotope) continue;
                        foreach (var position in spotsByPeakID.Find(repFileID, rLinkID)) {
                            var rSpot = alignments[position];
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
        /// Verbatim copies of AlignmentRefiner.AssignLinksByIdentifiedIonFeatures and
        /// AssignLinksByRepresentativeIonFeatures at origin/master 3dd53d4c9: the reference.
        /// </summary>
        private sealed class OracleRefiner : TestRefinerBase
        {
            public override void Identified(List<AlignmentSpotProperty> spots) => AssignLinksByIdentifiedIonFeatures(spots);
            public override void Representative(List<AlignmentSpotProperty> spots) => AssignLinksByRepresentativeIonFeatures(spots);

            public new void AssignLinksByIdentifiedIonFeatures(List<AlignmentSpotProperty> cSpots) {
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

            public new void AssignLinksByRepresentativeIonFeatures(List<AlignmentSpotProperty> alignments) {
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
        /// The oracle with each 'continue' past a rejected match turned into a stop: the 'first match' mistake that
        /// <see cref="TheDataExerciseContinueAndTheResort"/> shows these data would catch.
        /// </summary>
        private sealed class FirstMatchOnlyRefiner : TestRefinerBase
        {
            public override void Identified(List<AlignmentSpotProperty> cSpots) {
                foreach (var cSpot in cSpots) {
                    if (!cSpot.IsReferenceMatched(evaluator)) continue;
                    var repFileID = cSpot.RepresentativeFileID;
                    var repLinks = cSpot.AlignedPeakProperties[repFileID].PeakCharacter.PeakLinks;
                    for (var i = 0; i < repLinks.Count; i++) {
                        var rLink = repLinks[i];
                        if (rLink.Character == PeakLinkFeatureEnum.Isotope) continue;
                        var rSpot = cSpots.FirstOrDefault(s => s.AlignedPeakProperties[repFileID].PeakID == rLink.LinkedPeakID);
                        if (rSpot is null) continue;
                        if (rLink.Character == PeakLinkFeatureEnum.Adduct) {
                            if (rSpot.IsReferenceMatched(evaluator)) {
                                if (cSpot.AdductType.AdductIonName == rSpot.AdductType.AdductIonName) continue;
                            }
                            else {
                                rSpot.SetAdductType(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                            }
                        }
                        RegisterLinks(cSpot, rSpot, rLink.Character);
                    }
                }
            }

            public override void Representative(List<AlignmentSpotProperty> alignments) {
                foreach (var fcSpot in alignments) {
                    var repFileID = fcSpot.RepresentativeFileID;
                    var repIntensity = fcSpot.AlignedPeakProperties[repFileID].PeakHeightTop;
                    var maxIdx = fcSpot.AlignedPeakProperties.Select(peak => peak.PeakHeightTop).Argmax();
                    if (repIntensity < fcSpot.AlignedPeakProperties[maxIdx].PeakHeightTop) repFileID = maxIdx;
                    foreach (var rLink in fcSpot.AlignedPeakProperties[repFileID].PeakCharacter.PeakLinks) {
                        if (rLink.Character == PeakLinkFeatureEnum.Isotope) continue;
                        var rSpot = alignments.FirstOrDefault(s => s.AlignedPeakProperties[repFileID].PeakID == rLink.LinkedPeakID);
                        if (rSpot is null) continue;
                        if (rLink.Character == PeakLinkFeatureEnum.Adduct) {
                            if (rSpot.PeakCharacter.AdductType.HasAdduct) continue;
                            if (rSpot.PeakCharacter.Charge != AdductIonParser.GetChargeNumber(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType.AdductIonName)) continue;
                            if (fcSpot.PeakCharacter.Charge != AdductIonParser.GetChargeNumber(fcSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType.AdductIonName)) continue;
                            RegisterLinks(fcSpot, rSpot, rLink.Character);
                            rSpot.SetAdductType(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                            if (!fcSpot.AdductType.HasAdduct) {
                                fcSpot.SetAdductType(fcSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                            }
                        }
                        else {
                            RegisterLinks(fcSpot, rSpot, rLink.Character);
                        }
                    }
                }
            }
        }
    }
}
