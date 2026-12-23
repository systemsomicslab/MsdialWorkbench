using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Alignment.Tests
{
    [TestClass()]
    public class SpotFilterTests
    {
        [TestMethod()]
        public void PeakCountFilterTest() {
            ISpotFilter filter = new PeakCountFilter(75f, 4);

            var props = new List<AlignmentSpotProperty>
            {
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                    }
                },

                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                    }
                },

                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1 },
                        new AlignmentChromPeakFeature { MasterPeakID = 2, PeakID = 2 },
                        new AlignmentChromPeakFeature { MasterPeakID = 3, PeakID = 3 },
                    }
                },

                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1 },
                        new AlignmentChromPeakFeature { MasterPeakID = 2, PeakID = 2 },
                        new AlignmentChromPeakFeature { MasterPeakID = 3, PeakID = 3 },
                    }
                },

                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = 0, PeakID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1 },
                        new AlignmentChromPeakFeature { MasterPeakID = -2, PeakID = -2 },
                        new AlignmentChromPeakFeature { MasterPeakID = 3, PeakID = 3 },
                    }
                },
            };

            var expected = new List<AlignmentSpotProperty> { props[0], props[1], props[2], props[3], };

            var actual = filter.Filter(props);

            CollectionAssert.AreEqual(expected, actual.ToList());
        }

        [TestMethod]
        public void QcFilterTest() {
            var file2type = new Dictionary<int, AnalysisFileType>
            {
                { 0, AnalysisFileType.Blank },
                { 1, AnalysisFileType.QC },
                { 2, AnalysisFileType.Sample },
                { 3, AnalysisFileType.Sample },
                { 4, AnalysisFileType.Sample },
                { 5, AnalysisFileType.QC },
            };

            var spots = new List<AlignmentSpotProperty>
            {
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 1 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 2 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 3 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 4 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 5 },
                    },
                },

                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 1 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 2 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 3 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 4 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 5 },
                    },
                },

                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 1 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 2 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 3 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 4 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 5 },
                    },
                },
            };

            var expected = new List<AlignmentSpotProperty> { spots[0], spots[1], };

            ISpotFilter filter = new QcFilter(file2type);
            var actual = filter.Filter(spots);

            CollectionAssert.AreEqual(expected, actual.ToList());
        }

        [TestMethod]
        public void DetectedNumberFilterTest() {
            var file2class = new Dictionary<int, string>
            {
                { 0, "1" },
                { 1, "2" }, { 2, "2" },
                { 3, "3" }, { 4, "3" }, { 5, "3" },
            };
            var percent = 50f;

            var spots = new List<AlignmentSpotProperty>
            {
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 1 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 2 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 3 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 4 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 5 },
                    },
                },

                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 1 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 2 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 3 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 4 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 5 },
                    },
                },

                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 0 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 1 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 2 },
                        new AlignmentChromPeakFeature { MasterPeakID = 1, PeakID = 1, FileID = 3 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 4 },
                        new AlignmentChromPeakFeature { MasterPeakID = -1, PeakID = -1, FileID = 5 },
                    },
                },
            };

            var expected = new List<AlignmentSpotProperty> { spots[0], spots[1] };

            ISpotFilter filter = new DetectedNumberFilter(file2class, percent);
            var actual = filter.Filter(spots).ToList();

            Assert.AreEqual(2, actual.Count);
            CollectionAssert.AreEqual(expected, actual);
        }

        // A peak joined from its file that the gap filler then counted as not detected (the GC-MS gap filler does so for
        // a peak with no signal at the spot's quant mass) keeps its MasterPeakID and has PeakID -2.
        private static AlignmentChromPeakFeature Demoted(int fileID) {
            return new AlignmentChromPeakFeature { MasterPeakID = 5, PeakID = -2, FileID = fileID };
        }

        private static AlignmentChromPeakFeature Detected(int fileID) {
            return new AlignmentChromPeakFeature { MasterPeakID = 5, PeakID = 5, FileID = fileID };
        }

        [TestMethod]
        public void PeakCountFilterDoesNotCountAPeakCountedAsNotDetected() {
            var spot = new AlignmentSpotProperty
            {
                AlignedPeakProperties = new List<AlignmentChromPeakFeature> { Detected(0), Demoted(1), Demoted(2), },
            };

            var actual = new PeakCountFilter(50f, 3).Filter(new[] { spot, }).ToList();

            Assert.AreEqual(0, actual.Count);
        }

        [TestMethod]
        public void QcFilterRejectsAQcPeakCountedAsNotDetected() {
            var file2type = new Dictionary<int, AnalysisFileType>
            {
                { 0, AnalysisFileType.QC },
                { 1, AnalysisFileType.QC },
            };
            var spot = new AlignmentSpotProperty
            {
                AlignedPeakProperties = new List<AlignmentChromPeakFeature> { Detected(0), Demoted(1), },
            };

            var actual = new QcFilter(file2type).Filter(new[] { spot, }).ToList();

            Assert.AreEqual(0, actual.Count);
        }

        [TestMethod]
        public void DetectedNumberFilterDoesNotCountAPeakCountedAsNotDetected() {
            var file2class = new Dictionary<int, string> { { 0, "A" }, { 1, "A" }, { 2, "A" }, { 3, "A" }, };
            var spot = new AlignmentSpotProperty
            {
                AlignedPeakProperties = new List<AlignmentChromPeakFeature> { Detected(0), Demoted(1), Demoted(2), Detected(3), },
            };

            var actual = new DetectedNumberFilter(file2class, 75f).Filter(new[] { spot, }).ToList();

            Assert.AreEqual(0, actual.Count);
        }

        [TestMethod]
        public void CompositeFilterTest() {
            var filter = new CompositeFilter();
            filter.Filters.Add(new MockFilter { X = 2 });
            filter.Filters.Add(new MockFilter { X = 3 });

            var spots = new List<AlignmentSpotProperty>
            {
                new AlignmentSpotProperty(), new AlignmentSpotProperty(), new AlignmentSpotProperty(),
                new AlignmentSpotProperty(), new AlignmentSpotProperty(), new AlignmentSpotProperty(),
                new AlignmentSpotProperty(), new AlignmentSpotProperty(), new AlignmentSpotProperty(),
                new AlignmentSpotProperty(), 
            };

            var expected = new List<AlignmentSpotProperty>
            {
                spots[0], spots[6],
            };
            var actual = filter.Filter(spots).ToList();
            CollectionAssert.AreEqual(expected, actual);
        }

        [TestMethod]
        public void BlankFilterSampleAverageTest() {
            var fileId2analysisType = new Dictionary<int, AnalysisFileType>
            {
                {0, AnalysisFileType.Blank },
                {1, AnalysisFileType.QC },
                {2, AnalysisFileType.Blank },
                {3, AnalysisFileType.Sample },
                {4, AnalysisFileType.Sample },
                {5, AnalysisFileType.Sample },
            };
            var foldChange = 0.1f;
            var blankFiltering = BlankFiltering.SampleAveOverBlankAve;
            var keepRefMatched = true;
            var keepSuggested = true;
            var keepUnknown = false;
            ISpotFilter blankFilter = new BlankFilter(
                fileId2analysisType, foldChange, blankFiltering,
                keepRefMatched, keepSuggested, keepUnknown, new FacadeMatchResultEvaluator());

            var spots = new List<AlignmentSpotProperty>
            {
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=10 },
                    },
                },
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=5 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=15 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=0.9 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=0.5 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=1.5 },
                    },
                },
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=5 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=15 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=0.9 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=0.5 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=2.0 },
                    },
                },
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=0.1 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=20 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=0.4 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=0.5 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=2.0 },
                    },
                },
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=0.1 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=20 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=0.4 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=0.5 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=0.9 },
                    },
                },
            };
            var expected = new List<AlignmentSpotProperty> { spots[0], spots[2], };

            var actual = blankFilter.Filter(spots).ToList();
            Assert.AreEqual(2, actual.Count);
            CollectionAssert.AreEquivalent(expected, actual);
        }

        [TestMethod]
        public void BlankFilterSampleMaxTest() {
            var fileId2analysisType = new Dictionary<int, AnalysisFileType>
            {
                {0, AnalysisFileType.Blank },
                {1, AnalysisFileType.QC },
                {2, AnalysisFileType.Blank },
                {3, AnalysisFileType.Sample },
                {4, AnalysisFileType.Sample },
                {5, AnalysisFileType.Sample },
            };
            var foldChange = 0.1f;
            var blankFiltering = BlankFiltering.SampleMaxOverBlankAve;
            var keepRefMatched = true;
            var keepSuggested = true;
            var keepUnknown = false;
            ISpotFilter blankFilter = new BlankFilter(
                fileId2analysisType, foldChange, blankFiltering,
                keepRefMatched, keepSuggested, keepUnknown, new FacadeMatchResultEvaluator());

            var spots = new List<AlignmentSpotProperty>
            {
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=10 },
                    },
                },
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=5 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=15 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=0.9 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=0.5 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=1.5 },
                    },
                },
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=5 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=15 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=0.9 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=0.5 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=2.0 },
                    },
                },
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=0.1 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=20 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=0.4 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=0.5 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=2.0 },
                    },
                },
                new AlignmentSpotProperty
                {
                    AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                    {
                        new AlignmentChromPeakFeature { FileID=0, PeakHeightTop=0.1 },
                        new AlignmentChromPeakFeature { FileID=1, PeakHeightTop=10 },
                        new AlignmentChromPeakFeature { FileID=2, PeakHeightTop=20 },
                        new AlignmentChromPeakFeature { FileID=3, PeakHeightTop=0.4 },
                        new AlignmentChromPeakFeature { FileID=4, PeakHeightTop=0.5 },
                        new AlignmentChromPeakFeature { FileID=5, PeakHeightTop=0.9 },
                    },
                },
            };
            var expected = new List<AlignmentSpotProperty> { spots[0], spots[1], spots[2], spots[3] };

            var actual = blankFilter.Filter(spots).ToList();
            Assert.AreEqual(4, actual.Count);
            CollectionAssert.AreEquivalent(expected, actual);
        }

        // The blanks are 0 in every row, so a tenth of the smallest height above 0 stands in for their average.
        [TestMethod]
        [DataRow(BlankFiltering.SampleMaxOverBlankAve, 5f, 0d, new[] { 1000d, 1000d, 1000d, 1000d }, false, DisplayName = "max, 5: signal in every sample, limit 500")]
        [DataRow(BlankFiltering.SampleMaxOverBlankAve, 5f, 0d, new[] { 0d, 0d, 0d, 1000d }, false, DisplayName = "max, 5: signal in one sample, limit 500")]
        [DataRow(BlankFiltering.SampleMaxOverBlankAve, 5f, 1000d, new[] { 0d, 0d, 0d, 0d }, true, DisplayName = "max, 5: signal in the QC only, limit 500")]
        [DataRow(BlankFiltering.SampleMaxOverBlankAve, 5f, 0d, new[] { 0d, 0d, 0d, 0d }, true, DisplayName = "max, 5: no signal anywhere, limit 5")]
        [DataRow(BlankFiltering.SampleMaxOverBlankAve, 20f, 0d, new[] { 0d, 0d, 1000d, 1500d }, true, DisplayName = "max, 20: maximum 1500, limit 2000")]
        [DataRow(BlankFiltering.SampleMaxOverBlankAve, 20f, 0d, new[] { 0d, 0d, 1000d, 2500d }, false, DisplayName = "max, 20: maximum 2500, limit 2000")]
        [DataRow(BlankFiltering.SampleAveOverBlankAve, 5f, 0d, new[] { 1000d, 1000d, 1000d, 1000d }, false, DisplayName = "average, 5: average 1000, limit 500")]
        [DataRow(BlankFiltering.SampleAveOverBlankAve, 5f, 0d, new[] { 0d, 0d, 1000d, 1000d }, false, DisplayName = "average, 5: average 500, limit 500")]
        [DataRow(BlankFiltering.SampleAveOverBlankAve, 5f, 0d, new[] { 0d, 0d, 0d, 1000d }, true, DisplayName = "average, 5: average 250, limit 500")]
        public void BlankFilterWithEmptyBlanksTest(BlankFiltering blankFiltering, float foldChange, double qcHeight, double[] sampleHeights, bool isFiltered) {
            var fileTypes = new[] { AnalysisFileType.Blank, AnalysisFileType.Blank, AnalysisFileType.QC }.Concat(sampleHeights.Select(_ => AnalysisFileType.Sample));
            var fileId2analysisType = fileTypes.Select((type, id) => (type, id)).ToDictionary(pair => pair.id, pair => pair.type);
            var spot = new AlignmentSpotProperty
            {
                AlignedPeakProperties = new[] { 0d, 0d, qcHeight }.Concat(sampleHeights)
                    .Select((height, id) => new AlignmentChromPeakFeature { FileID = id, PeakHeightTop = height }).ToList(),
            };

            var tagged = new BlankFilter(fileId2analysisType, foldChange, blankFiltering, false, false, true, new FacadeMatchResultEvaluator()).Filter(new[] { spot }).Single();
            Assert.AreEqual(isFiltered, tagged.FeatureFilterStatus.IsBlankFiltered);

            var kept = new BlankFilter(fileId2analysisType, foldChange, blankFiltering, false, false, false, new FacadeMatchResultEvaluator()).Filter(new[] { spot });
            Assert.AreEqual(isFiltered ? 0 : 1, kept.Count());
        }

        // One signal and empty blanks. The value of the samples is exactly the limit, so rounding must not filter the row.
        [TestMethod]
        [DataRow(BlankFiltering.SampleMaxOverBlankAve, 10f, 1, DisplayName = "max, 10: signal in the only sample")]
        [DataRow(BlankFiltering.SampleMaxOverBlankAve, 10f, 3, DisplayName = "max, 10: signal in one of three samples")]
        [DataRow(BlankFiltering.SampleAveOverBlankAve, 10f, 1, DisplayName = "average, 10: signal in the only sample")]
        [DataRow(BlankFiltering.SampleAveOverBlankAve, 5f, 2, DisplayName = "average, 5: signal in one of two samples")]
        [DataRow(BlankFiltering.SampleAveOverBlankAve, 2f, 5, DisplayName = "average, 2: signal in one of five samples")]
        [DataRow(BlankFiltering.SampleAveOverBlankAve, 1f, 10, DisplayName = "average, 1: signal in one of ten samples")]
        public void BlankFilterKeepsARowWhoseSampleValueEqualsTheLimitTest(BlankFiltering blankFiltering, float foldChange, int samples) {
            var fileId2analysisType = Enumerable.Range(0, samples + 1).ToDictionary(id => id, id => id == 0 ? AnalysisFileType.Blank : AnalysisFileType.Sample);
            var heights = Enumerable.Range(0, 2000).Select(i => i % 2 == 0 ? 1000d + i : 1000d + i * 1.7).ToArray();
            var spots = heights.Select(height => new AlignmentSpotProperty
            {
                AlignedPeakProperties = Enumerable.Range(0, samples + 1)
                    .Select(id => new AlignmentChromPeakFeature { FileID = id, PeakHeightTop = id == 1 ? height : 0d }).ToList(),
            }).ToArray();

            var kept = new BlankFilter(fileId2analysisType, foldChange, blankFiltering, false, false, false, new FacadeMatchResultEvaluator()).Filter(spots);

            Assert.AreEqual(heights.Length, kept.Count());
        }

        class MockFilter : ISpotFilter
        {
            public int X { get; set; }
            public IEnumerable<AlignmentSpotProperty> Filter(IEnumerable<AlignmentSpotProperty> spots) {
                foreach ((var spot, var idx) in spots.Select((spot, idx) => Tuple.Create(spot, idx))) {
                    if (idx % X == 0) yield return spot;
                }
            }
        }
    }
}