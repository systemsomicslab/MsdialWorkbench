using CompMs.Common.Components;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.Common.Algorithm.PeakPick;

/// <summary>The settings of <see cref="LadderNoiseCleanup"/>, in the units the settings screen and the method file show.</summary>
public sealed class LadderNoiseCleanupOptions
{
    public const double DefaultMinRippleRatio = 2.5d, MinRippleRatioLowerBound = 1d, MinRippleRatioUpperBound = 10d;
    public const double DefaultMaxProminencePercent = 30d, MaxProminencePercentLowerBound = 5d, MaxProminencePercentUpperBound = 80d;
    public const int DefaultRippleWindow = 120, RippleWindowLowerBound = 30, RippleWindowUpperBound = 1000;
    public const int DefaultMinRipples = 5, MinRipplesLowerBound = 3, MinRipplesUpperBound = 20;
    public const int DefaultMinRegularPeaks = 9, MinRegularPeaksLowerBound = 6, MinRegularPeaksUpperBound = 50;
    public const double DefaultMaxSpacingVariationPercent = 10d, MaxSpacingVariationPercentLowerBound = 1d, MaxSpacingVariationPercentUpperBound = 30d;

    public static LadderNoiseCleanupOptions Default { get; } = new LadderNoiseCleanupOptions();

    public LadderNoiseCleanupOptions(
        double minRippleRatio = DefaultMinRippleRatio,
        double maxProminencePercent = DefaultMaxProminencePercent,
        int rippleWindow = DefaultRippleWindow,
        int minRipples = DefaultMinRipples,
        bool removeRegularLadders = true,
        int minRegularPeaks = DefaultMinRegularPeaks,
        double maxSpacingVariationPercent = DefaultMaxSpacingVariationPercent) {
        MinRippleRatio = Within(minRippleRatio, MinRippleRatioLowerBound, MinRippleRatioUpperBound, nameof(minRippleRatio));
        MaxProminencePercent = Within(maxProminencePercent, MaxProminencePercentLowerBound, MaxProminencePercentUpperBound, nameof(maxProminencePercent));
        RippleWindow = (int)Within(rippleWindow, RippleWindowLowerBound, RippleWindowUpperBound, nameof(rippleWindow));
        MinRipples = (int)Within(minRipples, MinRipplesLowerBound, MinRipplesUpperBound, nameof(minRipples));
        RemoveRegularLadders = removeRegularLadders;
        MinRegularPeaks = (int)Within(minRegularPeaks, MinRegularPeaksLowerBound, MinRegularPeaksUpperBound, nameof(minRegularPeaks));
        MaxSpacingVariationPercent = Within(maxSpacingVariationPercent, MaxSpacingVariationPercentLowerBound, MaxSpacingVariationPercentUpperBound, nameof(maxSpacingVariationPercent));
    }

    /// <summary>A shallow peak stays when its prominence is at least this many times the reference ripple.</summary>
    public double MinRippleRatio { get; }
    /// <summary>A peak stays when its prominence is at least this share of its height, in %, whatever the ripples are.</summary>
    public double MaxProminencePercent { get; }
    /// <summary>The ripples are taken from this many MS1 scans on each side of the peak.</summary>
    public int RippleWindow { get; }
    /// <summary>The reference ripple is the one with this rank by prominence; with fewer ripples every peak stays.</summary>
    public int MinRipples { get; }
    /// <summary>Whether long runs of equally spaced peaks are removed as well.</summary>
    public bool RemoveRegularLadders { get; }
    /// <summary>The number of equally spaced maxima that makes a regular ladder.</summary>
    public int MinRegularPeaks { get; }
    /// <summary>The largest standard deviation of the spacings in a regular ladder, in % of their mean.</summary>
    public double MaxSpacingVariationPercent { get; }

    private static double Within(double value, double lowerBound, double upperBound, string name) =>
        value >= lowerBound && value <= upperBound ? value
            : throw new ArgumentOutOfRangeException(name, value, $"The value must be from {lowerBound} to {upperBound}.");
}

/// <summary>Which test of <see cref="LadderNoiseCleanup"/> takes a peak for noise.</summary>
public enum LadderNoiseVerdict
{
    /// <summary>Not noise.</summary>
    None,
    /// <summary>A shallow peak no larger than the other ripples around it.</summary>
    Ripple,
    /// <summary>One of a long run of equally spaced peaks.</summary>
    RegularLadder,
}

/// <summary>What <see cref="LadderNoiseCleanup.Examine"/> measured on one peak.</summary>
public sealed class LadderNoiseEvidence
{
    public LadderNoiseVerdict Verdict { get; internal set; }
    /// <summary>The peak's top on the trace, which may be up to two scans from the detected one.</summary>
    public int Top { get; internal set; }
    /// <summary>The smoothed intensity at the top.</summary>
    public double Height { get; internal set; }
    /// <summary>Rise above the higher of the two valleys beside the peak, in % of the height.</summary>
    public double ProminencePercent { get; internal set; }
    /// <summary>The number of ripples in the window; null when the peak was too prominent to be compared with them.</summary>
    public int? Ripples { get; internal set; }
    /// <summary>The prominence divided by that of the reference ripple; null with too few ripples.</summary>
    public double? RippleRatio { get; internal set; }
    /// <summary>The mean distance between the peaks of the most regular run, in the unit of the chromatogram; null when there is no run.</summary>
    public double? Spacing { get; internal set; }
    /// <summary>The standard deviation of that distance, in % of it.</summary>
    public double? SpacingVariationPercent { get; internal set; }

    // The part of the trace around the top that is higher than the deepest valley a removable peak can have. Another top
    // in it is a top of the same larger peak. Null when it reaches beyond the ripple window and so is a background.
    internal (int Left, int Right)? Summit { get; set; }
}

/// <summary>
/// Finds the peaks of a "ladder": many small peaks at one m/z that are fluctuations of a persistent ion's signal.
/// </summary>
/// <remarks>
/// A real peak can be as small as a rung, so neither the size, the shape nor the number of peaks at the m/z decides.
/// A rung is told by its neighbours on the same trace: there are several others as prominent as it is, or it belongs to
/// a long run of equally spaced ones. The prominence of a maximum is its rise above the higher of its two valleys, each
/// the lowest point before the trace rises above the maximum.
/// </remarks>
public static class LadderNoiseCleanup
{
    // Peaks of a regular run are up to three times as prominent as each other. A peak that falls to the baseline on both
    // sides is not part of a ladder's fluctuation, however regular its neighbours are.
    private const double SimilarProminence = 3d, MaxRegularProminenceRatio = .95;

    /// <summary>
    /// Whether a peak with these smoothed heights can be a rung at all. The prominence is at least the rise above the
    /// higher edge, so a peak that stands clear of its edges needs no trace.
    /// </summary>
    public static bool CanBeNoise(double leftHeight, double topHeight, double rightHeight, LadderNoiseCleanupOptions options) {
        var limit = options.MaxProminencePercent / 100d;
        if (options.RemoveRegularLadders) limit = Math.Max(limit, MaxRegularProminenceRatio);
        return topHeight > 0d && topHeight - Math.Max(leftHeight, rightHeight) < limit * topHeight;
    }

    /// <summary>
    /// Judges one detected peak on the smoothed trace of its m/z. The scan numbers of <paramref name="peak"/> are
    /// positions in the trace. Null when the peak is not on the trace.
    /// </summary>
    public static LadderNoiseEvidence Examine(PeakDetectionResult peak, Chromatogram smoothed, LadderNoiseCleanupOptions options) {
        if (peak is null) throw new ArgumentNullException(nameof(peak));
        if (smoothed is null) throw new ArgumentNullException(nameof(smoothed));
        if (options is null) throw new ArgumentNullException(nameof(options));
        int left = peak.ScanNumAtLeftPeakEdge, right = peak.ScanNumAtRightPeakEdge, top = peak.ScanNumAtPeakTop;
        if (left < 0 || left >= top || top >= right || right >= smoothed.Length) return null;
        var trace = new double[smoothed.Length];
        for (int i = 0; i < trace.Length; i++) {
            trace[i] = smoothed.Intensity(i);
            if (double.IsNaN(trace[i]) || double.IsInfinity(trace[i])) return null;
        }
        // The peak was detected on a slightly different trace, before its mass was refined.
        int from = Math.Max(1, top - 2), to = Math.Min(trace.Length - 2, top + 2);
        for (int i = from; i <= to; i++) {
            if (trace[i] > trace[top]) top = i;
        }
        var height = trace[top];
        if (!(height > 0d)) return null;

        var prominences = MeasureProminences(trace);
        var prominence = prominences[top];
        var evidence = new LadderNoiseEvidence { Top = top, Height = height, ProminencePercent = 100d * prominence / height };
        if (options.RemoveRegularLadders && prominence < MaxRegularProminenceRatio * height
            && MeasureRegularity(trace, prominences, top, options.MinRegularPeaks - 1) is { } run) {
            evidence.Spacing = (smoothed.Time(run.Last) - smoothed.Time(run.First)) / (options.MinRegularPeaks - 1);
            evidence.SpacingVariationPercent = 100d * run.Variation;
            if (run.Variation < options.MaxSpacingVariationPercent / 100d) {
                evidence.Verdict = LadderNoiseVerdict.RegularLadder;
                return evidence;
            }
        }

        var maxProminenceRatio = options.MaxProminencePercent / 100d;
        if (!(prominence < maxProminenceRatio * height)) return evidence;
        var ripples = CollectRipples(trace, prominences, Math.Max(1, top - options.RippleWindow), Math.Min(trace.Length - 2, top + options.RippleWindow),
            left, right, maxProminenceRatio);
        evidence.Ripples = ripples.Count;
        if (ripples.Count < options.MinRipples) return evidence;
        ripples.Sort();
        var reference = ripples[ripples.Count - options.MinRipples];
        evidence.RippleRatio = prominence / reference;
        if (prominence < options.MinRippleRatio * reference) {
            evidence.Verdict = LadderNoiseVerdict.Ripple;
            evidence.Summit = FindSummit(trace, top, (1d - maxProminenceRatio) * height, options.RippleWindow);
        }
        return evidence;
    }

    /// <summary>
    /// The peaks to remove: those with a verdict, but for one of the ripples on the top of a larger peak that nothing
    /// else represents. The detected top of a broad or noisy peak may be any of its ripples, and removing it would remove
    /// the larger peak from the result.
    /// </summary>
    /// <param name="masses">The m/z of every peak, in ascending order.</param>
    /// <param name="tops">The position of every peak's top on the trace.</param>
    /// <param name="evidence">What <see cref="Examine"/> gave for each peak; null for a peak that stays.</param>
    /// <param name="massTolerance">Peaks within this m/z difference are peaks of the same trace.</param>
    public static bool[] SelectNoise(IReadOnlyList<double> masses, IReadOnlyList<int> tops, IReadOnlyList<LadderNoiseEvidence> evidence, double massTolerance) {
        if (masses is null) throw new ArgumentNullException(nameof(masses));
        if (tops is null) throw new ArgumentNullException(nameof(tops));
        if (evidence is null) throw new ArgumentNullException(nameof(evidence));
        if (tops.Count != masses.Count || evidence.Count != masses.Count) throw new ArgumentException("Every peak needs its m/z, top and evidence.");
        LadderNoiseVerdict Verdict(int i) => evidence[i]?.Verdict ?? LadderNoiseVerdict.None;
        var noise = Enumerable.Range(0, masses.Count).Select(i => Verdict(i) != LadderNoiseVerdict.None).ToArray();
        // From the highest down, so that it is the highest ripple that stays for the larger peak.
        foreach (int i in Enumerable.Range(0, masses.Count).Where(i => evidence[i]?.Summit != null).OrderByDescending(i => evidence[i].Height).ThenBy(i => i)) {
            var summit = evidence[i].Summit.Value;
            // A rung of a regular ladder also stands for the summit it is on: the summit is that rung.
            bool Represents(int j) => (!noise[j] || Verdict(j) == LadderNoiseVerdict.RegularLadder) && tops[j] >= summit.Left && tops[j] <= summit.Right;
            bool represented = false;
            for (int j = i - 1; j >= 0 && masses[i] - masses[j] <= massTolerance && !represented; j--) represented = Represents(j);
            for (int j = i + 1; j < masses.Count && masses[j] - masses[i] <= massTolerance && !represented; j++) represented = Represents(j);
            if (!represented) noise[i] = false;
        }
        return noise;
    }

    private static (int Left, int Right)? FindSummit(double[] trace, int top, double level, int window) {
        int left = top, right = top;
        while (left > 0 && trace[left - 1] > level) left--;
        while (right < trace.Length - 1 && trace[right + 1] > level) right++;
        return top - left > window || right - top > window ? null : (left, right);
    }

    // The shallow maxima from first to last, without those between the peak's own edges. Deeper ones are peaks.
    private static List<double> CollectRipples(double[] trace, double[] prominences, int first, int last, int left, int right, double maxProminenceRatio) {
        var ripples = new List<double>();
        for (int i = first; i <= last; i++) {
            if (!TryGetMaximum(trace, ref i, out var start)) continue;
            if (start >= left && start <= right) continue;
            var prominence = prominences[start];
            if (prominence > 0d && prominence < maxProminenceRatio * trace[start]) ripples.Add(prominence);
        }
        return ripples;
    }

    // The most evenly spaced run of gaps + 1 similar maxima that the peak belongs to; null when there are not so many.
    private static (int First, int Last, double Variation)? MeasureRegularity(double[] trace, double[] prominences, int top, int gaps) {
        var prominence = prominences[top];
        var tops = new List<int>();
        int self = -1;
        for (int i = 1; i < trace.Length - 1; i++) {
            if (!TryGetMaximum(trace, ref i, out var start)) continue;
            if (top >= start && top <= i) {
                self = tops.Count;
            }
            else {
                var other = prominences[start];
                if (other * SimilarProminence < prominence || other > prominence * SimilarProminence) continue;
            }
            tops.Add((start + i) / 2);
        }
        if (self < 0 || tops.Count <= gaps) return null;
        (int, int, double)? best = null;
        var lowest = double.PositiveInfinity;
        for (int s = Math.Max(0, self - gaps); s <= Math.Min(self, tops.Count - 1 - gaps); s++) {
            double mean = (tops[s + gaps] - tops[s]) / (double)gaps, squares = 0d;
            for (int i = s; i < s + gaps; i++) {
                var difference = tops[i + 1] - tops[i] - mean;
                squares += difference * difference;
            }
            var variation = Math.Sqrt(squares / gaps) / mean;
            if (variation < lowest) {
                lowest = variation;
                best = (tops[s], tops[s + gaps], variation);
            }
        }
        return best;
    }

    // Whether a maximum starts at the position; a flat one counts once. Moves the position to its last point.
    private static bool TryGetMaximum(double[] trace, ref int position, out int start) {
        start = position;
        if (!(trace[position] > trace[position - 1])) return false;
        while (position < trace.Length - 1 && trace[position + 1] == trace[start]) position++;
        return position < trace.Length - 1 && trace[position + 1] < trace[start];
    }

    // The rise of every point above the higher of its valleys, 0 on a slope: the lowest points on either side before the
    // trace rises above it, or ends.
    private static double[] MeasureProminences(double[] trace) {
        var prominences = new double[trace.Length];
        var valleys = new double[trace.Length];
        var higher = new int[trace.Length];
        // From either side: the points that no later one reaches stay in "higher", each with the valley it closes.
        int count = 0;
        for (int i = 0; i < trace.Length; i++) {
            Descend(i);
            prominences[i] = valleys[i];
        }
        count = 0;
        for (int i = trace.Length - 1; i >= 0; i--) {
            Descend(i);
            prominences[i] = trace[i] - Math.Max(prominences[i], valleys[i]);
        }
        return prominences;

        void Descend(int i) {
            var valley = trace[i];
            while (count > 0 && trace[higher[count - 1]] <= trace[i]) valley = Math.Min(valley, valleys[higher[--count]]);
            valleys[i] = valley;
            higher[count++] = i;
        }
    }
}
