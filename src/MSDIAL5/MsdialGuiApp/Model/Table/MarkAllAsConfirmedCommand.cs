using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;

namespace CompMs.App.Msdial.Model.Table
{
    /// <summary>
    /// "Mark all as confirmed" and "Mark all as unconfirmed" of the peak tables: a person's decision on Confirmed for every
    /// peak or spot the table shows. While the table is filtered, only the rows left by the filters are marked; the rows
    /// the filters hide keep their tags.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Marking all as confirmed takes ownership of any sourced Confirmed tag. Marking all as unconfirmed removes
    /// Confirmed and records a suppression when the tag has a source. Undo restores its provenance and suppression.
    /// The automatic RT pass tag is independent of both commands.
    /// </para>
    /// </remarks>
    internal sealed class MarkAllAsConfirmedCommand<T> : IDoCommand where T : IPeakSpotTagEditable
    {
        private readonly IReadOnlyList<T> _peaks;
        private readonly bool _status;
        private readonly List<(T Peak, PeakSpotTagState Before)> _changed;

        public MarkAllAsConfirmedCommand(IReadOnlyList<T> peaks, bool status) {
            _peaks = peaks ?? throw new ArgumentNullException(nameof(peaks));
            _status = status;
            _changed = new List<(T, PeakSpotTagState)>();
        }

        public void Do() {
            _changed.Clear();
            foreach (var peak in _peaks) {
                var before = peak.CapturePeakSpotTag(PeakSpotTag.CONFIRMED);
                if (_status) {
                    if (before.IsSelected && before.Source is null && !before.IsSuppressed) {
                        continue; // already the person's
                    }
                    peak.SelectPeakSpotTagByPerson(PeakSpotTag.CONFIRMED);
                }
                else {
                    if (!before.IsSelected) {
                        continue;
                    }
                    peak.Confirmed = false;
                }
                _changed.Add((peak, before));
            }
        }

        public void Undo() {
            foreach (var (peak, before) in _changed) {
                peak.RestorePeakSpotTag(before);
            }
        }
    }
}
