using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.MsdialGcMsApi.Algorithm.Alignment.Tests {
    [TestClass()]
    public class GcmsPeakJoinerTests {
        private const double RiTolerance = 10d;

        private static readonly (double Mz, double Intensity)[] SpectrumA = [(73d, 1000d), (147d, 600d), (221d, 300d), (295d, 150d)];
        private static readonly (double Mz, double Intensity)[] SpectrumB = [(86d, 1000d), (130d, 500d), (174d, 250d), (218d, 120d)];
        // Shares two of SpectrumA's four peaks: an integrated EI similarity to SpectrumA of about 0.67,
        // and the default dot-product cutoffs alone do not call it a match (see the premise test).
        private static readonly (double Mz, double Intensity)[] SpectrumAInPart = [(73d, 1000d), (147d, 600d), (117d, 900d), (191d, 700d), (265d, 400d)];
        // SpectrumA's four peaks with other intensities: the default dot-product cutoffs call it a match.
        private static readonly (double Mz, double Intensity)[] SpectrumAReweighed = [(73d, 1000d), (147d, 250d), (221d, 700d), (295d, 40d)];
        // Four peaks of equal height, and two spectra that each share two of them and nothing with each other.
        private static readonly (double Mz, double Intensity)[] SpectrumC = [(73d, 1000d), (147d, 1000d), (221d, 1000d), (295d, 1000d)];
        private static readonly (double Mz, double Intensity)[] SpectrumCFirstHalf = [(73d, 1000d), (147d, 1000d), (117d, 1000d), (191d, 1000d)];
        private static readonly (double Mz, double Intensity)[] SpectrumCSecondHalf = [(221d, 1000d), (295d, 1000d), (265d, 1000d), (339d, 1000d)];

        private string _directory = string.Empty;

        [TestInitialize]
        public void Initialize() {
            _directory = Path.Combine(Path.GetTempPath(), "GcmsPeakJoinerTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TestCleanup]
        public void Cleanup() {
            if (Directory.Exists(_directory)) {
                Directory.Delete(_directory, recursive: true);
            }
        }

        [TestMethod]
        public void RIJoinerAlignsEveryPeakWhenTheReferenceFileIsNotInRetentionIndexOrder() {
            // The reference file lists the later compound first, so the master list, built from
            // the reference file's RI buckets in insertion order, is not in (RI, Mass) order unless
            // the joiner sorts it before its binary search.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1500d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1000d, height: 1000d, SpectrumB),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumB),
                    CreateFeature(scanId: 1, ri: 1501d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data);

            Assert.AreEqual(2, spots.Count);
            var byRi = spots.OrderBy(s => s.AlignedPeakProperties[0].ChromXsTop.RI.Value).ToArray();
            Assert.AreEqual(1000d, byRi[0].AlignedPeakProperties[0].ChromXsTop.RI.Value);
            Assert.AreEqual(1002d, byRi[0].AlignedPeakProperties[1].ChromXsTop.RI.Value);
            Assert.AreEqual(1500d, byRi[1].AlignedPeakProperties[0].ChromXsTop.RI.Value);
            Assert.AreEqual(1501d, byRi[1].AlignedPeakProperties[1].ChromXsTop.RI.Value);
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.All(p => p.MasterPeakID >= 0)));
        }

        [TestMethod]
        public void RIJoinerKeepsTheBestMatchingPeakOfAFileForASpot() {
            AssertBestMatchingPeakKeptAndTheOtherMadeAMaster(Join(BestMatchingPeakData()));
        }

        [TestMethod]
        public void RTJoinerKeepsTheBestMatchingPeakOfAFileForASpot() {
            // The retention-time version of the case above, with a 0.1 min tolerance.
            AssertBestMatchingPeakKeptAndTheOtherMadeAMaster(Join(BestMatchingPeakData(), AlignmentIndexType.RT));
        }

        // Both peaks of file 1 match the reference file's master; the first is the closer one in RI and so scores higher.
        // A later, weaker peak must not overwrite it in the reference file's spot. Two peaks of one file are two
        // components, and a master covers at most one peak of a file, so the weaker peak becomes a master of its own:
        // its own spot, not a spot lost to its stronger sibling.
        private static List<List<SpectrumFeature>> BestMatchingPeakData() {
            return new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1001d, height: 5000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1008d, height: 1000d, SpectrumA),
                },
            };
        }

        private static void AssertBestMatchingPeakKeptAndTheOtherMadeAMaster(List<AlignmentSpotProperty> spots) {
            Assert.AreEqual(2, spots.Count);
            var byRi = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 1000d, 1008d }, byRi.Select(s => s.TimesCenter.RI.Value).ToArray(), "masters");
            var peak = byRi[0].AlignedPeakProperties[1];
            Assert.AreEqual(0, peak.PeakID);
            Assert.AreEqual(1001d, peak.ChromXsTop.RI.Value);
            Assert.AreEqual(5000d, peak.PeakHeightTop);
            CollectionAssert.AreEqual(new[] { -1, 1 }, byRi[1].AlignedPeakProperties.Select(p => p.PeakID).ToArray());
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void AMasterCoversAtMostOnePeakOfAFile(AlignmentIndexType indexType) {
            // Compound Y is in files 0 and 1, compound X, whose spectrum matches Y's in part (integrated EI similarity
            // about 0.67), in files 1 and 2, 4 RI units (0.04 min) later. File 1's Y takes Y's master; its X, though
            // similar to that master, is not covered by it and becomes the master of X, which file 2's X then joins.
            // Had Y's master covered both of file 1's peaks, X would have had no master: in file 1 it would have lost
            // the spot to Y, and in file 2 it would have sat in Y's spot.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1004d, height: 1000d, SpectrumAInPart),
                },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1004d, height: 1000d, SpectrumAInPart), },
            };

            var spots = Join(data, indexType);

            Assert.AreEqual(2, spots.Count);
            var byRi = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 1000d, 1004d }, byRi.Select(s => s.TimesCenter.RI.Value).ToArray(), "masters");
            CollectionAssert.AreEqual(new[] { 0, 0, -1 }, byRi[0].AlignedPeakProperties.Select(p => p.PeakID).ToArray(), "Y");
            CollectionAssert.AreEqual(new[] { -1, 1, 0 }, byRi[1].AlignedPeakProperties.Select(p => p.PeakID).ToArray(), "X");
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI, false)]
        [DataRow(AlignmentIndexType.RI, true)]
        [DataRow(AlignmentIndexType.RT, false)]
        [DataRow(AlignmentIndexType.RT, true)]
        public void TheBestScoringPeakOfAFileTakesAMasterWhateverItsPlaceInTheFile(AlignmentIndexType indexType, bool weakerFirst) {
            // File 1's peaks at RI 1001 and 1008 both match the master at RI 1000; the one at 1001 scores higher. It takes
            // the master whichever of the two the file lists first, and the one at 1008 becomes a master. Taken in file
            // order, the peak at 1008 would take the master when listed first, and the master list would hold 1001.
            var weaker = CreateFeature(scanId: 1, ri: 1008d, height: 1000d, SpectrumA);
            var stronger = CreateFeature(scanId: 0, ri: 1001d, height: 1000d, SpectrumA);
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                weakerFirst ? new List<SpectrumFeature> { weaker, stronger, } : new List<SpectrumFeature> { stronger, weaker, },
            };

            var spots = Join(data, indexType);

            var byRi = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 1000d, 1008d }, byRi.Select(s => s.TimesCenter.RI.Value).ToArray(), "masters");
            Assert.AreEqual(1001d, byRi[0].AlignedPeakProperties[1].ChromXsTop.RI.Value);
            Assert.AreEqual(1008d, byRi[1].AlignedPeakProperties[1].ChromXsTop.RI.Value);
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void TheMasterListDoesNotDependOnTheOrderOfAFilesPeaks(AlignmentIndexType indexType) {
            // Masters at RI 1000 and 1007 from the reference file; file 1 has peaks at 1001, 1003 and 1009, all of one
            // spectrum and each within the tolerance of both masters. The best pairs are 1001-1000 and 1009-1007, which
            // leaves 1003 a master of its own, in every order of the file's peaks. Peaks that took their best free master
            // in file order would give another master list for some orders: 1003 first takes 1000, 1001 then 1007, and
            // 1009 is left.
            var peaks = new[]
            {
                CreateFeature(scanId: 0, ri: 1001d, height: 1000d, SpectrumA),
                CreateFeature(scanId: 1, ri: 1003d, height: 1000d, SpectrumA),
                CreateFeature(scanId: 2, ri: 1009d, height: 1000d, SpectrumA),
            };
            var orders = new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 }, };

            foreach (var order in orders) {
                var data = new List<List<SpectrumFeature>>
                {
                    new List<SpectrumFeature>
                    {
                        CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                        CreateFeature(scanId: 1, ri: 1007d, height: 1000d, SpectrumA),
                    },
                    order.Select(i => peaks[i]).ToList(),
                };

                var spots = Join(data, indexType);

                var byRi = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
                var label = string.Join(",", order);
                CollectionAssert.AreEqual(new[] { 1000d, 1003d, 1007d }, byRi.Select(s => s.TimesCenter.RI.Value).ToArray(), $"masters, order {label}");
                CollectionAssert.AreEqual(new[] { 1001d, 1003d, 1009d }, byRi.Select(s => s.AlignedPeakProperties[1].ChromXsTop.RI.Value).ToArray(), $"file 1, order {label}");
                CollectionAssert.AreEqual(new[] { 0, -1, 1 }, byRi.Select(s => s.AlignedPeakProperties[0].PeakID).ToArray(), $"file 0, order {label}");
            }
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI, false)]
        [DataRow(AlignmentIndexType.RI, true)]
        [DataRow(AlignmentIndexType.RT, false)]
        [DataRow(AlignmentIndexType.RT, true)]
        public void OfTwoPeaksOfAFileThatScoreAMasterAlikeTheOneListedFirstTakesIt(AlignmentIndexType indexType, bool lowerFirst) {
            // File 1's peaks at RI 999 and 1001 (9.99 and 10.01 min) have the master's spectrum and lie 1 RI unit
            // (0.01 min) from it on either side, so they score it exactly alike. The tie goes by the order of the file:
            // the peak listed first takes the master and the other becomes a master, the same on every run.
            var (first, second) = lowerFirst ? (999d, 1001d) : (1001d, 999d);
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: first, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: second, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data, indexType);

            var byRi = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 1000d, second }.OrderBy(ri => ri).ToArray(), byRi.Select(s => s.TimesCenter.RI.Value).ToArray(), "masters");
            var master = spots.Single(s => s.TimesCenter.RI.Value == 1000d);
            CollectionAssert.AreEqual(new[] { 0, 0 }, master.AlignedPeakProperties.Select(p => p.PeakID).ToArray());
            Assert.AreEqual(first, master.AlignedPeakProperties[1].ChromXsTop.RI.Value);
            var added = spots.Single(s => s.TimesCenter.RI.Value == second);
            CollectionAssert.AreEqual(new[] { -1, 1 }, added.AlignedPeakProperties.Select(p => p.PeakID).ToArray());
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI, false)]
        [DataRow(AlignmentIndexType.RI, true)]
        [DataRow(AlignmentIndexType.RT, false)]
        [DataRow(AlignmentIndexType.RT, true)]
        public void APeakThatScoresTwoMastersAlikeTakesTheMasterOfTheEarlierBucket(AlignmentIndexType indexType, bool laterMasterFirst) {
            // Masters at RI 995 and 1005 (9.95 and 10.05 min) with one spectrum, in two buckets (buckets are twice the
            // tolerance wide). File 1's peak at RI 1000 is 5 RI units from both and scores them exactly alike; its peak at
            // RI 1012 is within the tolerance of the master at 1005 only. The tie goes by master order, the earlier bucket
            // first, whatever the order of the reference file: the peak at 1000 takes the master at 995, the one at 1012
            // the master at 1005, and no master is added.
            var earlier = CreateFeature(scanId: laterMasterFirst ? 1 : 0, ri: 995d, height: 1000d, SpectrumA);
            var later = CreateFeature(scanId: laterMasterFirst ? 0 : 1, ri: 1005d, height: 1000d, SpectrumA);
            var data = new List<List<SpectrumFeature>>
            {
                laterMasterFirst ? new List<SpectrumFeature> { later, earlier, } : new List<SpectrumFeature> { earlier, later, },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1012d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data, indexType);

            var byRi = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 995d, 1005d }, byRi.Select(s => s.TimesCenter.RI.Value).ToArray(), "masters");
            CollectionAssert.AreEqual(new[] { 1000d, 1012d }, byRi.Select(s => s.AlignedPeakProperties[1].ChromXsTop.RI.Value).ToArray(), "file 1");
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.All(p => p.MasterPeakID >= 0)));
        }

        [TestMethod]
        public void RTJoinerReplacesAMasterByAnAnnotatedPeakOnlyAfterTheFile() {
            // The unannotated master at 10.00 min is matched to file 1's annotated peak at 10.08 min, which takes its
            // place in the master list. File 1's unannotated peak at 10.15 min is beyond the tolerance of the master at
            // 10.00 min, so no master covers it and it becomes one. Made at once, the replacement put a master at
            // 10.08 min that covered the peak at 10.15 min, which then lost that master's spot to the annotated peak.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1008d, height: 1000d, SpectrumA, annotated: true),
                    CreateFeature(scanId: 1, ri: 1015d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data, AlignmentIndexType.RT, _ => { }, new StubEvaluator());

            var byRt = spots.OrderBy(s => s.TimesCenter.RT.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 1008d, 1015d }, byRt.Select(s => s.TimesCenter.RI.Value).ToArray(), "masters");
            CollectionAssert.AreEqual(new[] { 0, 0 }, byRt[0].AlignedPeakProperties.Select(p => p.PeakID).ToArray());
            CollectionAssert.AreEqual(new[] { -1, 1 }, byRt[1].AlignedPeakProperties.Select(p => p.PeakID).ToArray());
        }

        [TestMethod]
        public void RTJoinerReplacesOnlyTheMasterAnAnnotatedPeakIsMatchedTo() {
            // Unannotated masters at 10.00 and 10.06 min. File 1's unannotated peak at 10.02 min is matched to the
            // first, its annotated peak at 10.05 min to the second, which it replaces. The first master stays: the
            // annotated peak is within the tolerance of it too, but is not matched to it.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1006d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1005d, height: 1000d, SpectrumA, annotated: true),
                },
            };

            var spots = Join(data, AlignmentIndexType.RT, _ => { }, new StubEvaluator());

            var byRt = spots.OrderBy(s => s.TimesCenter.RT.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 1000d, 1005d }, byRt.Select(s => s.TimesCenter.RI.Value).ToArray(), "masters");
            CollectionAssert.AreEqual(new[] { 0, 0 }, byRt[0].AlignedPeakProperties.Select(p => p.PeakID).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 1 }, byRt[1].AlignedPeakProperties.Select(p => p.PeakID).ToArray());
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void RTJoinerKeepsAMasterAnAnnotatedPeakIsNotMatchedTo(bool annotatedFirst) {
            // The unannotated master at 10.00 min is within the tolerance of both of file 1's peaks, an unannotated one
            // at 10.01 min and an annotated one at 10.05 min. The closer peak scores higher and takes the master, so the
            // annotated peak is matched to no master: it replaces none and becomes a master of its own. Had it replaced
            // the first similar unannotated master, the master at 10.00 min would have been gone and the two peaks of
            // file 1 would have had one master between them.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                annotatedFirst
                    ? new List<SpectrumFeature>
                    {
                        CreateFeature(scanId: 0, ri: 1005d, height: 1000d, SpectrumA, annotated: true),
                        CreateFeature(scanId: 1, ri: 1001d, height: 1000d, SpectrumA),
                    }
                    : new List<SpectrumFeature>
                    {
                        CreateFeature(scanId: 0, ri: 1001d, height: 1000d, SpectrumA),
                        CreateFeature(scanId: 1, ri: 1005d, height: 1000d, SpectrumA, annotated: true),
                    },
            };

            var spots = Join(data, AlignmentIndexType.RT, _ => { }, new StubEvaluator());

            var byRt = spots.OrderBy(s => s.TimesCenter.RT.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 1000d, 1005d }, byRt.Select(s => s.TimesCenter.RI.Value).ToArray(), "masters");
            CollectionAssert.AreEqual(new[] { 1000d, 1001d }, byRt[0].AlignedPeakProperties.Select(p => p.ChromXsTop.RI.Value).ToArray());
            Assert.AreEqual(-1, byRt[1].AlignedPeakProperties[0].PeakID);
            Assert.AreEqual(1005d, byRt[1].AlignedPeakProperties[1].ChromXsTop.RI.Value);
            Assert.IsTrue(byRt[1].AlignedPeakProperties[1].MasterPeakID >= 0);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void SpectrumAInPartScoresAbout067OnEIAloneAndPassesNoDotProductCutoff(bool isUseRetentionIndex) {
            // The premise of the threshold tests below. 2 RI units (0.02 min) apart, a retention
            // similarity of 0.98 for either tolerance; with the default factors of 0.5 the total
            // score is about 0.82, while the integrated EI similarity alone is about 0.67. Only two
            // peaks are shared, fewer than the three the dot-product cutoffs need, so only the
            // threshold on the integrated EI similarity decides whether the two match.
            var parameter = new MsRefSearchParameterBase { Ms1Tolerance = .5f, Ms2Tolerance = .5f, MassRangeBegin = 0, MassRangeEnd = 2000, };
            var a = CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA).AnnotatedMSDecResult.MSDecResult;
            var b = CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumAInPart).AnnotatedMSDecResult.MSDecResult;

            var result = MsScanMatching.CompareEIMSScanProperties(a, b, parameter, rtTol: .1, riTol: RiTolerance, eiFactor: .5, riFactor: .5, isUseRetentionIndex: isUseRetentionIndex);

            var ei = MsScanMatching.GetIntegratedSpectraSimilarity(result);
            Assert.IsTrue(ei > .6 && ei < .7, $"integrated EI similarity {ei}");
            Assert.IsTrue(result.TotalScore > .8 && result.TotalScore < .85, $"total score {result.TotalScore}");
            Assert.IsTrue(result.IsRiMatch && result.IsRtMatch);
            Assert.IsFalse(result.IsSpectrumMatch, "the dot-product cutoffs alone do not call it a match");
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void JoinerKeepsSpectraBelowTheSpectrumSimilarityToleranceApart(AlignmentIndexType indexType) {
            // A method file written like an LC-MS one carries an m/z tolerance in "MS1 tolerance for
            // alignment" (0.015). The joiner took its threshold from there, which admits any spectrum
            // within the retention window.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumAInPart), },
            };

            var spots = Join(data, indexType, p => {
                p.AlignmentBaseParam.Ms1AlignmentTolerance = .015f;
                p.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = .9f;
            });

            Assert.AreEqual(2, spots.Count);
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0) == 1));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void JoinerJoinsByTheEISimilarityAboveTheSpectrumSimilarityTolerance(AlignmentIndexType indexType) {
            // Integrated EI similarity about 0.67: joined at 0.6, which a threshold taken from the MS1
            // tolerance (0.9 here) would not do.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumAInPart), },
            };

            var spots = Join(data, indexType, p => {
                p.AlignmentBaseParam.Ms1AlignmentTolerance = .9f;
                p.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = .6f;
            });

            Assert.AreEqual(1, spots.Count);
            Assert.IsTrue(spots[0].AlignedPeakProperties.All(p => p.MasterPeakID >= 0));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI, 0f, 1)]
        [DataRow(AlignmentIndexType.RT, 0f, 1)]
        [DataRow(AlignmentIndexType.RI, .3f, 2)]
        [DataRow(AlignmentIndexType.RT, .3f, 2)]
        public void TheEiCosineToleranceKeepsSpectraWithFewCommonIonsApart(AlignmentIndexType indexType, float cosine, int expected) {
            // The master has one ion, and the peak has it as a small one among others. Seen from the master alone the ion
            // is there, so the integrated EI similarity passes 0.5; the cosine over the ions of both is low.
            var few = new[] { (73d, 1000d), };
            var many = new[] { (73d, 60d), (217d, 1000d), (307d, 900d), (319d, 800d), };
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, few), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1002d, height: 1000d, many), },
            };

            var spots = Join(data, indexType, p => p.EiCosineAlignmentTolerance = cosine);

            Assert.AreEqual(expected, spots.Count);
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void TheEiCosineToleranceLeavesTheSpectraOfOneCompoundTogether(AlignmentIndexType indexType) {
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumAReweighed), },
            };

            var spots = Join(data, indexType, p => p.EiCosineAlignmentTolerance = .4f);

            Assert.AreEqual(1, spots.Count);
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void TheToleranceAppliesToTheEISimilarityNotToTheTotalScore(AlignmentIndexType indexType) {
            // Total score about 0.82, integrated EI similarity about 0.67: kept apart at 0.7, which a
            // threshold on the total score would join.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumAInPart), },
            };

            var spots = Join(data, indexType, p => {
                p.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = .7f;
            });

            Assert.AreEqual(2, spots.Count);
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0) == 1));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void RetentionIsJudgedByItsToleranceAloneAndDoesNotLowerTheSpectrumMatch(AlignmentIndexType indexType) {
            // The same spectrum 9 RI units (0.09 min) away, inside the retention tolerance: retention
            // similarity 0.67, total score 0.83, integrated EI similarity 1.0. Joined at 0.9, which a
            // threshold on the total score would not do.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1009d, height: 1000d, SpectrumA), },
            };

            var spots = Join(data, indexType, p => {
                p.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = .9f;
            });

            Assert.AreEqual(1, spots.Count);
            Assert.IsTrue(spots[0].AlignedPeakProperties.All(p => p.MasterPeakID >= 0));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void TheSameSpectrumBeyondTwiceTheRetentionToleranceIsKeptApart(AlignmentIndexType indexType) {
            // 25 RI units (0.25 min) away: outside both retention tolerances (10 RI units, 0.1 min),
            // and beyond twice them, within which two spots split by retention drift are joined.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1025d, height: 1000d, SpectrumA), },
            };

            var spots = Join(data, indexType, _ => { });

            Assert.AreEqual(2, spots.Count);
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0) == 1));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI, 1010d, 1)]
        [DataRow(AlignmentIndexType.RI, 1010.5d, 2)]
        [DataRow(AlignmentIndexType.RT, 1010d, 1)]
        [DataRow(AlignmentIndexType.RT, 1010.00000005d, 1)]
        [DataRow(AlignmentIndexType.RT, 1010.5d, 2)]
        public void TheRetentionToleranceIncludesItsBoundary(AlignmentIndexType indexType, double ri, int expectedSpots) {
            // The joiner tests retention before it compares spectra, and must apply the rule of the comparison: at most
            // the tolerance apart, the tolerance being the float the setting holds. 10 RI units (0.1 min) apart is
            // within it. 0.1000000005 min apart is beyond 0.1 but within the float 0.1 (0.10000000149), so it is within.
            // 10.5 RI units (0.105 min) apart is beyond it; with the join of spots split by retention drift off, the
            // two peaks stay in two spots.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: ri, height: 1000d, SpectrumA), },
            };

            var spots = Join(data, indexType, p => p.JoinSpotsSplitByRetentionDrift = false);

            Assert.AreEqual(expectedSpots, spots.Count);
            Assert.AreEqual(2, spots.Sum(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0)));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void SpotsOfOneCompoundSplitByRetentionDriftAreJoined(AlignmentIndexType indexType) {
            // 12 RI units (0.12 min) away, outside the retention tolerance: the joiner makes a master
            // of each, and the two spots, with the same spectrum and no file in common, are joined.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 1000d, SpectrumA), },
            };

            var spots = Join(data, indexType, _ => { });

            Assert.AreEqual(1, spots.Count);
            Assert.IsTrue(spots[0].AlignedPeakProperties.All(p => p.MasterPeakID >= 0));
            Assert.AreEqual(1000d, spots[0].AlignedPeakProperties[0].ChromXsTop.RI.Value);
            Assert.AreEqual(1012d, spots[0].AlignedPeakProperties[1].ChromXsTop.RI.Value);
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void SpotsSplitByRetentionDriftAreLeftApartWhenTheJoinIsOff(AlignmentIndexType indexType) {
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 1000d, SpectrumA), },
            };

            var spots = Join(data, indexType, p => p.JoinSpotsSplitByRetentionDrift = false);

            Assert.AreEqual(2, spots.Count);
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0) == 1));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI, 2f, 15d, 1)]
        [DataRow(AlignmentIndexType.RI, 1f, 15d, 2)]
        [DataRow(AlignmentIndexType.RI, 0f, 15d, 2)]
        [DataRow(AlignmentIndexType.RI, 3f, 25d, 2)]
        [DataRow(AlignmentIndexType.RT, 2f, 15d, 1)]
        [DataRow(AlignmentIndexType.RT, 1f, 15d, 2)]
        [DataRow(AlignmentIndexType.RT, 0f, 15d, 2)]
        [DataRow(AlignmentIndexType.RT, 3f, 25d, 2)]
        public void TheJoinWindowIsInMultiplesOfTheRetentionTolerance(AlignmentIndexType indexType, float window, double distance, int expectedSpots) {
            // 15 RI units (0.15 min) apart, 1.5 retention tolerances: within a window of 2, beyond one of 1, and 0 turns
            // the join off. 25 apart are not joined even within a window of 3: the joined spot's centre would be 12.5
            // from each peak, outside the gap filler's re-extraction window of one tolerance.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d + distance, height: 1000d, SpectrumA), },
            };

            var spots = Join(data, indexType, p => p.SplitSpotJoinWindow = window);

            Assert.AreEqual(expectedSpots, spots.Count);
            Assert.AreEqual(2, spots.Sum(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0)), "no detected peak is lost either way");
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void ACompoundSplitThreeWaysIsJoinedOnlyAsFarAsOneReextractionWindowReaches(AlignmentIndexType indexType) {
            // Each file 12 RI units (0.12 min) later than the one before: three masters. The first two spots are joined
            // (centre 1006, both peaks within 10 of it). Joined with the third, the centre would be 1012 and the peaks
            // at 1000 and 1024 would lie outside the window the gap filler re-extracts in, so the third stays apart.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1024d, height: 1000d, SpectrumA), },
            };

            var spots = Join(data, indexType, _ => { });

            Assert.AreEqual(2, spots.Count);
            Assert.AreEqual(3, spots.Sum(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0)), "no detected peak is lost");
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void SpotsAreNotJoinedWhenAPeakWouldLieOutsideTheReextractionWindow(AlignmentIndexType indexType) {
            // Six files near 1000 and two near 1018: masters 18 apart, within the join window of 20. Joined, the
            // centre would be 1004.5 and the gap filler would re-extract within 994.5-1014.5, where the peaks at 1018
            // are not. Two files near 1000 and two near 1012 (centre 1006) are joined.
            List<List<SpectrumFeature>> Data(int near, double far) {
                var data = Enumerable.Range(0, near)
                    .Select(i => new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d + (i % 2), height: 1000d, SpectrumA), })
                    .ToList();
                data.Add(new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: far, height: 1000d, SpectrumA), });
                data.Add(new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: far, height: 1000d, SpectrumA), });
                return data;
            }

            var unbalanced = Join(Data(6, 1018d), indexType, _ => { });
            var balanced = Join(Data(2, 1012d), indexType, _ => { });

            Assert.AreEqual(2, unbalanced.Count);
            Assert.AreEqual(1, balanced.Count);
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void SpotsWithPeaksOfOneFileInBothAreNotJoined(AlignmentIndexType indexType) {
            // File 2 has a peak of this spectrum in each spot: two compounds of one spectrum (isomers),
            // or two components of one, and joining the spots would drop one of file 2's peaks.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1012d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data, indexType, _ => { });

            Assert.AreEqual(2, spots.Count);
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0) == 2));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void SpotsOfSpectraBelowTheDotProductCutoffsAreNotJoined(AlignmentIndexType indexType) {
            // Integrated EI similarity about 0.67, above the GC-MS spectrum similarity tolerance (0.5)
            // that joins features within the retention tolerance, but below the dot-product cutoffs
            // that joining two spots asks for.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 1000d, SpectrumAInPart), },
            };

            var spots = Join(data, indexType, _ => { });

            Assert.AreEqual(2, spots.Count);
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0) == 1));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void SpotsWhoseMastersTheJoinerKeptApartWithinTheToleranceAreNotJoined(AlignmentIndexType indexType) {
            // Two masters 8 RI units (0.08 min) apart, inside the retention tolerance, made two because
            // their spectra share nothing. The taller peak each takes from another file has the same
            // spectrum, which matches both masters in part, so the two spots' representative spectra
            // match. Retention did not keep these spots apart, and they are not joined.
            var parameter = new MsRefSearchParameterBase { Ms1Tolerance = .5f, Ms2Tolerance = .5f, MassRangeBegin = 0, MassRangeEnd = 2000, };
            var isRi = indexType == AlignmentIndexType.RI;
            CompMs.Common.DataObj.Result.MsScanMatchResult Compare((double, double)[] x, (double, double)[] y) => MsScanMatching.CompareEIMSScanProperties(
                CreateFeature(scanId: 0, ri: 1000d, height: 1000d, x).AnnotatedMSDecResult.MSDecResult,
                CreateFeature(scanId: 0, ri: 1000d, height: 1000d, y).AnnotatedMSDecResult.MSDecResult,
                parameter, rtTol: .1, riTol: RiTolerance, eiFactor: .5, riFactor: .5, isUseRetentionIndex: isRi);
            var first = MsScanMatching.GetIntegratedSpectraSimilarity(Compare(SpectrumC, SpectrumCFirstHalf));
            var second = MsScanMatching.GetIntegratedSpectraSimilarity(Compare(SpectrumC, SpectrumCSecondHalf));
            var halves = Compare(SpectrumCFirstHalf, SpectrumCSecondHalf);
            Assert.IsTrue(first > .5 && second > .5, $"the full spectrum matches each half: {first}, {second}");
            Assert.IsTrue(MsScanMatching.GetIntegratedSpectraSimilarity(halves) < .5 && !halves.IsSpectrumMatch, "the halves do not match each other");
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumCFirstHalf), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 999d, height: 5000d, SpectrumC), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1008d, height: 1000d, SpectrumCSecondHalf), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1009d, height: 5000d, SpectrumC), },
            };

            var spots = Join(data, indexType, _ => { });

            Assert.AreEqual(2, spots.Count);
            var byFirstFile = spots.OrderBy(s => s.AlignedPeakProperties[0].MasterPeakID >= 0 ? 0 : 1).ToArray();
            CollectionAssert.AreEqual(new[] { 0, 1 }, byFirstFile[0].AlignedPeakProperties.Where(p => p.MasterPeakID >= 0).Select(p => p.FileID).ToArray());
            CollectionAssert.AreEqual(new[] { 2, 3 }, byFirstFile[1].AlignedPeakProperties.Where(p => p.MasterPeakID >= 0).Select(p => p.FileID).ToArray());
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void TheMasterGapIsJudgedOnTheMSDecRetentionTheJoinerCompares(AlignmentIndexType indexType) {
            // As SpotsWhoseMastersTheJoinerKeptApartWithinTheToleranceAreNotJoined, but file 2's quantified peak tops at
            // 1012: its MSDec retention, 1008, is what the joiner compared with the master at 1000 and found within the
            // tolerance. Read on the quant top the masters would seem 12 apart and the spots would be joined.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumCFirstHalf), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 999d, height: 5000d, SpectrumC), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1008d, height: 1000d, SpectrumCSecondHalf, quantTopRi: 1012d), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1009d, height: 5000d, SpectrumC), },
            };

            var spots = Join(data, indexType, _ => { });

            Assert.AreEqual(2, spots.Count);
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void SpotsBelowTheEISimilarityToleranceAreNotJoined(AlignmentIndexType indexType) {
            // The pair of TheDotProductCutoffsDoNotGrantAMatchBelowTheTolerance (integrated EI similarity about 0.92,
            // dot-product cutoffs passed) 12 RI units (0.12 min) apart. At a tolerance of 0.95 the joiner keeps them
            // apart within the retention tolerance, and joining their spots must not undo that farther away.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 1000d, SpectrumAReweighed), },
            };

            var strict = Join(data, indexType, p => p.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = .95f);
            var gcmsDefault = Join(data, indexType, _ => { });

            Assert.AreEqual(2, strict.Count);
            Assert.AreEqual(1, gcmsDefault.Count, "at the GC-MS default of 0.5 the same pair is joined");
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI, .97f, 2)]
        [DataRow(AlignmentIndexType.RT, .97f, 2)]
        [DataRow(AlignmentIndexType.RI, .9f, 1)]
        [DataRow(AlignmentIndexType.RT, .9f, 1)]
        public void SpotsBelowTheEiCosineToleranceAreNotJoined(AlignmentIndexType indexType, float cosine, int expected) {
            // The same pair, 12 RI units apart; the cosine of the two spectra is about 0.95. Joining their spots must not
            // undo what the joiner would refuse within the retention tolerance.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 1000d, SpectrumAReweighed), },
            };

            var spots = Join(data, indexType, p => p.EiCosineAlignmentTolerance = cosine);

            Assert.AreEqual(expected, spots.Count);
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void MastersKeptApartStayApartAfterOneOfTheirSpotsJoinsAnother(AlignmentIndexType indexType) {
            // Three masters: C at 1000 (file 0), C1st at 1012 (file 1) and C2nd at 1020 (file 2). C1st and C2nd are 8
            // apart, within the tolerance, and two masters because their spectra share nothing. Files 3 and 4 add C
            // to each of them, and file 5 adds C at 1001 to the first. The spots of C (1000) and C1st (1012) are
            // joined. The joined spot still holds the master C1st, which the joiner kept apart from C2nd, so the
            // spot of C2nd is not joined to it in the next round.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumC), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 1000d, SpectrumCFirstHalf), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1020d, height: 1000d, SpectrumCSecondHalf), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1012d, height: 5000d, SpectrumC), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1022d, height: 5000d, SpectrumC), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1001d, height: 1000d, SpectrumC), },
            };

            var spots = Join(data, indexType, _ => { });

            var files = spots.Select(s => s.AlignedPeakProperties.Where(p => p.MasterPeakID >= 0).Select(p => p.FileID).OrderBy(f => f).ToArray())
                .OrderBy(f => f[0]).ToArray();
            Assert.AreEqual(2, files.Length, string.Join(" | ", files.Select(f => string.Join(",", f))));
            CollectionAssert.AreEqual(new[] { 0, 1, 3, 5 }, files[0]);
            CollectionAssert.AreEqual(new[] { 2, 4 }, files[1]);
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void TheGcmsDefaultJoinsAPartlyMatchingSpectrumOfTheSameRetention(AlignmentIndexType indexType) {
            // Integrated EI similarity about 0.67, as two spectra of one compound in two files often
            // score: the GC-MS default (0.5 on the integrated EI similarity) joins them.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumAInPart), },
            };

            var spots = Join(data, indexType, _ => { });

            Assert.AreEqual(.5f, new MsdialGcmsParameter().AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
            Assert.AreEqual(1, spots.Count);
            Assert.IsTrue(spots[0].AlignedPeakProperties.All(p => p.MasterPeakID >= 0));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void TheDotProductCutoffsDoNotGrantAMatchBelowTheTolerance(AlignmentIndexType indexType) {
            // SpectrumA's peaks with other intensities pass the fixed dot-product cutoffs, which set
            // IsSpectrumMatch whatever the tolerance. The joiner reads only the integrated EI similarity
            // (about 0.92 here), so at a tolerance of 0.95 the two stay apart; with the cutoffs OR'ed in they joined.
            var parameter = new MsRefSearchParameterBase { Ms1Tolerance = .5f, Ms2Tolerance = .5f, MassRangeBegin = 0, MassRangeEnd = 2000, };
            var a = CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA).AnnotatedMSDecResult.MSDecResult;
            var b = CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumAReweighed).AnnotatedMSDecResult.MSDecResult;
            var premise = MsScanMatching.CompareEIMSScanProperties(a, b, parameter, rtTol: .1, riTol: RiTolerance, eiFactor: .5, riFactor: .5, isUseRetentionIndex: indexType == AlignmentIndexType.RI);
            var ei = MsScanMatching.GetIntegratedSpectraSimilarity(premise);
            Assert.IsTrue(premise.IsSpectrumMatch, $"the dot-product cutoffs pass: weighted {premise.WeightedDotProduct}, simple {premise.SimpleDotProduct}, reverse {premise.ReverseDotProduct}, matched {premise.MatchedPeaksPercentage} / {premise.MatchedPeaksCount}");
            Assert.IsTrue(ei < .95, $"integrated EI similarity {ei}");
            var selfA = MsScanMatching.GetIntegratedSpectraSimilarity(MsScanMatching.CompareEIMSScanProperties(a, a, parameter, rtTol: .1, riTol: RiTolerance, eiFactor: .5, riFactor: .5, isUseRetentionIndex: indexType == AlignmentIndexType.RI));
            var selfB = MsScanMatching.GetIntegratedSpectraSimilarity(MsScanMatching.CompareEIMSScanProperties(b, b, parameter, rtTol: .1, riTol: RiTolerance, eiFactor: .5, riFactor: .5, isUseRetentionIndex: indexType == AlignmentIndexType.RI));
            // A spectrum compared with itself scores below 1 on the integrated similarity (about 0.99 and 0.97 here),
            // so each feature still joins its own master at 0.95.
            Assert.IsTrue(selfA > .95 && selfB > .95, $"self-similarity {selfA}, {selfB}");
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumAReweighed), },
            };

            var spots = Join(data, indexType, p => {
                p.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = .95f;
            });

            Assert.AreEqual(2, spots.Count);
            Assert.IsTrue(spots.All(s => s.AlignedPeakProperties.Count(p => p.MasterPeakID >= 0) == 1));
        }

        [TestMethod]
        [DataRow(AlignmentIndexType.RI, .9f, 1008d)]
        [DataRow(AlignmentIndexType.RI, .1f, 1000d)]
        [DataRow(AlignmentIndexType.RT, .9f, 1008d)]
        [DataRow(AlignmentIndexType.RT, .1f, 1000d)]
        public void JoinerWeighsTheEISimilarityBySpectrumSimilarityFactor(AlignmentIndexType indexType, float eiFactor, double expectedMasterRi) {
            // The peak of file 1 is similar to both masters: one at the same retention whose spectrum
            // matches in part, one 8 RI units (0.08 min) away with the same spectrum. Which one it
            // joins depends on how the EI similarity is weighed against the retention similarity in
            // the total score that chooses between similar masters.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumAInPart),
                    CreateFeature(scanId: 1, ri: 1008d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature> { CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA), },
            };

            var spots = Join(data, indexType, p => {
                p.AlignmentBaseParam.Ms1AlignmentTolerance = .5f;
                p.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = .5f;
                p.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor = eiFactor;
                p.AlignmentBaseParam.RetentionTimeAlignmentFactor = 1f - eiFactor;
                // At the other extreme, so that a joiner weighing by the MS1 factor joins the other master.
                p.AlignmentBaseParam.Ms1AlignmentFactor = eiFactor > .5f ? 0f : 1f;
            });

            Assert.AreEqual(2, spots.Count);
            var joined = spots.Single(s => s.AlignedPeakProperties[1].MasterPeakID >= 0);
            Assert.AreEqual(expectedMasterRi, joined.AlignedPeakProperties[0].ChromXsTop.RI.Value);
        }

        [TestMethod]
        public void RIJoinerLetsAPeakJoinAMasterAnEarlierPeakOnlyPassedOver() {
            // Two masters with the same spectrum, 6 RI apart. File 1's first peak lies near both and
            // joins the closer one (RI 1006); on its way it scores the farther one (RI 1000) too. Its
            // second peak, at RI 994, can only join the master at RI 1000, with a lower score than the
            // first peak had there. That master must still take it: the first peak did not join it.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1006d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1005d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 994d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data);

            Assert.AreEqual(2, spots.Count);
            var byRi = spots.OrderBy(s => s.AlignedPeakProperties[0].ChromXsTop.RI.Value).ToArray();
            Assert.AreEqual(1, byRi[0].AlignedPeakProperties[1].PeakID, "the peak at RI 994 joins the master at RI 1000");
            Assert.AreEqual(994d, byRi[0].AlignedPeakProperties[1].ChromXsTop.RI.Value);
            Assert.AreEqual(0, byRi[1].AlignedPeakProperties[1].PeakID, "the peak at RI 1005 joins the master at RI 1006");
        }

        [TestMethod]
        public void RTJoinerLetsAPeakJoinAMasterAnEarlierPeakOnlyPassedOver() {
            // The retention-time version of the case above, 0.06 min apart with a 0.1 min tolerance.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1006d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1005d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 994d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data, AlignmentIndexType.RT);

            Assert.AreEqual(2, spots.Count);
            var byRt = spots.OrderBy(s => s.AlignedPeakProperties[0].ChromXsTop.RT.Value).ToArray();
            Assert.AreEqual(1, byRt[0].AlignedPeakProperties[1].PeakID, "the peak at 9.94 min joins the master at 10.00 min");
            Assert.AreEqual(0, byRt[1].AlignedPeakProperties[1].PeakID, "the peak at 10.05 min joins the master at 10.06 min");
        }

        [TestMethod]
        public void RIJoinerLetsAPeakJoinAMasterAnEarlierPeakOnlyPassedOverInRetentionOrder() {
            // The case above with file 1's peaks in ascending RI, the order a file lists them in.
            // The peak at RI 1005 scores both masters and joins the closer one (RI 1006). The peak at
            // RI 1007 scores the master at RI 1006 no higher than the peak that joined it, so it can
            // only join the master at RI 1000, with a lower score there than the first peak had. That
            // master must take it: the first peak did not join it.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1006d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1005d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1007d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data);

            Assert.AreEqual(2, spots.Count);
            var byRi = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
            Assert.AreEqual(1, byRi[0].AlignedPeakProperties[1].PeakID, "the peak at RI 1007 joins the master at RI 1000");
            Assert.AreEqual(1007d, byRi[0].AlignedPeakProperties[1].ChromXsTop.RI.Value);
            Assert.AreEqual(0, byRi[1].AlignedPeakProperties[1].PeakID, "the peak at RI 1005 joins the master at RI 1006");
            Assert.AreEqual(1005d, byRi[1].AlignedPeakProperties[1].ChromXsTop.RI.Value);
        }

        [TestMethod]
        public void RTJoinerLetsAPeakJoinAMasterAnEarlierPeakOnlyPassedOverInRetentionOrder() {
            // The retention-time version of the case above, with a 0.1 min tolerance.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1006d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1005d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1007d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data, AlignmentIndexType.RT);

            Assert.AreEqual(2, spots.Count);
            var byRt = spots.OrderBy(s => s.TimesCenter.RT.Value).ToArray();
            Assert.AreEqual(1, byRt[0].AlignedPeakProperties[1].PeakID, "the peak at 10.07 min joins the master at 10.00 min");
            Assert.AreEqual(0, byRt[1].AlignedPeakProperties[1].PeakID, "the peak at 10.05 min joins the master at 10.06 min");
        }

        [TestMethod]
        public void RIJoinerMakesEachOfTwoSimilarPeaksFirstSeenInANonReferenceFileAMaster() {
            // File 1 has two peaks with the same spectrum, 6 RI apart, that the reference file lacks.
            // Compared with the masters from earlier files only, neither is covered, so both become
            // masters. Had the first become a master at once, the second would have looked covered by
            // it, become no master, and joined no spot.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1500d, height: 1000d, SpectrumB),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1006d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 2, ri: 1500d, height: 1000d, SpectrumB),
                },
            };

            var spots = Join(data);

            Assert.AreEqual(3, spots.Count);
            var byRi = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, byRi.Select(s => s.AlignedPeakProperties[1].PeakID).ToArray());
            CollectionAssert.AreEqual(new[] { -1, -1, 0 }, byRi.Select(s => s.AlignedPeakProperties[0].PeakID).ToArray());
        }

        [TestMethod]
        public void RTJoinerMakesEachOfTwoSimilarPeaksFirstSeenInANonReferenceFileAMaster() {
            // The retention-time version of the case above, 0.06 min apart with a 0.1 min tolerance.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1500d, height: 1000d, SpectrumB),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1006d, height: 1000d, SpectrumA),
                    CreateFeature(scanId: 2, ri: 1500d, height: 1000d, SpectrumB),
                },
            };

            var spots = Join(data, AlignmentIndexType.RT);

            Assert.AreEqual(3, spots.Count);
            var byRt = spots.OrderBy(s => s.TimesCenter.RT.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, byRt.Select(s => s.AlignedPeakProperties[1].PeakID).ToArray());
            CollectionAssert.AreEqual(new[] { -1, -1, 0 }, byRt.Select(s => s.AlignedPeakProperties[0].PeakID).ToArray());
        }

        [TestMethod]
        public void RIJoinerJoinsAPeakWhoseQuantPeakTopIsOutsideTheToleranceWhenItsMSDecRetentionIsInside() {
            // File 1's peak has its MSDec result at RI 1008, within the tolerance (10) of the master at RI 1000, but
            // the top of its quant-mass peak at RI 1012, outside it. The joiner scores the MSDec retention, so the
            // peak covers the master and makes no master of its own; the search window must open on the same
            // retention, or the peak is never compared with that master and joins no spot.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1008d, height: 1000d, SpectrumA, quantTopRi: 1012d),
                },
            };

            var spots = Join(data);

            Assert.AreEqual(1, spots.Count);
            Assert.AreEqual(0, spots[0].AlignedPeakProperties[1].PeakID, "the peak joins the master at RI 1000");
            Assert.AreEqual(1012d, spots[0].AlignedPeakProperties[1].ChromXsTop.RI.Value, "the aligned peak keeps its quant-peak top");
        }

        [TestMethod]
        public void RTJoinerJoinsAPeakWhoseQuantPeakTopIsOutsideTheToleranceWhenItsMSDecRetentionIsInside() {
            // The retention-time version of the case above: MSDec result at 10.08 min, quant-peak top at 10.12 min,
            // master at 10.00 min, tolerance 0.1 min.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1008d, height: 1000d, SpectrumA, quantTopRi: 1012d),
                },
            };

            var spots = Join(data, AlignmentIndexType.RT);

            Assert.AreEqual(1, spots.Count);
            Assert.AreEqual(0, spots[0].AlignedPeakProperties[1].PeakID, "the peak joins the master at 10.00 min");
        }

        [TestMethod]
        public void RIJoinerMakesNoSecondMasterOfAPeakWhoseMSDecRetentionMatchesAMaster() {
            // File 1's peak has its MSDec result at RI 1009, within the tolerance of the master at RI 1000, and the
            // top of its quant-mass peak at RI 1025. Looked up by the quant-peak top it was not near the master,
            // became a second master, and the two files' peaks of one compound ended in two spots.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1009d, height: 1000d, SpectrumA, quantTopRi: 1025d),
                },
            };

            var spots = Join(data);

            Assert.AreEqual(1, spots.Count);
            Assert.AreEqual(0, spots[0].AlignedPeakProperties[0].PeakID);
            Assert.AreEqual(0, spots[0].AlignedPeakProperties[1].PeakID);
        }

        [TestMethod]
        public void RTJoinerMakesNoSecondMasterOfAPeakWhoseMSDecRetentionMatchesAMaster() {
            // The retention-time version of the case above: MSDec result at 10.09 min, quant-peak top at 10.25 min,
            // master at 10.00 min, tolerance 0.1 min.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1009d, height: 1000d, SpectrumA, quantTopRi: 1025d),
                },
            };

            var spots = Join(data, AlignmentIndexType.RT);

            Assert.AreEqual(1, spots.Count);
            Assert.AreEqual(0, spots[0].AlignedPeakProperties[0].PeakID);
            Assert.AreEqual(0, spots[0].AlignedPeakProperties[1].PeakID);
        }

        [DataTestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void JoinerSortsTheMastersOnTheRetentionItSearches(AlignmentIndexType indexType) {
            // Master P: MSDec RI 1000, quant top 1030. Master Q: MSDec RI 1040, quant top 1005, another spectrum.
            // Sorted on the quant top the list is [Q, P]; the search for file 1's peak (MSDec RI 1002) would then start
            // at Q, find it beyond the window and stop before P. Sorted on the MSDec retention it reaches P.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA, quantTopRi: 1030d),
                    CreateFeature(scanId: 1, ri: 1040d, height: 1000d, SpectrumB, quantTopRi: 1005d),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1002d, height: 1000d, SpectrumA),
                },
            };

            var spots = Join(data, indexType);

            Assert.AreEqual(2, spots.Count);
            var p = spots.Single(s => s.AlignedPeakProperties[0].PeakID == 0);
            Assert.AreEqual(0, p.AlignedPeakProperties[1].PeakID, "file 1's peak joins master P");
        }

        [DataTestMethod]
        [DataRow(AlignmentIndexType.RI)]
        [DataRow(AlignmentIndexType.RT)]
        public void JoinerDoesNotStopItsScanOnAQuantPeakTopBeforeTheMSDecRetention(AlignmentIndexType indexType) {
            // File 1's peak has its MSDec result at RI 1008 (within 10 of the master at RI 1000) but its quant-peak top
            // at RI 985. A scan that stopped on the quant top (985 + 10 < 1000) would never compare the master.
            var data = new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1000d, SpectrumA),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1008d, height: 1000d, SpectrumA, quantTopRi: 985d),
                },
            };

            var spots = Join(data, indexType);

            Assert.AreEqual(1, spots.Count);
            Assert.AreEqual(0, spots[0].AlignedPeakProperties[1].PeakID, "the peak joins the master");
        }

        [TestMethod]
        public void RIJoinerMakesAPeakANewMasterOnlyAboveATenthOfAPercentOfTheTallestMaster() {
            AssertMasterHeightFloor(Join(MasterHeightFloorData()));
        }

        [TestMethod]
        public void RTJoinerMakesAPeakANewMasterOnlyAboveATenthOfAPercentOfTheTallestMaster() {
            AssertMasterHeightFloor(Join(MasterHeightFloorData(), AlignmentIndexType.RT));
        }

        // The tallest master before file 1 is the reference file's peak at RI 1000 (height 1,000,000), so the floor
        // for file 1 is 1000. File 1's peak at RI 1500 (height 1000) is not above it and becomes no master; its peaks
        // at RI 2000 (height 10,000,000) and RI 2500 (height 5000) are, and become masters. The floor is not raised by
        // the file's own new masters, so the peak at RI 2500 stays a master although it is below 0.1% of the peak at
        // RI 2000. It is raised for file 2: its peak at RI 3000 (height 5000) is below 10,000 and becomes no master.
        // The floor only bounds new masters: file 1's peak at RI 1001 (height 10) still joins the master at RI 1000,
        // and the reference file's peak at RI 4000 (height 1) is a master. The height compared is the MSDec model
        // peak height, MS-DIAL 4's BasepeakHeight, not the height of the quantified peak (1 for the peak at RI 2500).
        private static List<List<SpectrumFeature>> MasterHeightFloorData() {
            return new List<List<SpectrumFeature>>
            {
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1000d, height: 1_000_000d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 4000d, height: 1d, SpectrumB),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 1001d, height: 10d, SpectrumA),
                    CreateFeature(scanId: 1, ri: 1500d, height: 1000d, SpectrumB),
                    CreateFeature(scanId: 2, ri: 2000d, height: 10_000_000d, SpectrumA),
                    CreateFeature(scanId: 3, ri: 2500d, height: 5000d, SpectrumB, quantPeakHeight: 1d),
                },
                new List<SpectrumFeature>
                {
                    CreateFeature(scanId: 0, ri: 3000d, height: 5000d, SpectrumA),
                },
            };
        }

        private static void AssertMasterHeightFloor(List<AlignmentSpotProperty> spots) {
            var byRetention = spots.OrderBy(s => s.TimesCenter.RI.Value).ToArray();
            CollectionAssert.AreEqual(new[] { 1000d, 2000d, 2500d, 4000d }, byRetention.Select(s => s.TimesCenter.RI.Value).ToArray(),
                "masters: the reference file's two peaks and file 1's peaks at RI 2000 and 2500");
            CollectionAssert.AreEqual(new[] { 0, -1, -1, 1 }, byRetention.Select(s => s.AlignedPeakProperties[0].PeakID).ToArray());
            CollectionAssert.AreEqual(new[] { 0, 2, 3, -1 }, byRetention.Select(s => s.AlignedPeakProperties[1].PeakID).ToArray(),
                "file 1's peak at RI 1001 joins the master at RI 1000");
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1 }, byRetention.Select(s => s.AlignedPeakProperties[2].PeakID).ToArray());
        }

        private List<AlignmentSpotProperty> Join(List<List<SpectrumFeature>> data, AlignmentIndexType indexType = AlignmentIndexType.RI) {
            return Join(data, indexType, _ => { });
        }

        private List<AlignmentSpotProperty> Join(List<List<SpectrumFeature>> data, AlignmentIndexType indexType, Action<MsdialGcmsParameter> configure, IMatchResultEvaluator<MsScanMatchResult>? evaluator = null) {
            var files = new List<AnalysisFileBean>();
            for (int i = 0; i < data.Count; i++) {
                var dcl = Path.Combine(_directory, $"file{i}.dcl");
                MsdecResultsWriter.Write(dcl, data[i].Select(f => f.AnnotatedMSDecResult.MSDecResult).ToList());
                files.Add(new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = $"file{i}", DeconvolutionFilePath = dcl, });
            }
            var parameter = new MsdialGcmsParameter
            {
                AlignmentIndexType = indexType,
                RetentionIndexAlignmentTolerance = (float)RiTolerance,
            };
            parameter.AlignmentBaseParam.RetentionTimeAlignmentTolerance = (float)(RiTolerance / 100d);
            configure(parameter);
            var accessor = new StubAccessor(data);
            var joiner = indexType == AlignmentIndexType.RI
                ? GcmsPeakJoiner.CreateRIJoiner(RiTolerance, parameter, evaluator, refer: null, accessor)
                : GcmsPeakJoiner.CreateRTJoiner(parameter, evaluator, refer: null, accessor);
            return joiner.Join(files, referenceId: 0, null);
        }

        // ri is the retention of the MSDec result (RT is ri / 100 min). quantTopRi is the top of the quantified
        // (quant-mass) chromatogram peak; it is the same as ri unless given. height is the MSDec model peak height;
        // quantPeakHeight, the height of the quantified peak, is the same unless given. An annotated feature carries a
        // library match that StubEvaluator counts as reference matched.
        private static SpectrumFeature CreateFeature(int scanId, double ri, double height, (double Mz, double Intensity)[] spectrum, double? quantTopRi = null, double? quantPeakHeight = null, bool annotated = false) {
            var quantMass = spectrum[0].Mz;
            var top = quantTopRi ?? ri;
            ChromXs Times(double value) => new ChromXs(new RetentionIndex(value)) { RT = new RetentionTime(value / 100d), };
            var msdec = new MSDecResult
            {
                ScanID = scanId,
                RawSpectrumID = scanId,
                ChromXs = Times(ri),
                ModelPeakMz = quantMass,
                ModelPeakHeight = height,
                Spectrum = spectrum.Select(p => new SpectrumPeak(p.Mz, p.Intensity)).ToList(),
            };
            var peak = new BaseChromatogramPeakFeature
            {
                ChromXsLeft = Times(top),
                ChromXsTop = Times(top),
                ChromXsRight = Times(top),
                PeakHeightTop = quantPeakHeight ?? height,
                Mass = quantMass,
            };
            var container = new MsScanMatchResultContainer();
            if (annotated) {
                container.AddResult(new MsScanMatchResult
                {
                    LibraryID = 0,
                    Name = "library entry",
                    AnnotatorID = StubEvaluator.AnnotatorId,
                    Source = SourceType.MspDB,
                    IsSpectrumMatch = true,
                    TotalScore = .9f,
                });
            }
            return new SpectrumFeature(
                new AnnotatedMSDecResult(msdec, container, new MoleculeProperty(), quantMass),
                new QuantifiedChromatogramPeak(peak, new ChromatogramPeakShape(), scanId, scanId, scanId));
        }

        private sealed class StubEvaluator : IMatchResultEvaluator<MsScanMatchResult> {
            public const string AnnotatorId = "msp";

            public bool IsReferenceMatched(MsScanMatchResult result) => result.AnnotatorID == AnnotatorId && result.IsSpectrumMatch;
            public bool IsAnnotationSuggested(MsScanMatchResult result) => false;
            public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) => results.OrderByDescending(r => r.TotalScore).First();
            public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) => results.ToList();
            public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) => results.Where(IsReferenceMatched).ToList();
        }

        private sealed class StubAccessor : IFeatureAccessor<SpectrumFeature> {
            private readonly List<List<SpectrumFeature>> _data;

            public StubAccessor(List<List<SpectrumFeature>> data) {
                _data = data;
            }

            public List<SpectrumFeature> GetMSScanProperties(AnalysisFileBean analysisFile) {
                return _data[analysisFile.AnalysisFileId];
            }

            public ChromatogramPeakInfo AccumulateChromatogram(AlignmentChromPeakFeature peak, AlignmentSpotProperty spot, Ms1Spectra ms1Spectra, float ms1MassTolerance) {
                throw new NotSupportedException();
            }
        }
    }
}
