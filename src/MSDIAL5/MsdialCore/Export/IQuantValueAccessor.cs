using CompMs.Common.Mathematics.Basic;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Export
{
    public enum StatsValue
    {
        Average,
        Stdev,
    }

    public interface IQuantValueAccessor
    {
        List<string> GetQuantHeaders(IReadOnlyList<AnalysisFileBean> files);
        List<string> GetStatHeaders();
        Dictionary<string, string> GetQuantValues(AlignmentSpotProperty spot);
        Dictionary<string, string> GetStatsValues(AlignmentSpotProperty spot, StatsValue stat);
    }

    /// <summary>
    /// An accessor that can say which quantity its values are.
    /// </summary>
    /// <remarks>
    /// The export type is the vocabulary <see cref="DataAccess.GetSpotValueAsString"/> reads: "Height", "Area",
    /// "Normalized height", "Normalized area", and the columns that are not abundances. A writer that has to
    /// describe the numbers it wrote, as mzTab-M's quantification unit does, asks the accessor that produced them.
    /// The project's export flags cannot answer that: several can be on at once, and the Console exports heights
    /// whatever they say.
    /// </remarks>
    public interface IQuantValueExportType
    {
        string ExportType { get; }
    }

    public class LegacyQuantValueAccessor : IQuantValueAccessor, IQuantValueExportType
    {
        public LegacyQuantValueAccessor(string exportType, ParameterBase parameter) {
            this.exportType = exportType;
            this.parameter = parameter;
        }

        private readonly string exportType;
        private readonly ParameterBase parameter;

        /// <inheritdoc/>
        public string ExportType => exportType;

        /// <summary>
        /// Whether this accessor reads the normalized height or area rather than a raw value.
        /// </summary>
        public bool IsNormalized => exportType == "Normalized height" || exportType == "Normalized area";

        public List<string> GetQuantHeaders(IReadOnlyList<AnalysisFileBean> files) {
            return files.OrderBy(file => file.AnalysisFileId).Select(file => file.AnalysisFileName).ToList();
        }

        public List<string> GetStatHeaders() {
            return parameter.ClassnameToOrder.OrderBy(kvp => kvp.Value).Select(kvp => kvp.Key).ToList();
        }

        public Dictionary<string, string> GetQuantValues(AlignmentSpotProperty feature) {
            var quantValues = new Dictionary<string, string>();
            var peaks = feature.AlignedPeakProperties;
            var nonZeroMin = DataAccess.GetInterpolatedValueForMissingValue(peaks, parameter.IsReplaceTrueZeroValuesWithHalfOfMinimumPeakHeightOverAllSamples, exportType);
            foreach (var peak in peaks) {
                var spotValue = DataAccess.GetSpotValueAsString(peak, exportType);
                if (nonZeroMin >= 0) {
                    double.TryParse(spotValue, out var doublevalue);
                    if (doublevalue == 0)
                        doublevalue = nonZeroMin * 0.1;
                    spotValue = doublevalue.ToString();
                }
                quantValues.Add(peak.FileName, spotValue);
            }
            return quantValues;
        }

        public Dictionary<string, string> GetStatsValues(AlignmentSpotProperty spot, StatsValue stat) {
            var groups = spot.AlignedPeakProperties.GroupBy(
                peak => parameter.FileID_ClassName[peak.FileID],
                peak => DataAccess.GetSpotValue(peak, exportType));
            switch (stat) {
                case StatsValue.Average:
                    return groups.ToDictionary(
                        group => group.Key,
                        group => BasicMathematics.Mean(group.ToArray()).ToString()
                    );
                case StatsValue.Stdev:
                    return groups.ToDictionary(
                        group => group.Key,
                        group => ReplaceNaN(BasicMathematics.Stdev(group.ToArray())).ToString()
                    );
            }
            return new Dictionary<string, string>();
        }

        private static double ReplaceNaN(double val) => double.IsNaN(val) ? 0d : val;
    }
}
