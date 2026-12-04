using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.MassCalibration;

/// <summary>One model tried: its terms and its mean losses on the points held out from it.</summary>
public sealed class MassErrorCandidate
{
    public MassErrorCandidate(MassErrorTerms terms, double heldOutLoss, double heldOutBiweightLoss = double.NaN) {
        Terms = terms;
        HeldOutLoss = heldOutLoss;
        HeldOutBiweightLoss = heldOutBiweightLoss;
    }

    public MassErrorTerms Terms { get; }

    /// <summary>
    /// Mean over all points of the squared residual on held-out points, in units of each point's scatter and capped at
    /// the biweight cut-off, by which a model is chosen among those tried; NaN when the model could not be fitted (too
    /// few points, or terms that cannot be told apart).
    /// </summary>
    public double HeldOutLoss { get; }

    /// <summary>
    /// Mean over all points of the biweight loss of the residual on held-out points, the fit's own objective
    /// (<see cref="MassErrorModelFitter.BiweightLoss"/>), by which a model is judged against the m/z as read; NaN when
    /// the model could not be fitted.
    /// </summary>
    public double HeldOutBiweightLoss { get; }

    public bool CouldBeFitted => !double.IsNaN(HeldOutLoss);
}

/// <summary>
/// Whether one file's MS1 or MS2 m/z should be recalibrated, and by which model: the model chosen by cross-validation
/// among a constant offset, a 1/√(m/z) term or a piecewise linear term in ln(m/z), a retention-time drift and
/// isolation-window offsets, and the rule that decides whether it is worth applying.
/// </summary>
/// <remarks>
/// <para>
/// The points are split into <see cref="Folds"/> by feature. Each model is fitted to the other folds, and the residual
/// of each point when its fold is held out is scored twice: by its square in units of the point's scatter, capped at
/// the biweight's cut-off, and by the biweight loss the fit itself minimizes
/// (<see cref="MassErrorModelFitter.BiweightLoss"/>, the square near zero). The cross-validation prefers the simplest
/// model whose capped loss is within one standard error of the best (the paired difference, or
/// <see cref="NegligibleLoss"/>). That model is chosen when it improved the held-out points on the m/z as read: when, by
/// the biweight loss and the same rule, it is better than leaving them as read. Where the scatter is wide, as for weak
/// product ions, the capped square takes in a shoulder of satellite peaks tens of ppm below the peak almost as fully as
/// the peak itself, so its optimum moves off the peak and a correct offset can score no better than the m/z as read;
/// the biweight keeps its optimum on the peak, as the fit does.
/// </para>
/// <para>
/// A model is applied only when all of these hold: at least <see cref="MassErrorEstimate.MinimumSignalPairs"/> points
/// stand above the background as read; the model improved the held-out points on the m/z as read; at some point within
/// its band the error it models is at least the minimum correction and at least <see cref="SignificanceFactor"/>
/// standard errors from zero (of the points where it reaches the minimum correction, the one where it is most standard
/// errors from zero is tested); what it leaves of the errors still has at least
/// <see cref="MassErrorEstimate.MinimumSignalPairs"/> points above the background; what it leaves of the errors of the
/// points of the peak as read scatters no more than <see cref="MaximumScatterGrowth"/> times those errors as read; and
/// what it leaves of them is centred within <see cref="MaximumPeakShift"/> standard errors of that centre of zero, or
/// within <see cref="MaximumPeakShiftOfScatter"/> of their scatter, whichever is wider; and the median of what it
/// leaves of them, every point weighing alike, lies no farther from zero than their median as read, or within
/// <see cref="MaximumMedianShift"/> standard errors of that median of zero.
/// </para>
/// <para>
/// The points of the peak as read are those whose error lies within <see cref="MassErrorEstimate.HalfWidthPpm"/> of
/// <see cref="MassErrorEstimate.OffsetPpm"/>. Their scatter (1.2533 × the mean absolute deviation from the median, the
/// SD of normal errors) is measured as read and after the model over the same points, so that an error the model
/// takes out narrows the peak and points the model draws in from outside it do not count. A model that a few far
/// points pull, at the ends of a short range of m/z, can pass the held-out comparison and still move the points of the
/// peak apart, which widens it, or move them all away from zero, which shifts its centre. The mean absolute deviation
/// is used rather than the median one because the ratio of two median absolute deviations scatters too widely over
/// tens of points: a correct model with as many terms as the piecewise one would too often seem to widen the peak.
/// The centre is measured as the fit weighs the points: their biweight location, each in units of the scatter of its
/// intensity class (<see cref="MassErrorModelFitter.Location"/>), with its standard error. A median that weighs every
/// point alike, held to that allowance, reads the centre of the many weak ions where the fit follows the few intense
/// ones, and refuses a correct offset whenever the two read apart.
/// </para>
/// <para>
/// That centre in turn lets a minority of intense ions set the model and leave the many weak ones off zero. So the bulk
/// of the peak is also read every point weighing alike, against what it read rather than against zero alone: a model
/// may not leave the median of the n points of the peak both farther from zero than it read and more than
/// <see cref="MaximumMedianShift"/> standard errors of that median (1.2533 × the scatter left / √n) from zero. A correct offset moves that median toward zero even when it does not take it all the way: where 15% of 400
/// MS1 points, the intense ions, read +3.5 ppm and the rest +2 ppm, the offset of +3.1 ppm moves it from about +2.4 to
/// -0.6 ppm and is applied; where a fifth read +3 ppm and the rest 0 ppm, an offset of some +2.4 ppm would move it from
/// about +0.7 to -1.7 ppm, four ions in five away from their m/z, and is refused. The allowance in standard errors
/// keeps the noise of the median from refusing a correct model of an error that changes with m/z, whose median as read
/// may lie near zero: held to the median as read alone, 10-22% of the correct 1/√(m/z) and piecewise models of product
/// ions that pass every other condition were refused (160-400 points, an independent generator), with the allowance
/// none.
/// </para>
/// <para>
/// When the model the cross-validation preferred does not improve the held-out points on the m/z as read, or the chosen
/// model is refused for what it leaves of the errors (too few points above the background, a wider scatter, a centre
/// or median off zero), the models with some of its terms dropped, and none added, that improved the held-out points
/// on the m/z as read are judged, and of those that pass every condition the one with the lowest capped held-out loss
/// is applied instead; <see cref="Reason"/> then says which model was refused and why, and which was applied. The
/// preferred model may owe its capped loss to terms that only follow a few far points, as a piecewise term that a
/// cluster of distorted low-m/z product ions pulls does, while the offset alone improves the held-out points. A chosen
/// model whose error stays below the minimum correction, or is not significant, is not replaced: trying other models
/// until one passes would find an error where there is none. When nothing is applied, <see cref="Reason"/> says which
/// condition failed.
/// </para>
/// <para>
/// The allowances were set by simulation over the test generators' seeds 0-999, and checked against an independent
/// generator with other spreads of m/z, intensity and scatter. A correct model was refused for what it leaves of the
/// errors in none of the files with a 1/√(m/z) error smaller than the scatter (50 to 400 points, a fifth of them wrong
/// matches), and in 0.1-0.6% of the files with an error that rises only below m/z 150, read with a constant scatter in
/// mDa (80-100 points; none from 150 points). Models that a simulated cluster of distorted low-m/z product ions pulls
/// (a fifth of the points, below m/z 110, reading -55 ppm) widen the scatter of the peak 1.9-fold or more
/// in nine files of ten (median 2.2 to 3.1 times); in simulated files with a shoulder of satellite peaks 33-55 ppm below
/// the peak, an offset that the satellites draw to them leaves the peak some 40 ppm, tens of standard errors, from
/// zero. Where 15% of 400 MS1 points, the intense ions, read 1.25 or 1.5 ppm above the rest, a median
/// weighing every point alike, held to the allowance of the centre, refused the correct offset in 8 and 19 of 20 files,
/// the centre as the fit weighs the points in none; where they read 1.5 ppm above the rest, the offset passes the
/// check of the median against the median as read in all of 200 files (seeds 0-199). Where a fifth of the MS1 points
/// read +3 ppm and the rest 0 ppm, the offset the intense ones set was applied in 6, 0 and 0 of 500 files at 160, 400
/// and 1000 points (353, 445 and 488 without that check; in the independent generator 74, 10 and 2 of 500 at 60, 160
/// and 400 points, against 179, 349 and 442). Over windows reading up to 10 ppm apart about +3 ppm beside a cluster of
/// distorted low-m/z ions (seeds 0-49), an offset of +2.1 to +2.8 ppm was applied in 7 files in place of a piecewise
/// model that did not improve the held-out points, where nothing would otherwise be applied. On product ions without
/// an error (60, 160 and 400 points, a fifth wrong matches) a model was applied in 4.5, 2.0 and 0.8% of 1000 files
/// (4.7, 3.2 and 1.3% with the capped loss as the judge), and in 4.5, 3.4 and 0.9% in the independent generator (5.0,
/// 4.2 and 0.8%). Over a peak at +7 ppm with 45% of its ions in a satellite shoulder, at 160 points, a model was
/// applied in 140 of 200 files rather than 91, one of them, as before, more than 5 ppm off; in the independent
/// generator, at 60, 160 and 400 points, in 185, 301 and 426 of 500 files rather than 105, 182 and 193, of them 10, 3
/// and none more than 5 ppm off (10, 4 and none before).
/// </para>
/// <para>
/// Known limits. Product ions whose error depends on intensity but stays below the minimum correction (+1.2, +0.3,
/// -0.6 and -1.2 ppm from the most intense decade down, read with a scatter of 3, 6, 10 and 14 ppm), 30% of them in a
/// satellite shoulder, were given a model in 33 of 1000 files at 400 points, 70 of 2000 with other seeds (15 and 37
/// with the capped loss as the judge), in the independent generator. The offsets applied, +1.6 to +1.8 ppm at the
/// median, follow the intense ions, where the truth weighed as the fit weighs the points is +0.7 ppm and its unweighted
/// mean -0.1 ppm: the scatter of product ions allows the median some 2 ppm, so its check does not refuse them. Without
/// the shoulder the rate is as before (32 of 1000 and 76 of 2000, against 39 and 80). For the same reason the median
/// check protects product ions less than precursors: where the most intense sixth of the product ions reads +4 ppm and
/// the rest 0 ppm, an offset was still applied in 348 and 426 of 500 files at 160 and 400 points (380 and 467 with the
/// capped loss as the judge and no median check), leaving most ions worse. Falling back to a model with fewer terms
/// when the preferred one does not improve the held-out points also corrects errors below the minimum correction more
/// often: product ions at -1 ppm beside a cluster of distorted low-m/z ions were given an offset of about -1.6 ppm in
/// 162 of 1000 files at 400 points rather than 150 (their error was reduced). And the median check refuses a correct
/// offset when the noise puts the median as read far below the truth: 1 of 500 files at 160 points, none at 400.
/// </para>
/// </remarks>
public sealed class MassCalibrationDecision
{
    /// <summary>Changes whenever the model, its fit or the rule changes, so that a recorded decision can be traced to its rule.</summary>
    public const string AlgorithmVersion = "3";

    public const double DefaultMinimumCorrectionPpm = 1.5d;
    public const double SignificanceFactor = 3d;
    public const int Folds = 5;

    /// <summary>Points within the band each fixed term needs in the fit to all points.</summary>
    public const int MinimumInliersPerTerm = 10;

    /// <summary>A loss lower by less than this (a tenth of a standard deviation, squared, per point) is no improvement.</summary>
    public const double NegligibleLoss = 0.01d;

    /// <summary>The 1/√(m/z) term is tried only when the points span at least this ratio of m/z; over less it is an offset.</summary>
    public const double MinimumMzRatioForSlope = 1.5d;

    /// <summary>A window gets an offset of its own only with at least this many points.</summary>
    public const int MinimumPointsPerWindow = 3;

    /// <summary>
    /// How much a model may widen the scatter of the n points of the peak as read, times √n: see
    /// <see cref="MaximumScatterGrowth"/>.
    /// </summary>
    public const double ScatterGrowthAllowance = 1d;

    /// <summary>
    /// How far from zero, in standard errors of that centre, a model may leave the centre of what it leaves of the
    /// errors of the points of the peak as read, measured as the fit weighs them. A correct model leaves them centred on
    /// zero; one fitted to other points, or pulled by them, moves the whole peak.
    /// </summary>
    public const double MaximumPeakShift = 4d;

    /// <summary>
    /// The shift, as a fraction of the scatter a model leaves, that is allowed whatever the number of points: over some
    /// thousands of points the standard error of the centre falls to hundredths of a ppm, and a model whose knots are not
    /// on the true bends leaves the centre of the peak about that far from zero.
    /// </summary>
    public const double MaximumPeakShiftOfScatter = 0.25d;

    /// <summary>
    /// How far from zero, in standard errors of that median (1.2533 × the scatter left / √n), a model may leave the
    /// median of what it leaves of the errors of the n points of the peak as read, every point weighing alike, when it
    /// leaves that median farther from zero than it read. A model that takes out an error changing with m/z can
    /// find the median of the errors as read near zero, and the median of tens of weak product ions after it scatters
    /// by tenths of a ppm: without this allowance a correct model would be refused whenever the median it leaves happens
    /// to lie a little farther from zero than that.
    /// </summary>
    public const double MaximumMedianShift = 3d;

    /// <summary>The piecewise m/z term splits the points into this many parts of equal count, bending between them.</summary>
    public const int PiecewiseSegments = 5;

    /// <summary>The ratio of m/z by which each knot of the piecewise term stands above the last, and below the highest point.</summary>
    public const double MinimumKnotSpacing = 1.05d;

    private MassCalibrationDecision(
        MassErrorEstimate estimate,
        IReadOnlyList<MassErrorCandidate> candidates,
        double heldOutLossWithoutModel,
        double heldOutBiweightLossWithoutModel,
        MassErrorTerms chosenTerms,
        Judgement? judgement,
        double heldOutBiweightLossOfModel,
        bool isApplied,
        string reason) {
        Estimate = estimate;
        Candidates = candidates;
        HeldOutLossWithoutModel = heldOutLossWithoutModel;
        HeldOutBiweightLossWithoutModel = heldOutBiweightLossWithoutModel;
        HeldOutBiweightLossOfModel = heldOutBiweightLossOfModel;
        ChosenTerms = chosenTerms;
        Model = judgement?.Model ?? MassErrorModel.None;
        InlierCount = judgement?.InlierCount ?? 0;
        SmallestErrorPpm = judgement?.SmallestPpm ?? double.NaN;
        LargestErrorPpm = judgement?.LargestPpm ?? double.NaN;
        LargestErrorStandardErrorPpm = judgement?.LargestStandardErrorPpm ?? double.NaN;
        TestedMz = judgement?.TestedMz ?? double.NaN;
        TestedErrorPpm = judgement?.TestedPpm ?? double.NaN;
        TestedErrorStandardErrorPpm = judgement?.TestedStandardErrorPpm ?? double.NaN;
        ResidualEstimate = judgement?.Residual;
        PeakPointCount = judgement?.PeakCount ?? 0;
        PeakScatterAsReadPpm = judgement?.PeakAsReadPpm ?? double.NaN;
        PeakScatterLeftPpm = judgement?.PeakLeftPpm ?? double.NaN;
        PeakCentreLeftPpm = judgement?.PeakCentrePpm ?? double.NaN;
        PeakMedianAsReadPpm = judgement?.PeakMedianAsReadPpm ?? double.NaN;
        PeakMedianLeftPpm = judgement?.PeakMedianLeftPpm ?? double.NaN;
        IsApplied = isApplied;
        Reason = reason;
    }

    /// <summary>The error of the points as read: a constant offset over the background.</summary>
    public MassErrorEstimate Estimate { get; }

    /// <summary>The models tried, simplest first.</summary>
    public IReadOnlyList<MassErrorCandidate> Candidates { get; }

    /// <summary>The held-out loss of leaving the m/z as read; NaN when no model was tried.</summary>
    public double HeldOutLossWithoutModel { get; }

    /// <summary>
    /// The mean biweight loss of the points as read (<see cref="MassErrorCandidate.HeldOutBiweightLoss"/>), against
    /// which a model must improve the held-out points; NaN when no model was tried.
    /// </summary>
    public double HeldOutBiweightLossWithoutModel { get; }

    /// <summary>
    /// The mean held-out biweight loss of the model applied; when none is, of the chosen model; when none was chosen
    /// because the model the cross-validation preferred did not improve the held-out points on the m/z as read, of that
    /// model, which the reason names. NaN when no model was tried.
    /// </summary>
    public double HeldOutBiweightLossOfModel { get; }

    /// <summary>
    /// The terms of the model chosen: the one the cross-validation preferred by the capped loss, when it improved the
    /// held-out points on the m/z as read or another model is applied in its place. <see cref="MassErrorTerms.None"/>
    /// when none was chosen: no model could be fitted, or the one preferred did not improve the held-out points and
    /// none with fewer of its terms is applied instead. They differ from <see cref="Model"/>'s when the chosen model was
    /// refused and another one is applied instead.
    /// </summary>
    public MassErrorTerms ChosenTerms { get; }

    /// <summary>
    /// The model applied, fitted to all points; when none is applied, the chosen model, or
    /// <see cref="MassErrorModel.None"/> when none was chosen. The properties below describe this model.
    /// </summary>
    public MassErrorModel Model { get; }

    /// <summary>Points within the model's band.</summary>
    public int InlierCount { get; }

    /// <summary>The smallest modelled error over the points within the band, in ppm; NaN without a model.</summary>
    public double SmallestErrorPpm { get; }

    /// <summary>The largest modelled error over the points within the band, in ppm; NaN without a model.</summary>
    public double LargestErrorPpm { get; }

    /// <summary>The standard error of the modelled error where it is largest in size, in ppm; NaN without a model.</summary>
    public double LargestErrorStandardErrorPpm { get; }

    /// <summary>
    /// The observed m/z of the point within the band whose modelled error was tested for significance: of the points
    /// where the modelled error reaches the minimum correction, the one where it is most standard errors from zero, or
    /// the one where it is largest in size when it reaches the minimum correction nowhere. NaN without a model.
    /// </summary>
    public double TestedMz { get; }

    /// <summary>The modelled error tested for significance, at <see cref="TestedMz"/>, in ppm; NaN without a model.</summary>
    public double TestedErrorPpm { get; }

    /// <summary>The standard error of <see cref="TestedErrorPpm"/>, in ppm; NaN without a model.</summary>
    public double TestedErrorStandardErrorPpm { get; }

    /// <summary>The error left after the model: the residuals of all points as <see cref="Estimate"/> measures the errors; null without a model.</summary>
    public MassErrorEstimate? ResidualEstimate { get; }

    /// <summary>The points of the peak as read: those within <see cref="MassErrorEstimate.HalfWidthPpm"/> of its offset; 0 without a model.</summary>
    public int PeakPointCount { get; }

    /// <summary>
    /// The scatter of the errors of the points of the peak as read: 1.2533 × their mean absolute deviation from their
    /// median, in ppm; NaN without a model.
    /// </summary>
    public double PeakScatterAsReadPpm { get; }

    /// <summary>The scatter, measured the same way, of what the model leaves of the errors of the same points, in ppm; NaN without a model.</summary>
    public double PeakScatterLeftPpm { get; }

    /// <summary>
    /// The centre of what the model leaves of the errors of the points of the peak as read, as the fit weighs them (their
    /// biweight location, each in units of the scatter of its intensity class: <see cref="MassErrorModelFitter.Location"/>),
    /// in ppm; NaN without a model.
    /// </summary>
    public double PeakCentreLeftPpm { get; }

    /// <summary>The median of the errors of the points of the peak as read, every point weighing alike, in ppm; NaN without a model.</summary>
    public double PeakMedianAsReadPpm { get; }

    /// <summary>
    /// The median of what the model leaves of the errors of the points of the peak as read, every point weighing alike,
    /// in ppm; NaN without a model. A model that leaves it farther from zero than <see cref="PeakMedianAsReadPpm"/>, and
    /// more than <see cref="MaximumMedianShift"/> standard errors of it from zero, is refused.
    /// </summary>
    public double PeakMedianLeftPpm { get; }

    public bool IsApplied { get; }

    public string Reason { get; }

    /// <summary>
    /// The most a model may widen the scatter of the <paramref name="pointsInPeak"/> points of the peak as read, as a
    /// ratio: 1 + <see cref="ScatterGrowthAllowance"/> / √n. A correct model narrows the peak or leaves it as it is, but
    /// the ratio of the two scatters varies by a few percent over tens of points when the model's own error is not
    /// small beside the scatter.
    /// </summary>
    public static double MaximumScatterGrowth(int pointsInPeak) {
        return 1d + ScatterGrowthAllowance / Math.Sqrt(Math.Max(1, pointsInPeak));
    }

    /// <summary>
    /// Chooses and judges a mass error model for one file's points. Points with an error beyond
    /// <paramref name="searchPpm"/>, or without a positive m/z, are left out.
    /// </summary>
    public static MassCalibrationDecision Decide(IReadOnlyList<MassCalibrationPoint> points, double searchPpm, double minimumCorrectionPpm = DefaultMinimumCorrectionPpm) {
        if (points is null) {
            throw new ArgumentNullException(nameof(points));
        }
        if (!(searchPpm > 0d)) {
            throw new ArgumentOutOfRangeException(nameof(searchPpm), searchPpm, "The search window must be positive.");
        }
        if (!(minimumCorrectionPpm >= 0d)) {
            throw new ArgumentOutOfRangeException(nameof(minimumCorrectionPpm), minimumCorrectionPpm, "The minimum correction must not be negative.");
        }

        var usable = points
            .Where(point => point.Mz > 0d && !double.IsInfinity(point.Mz) && !double.IsNaN(point.ErrorPpm) && Math.Abs(point.ErrorPpm) <= searchPpm
                && !double.IsNaN(point.RetentionTime) && !double.IsInfinity(point.RetentionTime))
            .ToList();
        var errors = usable.Select(point => point.ErrorPpm).ToArray();
        var estimate = MassErrorEstimate.Estimate(errors, searchPpm);
        if (!estimate.IsReliable) {
            return NotApplied(estimate, Array.Empty<MassErrorCandidate>(), double.NaN, double.NaN,
                $"Fewer than {MassErrorEstimate.MinimumSignalPairs.ToString(CultureInfo.InvariantCulture)} points above the background.");
        }

        // The references and ranges are the points' own: a window or an m/z range that reads far from the overall offset
        // is still within them.
        var windows = usable
            .Where(point => point.Window != MassCalibrationPoint.NoWindow)
            .GroupBy(point => point.Window)
            .Where(group => group.Count() >= MinimumPointsPerWindow)
            .Select(group => group.Key)
            .OrderBy(window => window)
            .ToArray();
        var knots = Knots(usable.Select(point => point.Mz));
        var full = new MassErrorDesign(
            MassErrorTerms.Offset | MassErrorTerms.InverseSqrtMz | MassErrorTerms.RetentionTime | MassErrorTerms.Window | (knots.Count > 0 ? MassErrorTerms.PiecewiseMz : MassErrorTerms.None),
            Median(usable.Select(point => point.Mz)), Median(usable.Select(point => point.RetentionTime)),
            usable.Min(point => point.Mz), usable.Max(point => point.Mz),
            usable.Min(point => point.RetentionTime), usable.Max(point => point.RetentionTime),
            windows, knots);
        var termSets = TermSets(full, windows.Length);

        var all = Enumerable.Range(0, usable.Count).ToArray();
        var sigmas = MassErrorModelFitter.Sigmas(usable, errors, searchPpm);
        // The scatter is measured again about the richest model that fits, so that an error that follows m/z or RT is not
        // taken for scatter.
        var richest = Enumerable.Reverse(termSets).Select(terms => Fit(usable, sigmas, all, full.With(terms), estimate.OffsetPpm)).FirstOrDefault(fit => fit is not null);
        if (richest is not null) {
            sigmas = MassErrorModelFitter.Sigmas(usable, Residuals(usable, richest.Model), searchPpm);
        }

        // Each model's residuals on the points held out from it give two losses: the capped square, by which a model is
        // chosen among those tried, and the biweight, the fit's own objective, by which it is judged against the m/z as
        // read.
        var folds = usable.Select(point => ((point.FeatureId % Folds) + Folds) % Folds).ToArray();
        var withoutModel = usable.Select((point, i) => MassErrorModelFitter.Loss(point.ErrorPpm, sigmas[i])).ToArray();
        var withoutModelBiweight = usable.Select((point, i) => MassErrorModelFitter.BiweightLoss(point.ErrorPpm, sigmas[i])).ToArray();
        var lossWithoutModel = withoutModel.Average();
        var biweightLossWithoutModel = withoutModelBiweight.Average();
        var fits = new List<MassErrorFit?>();
        var losses = new List<double[]?>();
        var biweightLosses = new List<double[]?>();
        foreach (var terms in termSets) {
            var fit = Fit(usable, sigmas, all, full.With(terms), estimate.OffsetPpm);
            fits.Add(fit);
            var heldOut = fit is null ? null : CrossValidate(usable, sigmas, folds, full.With(terms), searchPpm);
            losses.Add(heldOut?.Select((residual, i) => MassErrorModelFitter.Loss(residual, sigmas[i])).ToArray());
            biweightLosses.Add(heldOut?.Select((residual, i) => MassErrorModelFitter.BiweightLoss(residual, sigmas[i])).ToArray());
        }
        var candidates = termSets.Select((terms, k) => new MassErrorCandidate(terms, Mean(losses[k]), Mean(biweightLosses[k]))).ToList();
        var fitted = Enumerable.Range(0, termSets.Count).Where(k => losses[k] is not null).ToList();
        if (fitted.Count == 0) {
            return NotApplied(estimate, candidates, lossWithoutModel, biweightLossWithoutModel,
                "No model could be fitted: too few points stay within its band, or the points cannot tell its terms apart.");
        }
        var chosenAt = Choose(fitted, losses);
        var chosen = termSets[chosenAt];
        var peak = all.Where(i => Math.Abs(errors[i] - estimate.OffsetPpm) <= estimate.HalfWidthPpm).ToArray();

        // The models with some of the chosen one's terms dropped, and none added, that improved the held-out points on
        // the m/z as read, lowest capped held-out loss first. When the chosen model does not stand, the first of them
        // that passes every condition is applied in its place: a model that the few far points pulling the chosen one
        // do not pull, or one without the terms that only fit the scatter of the held-out points.
        var fewer = fitted.Where(k => k != chosenAt && (termSets[k] & chosen) == termSets[k]).ToList();
        var improved = fewer
            .Where(k => Improves(withoutModelBiweight, biweightLosses[k]!, out _))
            .OrderBy(k => candidates[k].HeldOutLoss)
            .ThenBy(k => k)
            .ToList();
        var tried = new List<string>();
        MassCalibrationDecision? Instead(string refusal) {
            foreach (var k in improved) {
                var alternative = Judge(usable, sigmas, peak, fits[k]!, estimate, minimumCorrectionPpm, searchPpm);
                if (alternative.Failure == Failure.None) {
                    return new MassCalibrationDecision(estimate, candidates, lossWithoutModel, biweightLossWithoutModel, chosen, alternative,
                        candidates[k].HeldOutBiweightLoss, true,
                        $"{refusal} Of the models with fewer of its terms that improved the held-out points and pass, {MassErrorModel.Describe(termSets[k])} has the lowest held-out loss and is applied instead. {alternative.Reason}");
                }
                tried.Add($"{MassErrorModel.Describe(termSets[k])}: {Describe(alternative.Failure)}");
            }
            return null;
        }
        string NoneInstead() => fewer.Count == 0
            ? string.Empty
            : improved.Count == 0
                ? " No model with fewer of its terms improved the held-out points."
                : $" No model with fewer of its terms that improved the held-out points passes ({string.Join("; ", tried)}).";

        if (!Improves(withoutModelBiweight, biweightLosses[chosenAt]!, out var margin)) {
            // The model the capped loss preferred is no better than the m/z as read by the fit's own loss. A model with
            // fewer of its terms may be: the terms dropped may have fitted only the scatter of the held-out points.
            var lossLeft = $"a mean biweight loss of {FormatLoss(candidates[chosenAt].HeldOutBiweightLoss)}, against {FormatLoss(biweightLossWithoutModel)} as read, and an improvement must exceed {FormatLoss(margin)}";
            var refusal = $"{MassErrorModel.Describe(chosen)}, the model the cross-validation preferred, does not improve the held-out points on the m/z as read: it leaves them {lossLeft}.";
            var instead = Instead(refusal);
            if (instead is not null) {
                return instead;
            }
            var reason = improved.Count == 0
                ? $"No model improved the held-out points on the m/z as read: {MassErrorModel.Describe(chosen)}, the model the cross-validation preferred, leaves them {lossLeft}.{NoneInstead()}"
                : refusal + NoneInstead();
            return new MassCalibrationDecision(estimate, candidates, lossWithoutModel, biweightLossWithoutModel, MassErrorTerms.None, null,
                candidates[chosenAt].HeldOutBiweightLoss, false, reason);
        }

        var judgement = Judge(usable, sigmas, peak, fits[chosenAt]!, estimate, minimumCorrectionPpm, searchPpm);
        // A chosen model whose error stays below the minimum correction, or is not significant, is not replaced: trying
        // other models until one passes would find an error where there is none.
        if (judgement.Failure is Failure.None or Failure.MinimumCorrection or Failure.Significance) {
            return new MassCalibrationDecision(estimate, candidates, lossWithoutModel, biweightLossWithoutModel, chosen, judgement,
                candidates[chosenAt].HeldOutBiweightLoss, judgement.Failure == Failure.None, judgement.Reason);
        }

        // What the chosen model leaves of the errors does not stand.
        return Instead($"{MassErrorModel.Describe(chosen)}, chosen by the held-out points, is not applied. {judgement.Reason}")
            ?? new MassCalibrationDecision(estimate, candidates, lossWithoutModel, biweightLossWithoutModel, chosen, judgement,
                candidates[chosenAt].HeldOutBiweightLoss, false, judgement.Reason + NoneInstead());
    }

    // What a model that failed a condition failed, for a list of the models tried in place of the chosen one.
    private static string Describe(Failure failure) {
        return failure switch
        {
            Failure.MinimumCorrection => "below the minimum correction",
            Failure.Significance => "not significant",
            Failure.ResidualBackground => "too few points left above the background",
            Failure.Scatter => "widens the peak",
            Failure.Shift => "moves the peak",
            _ => "passes",
        };
    }

    // Which condition a fitted model fails, in the order they are checked.
    private enum Failure
    {
        None,
        MinimumCorrection,
        Significance,
        ResidualBackground,
        Scatter,
        Shift,
    }

    // What judging one fitted model found, and why it is or is not to be applied.
    private sealed class Judgement
    {
        public Judgement(MassErrorModel model, int inlierCount) {
            Model = model;
            InlierCount = inlierCount;
        }

        public MassErrorModel Model { get; }
        public int InlierCount { get; }
        public double SmallestPpm { get; set; }
        public double LargestPpm { get; set; }
        public double LargestStandardErrorPpm { get; set; }
        public double TestedMz { get; set; }
        public double TestedPpm { get; set; }
        public double TestedStandardErrorPpm { get; set; }
        public MassErrorEstimate? Residual { get; set; }
        public int PeakCount { get; set; }
        public double PeakAsReadPpm { get; set; }
        public double PeakLeftPpm { get; set; }
        public double PeakCentrePpm { get; set; }
        public double PeakMedianAsReadPpm { get; set; }
        public double PeakMedianLeftPpm { get; set; }
        public Failure Failure { get; set; }
        public string Reason { get; set; } = string.Empty;
    }

    // Judges one model fitted to all points against every condition but the held-out comparison, which the caller has
    // made: its error against the minimum correction and its standard error, then what it leaves of the errors.
    private static Judgement Judge(IReadOnlyList<MassCalibrationPoint> points, double[] sigmas, int[] peak, MassErrorFit fit, MassErrorEstimate estimate, double minimumCorrectionPpm, double searchPpm) {
        var model = fit.Model;
        var judgement = new Judgement(model, fit.InlierCount);

        // The modelled error and its standard error at every point within the band. The point tested is the one most
        // standard errors from zero among those where the error reaches the minimum correction, so that a correction
        // plain over most of the m/z is not judged only where the model rests on the fewest points.
        var inliers = Enumerable.Range(0, points.Count).Where(i => fit.IsInlier[i]).ToArray();
        var modelled = inliers.Select(i => model.PredictPpm(points[i].Mz, points[i].RetentionTime, points[i].Window)).ToArray();
        var standardErrors = inliers.Select(i => model.StandardErrorPpm(points[i].Mz, points[i].RetentionTime, points[i].Window)).ToArray();
        var largestAt = 0;
        var testedAt = -1;
        for (var k = 0; k < inliers.Length; k++) {
            if (Math.Abs(modelled[k]) > Math.Abs(modelled[largestAt])) {
                largestAt = k;
            }
            if (Math.Abs(modelled[k]) >= minimumCorrectionPpm
                && (testedAt < 0 || Significance(modelled[k], standardErrors[k]) > Significance(modelled[testedAt], standardErrors[testedAt]))) {
                testedAt = k;
            }
        }
        judgement.SmallestPpm = modelled.Min();
        judgement.LargestPpm = modelled.Max();
        judgement.LargestStandardErrorPpm = standardErrors[largestAt];
        var tested = testedAt >= 0 ? testedAt : largestAt;
        judgement.TestedMz = points[inliers[tested]].Mz;
        judgement.TestedPpm = modelled[tested];
        judgement.TestedStandardErrorPpm = standardErrors[tested];
        var significance = Significance(judgement.TestedPpm, judgement.TestedStandardErrorPpm);

        // What the model leaves of the errors: of all points, and of the points of the peak as read, whose scatter is
        // measured as read and after the model, each about its own median, and whose centre after the model is measured
        // as the fit weighs the points, by the biweight with each point in units of the scatter of its intensity class,
        // and compared with its own standard error. A median that weighs every point alike would read the centre of the
        // weak ions where the fit follows the intense ones, and refuse a correct offset when the two read apart.
        judgement.Residual = MassErrorEstimate.Estimate(Residuals(points, model), searchPpm);
        var asRead = peak.Select(i => points[i].ErrorPpm).ToArray();
        var left = peak.Select(i => points[i].ErrorPpm - model.PredictPpm(points[i].Mz, points[i].RetentionTime, points[i].Window)).ToArray();
        judgement.PeakCount = peak.Length;
        judgement.PeakAsReadPpm = Scatter(asRead);
        judgement.PeakLeftPpm = Scatter(left);
        // The bulk of the peak, every point weighing alike. The fit, and the centre above, weigh a point by 1/σ² of its
        // intensity class, so a minority of intense ions reading apart from the rest can set both; a model that then
        // leaves the median of all the points of the peak farther from zero than it read, and measurably off zero,
        // corrects those few ions at the expense of the many.
        judgement.PeakMedianAsReadPpm = asRead.Length > 0 ? Median(asRead) : double.NaN;
        judgement.PeakMedianLeftPpm = left.Length > 0 ? Median(left) : double.NaN;
        judgement.PeakCentrePpm = MassErrorModelFitter.Location(left, peak.Select(i => sigmas[i]).ToArray(), out var centreStandardError);
        if (!(centreStandardError > 0d) || double.IsInfinity(centreStandardError)) {
            // Too few points within the cut-off to measure it: that of a median of the scatter left.
            centreStandardError = MedianStandardError * judgement.PeakLeftPpm / Math.Sqrt(peak.Length);
        }
        var maximumGrowth = MaximumScatterGrowth(peak.Length);
        var maximumShift = Math.Max(MaximumPeakShift * centreStandardError, MaximumPeakShiftOfScatter * judgement.PeakLeftPpm);
        var maximumMedianShift = MaximumMedianShift * MedianStandardError * judgement.PeakLeftPpm / Math.Sqrt(peak.Length);
        var peakPoints = peak.Length.ToString(CultureInfo.InvariantCulture);

        var at = $"at m/z {FormatMz(judgement.TestedMz)}";
        if (testedAt < 0) {
            judgement.Failure = Failure.MinimumCorrection;
            judgement.Reason = $"The largest modelled error, {Format(judgement.TestedPpm)} ppm {at}, is smaller than the minimum correction of {Format(minimumCorrectionPpm)} ppm.";
        }
        else if (significance < SignificanceFactor) {
            judgement.Failure = Failure.Significance;
            judgement.Reason = $"No modelled error of at least the minimum correction of {Format(minimumCorrectionPpm)} ppm is {Format(SignificanceFactor)} standard errors from zero: the most significant, {Format(judgement.TestedPpm)} ppm {at}, is {Format(significance)} standard errors ({Format(judgement.TestedStandardErrorPpm)} ppm).";
        }
        else if (!judgement.Residual.IsReliable) {
            judgement.Failure = Failure.ResidualBackground;
            judgement.Reason = $"What the model leaves of the errors has fewer than {MassErrorEstimate.MinimumSignalPairs.ToString(CultureInfo.InvariantCulture)} points above the background ({Format(judgement.Residual.SignalCount)}, against {Format(estimate.SignalCount)} as read).";
        }
        else if (judgement.PeakLeftPpm > maximumGrowth * judgement.PeakAsReadPpm + NegligiblePpm) {
            judgement.Failure = Failure.Scatter;
            judgement.Reason = $"The model widens the scatter of the {peakPoints} points of the peak as read from {Format(judgement.PeakAsReadPpm)} to {Format(judgement.PeakLeftPpm)} ppm, more than the {maximumGrowth.ToString("0.000", CultureInfo.InvariantCulture)} times allowed for {peakPoints} points.";
        }
        else if (Math.Abs(judgement.PeakCentrePpm) > maximumShift + NegligiblePpm) {
            judgement.Failure = Failure.Shift;
            judgement.Reason = $"The model leaves the {peakPoints} points of the peak as read centred at {Format(judgement.PeakCentrePpm)} ppm as the fit weighs them, more than {Format(maximumShift)} ppm ({Format(MaximumPeakShift)} standard errors of that centre, or a quarter of their scatter) from zero: it moves the peak rather than taking its error out.";
        }
        else if (Math.Abs(judgement.PeakMedianLeftPpm) > Math.Abs(judgement.PeakMedianAsReadPpm) + NegligiblePpm
            && Math.Abs(judgement.PeakMedianLeftPpm) > maximumMedianShift + NegligiblePpm) {
            judgement.Failure = Failure.Shift;
            judgement.Reason = $"The model leaves the {peakPoints} points of the peak as read with a median of {Format(judgement.PeakMedianLeftPpm)} ppm, every point weighing alike: farther from zero than their {Format(judgement.PeakMedianAsReadPpm)} ppm as read, and more than {Format(maximumMedianShift)} ppm ({Format(MaximumMedianShift)} standard errors of that median) from zero. It takes out the error of the points the fit weighs most and moves the bulk of the others away from zero.";
        }
        else {
            judgement.Failure = Failure.None;
            judgement.Reason = $"The modelled error reaches {Format(judgement.TestedPpm)} ppm {at}, above the minimum correction of {Format(minimumCorrectionPpm)} ppm and {Format(SignificanceFactor)} standard errors ({Format(judgement.TestedStandardErrorPpm)} ppm); the model improved the held-out points and leaves the {peakPoints} points of the peak as read a scatter of {Format(judgement.PeakLeftPpm)} ppm, against {Format(judgement.PeakAsReadPpm)} ppm as read, centred at {Format(judgement.PeakCentrePpm)} ppm.";
        }
        return judgement;
    }

    // The standard error of the median of n normal values, times √n, in units of their SD: √(π/2).
    private const double MedianStandardError = 1.2533d;

    // A scatter or a shift smaller than this, in ppm, is rounding: errors that follow a model exactly are not refused.
    private const double NegligiblePpm = 1e-3d;

    // How many standard errors a modelled error is from zero; infinite for an error with no standard error.
    private static double Significance(double modelledPpm, double standardErrorPpm) {
        if (standardErrorPpm > 0d) {
            return Math.Abs(modelledPpm) / standardErrorPpm;
        }
        return modelledPpm != 0d ? double.PositiveInfinity : 0d;
    }

    // The models to try, simplest first: an offset, with 1/√m, with RT drift, with both, then the piecewise m/z term in
    // place of 1/√m, with and without RT drift, then each of those with the window offsets. A term the points cannot pin
    // down is not tried.
    private static List<MassErrorTerms> TermSets(MassErrorDesign full, int windowCount) {
        var slope = full.MaximumMz / full.MinimumMz >= MinimumMzRatioForSlope;
        var piecewise = slope && full.Has(MassErrorTerms.PiecewiseMz);
        var drift = full.MaximumRetentionTime > full.MinimumRetentionTime;
        var basic = new List<MassErrorTerms> { MassErrorTerms.Offset };
        if (slope) {
            basic.Add(MassErrorTerms.Offset | MassErrorTerms.InverseSqrtMz);
        }
        if (drift) {
            basic.Add(MassErrorTerms.Offset | MassErrorTerms.RetentionTime);
        }
        if (slope && drift) {
            basic.Add(MassErrorTerms.Offset | MassErrorTerms.InverseSqrtMz | MassErrorTerms.RetentionTime);
        }
        if (piecewise) {
            basic.Add(MassErrorTerms.Offset | MassErrorTerms.PiecewiseMz);
        }
        if (piecewise && drift) {
            basic.Add(MassErrorTerms.Offset | MassErrorTerms.PiecewiseMz | MassErrorTerms.RetentionTime);
        }
        var sets = new List<MassErrorTerms>(basic);
        if (windowCount >= 2) {
            sets.AddRange(basic.Select(terms => terms | MassErrorTerms.Window));
        }
        return sets;
    }

    private static MassErrorFit? Fit(IReadOnlyList<MassCalibrationPoint> points, double[] sigmas, IReadOnlyList<int> rows, MassErrorDesign design, double startPpm) {
        return MassErrorModelFitter.Fit(points, sigmas, rows, design, startPpm, MinimumInliersPerTerm * Parameters(design));
    }

    // The fixed terms, and the window offsets counted as one: they are drawn toward the overall offset.
    private static int Parameters(MassErrorDesign design) => design.FixedCount + (design.Has(MassErrorTerms.Window) ? 1 : 0);

    // Per point, the residual when its fold is held out; null when the model cannot be fitted to one fold's complement.
    // The caller has already fitted the model to all points.
    private static double[]? CrossValidate(IReadOnlyList<MassCalibrationPoint> points, double[] sigmas, int[] folds, MassErrorDesign design, double searchPpm) {
        var all = Enumerable.Range(0, points.Count).ToArray();
        var residuals = new double[points.Count];
        for (var fold = 0; fold < Folds; fold++) {
            var heldOut = all.Where(i => folds[i] == fold).ToArray();
            if (heldOut.Length == 0) {
                continue;
            }
            var training = all.Where(i => folds[i] != fold).ToArray();
            var start = MassErrorEstimate.Estimate(training.Select(i => points[i].ErrorPpm), searchPpm);
            if (!start.IsEstimated) {
                return null;
            }
            var fit = MassErrorModelFitter.Fit(points, sigmas, training, design, start.OffsetPpm, Parameters(design) + 2);
            if (fit is null) {
                return null;
            }
            foreach (var i in heldOut) {
                var point = points[i];
                residuals[i] = point.ErrorPpm - fit.Model.PredictPpm(point.Mz, point.RetentionTime, point.Window);
            }
        }
        return residuals;
    }

    // Of the models at fitted, the simplest whose held-out loss is within one standard error of the paired difference
    // from the best, or within NegligibleLoss of it.
    private static int Choose(IReadOnlyList<int> fitted, IReadOnlyList<double[]?> losses) {
        var best = fitted.OrderBy(k => losses[k]!.Average()).ThenBy(k => k).First();
        foreach (var k in fitted) {
            if (IsNoWorse(losses[k]!, losses[best]!, out _)) {
                return k;
            }
        }
        return best;
    }

    // Whether a model improved the held-out points on the m/z as read by the fit's own loss, by the rule that chooses
    // among the models with the m/z as read the simplest of all: its loss lower by more than one standard error of the
    // paired difference and by more than NegligibleLoss, the larger of which is the margin.
    private static bool Improves(double[] asRead, double[] model, out double margin) => !IsNoWorse(asRead, model, out margin);

    // Whether the losses a exceed the losses b on average by no more than one standard error of their paired difference,
    // or by no more than NegligibleLoss; the margin is the larger of the two.
    private static bool IsNoWorse(double[] a, double[] b, out double margin) {
        var differences = a.Zip(b, (x, y) => x - y).ToArray();
        var mean = differences.Average();
        var sd = Math.Sqrt(differences.Sum(d => (d - mean) * (d - mean)) / Math.Max(1, differences.Length - 1));
        margin = Math.Max(sd / Math.Sqrt(differences.Length), NegligibleLoss);
        return mean <= margin;
    }

    private static double Mean(double[]? values) => values is null ? double.NaN : values.Average();

    private static double[] Residuals(IReadOnlyList<MassCalibrationPoint> points, MassErrorModel model) {
        return points.Select(point => point.ErrorPpm - model.PredictPpm(point.Mz, point.RetentionTime, point.Window)).ToArray();
    }

    private static MassCalibrationDecision NotApplied(MassErrorEstimate estimate, IReadOnlyList<MassErrorCandidate> candidates, double heldOutLossWithoutModel, double heldOutBiweightLossWithoutModel, string reason) {
        return new MassCalibrationDecision(estimate, candidates, heldOutLossWithoutModel, heldOutBiweightLossWithoutModel, MassErrorTerms.None, null, double.NaN, false, reason);
    }

    // 1.2533 × the mean absolute deviation from the median, which is the SD of normal values; NaN for no values.
    internal static double Scatter(IReadOnlyList<double> values) {
        if (values.Count == 0) {
            return double.NaN;
        }
        var median = Median(values);
        return 1.2533d * values.Average(value => Math.Abs(value - median));
    }

    // The piecewise term's knots: the quantiles of ln(m/z) that split the points into PiecewiseSegments equal parts, each
    // at least MinimumKnotSpacing above the one below; none when fewer than two remain.
    internal static IReadOnlyList<double> Knots(IEnumerable<double> mzs) {
        var sorted = mzs.Where(mz => mz > 0d).OrderBy(mz => mz).ToArray();
        var knots = new List<double>();
        if (sorted.Length < PiecewiseSegments * MinimumInliersPerTerm) {
            return knots;
        }
        for (var i = 1; i < PiecewiseSegments; i++) {
            var knot = sorted[i * sorted.Length / PiecewiseSegments];
            var previous = knots.Count > 0 ? knots[knots.Count - 1] : sorted[0];
            if (knot / previous >= MinimumKnotSpacing && sorted[sorted.Length - 1] / knot >= MinimumKnotSpacing) {
                knots.Add(knot);
            }
        }
        return knots.Count >= 2 ? knots : new List<double>();
    }

    private static double Median(IEnumerable<double> values) {
        var sorted = values.OrderBy(value => value).ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : 0.5d * (sorted[middle - 1] + sorted[middle]);
    }

    private static string Format(double value) => MassAccuracySummary.WithoutNegativeZero(value.ToString("0.0#", CultureInfo.InvariantCulture));

    private static string FormatLoss(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);

    private static string FormatMz(double mz) => mz.ToString("0.0###", CultureInfo.InvariantCulture);
}
