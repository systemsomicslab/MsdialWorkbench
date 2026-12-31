using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests
{
    [TestClass()]
    public class LcmsAlignmentRefinerTests
    {
        [TestMethod]
        public void RefineRemapsProductLinksWithoutMutatingFileEvidence() {
            var refiner = Create(new MsdialLcmsParameter {
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType> { { 0, AnalysisFileType.Sample } },
                FileID_ClassName = new Dictionary<int, string> { { 0, "A" } },
            }, new IupacDatabase());
            var low = BuildUnannotatedSpot(8, 120, 47, 0, 47, 300);
            var high = BuildUnannotatedSpot(3, 270, 21, 0, 21, 500);
            var lowerFile = low.AlignedPeakProperties[0].PeakCharacter;
            var upperFile = high.AlignedPeakProperties[0].PeakCharacter;
            lowerFile.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = 21, Character = PeakLinkFeatureEnum.FoundInUpperMsMs, InSourceFragment = InSourceFragmentEvidence.Likely });
            upperFile.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = 47, Character = PeakLinkFeatureEnum.FoundInUpperMsMs });
            low.PeakCharacter = lowerFile;
            high.PeakCharacter.PeakLinks = upperFile.PeakLinks;

            var (spots, _) = refiner.Refine(new List<AlignmentSpotProperty> { high, low });
            var tag = PeakSpotTag.SUSPECTED_IN_SOURCE_FRAGMENT;
            Assert.AreEqual(2, spots.Count);
            Assert.AreEqual(0, low.AlignmentID);
            Assert.AreEqual(1, high.AlignmentID);
            Assert.AreEqual(21, lowerFile.PeakLinks.Single().LinkedPeakID);
            Assert.AreEqual(47, upperFile.PeakLinks.Single().LinkedPeakID);
            Assert.IsTrue(low.PeakCharacter.PeakLinks.Any(l => l.LinkedPeakID == high.AlignmentID && l.Character == PeakLinkFeatureEnum.FoundInUpperMsMs));
            Assert.IsTrue(low.TagCollection.IsSelected(tag));
            Assert.IsFalse(high.TagCollection.IsSelected(tag));

            lowerFile.PeakLinks.Clear();
            upperFile.PeakLinks.Clear();
            refiner.Refine(spots);
            Assert.IsFalse(low.TagCollection.IsSelected(tag));
            Assert.IsFalse(low.PeakCharacter.PeakLinks.Any(l => l.Character == PeakLinkFeatureEnum.FoundInUpperMsMs));
        }

        [TestMethod()]
        public void RefineBaseTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" }
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(4, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);

            var expects = BatchBuildAlignmentSpotProperty(4, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        [Ignore]
        public void RefineMspDuplicateTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = true, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" }
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(4, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            alignments[0].MatchResults.ClearMspResults();
            alignments[0].MatchResults.AddMspResults(
                alignments[0].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>
                {
                    {0, BuildMsScanMatchResult(0, 0.8f) }, {1, BuildMsScanMatchResult(1, 0.2f) },
                });
            alignments[0].Name = alignments[0].MspBasedMatchResult.Name;
            alignments[1].MatchResults.ClearMspResults();
            alignments[1].MatchResults.AddMspResults(
                alignments[1].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>
                {
                    {0, BuildMsScanMatchResult(0, 0.2f) }, {1, BuildMsScanMatchResult(1, 0.8f) },
                });
            alignments[1].Name = alignments[1].MspBasedMatchResult.Name;
            alignments[2].MatchResults.ClearMspResults();
            alignments[2].MatchResults.AddMspResults(
                alignments[2].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>
                {
                    {0, BuildMsScanMatchResult(0, 0.7f) }, {1, BuildMsScanMatchResult(1, 0.1f) },
                });
            alignments[2].Name = alignments[2].MspBasedMatchResult.Name;
            alignments[3].MatchResults.ClearMspResults();
            alignments[3].MatchResults.AddMspResults(
                alignments[3].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>
                {
                    {0, BuildMsScanMatchResult(0, 0.9f) }, {1, BuildMsScanMatchResult(1, 0.1f) }, {2, BuildMsScanMatchResult(2, 1.0f) },
                });
            alignments[3].Name = alignments[3].MspBasedMatchResult.Name;

            var expects = BatchBuildAlignmentSpotProperty(4, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            expects[0].MatchResults.ClearMspResults();
            expects[0].MatchResults.AddMspResults(
                expects[0].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>
                {
                    {0, BuildMsScanMatchResult(0, 0.8f) }, {1, BuildMsScanMatchResult(1, 0.2f) },
                });
            expects[0].Name = expects[0].MspBasedMatchResult.Name;
            expects[1].MatchResults.ClearMspResults();
            expects[1].MatchResults.AddMspResults(
                expects[1].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>
                {
                    {0, BuildMsScanMatchResult(0, 0.2f) }, {1, BuildMsScanMatchResult(1, 0.8f) },
                });
            expects[1].Name = expects[1].MspBasedMatchResult.Name;
            expects[2].MatchResults.ClearMspResults();
            expects[2].MatchResults.AddMspResults(
                expects[2].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>
                {
                    {0, BuildMsScanMatchResult(0, 0.7f) }, {1, BuildMsScanMatchResult(1, 0.1f) },
                });
            expects[2].Name = expects[2].MspBasedMatchResult.Name;
            expects[3].MatchResults.ClearMspResults();
            expects[3].MatchResults.AddMspResults(
                expects[3].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>
                {
                    {0, BuildMsScanMatchResult(0, 0.9f) }, {1, BuildMsScanMatchResult(1, 0.1f) }, {2, BuildMsScanMatchResult(2, 1.0f) },
                });
            expects[3].Name = expects[3].MspBasedMatchResult.Name;

            expects[2].Name = string.Empty;
            expects[2].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[2].MatchResults.ClearMspResults();

            (var actuals, _) = refiner.Refine(alignments);

            actuals.ForEach(actual => Console.WriteLine($"{actual.MasterAlignmentID}"));
            actuals.ForEach(actual => Console.WriteLine($"{actual.AlignmentID}"));
            expects.ForEach(expect => Console.WriteLine($"{expect.MasterAlignmentID}"));
            Assert.AreEqual(4, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        [Ignore]
        public void RefineTextDuplicateTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = true,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" }
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(4, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            alignments[0].MatchResults.AddTextDbResult(
                alignments[0].TextDbBasedMatchResult = BuildMsScanMatchResult(id: 100));
            alignments[0].Name = alignments[0].TextDbBasedMatchResult.Name;
            alignments[1].MatchResults.AddTextDbResult(
                alignments[1].TextDbBasedMatchResult = BuildMsScanMatchResult(id: 102, score: 0.8f));
            alignments[1].Name = alignments[1].TextDbBasedMatchResult.Name;
            alignments[2].MatchResults.AddTextDbResult(
                alignments[2].TextDbBasedMatchResult = BuildMsScanMatchResult(id: 102, score: 0.9f));
            alignments[2].Name = alignments[2].TextDbBasedMatchResult.Name;
            alignments[3].MatchResults.AddTextDbResult(
                alignments[3].TextDbBasedMatchResult = BuildMsScanMatchResult(id: 103));
            alignments[3].Name = alignments[3].TextDbBasedMatchResult.Name;

            var expects = BatchBuildAlignmentSpotProperty(4, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            expects[0].MatchResults.AddTextDbResult(
                expects[0].TextDbBasedMatchResult = BuildMsScanMatchResult(id: 100));
            expects[0].Name = expects[0].TextDbBasedMatchResult.Name;
            expects[1].MatchResults.AddTextDbResult(
                expects[1].TextDbBasedMatchResult = BuildMsScanMatchResult(id: 102, score: 0.8f));
            expects[1].Name = expects[1].TextDbBasedMatchResult.Name;
            expects[2].MatchResults.AddTextDbResult(
                expects[2].TextDbBasedMatchResult = BuildMsScanMatchResult(id: 102, score: 0.9f));
            expects[2].Name = expects[2].TextDbBasedMatchResult.Name;
            expects[3].MatchResults.AddTextDbResult(
                expects[3].TextDbBasedMatchResult = BuildMsScanMatchResult(id: 103));
            expects[3].Name = expects[3].TextDbBasedMatchResult.Name;

            expects[1].Name = string.Empty;
            expects[1].TextDbBasedMatchResult = null;
            expects[1].MatchResults.ClearTextDbResults();

            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(4, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void RefineBlankFilterBySampleMax() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Blank },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" }
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(6, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var alignment in alignments) {
                alignment.MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
                alignment.MatchResults.ClearMspResults();
            }
            foreach (var alignment in alignments) {
                alignment.TextDbBasedMatchResult = null;
                alignment.MatchResults.ClearTextDbResults();
            }
            alignments[0].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 900), BuildAlignmentChromPeakFeature(fileid: 3, peak: 900), 
            };
            alignments[1].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 700), 
            };
            alignments[2].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 1100), 
            };
            alignments[3].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 900), BuildAlignmentChromPeakFeature(fileid: 3, peak: 900), 
            };
            alignments[4].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 700), 
            };
            alignments[5].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 1100), 
            };

            var expects = BatchBuildAlignmentSpotProperty(6, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var expect in expects) {
                expect.MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
                expect.MatchResults.ClearMspResults();
            }
            foreach (var expect in expects) {
                expect.TextDbBasedMatchResult = null;
                expect.MatchResults.ClearTextDbResults();
            }
            expects[0].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 900), BuildAlignmentChromPeakFeature(fileid: 3, peak: 900), 
            };
            expects[1].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 700), 
            };
            expects[2].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 1100), 
            };
            expects[3].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 900), BuildAlignmentChromPeakFeature(fileid: 3, peak: 900), 
            };
            expects[4].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 700), 
            };
            expects[5].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 1100), 
            };

            expects[0].FeatureFilterStatus.IsBlankFiltered = true;
            expects[3].FeatureFilterStatus.IsBlankFiltered = true;
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            for (int i = 0; i < expects.Count; i++) expects[i].AlignmentID = i;
            for (int i = 0; i < expects.Count; i++) expects[i].MasterAlignmentID = i;
            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void RefineBlankFilterBySampleAve() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Blank },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" }
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleAveOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(6, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var alignment in alignments) {
                alignment.MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
                alignment.MatchResults.ClearMspResults();
            }
            foreach (var alignment in alignments) {
                alignment.TextDbBasedMatchResult = null;
                alignment.MatchResults.ClearTextDbResults();
            }
            alignments[0].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 900), BuildAlignmentChromPeakFeature(fileid: 3, peak: 900), 
            };
            alignments[1].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 700), 
            };
            alignments[2].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 1100), 
            };
            alignments[3].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 900), BuildAlignmentChromPeakFeature(fileid: 3, peak: 900), 
            };
            alignments[4].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 700), 
            };
            alignments[5].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 1100), 
            };

            var expects = BatchBuildAlignmentSpotProperty(6, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var expect in expects) {
                expect.MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
                expect.MatchResults.ClearMspResults();
            }
            foreach (var expect in expects) {
                expect.TextDbBasedMatchResult = null;
                expect.MatchResults.ClearTextDbResults();
            }
            expects[0].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 900), BuildAlignmentChromPeakFeature(fileid: 3, peak: 900), 
            };
            expects[1].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 700), 
            };
            expects[2].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 1100), 
            };
            expects[3].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 900), BuildAlignmentChromPeakFeature(fileid: 3, peak: 900), 
            };
            expects[4].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 700), 
            };
            expects[5].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 15000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 5000), 
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 1100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 1100), 
            };

            expects[0].FeatureFilterStatus.IsBlankFiltered = true;
            expects[1].FeatureFilterStatus.IsBlankFiltered = true;
            expects[3].FeatureFilterStatus.IsBlankFiltered = true;
            expects[4].FeatureFilterStatus.IsBlankFiltered = true;
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            for (int i = 0; i < expects.Count; i++) expects[i].AlignmentID = i;
            for (int i = 0; i < expects.Count; i++) expects[i].MasterAlignmentID = i;
            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void KeepReferenceMatchWhenMergeTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample },
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" }
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(2, d_mass: -param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            alignments[0].MatchResults.ClearResults();
            alignments[0].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[0].TextDbBasedMatchResult = null;

            alignments[1].MatchResults.ClearResults();
            alignments[1].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[1].TextDbBasedMatchResult = null;
            alignments[1].MatchResults.AddResult(new MsScanMatchResult { IsSpectrumMatch = true, Source = SourceType.Manual });
            Assert.IsTrue(alignments[1].MatchResults.IsReferenceMatched(new FacadeMatchResultEvaluator()));

            (var actuals, _) = refiner.Refine(alignments);

            CollectionAssert.AreEquivalent(alignments, actuals);
        }

        [TestMethod()]
        public void RefineMergeOrderTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample },
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" }
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(8, d_mass: -param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            alignments[0].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[0].MatchResults.ClearMspResults();
            alignments[1].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[1].MatchResults.ClearMspResults();
            alignments[2].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[2].MatchResults.ClearMspResults();
            alignments[3].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[3].MatchResults.ClearMspResults();

            alignments[0].TextDbBasedMatchResult = null;
            alignments[0].MatchResults.ClearTextDbResults();
            alignments[1].TextDbBasedMatchResult = null;
            alignments[1].MatchResults.ClearTextDbResults();
            alignments[4].TextDbBasedMatchResult = null;
            alignments[4].MatchResults.ClearTextDbResults();
            alignments[5].TextDbBasedMatchResult = null;
            alignments[5].MatchResults.ClearTextDbResults();

            var expects = BatchBuildAlignmentSpotProperty(8, d_mass: -param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            expects[0].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[0].MatchResults.ClearMspResults();
            expects[1].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[1].MatchResults.ClearMspResults();
            expects[2].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[2].MatchResults.ClearMspResults();
            expects[3].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[3].MatchResults.ClearMspResults();

            expects[0].TextDbBasedMatchResult = null;
            expects[0].MatchResults.ClearTextDbResults();
            expects[1].TextDbBasedMatchResult = null;
            expects[1].MatchResults.ClearTextDbResults();
            expects[4].TextDbBasedMatchResult = null;
            expects[4].MatchResults.ClearTextDbResults();
            expects[5].TextDbBasedMatchResult = null;
            expects[5].MatchResults.ClearTextDbResults();

            expects.Sort((x, y) => x.MassCenter.CompareTo(y.MassCenter));
            for (int i = 0; i < expects.Count; i++) expects[i].AlignmentID = i;
            for (int i = 0; i < expects.Count; i++) expects[i].MasterAlignmentID = i;
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;

            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void RefineMergeCompressSpotsTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" }
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = false,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = false,
                IsKeepRefMatchedMetaboliteFeatures = false,
                IsKeepSuggestedMetaboliteFeatures = false,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(10, d_time: 10, d_mass: 10);
            alignments[1].MassCenter = alignments[0].MassCenter + param.Ms1AlignmentTolerance * 0.99;
            alignments[1].TimesCenter = alignments[0].TimesCenter;
            alignments[3].MassCenter = alignments[2].MassCenter;
            alignments[3].TimesCenter.RT = new RetentionTime(alignments[2].TimesCenter.RT.Value + param.RetentionTimeAlignmentTolerance * 0.99, alignments[3].TimesCenter.RT.Unit);
            alignments[5].MassCenter = alignments[4].MassCenter;
            alignments[5].TimesCenter.RT = new RetentionTime(alignments[4].TimesCenter.RT.Value + param.RetentionTimeAlignmentTolerance * 0.5 * 0.99, alignments[5].TimesCenter.RT.Unit);
            alignments[7].TimesCenter.RT = new RetentionTime(alignments[6].TimesCenter.RT.Value + param.RetentionTimeAlignmentTolerance * 0.5 * 0.99, alignments[7].TimesCenter.RT.Unit);
            alignments[9].MassCenter = alignments[8].MassCenter + param.Ms1AlignmentTolerance * 0.99;
            

            var expects = BatchBuildAlignmentSpotProperty(10, d_time: 10, d_mass: 10);
            expects[1].MassCenter = expects[0].MassCenter + param.Ms1AlignmentTolerance * 0.99;
            expects[1].TimesCenter = expects[0].TimesCenter;
            expects[3].MassCenter = expects[2].MassCenter;
            expects[3].TimesCenter.RT = new RetentionTime(expects[2].TimesCenter.RT.Value + param.RetentionTimeAlignmentTolerance * 0.99, expects[3].TimesCenter.RT.Unit);
            expects[5].MassCenter = expects[4].MassCenter;
            expects[5].TimesCenter.RT = new RetentionTime(expects[4].TimesCenter.RT.Value + param.RetentionTimeAlignmentTolerance * 0.5 * 0.99, expects[5].TimesCenter.RT.Unit);
            expects[7].TimesCenter.RT = new RetentionTime(expects[6].TimesCenter.RT.Value + param.RetentionTimeAlignmentTolerance * 0.5 * 0.99, expects[7].TimesCenter.RT.Unit);
            expects[9].MassCenter = expects[8].MassCenter + param.Ms1AlignmentTolerance * 0.99;

            expects.RemoveAt(5);
            expects.RemoveAt(1);
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            for (int i = 0; i < expects.Count; i++) expects[i].AlignmentID = i;
            for (int i = 0; i < expects.Count; i++) expects[i].MasterAlignmentID = i;
            
            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void RefineLinkCorrelationTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample },
                    { 4, AnalysisFileType.Sample }, { 5, AnalysisFileType.Sample },
                    { 6, AnalysisFileType.Sample }, { 7, AnalysisFileType.Sample },
                    { 8, AnalysisFileType.Sample }, { 9, AnalysisFileType.Sample },
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" },
                    { 4, "E" }, { 5, "F" },
                    { 6, "C" }, { 7, "H" },
                    { 8, "I" }, { 9, "J" },
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(6, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            alignments[0].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            alignments[1].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            alignments[2].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            alignments[3].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            alignments[4].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            alignments[5].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);

            var expects = BatchBuildAlignmentSpotProperty(6, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            expects[0].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 1},
            };
            expects[0].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 1, CorrelationScore = 1f},
            };
            expects[1].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 0},
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 2},
            };
            expects[1].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 0, CorrelationScore = 1f},
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 2, CorrelationScore = 1f},
            };
            expects[2].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 1},
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 3},
            };
            expects[2].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 1, CorrelationScore = 1f},
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 3, CorrelationScore = 1f},
            };
            expects[3].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[3].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 2},
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 4},
            };
            expects[3].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 2, CorrelationScore = 1f},
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 4, CorrelationScore = 1f},
            };
            expects[4].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[4].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 3},
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 5},
            };
            expects[4].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 3, CorrelationScore = 1f},
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 5, CorrelationScore = 1f},
            };
            expects[5].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[5].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 4},
            };
            expects[5].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 4, CorrelationScore = 1f},
            };

            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void RefineLinkCorrelationTest2() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample },
                    { 4, AnalysisFileType.Sample }, { 5, AnalysisFileType.Sample },
                    { 6, AnalysisFileType.Sample }, { 7, AnalysisFileType.Sample },
                    { 8, AnalysisFileType.Sample }, { 9, AnalysisFileType.Sample },
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" },
                    { 4, "E" }, { 5, "F" },
                    { 6, "C" }, { 7, "H" },
                    { 8, "I" }, { 9, "J" },
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(5, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            alignments[0].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11300), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10200), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11600),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9100), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10200),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10400), BuildAlignmentChromPeakFeature(fileid: 7, peak: 10800),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9100),
            };
            alignments[1].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11300), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10200), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11600),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9100), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10200),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10400), BuildAlignmentChromPeakFeature(fileid: 7, peak: 10800),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9100),
            };
            alignments[2].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10400),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11500),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9800), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10500),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10300), BuildAlignmentChromPeakFeature(fileid: 7, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9400),
            };
            alignments[3].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11300), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10200), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11600),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9100), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10200),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10400), BuildAlignmentChromPeakFeature(fileid: 7, peak: 11000),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9100),
            };
            alignments[4].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11300), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10200), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11600),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9100), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10200),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10400), BuildAlignmentChromPeakFeature(fileid: 7, peak: 11000),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9100),
            };

            var expects = BatchBuildAlignmentSpotProperty(5, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            expects[0].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11300), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10200), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11600),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9100), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10200),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10400), BuildAlignmentChromPeakFeature(fileid: 7, peak: 10800),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9100),
            };
            expects[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 1},
            };
            expects[0].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 1, CorrelationScore = 1f},
            };
            expects[1].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11300), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10200), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11600),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9100), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10200),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10400), BuildAlignmentChromPeakFeature(fileid: 7, peak: 10800),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9100),
            };
            expects[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 0},
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 2},
            };
            expects[1].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 0, CorrelationScore = 1f},
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 2, CorrelationScore = 0.9533083962667448f},
            };
            expects[2].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11000), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10400),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10100), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11500),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9800), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10500),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10300), BuildAlignmentChromPeakFeature(fileid: 7, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9400),
            };
            expects[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 1},
            };
            expects[2].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 1, CorrelationScore = 0.9533083962667448f},
            };
            expects[3].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11300), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10200), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11600),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9100), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10200),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10400), BuildAlignmentChromPeakFeature(fileid: 7, peak: 11000),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9100),
            };
            expects[3].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 4},
            };
            expects[3].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 4, CorrelationScore = 1f},
            };
            expects[4].AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                BuildAlignmentChromPeakFeature(fileid: 0, peak: 11300), BuildAlignmentChromPeakFeature(fileid: 1, peak: 10600),
                BuildAlignmentChromPeakFeature(fileid: 2, peak: 10200), BuildAlignmentChromPeakFeature(fileid: 3, peak: 11600),
                BuildAlignmentChromPeakFeature(fileid: 4, peak:  9100), BuildAlignmentChromPeakFeature(fileid: 5, peak: 10200),
                BuildAlignmentChromPeakFeature(fileid: 6, peak: 10400), BuildAlignmentChromPeakFeature(fileid: 7, peak: 11000),
                BuildAlignmentChromPeakFeature(fileid: 8, peak: 10900), BuildAlignmentChromPeakFeature(fileid: 9, peak:  9100),
            };
            expects[4].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 3},
            };
            expects[4].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 3, CorrelationScore = 1f},
            };

            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void RefineLinkCorrelationIsotopeTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample },
                    { 4, AnalysisFileType.Sample }, { 5, AnalysisFileType.Sample },
                    { 6, AnalysisFileType.Sample }, { 7, AnalysisFileType.Sample },
                    { 8, AnalysisFileType.Sample }, { 9, AnalysisFileType.Sample },
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" },
                    { 4, "E" }, { 5, "F" },
                    { 6, "C" }, { 7, "H" },
                    { 8, "I" }, { 9, "J" },
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(4, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            alignments[0].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            alignments[1].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            alignments[2].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            alignments[2].PeakCharacter.IsotopeWeightNumber = 1;
            alignments[2].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[2].MatchResults.ClearMspResults();
            alignments[2].TextDbBasedMatchResult = null;
            alignments[2].MatchResults.ClearTextDbResults();
            alignments[3].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);


            var expects = BatchBuildAlignmentSpotProperty(4, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;
            expects[0].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 1},
            };
            expects[0].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 1, CorrelationScore = 1f},
            };
            expects[1].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> {
                new LinkedPeakFeature { Character = PeakLinkFeatureEnum.CorrelSimilar, LinkedPeakID = 0},
            };
            expects[1].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> {
                new AlignmentSpotVariableCorrelation { CorrelateAlignmentID = 0, CorrelationScore = 1f},
            };
            expects[2].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            expects[2].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> { };
            expects[2].PeakCharacter.IsotopeWeightNumber = 1;
            expects[3].AlignedPeakProperties = BatchBuildAlignmentChromPeakFeature(10, 100);
            expects[3].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            expects[3].AlignmentSpotVariableCorrelations = new List<AlignmentSpotVariableCorrelation> { };

            // If IsotopWeightNumber is greater than 0, spot will be excluded.
            // After implement Isotope Tracking process, this should be rewrote.
            expects[3].MasterAlignmentID = 2;
            expects[3].AlignmentID = 2;
            expects[3].PeakCharacter.PeakGroupID = 2;
            expects.RemoveAt(2);

            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void RefineRegisterLinksTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" },
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = false,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = false,
                IsKeepRefMatchedMetaboliteFeatures = false,
                IsKeepSuggestedMetaboliteFeatures = false,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(5, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var alignment in alignments) alignment.AlignedPeakProperties = new List<AlignmentChromPeakFeature>();
            for (int i = 0; i < 4; i++) {
                foreach ((var spots, var peak) in alignments.Zip(BatchBuildAlignmentChromPeakFeature(5, param.RetentionTimeAlignmentTolerance))) {
                    spots.AlignedPeakProperties.Add(peak);
                }
            }
            alignments[0].RepresentativeFileID = 0;
            alignments[0].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Isotope },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.CorrelSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Adduct },
            };
            alignments[1].RepresentativeFileID = 1;
            alignments[1].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
            };
            alignments[1].SetAdductType(AdductIon.GetAdductIon("[M+Na]+"));
            alignments[2].RepresentativeFileID = 2;
            alignments[2].AlignedPeakProperties[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Isotope },
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.Adduct },
            };
            alignments[2].SetAdductType(AdductIon.GetAdductIon("[M+Na]+"));
            alignments[3].RepresentativeFileID = 3;
            alignments[3].AlignedPeakProperties[3].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Adduct },
            };
            alignments[3].PeakCharacter.Charge = 1;
            alignments[3].AlignedPeakProperties[1].PeakCharacter.AdductType = AdductIon.GetAdductIon("[M+2H]2+");
            alignments[3].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[3].TextDbBasedMatchResult = null;
            alignments[3].MatchResults.ClearMspResults();
            alignments[3].MatchResults.ClearTextDbResults();
            alignments[4].RepresentativeFileID = 2;
            alignments[4].AlignedPeakProperties[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Isotope },
            };
            alignments[4].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[4].TextDbBasedMatchResult = null;
            alignments[4].MatchResults.ClearMspResults();
            alignments[4].MatchResults.ClearTextDbResults();

            var expects = BatchBuildAlignmentSpotProperty(5, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var expect in expects) expect.AlignedPeakProperties = new List<AlignmentChromPeakFeature>();
            for (int i = 0; i < 4; i++) {
                foreach ((var spots, var peak) in expects.Zip(BatchBuildAlignmentChromPeakFeature(5, param.RetentionTimeAlignmentTolerance))) {
                    spots.AlignedPeakProperties.Add(peak);
                }
            }
            expects[0].RepresentativeFileID = 0;
            expects[0].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Isotope },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.CorrelSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Adduct },
            };
            expects[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.CorrelSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Adduct },
            };
            expects[0].PeakCharacter.PeakGroupID = 0;
            expects[1].RepresentativeFileID = 1;
            expects[1].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
            };
            expects[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.SameFeature },
            };
            expects[1].SetAdductType(AdductIon.GetAdductIon("[M+Na]+"));
            expects[1].PeakCharacter.PeakGroupID = 0;
            expects[2].RepresentativeFileID = 2;
            expects[2].AlignedPeakProperties[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Isotope },
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.Adduct },
            };
            expects[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.Adduct },
            };
            expects[2].SetAdductType(AdductIon.GetAdductIon("[M+Na]+"));
            expects[2].PeakCharacter.PeakGroupID = 0;
            expects[3].RepresentativeFileID = 3;
            expects[3].AlignedPeakProperties[3].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Adduct },
            };
            expects[3].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.CorrelSimilar },
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.SameFeature },
            };
            expects[3].SetAdductType(AdductIon.GetAdductIon("[M+2H]2+"));
            expects[3].AlignedPeakProperties[1].PeakCharacter.AdductType = AdductIon.GetAdductIon("[M+2H]2+");
            expects[3].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[3].TextDbBasedMatchResult = null;
            expects[3].MatchResults.ClearMspResults();
            expects[3].MatchResults.ClearTextDbResults();
            expects[3].PeakCharacter.PeakGroupID = 0;
            expects[4].RepresentativeFileID = 2;
            expects[4].AlignedPeakProperties[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Isotope },
            };
            expects[4].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.SameFeature },
            };
            expects[4].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[4].TextDbBasedMatchResult = null;
            expects[4].MatchResults.ClearMspResults();
            expects[4].MatchResults.ClearTextDbResults();
            expects[4].PeakCharacter.PeakGroupID = 0;

            (var actuals, _) = refiner.Refine(alignments);

            Assert.AreEqual(5, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals)) {
                AreEqual(expect, actual);
            }
        }

        [TestMethod()]
        public void RefineRegisterLinksOnlyRefMatchedTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" },
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = false,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = false,
                IsKeepRefMatchedMetaboliteFeatures = false,
                IsKeepSuggestedMetaboliteFeatures = false,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(7, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var alignment in alignments) alignment.AlignedPeakProperties = new List<AlignmentChromPeakFeature>();
            for (int i = 0; i < 4; i++) {
                foreach ((var spots, var peak) in alignments.Zip(BatchBuildAlignmentChromPeakFeature(n: 7, d_peak: 100 + i))) {
                    spots.AlignedPeakProperties.Add(peak);
                }
            }
            foreach (var alignment in alignments) alignment.RepresentativeFileID = 1;
            alignments[1].Name = alignments[2].Name = "Unknown";
            alignments[1].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[1].TextDbBasedMatchResult = null;
            alignments[1].MatchResults.ClearMspResults();
            alignments[1].MatchResults.ClearTextDbResults();
            alignments[2].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignments[2].TextDbBasedMatchResult = null;
            alignments[2].MatchResults.ClearMspResults();
            alignments[2].MatchResults.ClearTextDbResults();
            foreach (var kvp in alignments[3].MSRawID2MspBasedMatchResult) kvp.Value.IsSpectrumMatch = false;
            foreach (var kvp in alignments[4].MSRawID2MspBasedMatchResult) kvp.Value.IsSpectrumMatch = false;
            alignments[3].TextDbBasedMatchResult = null;
            alignments[3].MatchResults.ClearTextDbResults();
            alignments[4].TextDbBasedMatchResult = null;
            alignments[4].MatchResults.ClearTextDbResults();
            alignments[3].Name = "w/o MS2: " + alignments[3].Name;
            alignments[4].Name = "w/o MS2: " + alignments[4].Name;

            alignments[1].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            alignments[2].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            alignments[3].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            alignments[4].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            alignments[5].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            alignments[6].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };

            var expects = BatchBuildAlignmentSpotProperty(n: 7, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var expect in expects) expect.RepresentativeFileID = 1;
            foreach (var expect in expects) expect.AlignedPeakProperties = new List<AlignmentChromPeakFeature>();
            for (int i = 0; i < 4; i++) {
                foreach ((var spots, var peak) in expects.Zip(BatchBuildAlignmentChromPeakFeature(n: 7, d_peak: 100 + i))) {
                    spots.AlignedPeakProperties.Add(peak);
                }
            }
            // Unknown
            expects[1].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[1].TextDbBasedMatchResult = null;
            expects[1].MatchResults.ClearMspResults();
            expects[1].MatchResults.ClearTextDbResults();
            expects[1].Name = expects[2].Name = "Unknown";
            expects[2].MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            expects[2].TextDbBasedMatchResult = null;
            expects[2].MatchResults.ClearMspResults();
            expects[2].MatchResults.ClearTextDbResults();
            // Suggested
            foreach (var kvp in expects[3].MSRawID2MspBasedMatchResult) kvp.Value.IsSpectrumMatch = false;
            foreach (var kvp in expects[4].MSRawID2MspBasedMatchResult) kvp.Value.IsSpectrumMatch = false;
            expects[3].TextDbBasedMatchResult = null;
            expects[3].MatchResults.ClearTextDbResults();
            expects[4].TextDbBasedMatchResult = null;
            expects[4].MatchResults.ClearTextDbResults();
            expects[3].Name = "w/o MS2: " + expects[3].Name;
            expects[4].Name = "w/o MS2: " + expects[4].Name;

            for (int i = 0; i < expects.Count; i++) expects[i].PeakCharacter.PeakGroupID = i;

            expects[1].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            expects[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            expects[2].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            expects[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 5, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            expects[3].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            expects[3].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            expects[4].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            expects[4].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 5, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            expects[5].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            expects[5].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.ChromSimilar },
            };
            expects[6].AlignedPeakProperties[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            expects[6].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 5, Character = PeakLinkFeatureEnum.ChromSimilar },
            };

            Console.WriteLine("Before alignment:");
            alignments.ForEach(alignment => Console.WriteLine($"\t{alignment.Name}"));
            (var actuals, _) = refiner.Refine(alignments);

            Console.WriteLine("After alignment:");
            actuals.ForEach(actual => Console.WriteLine($"\t{actual.Name}"));
            Assert.AreEqual(expects.Count, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        [TestMethod()]
        public void RefinePeakGroupTest() {
            var param = new MsdialLcmsParameter
            {
                OnlyReportTopHitInMspSearch = false, OnlyReportTopHitInTextDBSearch = false,
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType>
                {
                    { 0, AnalysisFileType.Blank }, { 1, AnalysisFileType.Sample },
                    { 2, AnalysisFileType.Sample }, { 3, AnalysisFileType.Sample }
                },
                FileID_ClassName = new Dictionary<int, string>
                {
                    { 0, "A" }, { 1, "B" },
                    { 2, "C" }, { 3, "D" },
                },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
                FoldChangeForBlankFiltering = 0.1f,
                BlankFiltering = BlankFiltering.SampleMaxOverBlankAve,
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = true,
                IsKeepRemovableFeaturesAndAssignedTagForChecking = true,
                IsKeepRefMatchedMetaboliteFeatures = true,
                IsKeepSuggestedMetaboliteFeatures = true,
            };
            var iupac = new IupacDatabase();
            var refiner = Create(param, iupac);

            var alignments = BatchBuildAlignmentSpotProperty(8, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var alignment in alignments) alignment.AlignedPeakProperties = new List<AlignmentChromPeakFeature>();
            for (int i = 0; i < 4; i++) {
                foreach ((var spots, var peak) in alignments.Zip(BatchBuildAlignmentChromPeakFeature(n: 8, d_peak: 100))) {
                    spots.AlignedPeakProperties.Add(peak);
                }
            }
            foreach (var alignment in alignments) alignment.RepresentativeFileID = 0;
            alignments[0].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.CorrelSimilar },
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
            };
            alignments[1].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Isotope },
            };
            alignments[2].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Adduct },
            };
            alignments[2].SetAdductType(AdductIon.GetAdductIon("[M+Na]+"));
            alignments[3].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.SameFeature },
            };
            alignments[4].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            alignments[4].SetAdductType(AdductIon.GetAdductIon("[M+Na]+"));
            alignments[5].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Isotope },
            };
            alignments[6].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Adduct },
            };
            alignments[7].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.CorrelSimilar },
            };

            var expects = BatchBuildAlignmentSpotProperty(8, d_mass: param.Ms1AlignmentTolerance, d_time: param.RetentionTimeAlignmentTolerance);
            foreach (var expect in expects) expect.RepresentativeFileID = 0;
            foreach (var expect in expects) expect.AlignedPeakProperties = new List<AlignmentChromPeakFeature>();
            for (int i = 0; i < 4; i++) {
                foreach ((var spots, var peak) in expects.Zip(BatchBuildAlignmentChromPeakFeature(n: 8, d_peak: 100))) {
                    spots.AlignedPeakProperties.Add(peak);
                }
            }
            expects[0].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.CorrelSimilar },
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
            };
            expects[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.CorrelSimilar },
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
            };
            expects[0].PeakCharacter.PeakGroupID = 0;
            expects[1].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Isotope },
            };
            expects[1].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.ChromSimilar },
                new LinkedPeakFeature {LinkedPeakID = 7, Character = PeakLinkFeatureEnum.CorrelSimilar },
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.SameFeature },
            };
            expects[1].PeakCharacter.PeakGroupID = 1;
            expects[2].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Adduct },
            };
            expects[2].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 3, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.CorrelSimilar },
            };
            expects[2].PeakCharacter.PeakGroupID = 1;
            expects[2].SetAdductType(AdductIon.GetAdductIon("[M+Na]+"));
            expects[3].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.SameFeature },
            };
            expects[3].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 0, Character = PeakLinkFeatureEnum.FoundInUpperMsMs },
            };
            expects[3].PeakCharacter.PeakGroupID = 1;
            expects[4].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature> { };
            expects[4].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.Adduct },
            };
            expects[4].PeakCharacter.PeakGroupID = 2;
            expects[4].SetAdductType(AdductIon.GetAdductIon("[M+Na]+"));
            expects[5].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Isotope },
            };
            expects[5].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
            };
            expects[5].PeakCharacter.PeakGroupID = 3;
            expects[6].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Adduct },
            };
            expects[6].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Adduct },
                new LinkedPeakFeature {LinkedPeakID = 7, Character = PeakLinkFeatureEnum.SameFeature },
            };
            expects[6].PeakCharacter.PeakGroupID = 2;
            expects[7].AlignedPeakProperties[0].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.CorrelSimilar },
            };
            expects[7].PeakCharacter.PeakLinks = new List<LinkedPeakFeature>
            {
                new LinkedPeakFeature {LinkedPeakID = 6, Character = PeakLinkFeatureEnum.SameFeature },
                new LinkedPeakFeature {LinkedPeakID = 1, Character = PeakLinkFeatureEnum.CorrelSimilar },
            };
            expects[7].PeakCharacter.PeakGroupID = 2;
            (var actuals, _) = refiner.Refine(alignments);

            actuals[2].PeakCharacter.PeakLinks.ForEach(link => Console.WriteLine($"{link.LinkedPeakID}, {link.Character}"));
            Assert.AreEqual(8, actuals.Count);
            foreach ((var expect, var actual) in expects.Zip(actuals))
                AreEqual(expect, actual);
        }

        #region helper
        #region equality test method
        void AreEqual(AlignmentSpotProperty expected, AlignmentSpotProperty actual) {
            Assert.AreEqual(expected.MasterAlignmentID, actual.MasterAlignmentID,
                            $"MasterAlignmentID different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.AlignmentID, actual.AlignmentID,
                            $"AlignmentID different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.Name, actual.Name,
                            $"Name different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.MassCenter, actual.MassCenter,
                            $"MassCenter different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.TimesCenter.Value, actual.TimesCenter.Value,
                            $"TimesCenter value different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.TimesCenter.MainType, actual.TimesCenter.MainType,
                            $"TimesCenter type different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.TimesCenter.Unit, actual.TimesCenter.Unit,
                            $"TimesCenter unit different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.HeightAverage, actual.HeightAverage,
                            $"HeightAverage different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            CollectionAssert.AreEquivalent(expected.MSRawID2MspBasedMatchResult.Keys, actual.MSRawID2MspBasedMatchResult.Keys,
                            $"MsRawID2MspBasedMatchResult key different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            foreach (var key in expected.MSRawID2MspBasedMatchResult.Keys)
                AreEqual(expected.MSRawID2MspBasedMatchResult[key], actual.MSRawID2MspBasedMatchResult[key],
                         $"MSRawID2MspBasedMatchResult different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            AreEqual(expected.TextDbBasedMatchResult, actual.TextDbBasedMatchResult,
                     $"TextDbBasedMatchResult different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            AreEqual(expected.PeakCharacter, actual.PeakCharacter,
                     $"PeakCharacter different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.AdductType.AdductIonName, actual.AdductType.AdductIonName,
                            $"AdductIonName different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.FeatureFilterStatus.IsBlankFiltered, actual.FeatureFilterStatus.IsBlankFiltered,
                     $"IsBlankFiltered different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            Assert.AreEqual(expected.AlignedPeakProperties.Count, actual.AlignedPeakProperties.Count);
            foreach ((var exp, var act) in expected.AlignedPeakProperties.Zip(actual.AlignedPeakProperties))
                AreEqual(exp, act, $"AlignedPeakProperties different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            foreach ((var exp, var act) in expected.AlignmentSpotVariableCorrelations.Zip(actual.AlignmentSpotVariableCorrelations))
                Assert.AreEqual(exp.CorrelateAlignmentID, act.CorrelateAlignmentID,
                    $"AlignmentSpotVariableCorrelations CorrelateAlignmentID different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            foreach ((var exp, var act) in expected.AlignmentSpotVariableCorrelations.Zip(actual.AlignmentSpotVariableCorrelations))
                Assert.AreEqual(exp.CorrelationScore, act.CorrelationScore,
                    $"AlignmentSpotVariableCorrelations CorrelationScore different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}");
            CollectionAssert.AreEqual(
                expected.AlignmentSpotVariableCorrelations.Select(corr => corr.CorrelateAlignmentID).ToList(),
                actual.AlignmentSpotVariableCorrelations.Select(corr => corr.CorrelateAlignmentID).ToList(),
                $"AlignmentSpotVariableCorrelations CorrelateAlignmentID different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}"
                );
            CollectionAssert.AreEqual(
                expected.AlignmentSpotVariableCorrelations.Select(corr => corr.CorrelationScore).ToList(),
                actual.AlignmentSpotVariableCorrelations.Select(corr => corr.CorrelationScore).ToList(),
                $"AlignmentSpotVariableCorrelations CorrelationScore different. id: expected {expected.MasterAlignmentID}, actual {actual.MasterAlignmentID}"
                );
        }
        void AreEqual(AlignmentChromPeakFeature expected, AlignmentChromPeakFeature actual, string message = "") {
            Assert.AreEqual(expected.FileID, actual.FileID, "FileID in " + message);
            Assert.AreEqual(expected.PeakHeightTop, actual.PeakHeightTop, "PeakHeightTop in " + message);
            AreEqual(expected.PeakCharacter, actual.PeakCharacter, "PeakCharacter in " + message);
        }
        void AreEqual(MsScanMatchResult expected, MsScanMatchResult actual, string message = "") {
            if (expected == null && actual == null) return;
            if (expected == null || actual == null) Assert.Fail(message);
            Assert.AreEqual(expected.TotalScore, actual.TotalScore, "TotalScore in " + message);
            Assert.AreEqual(expected.LibraryID, actual.LibraryID, "LibraryID in " + message);
        }
        void AreEqual(IonFeatureCharacter expected, IonFeatureCharacter actual, string message = "") {
            Assert.AreEqual(expected.IsotopeWeightNumber, actual.IsotopeWeightNumber,
                $"\nIsotopeWightNumber in {message}\nexpected: {expected.IsotopeWeightNumber}\nactual: {actual.IsotopeWeightNumber}");
            Assert.AreEqual(expected.Charge, actual.Charge,
                $"\nCharge in {message}\nexpected: {expected.Charge}\nactual: {actual.Charge}");
            CollectionAssert.AreEquivalent(
                expected.PeakLinks.Select(p => p.Character).ToList(),
                actual.PeakLinks.Select(p => p.Character).ToList(),
                $"\nCharacter in {message}" +
                $"\nexpected: {string.Join(",", expected.PeakLinks.Select(p => p.Character).ToArray())}" +
                $"\nactual: {string.Join(",", actual.PeakLinks.Select(p => p.Character).ToArray())}"
                );
            CollectionAssert.AreEquivalent(
                expected.PeakLinks.Select(p => p.LinkedPeakID).ToList(),
                actual.PeakLinks.Select(p => p.LinkedPeakID).ToList(),
                $"\nLinkedPeakID in {message}" +
                $"\nexpected: {string.Join(",", expected.PeakLinks.Select(p => p.LinkedPeakID).ToArray())}" +
                $"\nactual: {string.Join(",", actual.PeakLinks.Select(p => p.LinkedPeakID).ToArray())}"
                );
            Assert.AreEqual(expected.AdductType.AdductIonName, actual.AdductType.AdductIonName, "AdductIonName in " + message);
            Assert.AreEqual(expected.PeakGroupID, actual.PeakGroupID, "PeakGroupID in " + message);
        }
        #endregion

        [TestMethod()]
        public void RefineRecordsSpotsRemovedAsIsotopesTest() {
            var param = new MsdialLcmsParameter
            {
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType> { { 0, AnalysisFileType.Sample } },
                FileID_ClassName = new Dictionary<int, string> { { 0, "A" } },
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
            };
            var refiner = Create(param, new IupacDatabase());
            var parent = BuildUnannotatedSpot(id: 0, mz: 276.1019, peakId: 10, weight: 0, parentPeakId: 10, height: 300);
            var isotope = BuildUnannotatedSpot(id: 1, mz: 278.1170, peakId: 11, weight: 2, parentPeakId: 10, height: 3000);

            (var actuals, _) = refiner.Refine(new List<AlignmentSpotProperty> { parent, isotope });

            Assert.AreEqual(1, actuals.Count);
            Assert.AreEqual(276.1019, actuals[0].MassCenter, 1e-6);
            Assert.IsNotNull(refiner.RemovedIsotopeSpots);
            Assert.AreEqual(1, refiner.RemovedIsotopeSpots.Count);
            var removed = refiner.RemovedIsotopeSpots[0];
            Assert.AreEqual(278.1170, removed.Mz, 1e-6);
            Assert.AreEqual(2, removed.IsotopeWeightNumber);
            Assert.AreEqual(10, removed.IsotopeParentPeakID);
            Assert.AreEqual("file0", removed.RepresentativeFileName);
            Assert.AreEqual(11, removed.RepresentativePeakID);
            Assert.AreEqual(276.1019, removed.ParentMz.Value, 1e-6);
            Assert.AreEqual(300d, removed.ParentHeight.Value);
            Assert.AreEqual(3000d, removed.RepresentativeHeight.Value);
        }

        [DataTestMethod()]
        [DataRow(false, false, 2)]
        [DataRow(false, true, 2)]
        [DataRow(true, false, 3)]
        public void RefineRemovesTheRowOfIsotopesThatOneFileNamedTest(bool tracksLabels, bool onlyTopHit, int expected) {
            const int files = 4;
            const double mz = 874.79, m2 = 2.00671;
            var param = new MsdialLcmsParameter
            {
                FileID_AnalysisFileType = Enumerable.Range(0, files).ToDictionary(i => i, _ => AnalysisFileType.Sample),
                FileID_ClassName = Enumerable.Range(0, files).ToDictionary(i => i, i => i < 2 ? "A" : "B"),
                RetentionTimeAlignmentTolerance = 0.05f, Ms1AlignmentTolerance = 0.015f, CentroidMs1Tolerance = 0.01f,
                OnlyReportTopHitInMspSearch = onlyTopHit, TrackingIsotopeLabels = tracksLabels, MachineCategory = MachineCategory.LCMS,
            };
            var evaluator = new FacadeMatchResultEvaluator();
            evaluator.Add("library", new MsScanMatchResultEvaluator(new Common.Parameter.MsRefSearchParameterBase()));
            var refiner = new LcmsAlignmentRefiner(param, IupacResourceParser.GetIUPACDatabase(), evaluator, null);
            var ion = Row(0, mz, 5.26, null, 0f, Enumerable.Repeat((0, 4e8), files).ToArray());
            // File 0 has a small ion of its own there. It names the row, although the row holds the M + 2 of the ion.
            var isotopes = Row(1, mz + m2, 5.26, "TG 52:1", 1.9f, (0, 1e6), (2, 8e7), (2, 9e7), (2, 8e7));
            var named = Row(2, mz + m2, 5.64, "TG 52:1", 1.5f, Enumerable.Repeat((0, 2e7), files).ToArray());

            (var actuals, var ids) = refiner.Refine(new List<AlignmentSpotProperty> { ion, isotopes, named });

            Assert.AreEqual(expected, actuals.Count);
            Assert.AreEqual(expected, ids.Count);
            CollectionAssert.Contains(actuals, ion);
            CollectionAssert.Contains(actuals, named);
            if (tracksLabels) {
                Assert.AreEqual(0, refiner.RemovedIsotopeSpots.Count);
                return;
            }
            Assert.AreEqual("TG 52:1", named.Name, "the isotopes do not take the name from the ion");
            Assert.IsTrue(named.IsReferenceMatched(evaluator));
            var removed = refiner.RemovedIsotopeSpots.Single();
            Assert.AreEqual("TG 52:1", removed.Name);
            Assert.AreEqual(2, removed.IsotopeWeightNumber);
            Assert.AreEqual("file2", removed.RepresentativeFileName, "the file with the highest isotope");
            Assert.AreEqual(9e7, removed.RepresentativeHeight.Value);
            Assert.AreEqual(mz, removed.ParentMz.Value, 1e-6);
            Assert.AreEqual(4e8, removed.ParentHeight.Value);

            AlignmentSpotProperty Row(int id, double rowMz, double rt, string name, float score, params (int Number, double Height)[] peaks) {
                var row = BuildUnannotatedSpot(id, rowMz, id, 0, id, peaks.Average(peak => peak.Height));
                row.TimesCenter = new ChromXs(rt);
                row.AlignedPeakProperties = peaks.Select((peak, file) => new AlignmentChromPeakFeature
                {
                    PeakID = id, MasterPeakID = id, FileID = file, FileName = $"file{file}",
                    Mass = rowMz, ChromXsTop = new ChromXs(rt), PeakHeightTop = peak.Height,
                    PeakCharacter = BuildIonFeatureCharacter(peak.Number),
                }).ToList();
                foreach (var peak in row.AlignedPeakProperties) {
                    peak.PeakCharacter.IsotopeParentPeakID = peak.PeakCharacter.IsotopeWeightNumber > 0 ? 0 : id;
                }
                if (name != null) {
                    row.Name = name;
                    row.MatchResults.AddResult(new MsScanMatchResult
                    {
                        Name = name, InChIKey = "KEY", LibraryID = 7, TotalScore = score, Source = SourceType.MspDB, AnnotatorID = "library",
                        IsPrecursorMzMatch = true, IsSpectrumMatch = true, IsReferenceMatched = true,
                    });
                }
                return row;
            }
        }

        [TestMethod()]
        public void RefineRecordsNoSpotWhenNoneIsAnIsotopeTest() {
            var param = new MsdialLcmsParameter
            {
                FileID_AnalysisFileType = new Dictionary<int, AnalysisFileType> { { 0, AnalysisFileType.Sample } },
                FileID_ClassName = new Dictionary<int, string> { { 0, "A" } },
            };
            var refiner = Create(param, new IupacDatabase());
            var spot = BuildUnannotatedSpot(id: 0, mz: 276.1019, peakId: 10, weight: 0, parentPeakId: 10, height: 300);

            refiner.Refine(new List<AlignmentSpotProperty> { spot });

            Assert.IsNotNull(refiner.RemovedIsotopeSpots);
            Assert.AreEqual(0, refiner.RemovedIsotopeSpots.Count);
        }

        [DataTestMethod()]
        [DataRow(true, 2)]
        [DataRow(false, 13)]
        public void RefineRemovesLadderNoiseOnRequestTest(bool isOn, int expected) {
            const int files = 8;
            var param = new MsdialLcmsParameter
            {
                FileID_AnalysisFileType = Enumerable.Range(0, files).ToDictionary(i => i, _ => AnalysisFileType.Sample),
                FileID_ClassName = Enumerable.Range(0, files).ToDictionary(i => i, _ => "A"),
                RetentionTimeAlignmentTolerance = 0.05f,
                Ms1AlignmentTolerance = 0.015f,
            };
            param.AlignmentBaseParam.RemoveLadderNoise = isOn;
            var spots = Enumerable.Range(0, 13).Select(i => Row(i, 1)).ToList();
            spots[4] = Row(4, 3); // Three files show it, so it stays.
            var identified = BuildMsScanMatchResult(1);
            identified.IsReferenceMatched = identified.IsPrecursorMzMatch = identified.IsRtMatch = true;
            identified.AnnotatorID = "library";
            var evaluator = new FacadeMatchResultEvaluator();
            evaluator.Add("library", new MsScanMatchResultEvaluator(new Common.Parameter.MsRefSearchParameterBase()));
            spots[7].MatchResults.AddResult(identified); // Identified with its retention time, so it stays.
            spots[7].Name = "Compound";
            var refiner = new LcmsAlignmentRefiner(param, new IupacDatabase(), evaluator, null);

            if (!isOn) {
                Assert.AreEqual(expected, refiner.Refine(spots).Item1.Count);
                Assert.IsNull(refiner.RemovedLadderNoiseRows);
                return;
            }
            Assert.AreEqual(13, refiner.Refine(spots).Item1.Count, "Nothing was measured, so nothing is removed.");
            Assert.AreEqual(0, refiner.RemovedLadderNoiseRows.Count);

            refiner.LadderNoiseRowMeter = Measured(spots, param);
            (var actuals, _) = refiner.Refine(spots);

            Assert.AreEqual(expected, actuals.Count);
            CollectionAssert.AreEquivalent(new[] { spots[4], spots[7] }, actuals.ToArray());
            Assert.AreEqual(11, refiner.RemovedLadderNoiseRows.Count);
            var removed = refiner.RemovedLadderNoiseRows[0];
            Assert.AreEqual(1, removed.DetectedFiles);
            Assert.AreEqual(10d, removed.RisePercent, 1e-3);
            Assert.AreEqual(13, removed.RowsAtMz);

            AlignmentSpotProperty Row(int i, int detected) {
                var row = BuildUnannotatedSpot(id: i, mz: 300.2, peakId: 100 + i, weight: 0, parentPeakId: 100 + i, height: 1000);
                row.TimesCenter = new ChromXs(5d + i);
                var first = row.AlignedPeakProperties[0];
                first.ChromXsTop = new ChromXs(5d + i);
                (first.PeakHeightLeft, first.PeakHeightRight) = (900, 500);
                (first.MS1RawSpectrumIdLeft, first.MS1RawSpectrumIdTop, first.MS1RawSpectrumIdRight) = (100 * i + 47, 100 * i + 50, 100 * i + 53);
                for (int file = 1; file < files; file++) {
                    row.AlignedPeakProperties.Add(new AlignmentChromPeakFeature
                    {
                        PeakID = file < detected ? 100 + i : -1, MasterPeakID = file < detected ? 100 + i : -1, FileID = file, FileName = $"file{file}",
                        Mass = 300.2, ChromXsTop = new ChromXs(5d + i), PeakHeightTop = 1000, PeakHeightLeft = 900, PeakHeightRight = 900,
                        PeakCharacter = BuildIonFeatureCharacter(),
                        MS1RawSpectrumIdLeft = 100 * i + 47, MS1RawSpectrumIdTop = 100 * i + 50, MS1RawSpectrumIdRight = 100 * i + 53,
                    });
                }
                return row;
            }

            // The same signal in every file: 900, and 1000 where the peaks are.
            static LadderNoiseRowMeter Measured(List<AlignmentSpotProperty> spots, MsdialLcmsParameter parameter) {
                parameter.SmoothingLevel = 0;
                var spectra = Enumerable.Range(0, 1400).Select(i => new RawSpectrum
                {
                    Index = i, ScanStartTime = i * 0.01, MsLevel = 1, ScanPolarity = ScanPolarity.Positive,
                    Spectrum = new[] { new RawPeakElement { Mz = 300.2, Intensity = i % 100 == 50 ? 1000 : 900 } },
                }).ToList();
                var meter = new LadderNoiseRowMeter(parameter);
                foreach (var spot in spots) {
                    spot.AlignedPeakProperties.ForEach(peak => meter.Add(spot, peak));
                }
                for (int file = 0; file < files; file++) {
                    meter.Measure(file, new Ms1Spectra(spectra, IonMode.Positive, AcquisitionType.DDA), spectra, 2);
                }
                return meter;
            }
        }

        AlignmentSpotProperty BuildUnannotatedSpot(int id, double mz, int peakId, int weight, int parentPeakId, double height) {
            IonFeatureCharacter Character() => new IonFeatureCharacter
            {
                IsotopeWeightNumber = weight, IsotopeParentPeakID = parentPeakId, Charge = 1,
                PeakLinks = new List<LinkedPeakFeature>(),
                AdductType = AdductIon.GetAdductIon("[M+H]+"),
            };
            var spot = new AlignmentSpotProperty
            {
                MasterAlignmentID = id, AlignmentID = id, RepresentativeFileID = 0,
                MassCenter = mz, TimesCenter = new ChromXs(5.0), Name = "Unknown",
                HeightAverage = (float)height,
                PeakCharacter = Character(),
                FeatureFilterStatus = new FeatureFilterStatus { IsBlankFiltered = false },
                AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                {
                    new AlignmentChromPeakFeature
                    {
                        PeakID = peakId, MasterPeakID = peakId, FileID = 0, FileName = "file0",
                        Mass = mz, ChromXsTop = new ChromXs(5.0), PeakHeightTop = height,
                        PeakCharacter = Character(),
                    },
                },
            };
            spot.SetAdductType(AdductIon.GetAdductIon("[M+H]+"));
            return spot;
        }

        #region builder
        LcmsAlignmentRefiner Create(MsdialLcmsParameter parameter, IupacDatabase iupac) {
            return new LcmsAlignmentRefiner(parameter, iupac, new FacadeMatchResultEvaluator(), null);
        }

        List<AlignmentSpotProperty> BatchBuildAlignmentSpotProperty(int n, double d_mass = 0, double d_time = 0) {
            return Enumerable.Range(0, n).Select(i => BuildAlignmentSpotProperty(i, d_mass * i, d_time * i)).ToList();
        }

        List<AlignmentChromPeakFeature> BatchBuildAlignmentChromPeakFeature(int n, double d_peak = 0) {
            return Enumerable.Range(0, n).Select(i => BuildAlignmentChromPeakFeature(id: i, peak: 10000 + i * d_peak)).ToList();
        }

        AlignmentSpotProperty BuildAlignmentSpotProperty(int id = 0, double d_mass = 0, double d_time = 0) {
            var mspResults = new Dictionary<int, MsScanMatchResult>
            {
                {0, BuildMsScanMatchResult(0, 0.1f) },
                {1, BuildMsScanMatchResult(1, 0.3f) },
                {2, BuildMsScanMatchResult(2, 0.9f) },
                {3, BuildMsScanMatchResult(3, 0.5f) },
            };
            var textDbResult = BuildMsScanMatchResult(id: 5);
            var result = new AlignmentSpotProperty
            {
                MasterAlignmentID = id, AlignmentID = id, RepresentativeFileID = 2,
                MassCenter = 100 + d_mass, TimesCenter = new ChromXs(20 + d_time),
                MSRawID2MspBasedMatchResult = mspResults,
                TextDbBasedMatchResult = textDbResult,
                PeakCharacter = BuildIonFeatureCharacter(),
                FeatureFilterStatus = new FeatureFilterStatus { IsBlankFiltered = false },
                AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                {
                    BuildAlignmentChromPeakFeature(fileid: 0, peak: 10000),
                    BuildAlignmentChromPeakFeature(fileid: 1, peak: 10200),
                    BuildAlignmentChromPeakFeature(fileid: 2, peak: 10300),
                    BuildAlignmentChromPeakFeature(fileid: 3, peak: 9500),
                }
            };
            result.SetAdductType(AdductIon.GetAdductIon("[M+H]+"));
            result.Name = result.TextDbBasedMatchResult.Name;
            result.HeightAverage = (float)result.AlignedPeakProperties.Average(peak => peak.PeakHeightTop);
            result.MatchResults.AddMspResults(mspResults);
            result.MatchResults.AddTextDbResult(textDbResult);
            return result;
        }

        AlignmentChromPeakFeature BuildAlignmentChromPeakFeature(int id = 0, int fileid = 0, double peak = 10000) {
            return new AlignmentChromPeakFeature
            {
                PeakID = id, FileID = fileid, PeakHeightTop = peak,
                PeakCharacter = BuildIonFeatureCharacter(),
            };
        }

        MsScanMatchResult BuildMsScanMatchResult(int id = 0, float score = 1) {
            return new MsScanMatchResult { TotalScore = score, LibraryID = id, Name = "Metabolite" + id, IsSpectrumMatch = true };
        }

        IonFeatureCharacter BuildIonFeatureCharacter(int weight = 0, int charge = 1) {
            return new IonFeatureCharacter
            {
                IsotopeWeightNumber = weight, Charge = charge,
                PeakLinks = new List<LinkedPeakFeature>(),
                AdductType = AdductIon.GetAdductIon("[M+H]+"),
            };
        }
        #endregion
        #endregion
    }
}
