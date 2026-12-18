using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;

namespace CompMs.MsdialCore.Algorithm.Annotation.LipidRt
{
    /// <summary>What applying one unit's verdicts did to its tags.</summary>
    public sealed class LipidRtTagSummary
    {
        /// <summary>RT pass tags cleared before applying the current verdicts.</summary>
        public int Withdrawn { get; internal set; }

        /// <summary>RT pass tags set from the current verdicts.</summary>
        public int Set { get; internal set; }

        /// <summary>Objects that received a verdict.</summary>
        public int Verdicts { get; internal set; }
    }

    /// <summary>
    /// Applies the check's verdicts and automatic RT pass tag to analysis peaks, alignment spots and reruns.
    /// </summary>
    public static class LipidRtTagProtocol
    {
        /// <summary>True when the source is this check's, of any rule version.</summary>
        public static bool IsOwnSource(string source) {
            return source != null && source.StartsWith(LipidRtCheckParameter.TagSourcePrefix, StringComparison.Ordinal);
        }

        /// <summary>Removes the RT pass tag. Returns true if a tag was removed.</summary>
        public static bool Withdraw(PeakSpotTagCollection tags) {
            if (tags is null) {
                throw new ArgumentNullException(nameof(tags));
            }
            var passed = PeakSpotTag.LIPID_RT_CHECK_PASSED;
            if (!tags.IsSelected(passed)) {
                return false;
            }
            tags.Deselect(passed);
            return true;
        }

        /// <summary>
        /// Replaces the automated pass tags and verdicts for one unit. Every passing verdict receives the RT pass tag,
        /// independently of the manual tags.
        /// </summary>
        /// <param name="result">The unit's result; null withdraws the check's tags and clears every verdict, which is
        /// what a unit gets when the check is switched off or could not run.</param>
        /// <param name="parameterHash">The hash of the parameter that produced <paramref name="result"/>.</param>
        public static LipidRtTagSummary Apply<T>(IEnumerable<T> objects, Func<T, int> id, Func<T, PeakSpotTagCollection> tags,
            Action<T, LipidRtVerdict> setVerdict, LipidRtRunResult result, string parameterHash) {
            if (objects is null) throw new ArgumentNullException(nameof(objects));
            if (id is null) throw new ArgumentNullException(nameof(id));
            if (tags is null) throw new ArgumentNullException(nameof(tags));
            if (setVerdict is null) throw new ArgumentNullException(nameof(setVerdict));

            var summary = new LipidRtTagSummary();
            var source = LipidRtCheckParameter.TagSource;
            foreach (var o in objects) {
                var collection = tags(o);
                if (Withdraw(collection)) {
                    summary.Withdrawn++;
                }
                if (result != null && result.TryGet(id(o), out var r)) {
                    setVerdict(o, r.ToVerdict(parameterHash));
                    summary.Verdicts++;
                    if (r.Outcome == LipidRtOutcome.Confirmed) {
                        collection.Select(PeakSpotTag.LIPID_RT_CHECK_PASSED, source);
                        summary.Set++;
                    }
                }
                else {
                    setVerdict(o, null);
                }
            }
            return summary;
        }

        /// <summary><see cref="Apply"/> on the peaks of one analysis file (hook A), keyed by MasterPeakID.</summary>
        public static LipidRtTagSummary ApplyToPeaks(IEnumerable<ChromatogramPeakFeature> peaks, LipidRtRunResult result, string parameterHash) {
            return Apply(peaks, p => p.MasterPeakID, p => p.TagCollection, (p, v) => p.LipidRtVerdict = v, result, parameterHash);
        }

        /// <summary><see cref="Apply"/> on the spots of one alignment (hook B), keyed by MasterAlignmentID.</summary>
        public static LipidRtTagSummary ApplyToSpots(IEnumerable<AlignmentSpotProperty> spots, LipidRtRunResult result, string parameterHash) {
            return Apply(spots, s => s.MasterAlignmentID, s => s.TagCollection, (s, v) => s.LipidRtVerdict = v, result, parameterHash);
        }
    }
}
