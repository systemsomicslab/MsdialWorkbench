using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Alignment
{
    public class CompositeFilter : ISpotFilter
    {
        public IList<ISpotFilter> Filters { get; } = new List<ISpotFilter>();
        public IEnumerable<AlignmentSpotProperty> Filter(IEnumerable<AlignmentSpotProperty> spots) {
            foreach (var filter in Filters) {
                spots = filter.Filter(spots);
            }
            return spots;
        }
    }

    public static class DetectionPercentage
    {
        /// <summary>Whether <paramref name="detected"/> of <paramref name="total"/> files are at least <paramref name="percent"/>
        /// (0 to 100) of them.</summary>
        /// <remarks>
        /// As in MS-DIAL 4, the percentage of the files is compared, as a float, which is how the setting is stored. A number of
        /// files calculated from the setting is not exact: 80% of 5 files came out above 4.
        /// </remarks>
        public static bool IsReached(int detected, int total, float percent) => (float)(100d * detected / total) >= percent;
    }

    // The detection filters count a peak as detected by its PeakID. Until gap filling it has the sign of MasterPeakID in
    // every mode. Gap filling can then count a peak joined from its file as not detected (PeakID -2, MasterPeakID kept),
    // which the GC-MS gap filler does for a peak with no signal at the spot's quant mass, so PeakAligner applies these
    // filters again after gap filling.
    public class PeakCountFilter : ISpotFilter
    {
        private readonly float percent;
        private readonly int fileCount;
        /// <param name="percent">From 0 to 100.</param>
        /// <param name="fileCount">The number of all files.</param>
        public PeakCountFilter(float percent, int fileCount) {
            this.percent = percent;
            this.fileCount = fileCount;
        }

        public IEnumerable<AlignmentSpotProperty> Filter(IEnumerable<AlignmentSpotProperty> spots) {
            foreach (var spot in spots) {
                if (DetectionPercentage.IsReached(spot.AlignedPeakProperties.Count(peak => peak.PeakID >= 0), fileCount, percent)) {
                    yield return spot;
                }
            }
        }
    }

    public class QcFilter : ISpotFilter
    {
        private readonly IReadOnlyDictionary<int, AnalysisFileType> FileID_AnalysisFileType; 

        public QcFilter(IReadOnlyDictionary<int, AnalysisFileType> fileID_analysisFileType) {
            FileID_AnalysisFileType = fileID_analysisFileType;
        }

        public IEnumerable<AlignmentSpotProperty> Filter(IEnumerable<AlignmentSpotProperty> spots) {
            foreach (var spot in spots) {
                var satisfied = spot.AlignedPeakProperties
                    .All(peak => FileID_AnalysisFileType[peak.FileID] != AnalysisFileType.QC
                              || peak.PeakID >= 0);
                if (satisfied)
                    yield return spot;
            }
        }
    }

    public class DetectedNumberFilter : ISpotFilter
    {
        private readonly IReadOnlyDictionary<int, string> FileID_ClassName;
        private readonly IReadOnlyDictionary<string, int> Group_FileCount;
        private readonly float percent;
        /// <param name="percent">From 0 to 100.</param>
        public DetectedNumberFilter(IReadOnlyDictionary<int, string> FileID_ClassName, float percent) {
            this.FileID_ClassName = FileID_ClassName;
            this.percent = percent;
            Group_FileCount = FileID_ClassName.Values.GroupBy(v => v).ToDictionary(group => group.Key, group => group.Count());
        }

        public IEnumerable<AlignmentSpotProperty> Filter(IEnumerable<AlignmentSpotProperty> spots) {
            foreach (var spot in spots) {
                var satisfied = spot.AlignedPeakProperties
                    .GroupBy(peak => FileID_ClassName[peak.FileID])
                    .Any(group => DetectionPercentage.IsReached(group.Count(peak => peak.PeakID >= 0), Group_FileCount[group.Key], percent));
                if (satisfied)
                    yield return spot;
            }
        }
    }

    public class BlankFilter : ISpotFilter
    {
        private static readonly double MINIMUM_PEAK_HEIGHT = 0.0001;

        private readonly Dictionary<int, AnalysisFileType> FileID2AnalysisFileType;
        private readonly float FoldChangeForBlankFiltering;
        private readonly BlankFiltering BlankFiltering;
        private readonly bool IsKeepRefMatchedMetaboliteFeatures;
        private readonly bool IsKeepSuggestedMetaboliteFeatures;
        private readonly bool IsKeepRemovableFeaturesAndAssignedTagForChecking;
        private readonly IMatchResultEvaluator<MsScanMatchResult> evaluator;

        public BlankFilter(
            Dictionary<int, AnalysisFileType> FileID2AnalysisFileType_,
            float FoldChangeForBlankFiltering_,
            BlankFiltering BlankFiltering_,
            bool IsKeepRefMatchedMetaboliteFeatures_,
            bool IsKeepSuggestedMetaboliteFeatures_,
            bool IsKeepRemovableFeaturesAndAssignedTagForChecking_,
            IMatchResultEvaluator<MsScanMatchResult> evaluator) {
            FileID2AnalysisFileType = FileID2AnalysisFileType_;
            FoldChangeForBlankFiltering = FoldChangeForBlankFiltering_;
            BlankFiltering = BlankFiltering_;
            IsKeepRefMatchedMetaboliteFeatures = IsKeepRefMatchedMetaboliteFeatures_;
            IsKeepSuggestedMetaboliteFeatures = IsKeepSuggestedMetaboliteFeatures_;
            IsKeepRemovableFeaturesAndAssignedTagForChecking = IsKeepRemovableFeaturesAndAssignedTagForChecking_;
            this.evaluator = evaluator;
        }

        public IEnumerable<AlignmentSpotProperty> Filter(IEnumerable<AlignmentSpotProperty> spots) {
            var blankExists = FileID2AnalysisFileType.Values.Any(v => v == AnalysisFileType.Blank);
            if (!blankExists) return spots;
            return FilterCore(spots);           
        }

        private IEnumerable<AlignmentSpotProperty> FilterCore(IEnumerable<AlignmentSpotProperty> spots) {
            foreach (var spot in spots) {
                var blankAve = spot.AlignedPeakProperties
                    .Where(peak => FileID2AnalysisFileType[peak.FileID] == AnalysisFileType.Blank)
                    .DefaultIfEmpty()
                    .Average(peak => peak?.PeakHeightTop) ?? 0d;
                var blankThresh = blankAve * FoldChangeForBlankFiltering;
                if (blankAve == 0) {
                    var nonMinValue = spot.AlignedPeakProperties
                        .Where(peak => peak.PeakHeightTop > MINIMUM_PEAK_HEIGHT)
                        .DefaultIfEmpty()
                        .Min(peak => peak?.PeakHeightTop);
                    // A tenth of that height stands in for the blanks. With a single division, a sample value that equals the
                    // limit, such as the only height at a fold change of 10, is not filtered because of rounding.
                    blankThresh = nonMinValue / (10d / FoldChangeForBlankFiltering) ?? FoldChangeForBlankFiltering;
                }

                var samplePeaks = spot.AlignedPeakProperties
                    .Where(peak => FileID2AnalysisFileType[peak.FileID] == AnalysisFileType.Sample)
                    .DefaultIfEmpty();
                var sampleThresh = BlankFiltering == BlankFiltering.SampleMaxOverBlankAve
                    ? samplePeaks.Max(peak => peak?.PeakHeightTop) ?? 0d
                    : samplePeaks.Average(peak => peak?.PeakHeightTop) ?? 0d;
            
                if (sampleThresh < blankThresh) {

                    if (IsKeepRefMatchedMetaboliteFeatures && spot.IsReferenceMatched(evaluator)) {

                    }
                    else if (IsKeepSuggestedMetaboliteFeatures && spot.IsAnnotationSuggested(evaluator)) {

                    }
                    else if (IsKeepRemovableFeaturesAndAssignedTagForChecking) {
                        spot.FeatureFilterStatus.IsBlankFiltered = true;
                    }
                    else {
                        continue;
                    }
                }
                yield return spot;
            }
        }
    }
}
