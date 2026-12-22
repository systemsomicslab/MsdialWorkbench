using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment;

/// <summary>
/// How far one compound of a file lies from its peak in the reference file, measured at clear
/// peaks of the two files. It takes no part in the correction; the report holds the correction
/// against it, since the anchors say nothing about what lies between them.
/// </summary>
public sealed class AutomaticRtCorrectionPeakShift {
    public AutomaticRtCorrectionPeakShift(int fileId, double originalRt, double shift, double ms1CycleTime) {
        FileId = fileId;
        OriginalRt = originalRt;
        Shift = shift;
        Ms1CycleTime = ms1CycleTime;
    }

    public int FileId { get; }
    public double OriginalRt { get; }
    /// <summary>The RT in the reference file minus the RT in this file, as an anchor's offset.</summary>
    public double Shift { get; }
    /// <summary>The file's MS1 cycle there; 0 when its scans are unknown.</summary>
    public double Ms1CycleTime { get; }
}

/// <summary>
/// A file's peaks, and which of them are clear enough to be found again in another file without
/// doubt: monoisotopic, not among the lowest, low at both edges, and with no other peak of a
/// comparable height at the same m/z near them.
/// </summary>
internal sealed class AutomaticRtCorrectionClearPeaks {
    private const double LowestHeightQuantile = 0.25d;
    private const double MaximumEdgeShare = 0.3d;
    private const double ComparableHeightShare = 1d / 3d;

    private readonly double _mzTolerance;
    private readonly double _rtTolerance;
    // All peaks, by m/z.
    private readonly double[] _mzs;
    private readonly double[] _rts;
    // The positions of the clear ones among them.
    private readonly int[] _clear;
    private readonly bool[] _isClear;

    public AutomaticRtCorrectionClearPeaks(IReadOnlyList<ChromatogramPeakFeature> features, double mzTolerance, double rtTolerance) {
        _mzTolerance = mzTolerance;
        _rtTolerance = rtTolerance;
        var peaks = features
            .Where(feature => feature.PrecursorMz > 0d && feature.PeakFeature.PeakHeightTop > 0d)
            .OrderBy(feature => feature.PrecursorMz)
            .ToList();
        _mzs = peaks.Select(peak => peak.PrecursorMz).ToArray();
        _rts = peaks.Select(peak => peak.ChromXs.RT.Value).ToArray();
        var heights = peaks.Select(peak => peak.PeakFeature.PeakHeightTop).ToArray();
        var lowest = heights.Length == 0 ? 0d : heights.OrderBy(height => height).ElementAt((int)(LowestHeightQuantile * (heights.Length - 1)));
        _isClear = peaks
            .Select((peak, index) => heights[index] >= lowest
                // Below 0 when the isotopes were not looked for.
                && (peak.PeakCharacter?.IsotopeWeightNumber ?? 0) <= 0
                && Math.Max(peak.PeakFeature.PeakHeightLeft, peak.PeakFeature.PeakHeightRight) <= MaximumEdgeShare * heights[index]
                && !At(_mzs[index], _rts[index]).Any(other => other != index && heights[other] > ComparableHeightShare * heights[index]))
            .ToArray();
        _clear = Enumerable.Range(0, _isClear.Length).Where(index => _isClear[index]).ToArray();
    }

    /// <summary>
    /// The shift of every clear peak that has one clear peak of <paramref name="reference"/> within
    /// the tolerances, when no other peak of either file lies nearer to its partner. Ions that
    /// co-elute in both files are one compound and give one shift, the median of theirs, so that a
    /// compound with many ions does not outvote its neighbours.
    /// </summary>
    public List<AutomaticRtCorrectionPeakShift> ShiftsFrom(AutomaticRtCorrectionClearPeaks reference, int fileId, Ms1CycleProfile cycles, Ms1CycleProfile referenceCycles) {
        var ions = new List<(double Rt, double ReferenceRt)>();
        foreach (var own in _clear) {
            var partners = reference.At(_mzs[own], _rts[own]).Where(index => reference._isClear[index]).Take(2).ToList();
            if (partners.Count == 1
                && IsNearest(own, reference._mzs[partners[0]], reference._rts[partners[0]])
                && reference.IsNearest(partners[0], _mzs[own], _rts[own])) {
                ions.Add((_rts[own], reference._rts[partners[0]]));
            }
        }
        ions.Sort();
        var compounds = new List<List<(double Rt, double ReferenceRt)>>();
        var compoundOf = new int[ions.Count];
        for (var index = 0; index < ions.Count; index++) {
            compoundOf[index] = -1;
            for (var earlier = index - 1; earlier >= 0 && CoElute(ions[earlier].Rt, ions[index].Rt, cycles); earlier--) {
                if (CoElute(ions[earlier].ReferenceRt, ions[index].ReferenceRt, referenceCycles)) {
                    compoundOf[index] = compoundOf[earlier];
                    break;
                }
            }
            if (compoundOf[index] < 0) {
                compoundOf[index] = compounds.Count;
                compounds.Add(new List<(double, double)>());
            }
            compounds[compoundOf[index]].Add(ions[index]);
        }
        return compounds
            .Select(compound => (Rt: AutomaticRtCorrectionFitCheck.Median(compound.Select(ion => ion.Rt)), Shift: AutomaticRtCorrectionFitCheck.Median(compound.Select(ion => ion.ReferenceRt - ion.Rt))))
            .Select(compound => new AutomaticRtCorrectionPeakShift(fileId, compound.Rt, compound.Shift, cycles.CycleTimeAt(compound.Rt)))
            .ToList();
    }

    // Two peak tops at most one MS1 scan apart; at the same RT when the scans are unknown.
    private static bool CoElute(double rt, double other, Ms1CycleProfile cycles) => rt == other
        || cycles.NearestScanIndex(rt) >= 0 && Math.Abs(cycles.NearestScanIndex(rt) - cycles.NearestScanIndex(other)) <= 1;

    // The peaks within the tolerances of an m/z and an RT.
    private IEnumerable<int> At(double mz, double rt) {
        for (var index = FirstAtOrAbove(mz - _mzTolerance); index < _mzs.Length && _mzs[index] <= mz + _mzTolerance; index++) {
            if (Math.Abs(_rts[index] - rt) <= _rtTolerance) {
                yield return index;
            }
        }
    }

    private bool IsNearest(int own, double mz, double rt) => At(mz, rt).All(index => Math.Abs(_rts[index] - rt) >= Math.Abs(_rts[own] - rt));

    private int FirstAtOrAbove(double mz) {
        var index = Array.BinarySearch(_mzs, mz);
        if (index < 0) {
            return ~index;
        }
        while (index > 0 && _mzs[index - 1] == mz) index--;
        return index;
    }
}

/// <summary>A stretch of a file's run that its correction moves away from the reference file's RTs.</summary>
internal sealed class AutomaticRtCorrectionMisfit {
    public AutomaticRtCorrectionMisfit(int fileId, double start, double end, double off, double uncorrected) {
        FileId = fileId;
        Start = start;
        End = end;
        Off = off;
        Uncorrected = uncorrected;
    }

    public int FileId { get; }
    /// <summary>The measured RT of the first and of the last of its peaks.</summary>
    public double Start { get; }
    public double End { get; }
    /// <summary>The median, over its peaks, of the RT in the reference file minus the corrected RT.</summary>
    public double Off { get; }
    /// <summary>The same median without the correction.</summary>
    public double Uncorrected { get; }
}

/// <summary>
/// Holds a correction against the shifts measured at the files' clear peaks: where it is off, and
/// whether a shift agrees with the peaks near it.
/// </summary>
/// <remarks>
/// A single peak proves nothing: it may be another compound of the same m/z. So the peaks are taken
/// nine at a time, in RT order, and a stretch counts when the median of the nine lies off the
/// corrected RT by more than two peak tops rounded to whole MS1 scans can, by more than three
/// standard errors of that median (from the scatter of the peaks about their neighbours), and by
/// more than two fifths of the RT tolerance of the alignment; when that is farther off than without
/// the correction, by more than one such rounding and by more than a fifth of the tolerance; and
/// when four in five of its peaks agree.
/// The run is judged from its first clear peak to its last, before the first anchor and after the
/// last one too.
/// <para>
/// Two fifths, because a smaller shift hardly changes what the alignment finds: it takes fewer than
/// two in a hundred compounds out of the tolerance. From there on the share rises fast, to about
/// one in ten at six tenths of the tolerance and to most of them beyond the tolerance.
/// </para>
/// </remarks>
internal sealed class AutomaticRtCorrectionFitCheck {
    private const int PeaksPerWindow = 9;
    private const double MaximumMinutesOfWindow = 2d;
    private const int MinimumPeaksOfStretch = 7;
    private const double MinimumShareThatAgrees = 0.8d;
    private const int MinimumPeaksNear = 5;
    private const double MinutesNear = 0.5d;
    private const double MinutesNearAtMost = 1d;
    // Rounding both peak tops to whole scans moves a shift by up to two cycles.
    private const double CyclesOfRounding = 2.5d;
    private const double StandardErrors = 3d;
    private const double ShareOfAlignmentTolerance = 0.4d;
    // Worse than without the correction by more than one peak top's rounding, and by enough to matter.
    private const double CyclesWorse = 1.5d;
    private const double ShareOfAlignmentToleranceWorse = 0.2d;
    // A peak this many times the usual scatter off its neighbours is another compound.
    private const double ScattersOfAnotherCompound = 5d;
    private const int NeighboursOnEachSide = 5;

    private readonly Dictionary<int, List<AutomaticRtCorrectionPeakShift>> _shifts;
    private readonly double _scatter;
    private readonly double _smallestWorsening;

    /// <param name="alignmentRtTolerance">The RT tolerance of the alignment (min); 0 when unknown.</param>
    public AutomaticRtCorrectionFitCheck(IEnumerable<AutomaticRtCorrectionPeakShift> shifts, AlignmentRetentionTimeCorrectionCollection correction, double alignmentRtTolerance) {
        SmallestThatMatters = ShareOfAlignmentTolerance * alignmentRtTolerance;
        _smallestWorsening = ShareOfAlignmentToleranceWorse * alignmentRtTolerance;
        var all = shifts.GroupBy(shift => shift.FileId).ToDictionary(file => file.Key, file => file.OrderBy(shift => shift.OriginalRt).ToList());
        var scatter = Scatter(all.Values);
        _shifts = all.ToDictionary(file => file.Key, file => WithoutOtherCompounds(file.Value, scatter));
        _scatter = Scatter(_shifts.Values);
        Misfits = _shifts
            .Where(file => file.Key != correction.ReferenceFileId && correction.TryGetModel(file.Key, out _))
            .SelectMany(file => FindMisfits(file.Key, file.Value, rt => correction.Correct(file.Key, rt) - rt))
            .ToList();
    }

    public IReadOnlyList<AutomaticRtCorrectionMisfit> Misfits { get; }

    /// <summary>A shift smaller than this (min) hardly changes what the alignment finds; 0 when its RT tolerance is unknown.</summary>
    public double SmallestThatMatters { get; }

    /// <summary>The file's shifts the check used, in RT order.</summary>
    public IReadOnlyList<AutomaticRtCorrectionPeakShift> ShiftsOf(int fileId) => _shifts.TryGetValue(fileId, out var shifts) ? shifts : Array.Empty<AutomaticRtCorrectionPeakShift>();

    /// <summary>
    /// Whether the peaks nearest <paramref name="rt"/> were shifted by <paramref name="shift"/> too;
    /// null when too few lie near it to say. Where that is so, peaks twice as far away can still
    /// confirm the shift. They cannot contradict it, since the RT may drift from there to here.
    /// </summary>
    public bool? Agrees(int fileId, double rt, double shift) => Agrees(fileId, rt, shift, MinutesNear)
        ?? (Agrees(fileId, rt, shift, MinutesNearAtMost) == true ? true : null);

    private bool? Agrees(int fileId, double rt, double shift, double minutes) {
        var near = ShiftsOf(fileId)
            .Where(peak => Math.Abs(peak.OriginalRt - rt) <= minutes)
            .OrderBy(peak => Math.Abs(peak.OriginalRt - rt))
            .Take(PeaksPerWindow)
            .ToList();
        return near.Count < MinimumPeaksNear
            ? null
            : Math.Abs(Median(near.Select(peak => peak.Shift)) - shift) <= Limit(CycleOf(ShiftsOf(fileId)));
    }

    internal static double Median(IEnumerable<double> values) {
        var ordered = values.OrderBy(value => value).ToList();
        return ordered.Count == 0 ? 0d : (ordered[(ordered.Count - 1) / 2] + ordered[ordered.Count / 2]) / 2d;
    }

    private double Limit(double cycle) => new[] {
        CyclesOfRounding * cycle,
        // 1.2533 / sqrt(n) of the scatter is the standard error of a median of n.
        StandardErrors * 1.2533d * _scatter / Math.Sqrt(PeaksPerWindow),
        SmallestThatMatters,
    }.Max();

    private static double CycleOf(IReadOnlyList<AutomaticRtCorrectionPeakShift> shifts) => Median(shifts.Select(shift => shift.Ms1CycleTime));

    private IEnumerable<AutomaticRtCorrectionMisfit> FindMisfits(int fileId, List<AutomaticRtCorrectionPeakShift> peaks, Func<double, double> applied) {
        var cycle = CycleOf(peaks);
        // An unknown MS1 cycle says nothing about how much is rounding.
        if (peaks.Count < PeaksPerWindow || cycle <= 0d) {
            yield break;
        }
        var limit = Limit(cycle);
        var worsening = Math.Max(CyclesWorse * cycle, _smallestWorsening);
        var off = peaks.Select(peak => peak.Shift - applied(peak.OriginalRt)).ToList();
        // Of each nine peaks: 1 when they lie later than the corrected RT, -1 when earlier, 0 when it fits.
        var windows = Enumerable.Range(0, peaks.Count - PeaksPerWindow + 1)
            .Select(first => {
                var median = Median(off.GetRange(first, PeaksPerWindow));
                var uncorrected = Median(peaks.GetRange(first, PeaksPerWindow).Select(peak => peak.Shift));
                return Math.Abs(median) > limit
                    && Math.Abs(median) > Math.Abs(uncorrected) + worsening
                    && peaks[first + PeaksPerWindow - 1].OriginalRt - peaks[first].OriginalRt <= MaximumMinutesOfWindow
                    ? Math.Sign(median) : 0;
            })
            .ToArray();
        var stretches = new List<(int Side, int Start, int End)>();
        for (var first = 0; first < windows.Length; first++) {
            if (windows[first] == 0) {
                continue;
            }
            var side = windows[first];
            var last = first;
            // One window that fits, between two that do not, does not end the stretch.
            while (last + 1 < windows.Length && windows[last + 1] == side || last + 2 < windows.Length && windows[last + 2] == side) {
                last++;
            }
            var members = Enumerable.Range(first, last - first + PeaksPerWindow).ToList();
            bool IsOff(int index) => side * off[index] > limit / 2d;
            // The outermost peaks of the first and last window can still fit.
            var start = members.First(IsOff);
            var end = members.Last(IsOff);
            members = Enumerable.Range(start, end - start + 1).ToList();
            if (members.Count >= MinimumPeaksOfStretch
                && members.Count(IsOff) >= MinimumShareThatAgrees * members.Count
                && Math.Abs(Median(members.Select(index => off[index]))) > limit) {
                var previous = stretches.Count == 0 ? (Side: 0, Start: 0, End: -1) : stretches[stretches.Count - 1];
                if (previous.Side == side && start <= previous.End) {
                    // The two share peaks: one stretch.
                    start = previous.Start;
                    stretches.RemoveAt(stretches.Count - 1);
                }
                stretches.Add((side, start, end));
            }
            first = last;
        }
        foreach (var (_, start, end) in stretches) {
            yield return new AutomaticRtCorrectionMisfit(
                fileId,
                peaks[start].OriginalRt,
                peaks[end].OriginalRt,
                Median(off.GetRange(start, end - start + 1)),
                Median(peaks.GetRange(start, end - start + 1).Select(peak => peak.Shift)));
        }
    }

    // How far a compound's shift usually lies from its neighbours', as a standard deviation.
    private static double Scatter(IEnumerable<List<AutomaticRtCorrectionPeakShift>> files) {
        const int neighbours = 3;
        return 1.4826d * Median(files.SelectMany(file => Enumerable.Range(neighbours, Math.Max(0, file.Count - 2 * neighbours))
            .Select(index => Math.Abs(file[index].Shift - Median(file.GetRange(index - neighbours, 2 * neighbours + 1).Select(shift => shift.Shift))))));
    }

    private static List<AutomaticRtCorrectionPeakShift> WithoutOtherCompounds(List<AutomaticRtCorrectionPeakShift> shifts, double scatter) {
        var limit = Math.Max(ScattersOfAnotherCompound * scatter, CyclesOfRounding * CycleOf(shifts));
        return shifts.Where((shift, index) => {
            var first = Math.Max(0, index - NeighboursOnEachSide);
            var last = Math.Min(shifts.Count - 1, index + NeighboursOnEachSide);
            var neighbours = shifts.GetRange(first, last - first + 1).Where(other => !ReferenceEquals(other, shift)).Select(other => other.Shift).ToList();
            return neighbours.Count < 3 || Math.Abs(shift.Shift - Median(neighbours)) <= limit;
        }).ToList();
    }
}
