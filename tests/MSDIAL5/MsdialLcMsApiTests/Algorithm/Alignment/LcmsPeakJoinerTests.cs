using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Interfaces;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests
{
    [TestClass()]
    public class LcmsPeakJoinerTests
    {
        [TestMethod]
        public void JoinTest() {
            var rtTol = 1d;
            var mzTol = 0.01;

            var data = new List<List<ChromatogramPeakFeature>>
            {
                new List<ChromatogramPeakFeature>
                {
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(0d), Mass = 100d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(2d + rtTol * 0.9), Mass = 200d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(4d), Mass = 300d + mzTol * 0.9 }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(6d + rtTol * 0.9), Mass = 400d + mzTol * 0.9 }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(8d), Mass = 500d + mzTol * 0.9 }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(8d), Mass = 500d + mzTol * 0.5 }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(10d), Mass = 601d }),
                },
                new List<ChromatogramPeakFeature>
                {
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(0d), Mass = 100d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(2d), Mass = 200d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(4d), Mass = 300d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(6d), Mass = 400d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(8d), Mass = 500d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(10d), Mass = 600d }),
                },
            };
            var files = new List<AnalysisFileBean>
            {
                new AnalysisFileBean { AnalysisFileId = 0 },
                new AnalysisFileBean { AnalysisFileId = 1 },
            };
            var accessor = new StubAccessor(data);
            var evaluator = new FakeEvaluator();

            var joiner = new LcmsPeakJoiner(new() { RetentionTimeAlignmentTolerance = (float)rtTol, Ms1AlignmentTolerance = (float)mzTol }, accessor, evaluator);
            var actual = joiner.Join(files, 1, accessor);

            Debug.WriteLine("data [0]:");
            data[0].ForEach(d => Debug.WriteLine($"\tMass: {d.PrecursorMz}\tRT: {d.ChromXs.RT.Value}"));
            Debug.WriteLine("Result [0]:");
            actual.ForEach(spot => Debug.WriteLine($"\tMass: {spot.AlignedPeakProperties[0]?.Mass}\tRT: {spot.AlignedPeakProperties[0]?.ChromXsTop?.RT.Value}"));
            Debug.WriteLine("data [1]:");
            data[1].ForEach(d => Debug.WriteLine($"\tMass: {d.PrecursorMz}\tRT: {d.ChromXs.RT.Value}"));
            Debug.WriteLine("Result [1]:");
            actual.ForEach(spot => Debug.WriteLine($"\tMass: {spot.AlignedPeakProperties[1]?.Mass}\tRT: {spot.AlignedPeakProperties[1]?.ChromXsTop?.RT.Value}"));

            Assert.AreEqual(7, actual.Count);
            Assert.AreEqual(data[0][0].PrecursorMz, actual[0].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][1].PrecursorMz, actual[1].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][2].PrecursorMz, actual[2].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][3].PrecursorMz, actual[3].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][5].PrecursorMz, actual[4].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][6].PrecursorMz, actual[6].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][0].ChromXs.RT.Value, actual[0].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][1].ChromXs.RT.Value, actual[1].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][2].ChromXs.RT.Value, actual[2].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][3].ChromXs.RT.Value, actual[3].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][5].ChromXs.RT.Value, actual[4].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][6].ChromXs.RT.Value, actual[6].AlignedPeakProperties[0].ChromXsTop.RT.Value);

            Assert.AreEqual(data[1][0].PrecursorMz, actual[0].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][1].PrecursorMz, actual[1].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][2].PrecursorMz, actual[2].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][3].PrecursorMz, actual[3].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][4].PrecursorMz, actual[4].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][5].PrecursorMz, actual[5].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][0].ChromXs.RT.Value, actual[0].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][1].ChromXs.RT.Value, actual[1].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][2].ChromXs.RT.Value, actual[2].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][3].ChromXs.RT.Value, actual[3].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][4].ChromXs.RT.Value, actual[4].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][5].ChromXs.RT.Value, actual[5].AlignedPeakProperties[1].ChromXsTop.RT.Value);
        }

        [TestMethod]
        public void AlignPeaksToMasterTest() {
            var rtTol = 1d;
            var mzTol = 0.01;

            var spots = new List<AlignmentSpotProperty>
            {
                new AlignmentSpotProperty {
                    MassCenter = 799.991d,
                    TimesCenter = new ChromXs(7),
                    AlignedPeakProperties =
                    [
                        new AlignmentChromPeakFeature(),
                    ]
                },
                new AlignmentSpotProperty {
                    MassCenter = 800d,
                    TimesCenter = new ChromXs(5),
                    AlignedPeakProperties =
                    [
                        new AlignmentChromPeakFeature(),
                    ]
                },
            };
            var masters = new List<ChromatogramPeakFeature>
            {
                new ChromatogramPeakFeature
                {
                    PrecursorMz = 799.991d,
                    ChromXs = new ChromXs(7),
                },
                new ChromatogramPeakFeature
                {
                    PrecursorMz = 800d,
                    ChromXs = new ChromXs(5),
                },
            };
            var target = new ChromatogramPeakFeature
            {
                MasterPeakID = 1,
                Name = "Target",
                PrecursorMz = 800d,
                ChromXs = new ChromXs(5),
            };
            var targets = new List<ChromatogramPeakFeature> { target, };

            var accessor = new StubAccessor([]);
            var evaluator = new FakeEvaluator();
            var joiner = new LcmsPeakJoiner(new() { RetentionTimeAlignmentTolerance = (float)rtTol, Ms1AlignmentTolerance = (float)mzTol }, accessor, evaluator);
            joiner.AlignPeaksToMaster(spots, masters, targets, 0);

            Assert.AreEqual(target.MasterPeakID, spots[1].AlignedPeakProperties[0].MasterPeakID);
            Assert.AreEqual(target.Name, spots[1].AlignedPeakProperties[0].Name);
        }

        [TestMethod]
        public void Join_OnlyRefMatched() {
            var rtTol = 1d;
            var mzTol = 0.01;

            var data = new List<List<ChromatogramPeakFeature>>
            {
                new List<ChromatogramPeakFeature>
                {
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(0d), Mass = 100d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(2d + rtTol * 0.9), Mass = 200d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(4d), Mass = 300d + mzTol * 0.9 }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(6d + rtTol * 0.9), Mass = 400d + mzTol * 0.9 }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(8d), Mass = 500d + mzTol * 0.9 }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(8d), Mass = 500d + mzTol * 0.5 }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(10d), Mass = 601d }),
                },
                new List<ChromatogramPeakFeature>
                {
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(0d), Mass = 100d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(2d), Mass = 200d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(4d), Mass = 300d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(6d), Mass = 400d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(8d), Mass = 500d }),
                    new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { ChromXsTop = new ChromXs(10d), Mass = 600d }),
                },
            };
            var files = new List<AnalysisFileBean>
            {
                new AnalysisFileBean { AnalysisFileId = 0 },
                new AnalysisFileBean { AnalysisFileId = 1 },
            };
            var accessor = new StubAccessor(data);
            var evaluator = new FakeEvaluator();

            var parameter = new MsdialCore.Parameter.AlignmentBaseParameter {
                RetentionTimeAlignmentTolerance = (float)rtTol,
                Ms1AlignmentTolerance = (float)mzTol,
                UseRefMatchedPeaksOnly = true,
            };
            var joiner = new LcmsPeakJoiner(parameter, accessor, evaluator);
            var actual = joiner.Join(files, 1, accessor);

            Debug.WriteLine("data [0]:");
            data[0].ForEach(d => Debug.WriteLine($"\tMass: {d.PrecursorMz}\tRT: {d.ChromXs.RT.Value}"));
            Debug.WriteLine("Result [0]:");
            actual.ForEach(spot => Debug.WriteLine($"\tMass: {spot.AlignedPeakProperties[0]?.Mass}\tRT: {spot.AlignedPeakProperties[0]?.ChromXsTop?.RT.Value}"));
            Debug.WriteLine("data [1]:");
            data[1].ForEach(d => Debug.WriteLine($"\tMass: {d.PrecursorMz}\tRT: {d.ChromXs.RT.Value}"));
            Debug.WriteLine("Result [1]:");
            actual.ForEach(spot => Debug.WriteLine($"\tMass: {spot.AlignedPeakProperties[1]?.Mass}\tRT: {spot.AlignedPeakProperties[1]?.ChromXsTop?.RT.Value}"));

            Assert.AreEqual(7, actual.Count);
            Assert.AreEqual(data[0][0].PrecursorMz, actual[0].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][1].PrecursorMz, actual[1].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][2].PrecursorMz, actual[2].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][3].PrecursorMz, actual[3].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][5].PrecursorMz, actual[4].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][6].PrecursorMz, actual[6].AlignedPeakProperties[0].Mass);
            Assert.AreEqual(data[0][0].ChromXs.RT.Value, actual[0].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][1].ChromXs.RT.Value, actual[1].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][2].ChromXs.RT.Value, actual[2].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][3].ChromXs.RT.Value, actual[3].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][5].ChromXs.RT.Value, actual[4].AlignedPeakProperties[0].ChromXsTop.RT.Value);
            Assert.AreEqual(data[0][6].ChromXs.RT.Value, actual[6].AlignedPeakProperties[0].ChromXsTop.RT.Value);

            Assert.AreEqual(data[1][0].PrecursorMz, actual[0].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][1].PrecursorMz, actual[1].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][2].PrecursorMz, actual[2].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][3].PrecursorMz, actual[3].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][4].PrecursorMz, actual[4].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][5].PrecursorMz, actual[5].AlignedPeakProperties[1].Mass);
            Assert.AreEqual(data[1][0].ChromXs.RT.Value, actual[0].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][1].ChromXs.RT.Value, actual[1].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][2].ChromXs.RT.Value, actual[2].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][3].ChromXs.RT.Value, actual[3].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][4].ChromXs.RT.Value, actual[4].AlignedPeakProperties[1].ChromXsTop.RT.Value);
            Assert.AreEqual(data[1][5].ChromXs.RT.Value, actual[5].AlignedPeakProperties[1].ChromXsTop.RT.Value);
        }

        [TestMethod()]
        public void AlignPeaksToMasterOverlapTest() {
            var rtTol = 1d;
            var mzTol = 0.01;
            var spots = new List<AlignmentSpotProperty>
            {
                BuildSpotProperty(100.00d, 10),
                BuildSpotProperty(100.01d, 11),
                BuildSpotProperty(100.02d, 12),
                BuildSpotProperty(100.03d, 13),
            };

            var masters = new List<ChromatogramPeakFeature>
            {
                BuildPeakFeature(0, 100.00d, 10),
                BuildPeakFeature(1, 100.01d, 11),
                BuildPeakFeature(2, 100.02d, 12),
                BuildPeakFeature(3, 100.03d, 13),
            };

            var targets = new List<ChromatogramPeakFeature>
            {
                BuildPeakFeature(1, 100.009d, 11),
                BuildPeakFeature(2, 100.011d, 11.2),
            };

            var evaluator = new FakeEvaluator();
            var accessor = new StubAccessor([]);
            var joiner = new LcmsPeakJoiner(new() { RetentionTimeAlignmentTolerance = (float)rtTol, Ms1AlignmentTolerance = (float)mzTol }, accessor, evaluator);
            joiner.AlignPeaksToMaster(spots, masters, targets, 0);

            Assert.AreEqual(-1, spots[0].AlignedPeakProperties[0].PeakID);
            Assert.AreEqual(1, spots[1].AlignedPeakProperties[0].PeakID);
            Assert.AreEqual(2, spots[2].AlignedPeakProperties[0].PeakID);
            Assert.AreEqual(-1, spots[3].AlignedPeakProperties[0].PeakID);
        }

        [TestMethod()]
        public void AlignPeaksToMasterLetsAPeakJoinAMasterAnEarlierPeakOnlyPassedOver() {
            // The first peak lies within the m/z tolerance of both masters and joins the closer one
            // (100.006); on its way it scores the other (100.000) too. The second peak can only join
            // the master at 100.000, with a lower score than the first peak had there. That master
            // must still take it: the first peak did not join it.
            var rtTol = 1d;
            var mzTol = 0.01;
            var spots = new List<AlignmentSpotProperty>
            {
                BuildSpotProperty(100.000d, 10),
                BuildSpotProperty(100.006d, 10),
            };
            var masters = new List<ChromatogramPeakFeature>
            {
                BuildPeakFeature(0, 100.000d, 10),
                BuildPeakFeature(1, 100.006d, 10),
            };
            var targets = new List<ChromatogramPeakFeature>
            {
                BuildPeakFeature(1, 100.005d, 10),
                BuildPeakFeature(2, 99.994d, 10),
            };

            var evaluator = new FakeEvaluator();
            var accessor = new StubAccessor([]);
            var joiner = new LcmsPeakJoiner(new() { RetentionTimeAlignmentTolerance = (float)rtTol, Ms1AlignmentTolerance = (float)mzTol }, accessor, evaluator);
            joiner.AlignPeaksToMaster(spots, masters, targets, 0);

            Assert.AreEqual(2, spots[0].AlignedPeakProperties[0].PeakID);
            Assert.AreEqual(1, spots[1].AlignedPeakProperties[0].PeakID);
        }

        // The reference file (0) shows only a small peak beside the main peak of the others, as a blank with a little
        // carry-over does. In file 1 that small peak is there too and fits the reference peak best.
        [TestMethod()]
        public void JoinKeepsTheMainPeakBesideASidePeakOfTheReferenceFile() {
            var actual = Join(
                [BuildPeakFeature(0, 806.558d, 2.693d, 2e4)],
                [BuildPeakFeature(0, 806.558d, 2.690d, 3e6), BuildPeakFeature(1, 806.569d, 2.612d, 1e8)],
                [BuildPeakFeature(0, 806.557d, 2.694d, 4e6), BuildPeakFeature(1, 806.569d, 2.615d, 2e8)]);

            Assert.AreEqual(2, actual.Count);
            CollectionAssert.AreEqual(new[] { 0, 0, 0, }, PeakIDs(actual[0]));
            CollectionAssert.AreEqual(new[] { -1, 1, 1, }, PeakIDs(actual[1]));
        }

        [TestMethod()]
        public void JoinDoesNotOpenARowForALowerPeakBesideTheOneThatTookItsPlace() {
            var actual = Join(
                [BuildPeakFeature(0, 806.569d, 2.612d, 1e8)],
                [BuildPeakFeature(0, 806.569d, 2.610d, 1e8), BuildPeakFeature(1, 806.558d, 2.690d, 3e6)]);

            Assert.AreEqual(1, actual.Count);
            CollectionAssert.AreEqual(new[] { 0, 0, }, PeakIDs(actual[0]));
        }

        [TestMethod()]
        public void JoinPutsAPeakThatFitsAFreeRowIntoThatRowHoweverHighItIs() {
            var actual = Join(
                [BuildPeakFeature(0, 806.558d, 2.693d, 2e4)],
                [BuildPeakFeature(0, 806.569d, 2.612d, 1e8)]);

            Assert.AreEqual(1, actual.Count);
            CollectionAssert.AreEqual(new[] { 0, 0, }, PeakIDs(actual[0]));
        }

        // Two peaks of the reference file always had a row each. The peaks of another file are treated the same way.
        [TestMethod()]
        public void JoinGivesTwoNewPeaksOfOneFileARowEach() {
            var actual = Join(
                [BuildPeakFeature(0, 500d, 5d, 1e6)],
                [BuildPeakFeature(0, 806.558d, 2.690d, 3e6), BuildPeakFeature(1, 806.569d, 2.612d, 1e8)]);

            Assert.AreEqual(3, actual.Count);
            CollectionAssert.AreEqual(new[] { 0, -1, }, PeakIDs(actual[0]));
            CollectionAssert.AreEqual(new[] { -1, 0, }, PeakIDs(actual[1]));
            CollectionAssert.AreEqual(new[] { -1, 1, }, PeakIDs(actual[2]));
        }

        // File 1 has a split peak, which opens a second row. The other files show one peak each, at a time that moves.
        [TestMethod()]
        public void JoinDoesNotDivideAnIonBecauseOneFileHasASplitPeak() {
            var actual = Join(
                [BuildPeakFeature(0, 300.1000d, 4.21d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 4.20d, 6e3), BuildPeakFeature(1, 300.1000d, 4.13d, 8e3)],
                [BuildPeakFeature(0, 300.1000d, 4.15d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 4.16d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 4.21d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 4.22d, 1e4)]);

            Assert.AreEqual(1, actual.Count);
            CollectionAssert.AreEqual(new[] { 0, 1, 0, 0, 0, 0, }, PeakIDs(actual[0]));
        }

        // The refiner would keep one of two rows that are 0.04 min apart, and it does not look for the higher one.
        [TestMethod()]
        public void JoinKeepsTheHigherOfTwoPeaksThatAreTooCloseForTwoRows() {
            var actual = Join(
                [BuildPeakFeature(0, 500d, 5d, 1e6)],
                [BuildPeakFeature(0, 784.583d, 2.772d, 1.1e8), BuildPeakFeature(1, 784.583d, 2.812d, 1.5e8)],
                [BuildPeakFeature(0, 784.583d, 2.771d, 1.1e8), BuildPeakFeature(1, 784.583d, 2.811d, 1.5e8)]);

            Assert.AreEqual(2, actual.Count);
            CollectionAssert.AreEqual(new[] { -1, 1, 1, }, PeakIDs(actual[1]));
        }

        // An ion beside the isotope of another one. The refiner drops the row of the isotope, so the two must stay apart.
        [TestMethod()]
        public void JoinKeepsAnIonApartFromTheIsotopeBesideIt() {
            var actual = Join(
                [BuildPeakFeature(0, 784.574d, 2.70d, 5e7, isotope: 2)],
                [BuildPeakFeature(0, 784.574d, 2.70d, 5e7, isotope: 2), BuildPeakFeature(1, 784.583d, 2.74d, 6e7)],
                [BuildPeakFeature(0, 784.574d, 2.70d, 5e7, isotope: 2), BuildPeakFeature(1, 784.583d, 2.74d, 4e7)]);

            Assert.AreEqual(2, actual.Count);
            CollectionAssert.AreEqual(new[] { 0, 0, 0, }, PeakIDs(actual[0]));
            CollectionAssert.AreEqual(new[] { -1, 1, 1, }, PeakIDs(actual[1]));
        }

        // The files 0 and 1 open a row each, 0.16 min apart. File 2 shows both side peaks and the main peak between them.
        // The row of the main peak takes both rows, because the other files show only the main peak.
        [TestMethod()]
        public void JoinTakesTheRowsOnBothSidesOfTheMainPeak() {
            var actual = Join(
                [BuildPeakFeature(0, 300.1000d, 5.000d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 5.160d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 5.000d, 1e4), BuildPeakFeature(1, 300.1000d, 5.085d, 3e4), BuildPeakFeature(2, 300.1000d, 5.160d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 5.085d, 3e4)],
                [BuildPeakFeature(0, 300.1000d, 5.085d, 3e4)],
                [BuildPeakFeature(0, 300.1000d, 5.085d, 3e4)]);

            Assert.AreEqual(1, actual.Count);
            CollectionAssert.AreEqual(new[] { 0, 0, 1, 0, 0, 0, }, PeakIDs(actual[0]));
        }

        // Two rows of the reference file are not touched, as before.
        [TestMethod()]
        public void JoinKeepsTheRowsOfTheReferenceFile() {
            var actual = Join(
                [BuildPeakFeature(0, 300.1000d, 4.21d, 1e4), BuildPeakFeature(1, 300.1000d, 4.13d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 4.21d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 4.13d, 1e4)],
                [BuildPeakFeature(0, 300.1000d, 4.13d, 1e4)]);

            Assert.AreEqual(2, actual.Count);
        }

        private static List<AlignmentSpotProperty> Join(params List<ChromatogramPeakFeature>[] files) {
            var accessor = new StubAccessor([.. files]);
            var joiner = new LcmsPeakJoiner(new() { RetentionTimeAlignmentTolerance = 0.1f, Ms1AlignmentTolerance = 0.015f }, accessor, new FakeEvaluator());
            return joiner.Join([.. files.Select((_, i) => new AnalysisFileBean { AnalysisFileId = i })], 0, accessor);
        }

        private static int[] PeakIDs(AlignmentSpotProperty spot) => spot.AlignedPeakProperties.Select(peak => peak.PeakID).ToArray();

        AlignmentSpotProperty BuildSpotProperty(double mass, double rt) {
            return new AlignmentSpotProperty
            {
                MassCenter = mass,
                TimesCenter = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
                AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                {
                    new AlignmentChromPeakFeature { PeakID = -1, },
                },
            };
        }

        static ChromatogramPeakFeature BuildPeakFeature(int id, double mass, double rt, double height = 0d, int isotope = 0) {
            var peak = new ChromatogramPeakFeature
            {
                PeakID = id,
                PrecursorMz = mass,
                ChromXs = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
                PeakHeightTop = height, };
            peak.PeakCharacter.IsotopeWeightNumber = isotope;
            peak.MatchResults.AddMspResult(100, MsScanMatchResultContainer.UnknownResult);
            return peak;
        }
    }

    class FakeEvaluator : IMatchResultEvaluator<MsScanMatchResult>
    {
        public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) {
            throw new NotImplementedException();
        }

        public bool IsAnnotationSuggested(MsScanMatchResult result) {
            throw new NotImplementedException();
        }

        public bool IsReferenceMatched(MsScanMatchResult result) {
            return result is not null;
        }

        public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) {
            throw new NotImplementedException();
        }

        public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) {
            throw new NotImplementedException();
        }
    }

    class StubAccessor : DataAccessor, IFeatureAccessor<ChromatogramPeakFeature>
    {
        private List<List<ChromatogramPeakFeature>> scans;

        public StubAccessor(List<List<ChromatogramPeakFeature>> scans) {
            this.scans = scans;
        }

        public override ChromatogramPeakInfo AccumulateChromatogram(AlignmentChromPeakFeature peak, AlignmentSpotProperty spot, Ms1Spectra ms1Spectra, float ms1MassTolerance) {
            throw new NotImplementedException();
        }

        List<ChromatogramPeakFeature> IFeatureAccessor<ChromatogramPeakFeature>.GetMSScanProperties(AnalysisFileBean analysisFile) {
            if (analysisFile.AnalysisFileId < scans.Count) {
                return scans[analysisFile.AnalysisFileId];
            }
            return new List<ChromatogramPeakFeature>(0);
        }

        public override List<IMSScanProperty> GetMSScanProperties(AnalysisFileBean analysisFile) {
            var scans = ((IFeatureAccessor<ChromatogramPeakFeature>)this).GetMSScanProperties(analysisFile);
            return new List<IMSScanProperty>(scans);
        }
    }
}