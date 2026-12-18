using CompMs.MsdialCore.Algorithm.Annotation.LipidRt;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CompMs.App.Msdial.Model.DataObj
{
    /// <summary>
    /// What a person reads in the GUI about the lipid retention-time order check on one peak or spot: the verdict, and who
    /// set or removed its Confirmed tag.
    /// </summary>
    internal static class LipidRtCheckDescription
    {
        /// <summary>One line for the peak information panel: the evidence sentence, or the outcome and reason.</summary>
        /// <returns>Null when the check has no verdict on the object.</returns>
        public static string? Line(LipidRtVerdict? verdict) {
            if (verdict is null) {
                return null;
            }
            return string.IsNullOrEmpty(verdict.Evidence) ? $"{verdict.Outcome} ({verdict.Reason})" : verdict.Evidence;
        }

        /// <summary>Who set or removed a sourced Confirmed tag, for the manual tag's tooltip.</summary>
        public static string? ConfirmedDetail(PeakSpotTagCollection tags) {
            var confirmed = PeakSpotTag.CONFIRMED;
            if (tags.IsSelected(confirmed)) {
                var source = tags.GetSource(confirmed);
                return source is null ? null : $"Confirmed: set by {source}.";
            }
            return tags.IsSuppressed(confirmed)
                ? "Confirmed: removed by a person after a tool had set it."
                : null;
        }

        /// <summary>The automatic pass provenance and the verdict, with the rules and parameters that produced it.</summary>
        public static string? Detail(PeakSpotTagCollection tags, LipidRtVerdict? verdict) {
            var lines = new List<string>();
            var passed = PeakSpotTag.LIPID_RT_CHECK_PASSED;
            if (tags.IsSelected(passed)) {
                var source = tags.GetSource(passed);
                lines.Add(source is null
                    ? "Lipid RT check passed (automatic)."
                    : $"Lipid RT check passed (automatic, {source}).");
            }
            if (verdict != null) {
                var score = verdict.Score.HasValue ? ", score " + verdict.Score.Value.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
                lines.Add($"Lipid RT check: {verdict.Outcome} ({verdict.Reason}){score}.");
                if (!string.IsNullOrEmpty(verdict.Evidence)) {
                    lines.Add(verdict.Evidence);
                }
                if (!string.IsNullOrEmpty(verdict.RuleVersion) || !string.IsNullOrEmpty(verdict.ParameterHash)) {
                    lines.Add($"Rules {verdict.RuleVersion}, parameter {verdict.ParameterHash}.");
                }
            }
            return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
        }

        /// <summary>
        /// What a person is told after GUI processing when the lipid RT check failed on analysis files or on the alignment.
        /// The failure does not stop processing, and those results are saved without the check's verdicts and tags, which
        /// without this message would look the same as a check that found nothing.
        /// </summary>
        /// <param name="runs">The units the check ran on (an analysis file's name, or the alignment's), with what it did.</param>
        /// <returns>Null when the check failed nowhere.</returns>
        public static string? ProcessingFailures(IEnumerable<(string Unit, LipidRtUnitRun? Run)> runs) {
            if (runs is null) {
                throw new ArgumentNullException(nameof(runs));
            }
            var failed = runs.Where(r => r.Run?.Error != null).ToList();
            if (failed.Count == 0) {
                return null;
            }
            var lines = new List<string>
            {
                "The lipid RT check failed during processing. These results were saved without its verdicts and RT pass tags:",
            };
            lines.AddRange(failed.Select(f => $"{f.Unit}: {f.Run!.Describe()}"));
            return string.Join(Environment.NewLine, lines);
        }
    }
}
