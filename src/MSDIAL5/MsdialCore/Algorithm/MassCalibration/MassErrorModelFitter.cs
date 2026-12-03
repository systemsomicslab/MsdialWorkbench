using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.MassCalibration;

/// <summary>A fitted mass error model and the points it rests on.</summary>
internal sealed class MassErrorFit
{
    public MassErrorFit(MassErrorModel model, bool[] isInlier, int inlierCount) {
        Model = model;
        IsInlier = isInlier;
        InlierCount = inlierCount;
    }

    public MassErrorModel Model { get; }

    /// <summary>Per point given, whether it lies within the band the fit kept; false for points not given.</summary>
    public bool[] IsInlier { get; }

    public int InlierCount { get; }
}

/// <summary>
/// Fits a mass error model to points of which a share are unrelated ions or wrong matches, by iteratively reweighted
/// least squares with Tukey's biweight: each point weighs 1/σ² of its intensity class, times the biweight of its
/// residual in units of that σ, so that the scattered weak ions count for less and a point more than
/// <see cref="TuningConstant"/> σ from the model counts for nothing.
/// </summary>
/// <remarks>
/// The window offsets are drawn toward the overall offset by a normal prior of <see cref="WindowPriorSdPpm"/>, so a
/// window with few points keeps close to the rest. The standard errors are those of an M-estimator:
/// (Σψ²/(n − p)) / (Σψ′/n)² × (XᵀΣ⁻¹X + prior)⁻¹ over the points within the band. The centre a model leaves of a set of
/// points (<see cref="Location"/>) and the loss by which a model is judged against the m/z as read
/// (<see cref="BiweightLoss"/>) are measured on the same footing: the same σ per point and the same biweight.
/// </remarks>
internal static class MassErrorModelFitter
{
    /// <summary>The biweight's cut-off, in standard deviations: 95% efficiency for normal errors.</summary>
    public const double TuningConstant = 4.685d;

    /// <summary>The spread expected of the isolation windows' offsets about the overall one, in ppm.</summary>
    public const double WindowPriorSdPpm = 5d;

    /// <summary>The smallest scatter a class of points is taken to have, in ppm, so that no class of a few close points outweighs the rest.</summary>
    public const double MinimumSdPpm = 0.5d;

    private const int MaximumIterations = 100;
    private const double ConvergencePpm = 1e-7;
    private static readonly double[] BandScales = { 4d, 2d, 1d };

    /// <summary>
    /// Fits <paramref name="design"/> to the points at <paramref name="rows"/>, starting from a constant error of
    /// <paramref name="startPpm"/>; null when fewer than <paramref name="minimumInliers"/> points stay within the band
    /// or the terms cannot be told apart.
    /// </summary>
    public static MassErrorFit? Fit(IReadOnlyList<MassCalibrationPoint> points, IReadOnlyList<double> sigmas, IReadOnlyList<int> rows, MassErrorDesign design, double startPpm, int minimumInliers) {
        var count = design.Count;
        var fixedCount = design.FixedCount;
        var coefficients = new double[count];
        coefficients[design.OffsetColumn] = startPpm;
        var row = new double[fixedCount];
        var windowColumns = new int[rows.Count];
        var features = new double[rows.Count][];
        for (var i = 0; i < rows.Count; i++) {
            var point = points[rows[i]];
            features[i] = new double[fixedCount];
            windowColumns[i] = design.Row(point.Mz, point.RetentionTime, point.Window, features[i]);
        }

        // The band starts wide and narrows, so that points the start leaves far off (an error that follows m/z, or a
        // window that reads apart) are drawn in before the band closes on them.
        foreach (var bandScale in BandScales) {
            for (var iteration = 0; iteration < MaximumIterations; iteration++) {
                var normal = new double[count, count];
                var rhs = new double[count];
                var inliers = 0;
                for (var i = 0; i < rows.Count; i++) {
                    var point = points[rows[i]];
                    var sigma = sigmas[rows[i]] * bandScale;
                    var residual = point.ErrorPpm - Predict(coefficients, features[i], windowColumns[i]);
                    var weight = Biweight(residual / sigma) / (sigma * sigma);
                    if (weight <= 0d) {
                        continue;
                    }
                    inliers++;
                    Accumulate(normal, rhs, features[i], windowColumns[i], weight, point.ErrorPpm);
                }
                if (inliers < minimumInliers) {
                    return null;
                }
                AddPrior(normal, design, bandScale);
                var factor = Cholesky(normal);
                if (factor is null) {
                    return null;
                }
                var next = Solve(factor, rhs);
                var change = 0d;
                for (var j = 0; j < count; j++) {
                    change = Math.Max(change, Math.Abs(next[j] - coefficients[j]));
                }
                coefficients = next;
                if (change < ConvergencePpm) {
                    break;
                }
            }
        }

        // The band and the standard errors at the solution.
        var isInlier = new bool[points.Count];
        var information = new double[count, count];
        var unused = new double[count];
        var sumPsiSquared = 0d;
        var sumPsiDerivative = 0d;
        var inlierCount = 0;
        for (var i = 0; i < rows.Count; i++) {
            var point = points[rows[i]];
            var sigma = sigmas[rows[i]];
            var u = (point.ErrorPpm - Predict(coefficients, features[i], windowColumns[i])) / sigma;
            if (Math.Abs(u) >= TuningConstant) {
                continue;
            }
            isInlier[rows[i]] = true;
            inlierCount++;
            var v = u / TuningConstant;
            var psi = u * (1d - v * v) * (1d - v * v);
            sumPsiSquared += psi * psi;
            sumPsiDerivative += (1d - v * v) * (1d - 5d * v * v);
            Accumulate(information, unused, features[i], windowColumns[i], 1d / (sigma * sigma), 0d);
        }
        var parameters = fixedCount + (design.Has(MassErrorTerms.Window) ? 1 : 0);
        if (inlierCount < minimumInliers || inlierCount <= parameters || sumPsiDerivative <= 0d) {
            return null;
        }
        AddPrior(information, design);
        var informationFactor = Cholesky(information);
        if (informationFactor is null) {
            return null;
        }
        var meanPsiDerivative = sumPsiDerivative / inlierCount;
        var scale = sumPsiSquared / (inlierCount - parameters) / (meanPsiDerivative * meanPsiDerivative);
        var covariance = Inverse(informationFactor);
        for (var j = 0; j < count; j++) {
            for (var k = 0; k < count; k++) {
                covariance[j, k] *= scale;
            }
        }
        return new MassErrorFit(new MassErrorModel(design, coefficients, covariance), isInlier, inlierCount);
    }

    /// <summary>
    /// The scatter of each point, in ppm: the robust SD of the residuals of its intensity decade, or of all points when
    /// its decade has fewer than <see cref="MassErrorEstimate.MinimumSignalPairs"/> above the background; never below
    /// <see cref="MinimumSdPpm"/>.
    /// </summary>
    public static double[] Sigmas(IReadOnlyList<MassCalibrationPoint> points, IReadOnlyList<double> residuals, double searchPpm) {
        var overall = MassErrorEstimate.Estimate(residuals, searchPpm);
        var fallback = overall.IsEstimated && overall.RobustSdPpm > 0d ? overall.RobustSdPpm : MassErrorEstimate.MaximumHalfWidthPpm / 4d;
        var byClass = Enumerable.Range(0, points.Count)
            .GroupBy(i => IntensityClass(points[i].Intensity))
            .ToDictionary(
                group => group.Key,
                group => {
                    var estimate = MassErrorEstimate.Estimate(group.Select(i => residuals[i]), searchPpm);
                    return estimate.IsReliable && estimate.RobustSdPpm > 0d ? estimate.RobustSdPpm : fallback;
                });
        return points.Select(point => Math.Max(MinimumSdPpm, byClass[IntensityClass(point.Intensity)])).ToArray();
    }

    /// <summary>
    /// The held-out loss by which a model is chosen among the models tried: the squared residual of one point in units
    /// of its σ, capped at the biweight's cut-off.
    /// </summary>
    public static double Loss(double residualPpm, double sigma) {
        var u = residualPpm / sigma;
        return Math.Min(u * u, TuningConstant * TuningConstant);
    }

    /// <summary>
    /// The held-out loss by which a model is judged against the m/z as read: the fit's own objective, Tukey's biweight
    /// ρ of one point's residual in units of its σ, (c²/3)(1 − (1 − (u/c)²)³) within the cut-off c and c²/3 beyond it,
    /// which is u² near zero.
    /// </summary>
    /// <remarks>
    /// Over points whose σ is wide, the capped square takes in a shoulder of points tens of ppm off the peak almost as
    /// fully as the peak, so that its optimum may lie between the two; the biweight weighs a point less the farther it
    /// lies, as the fit does, and keeps its optimum on the peak.
    /// </remarks>
    public static double BiweightLoss(double residualPpm, double sigma) {
        var v = residualPpm / sigma / TuningConstant;
        var saturated = TuningConstant * TuningConstant / 3d;
        if (!(Math.Abs(v) < 1d)) {
            return saturated;
        }
        var w = 1d - v * v;
        return saturated * (1d - w * w * w);
    }

    /// <summary>
    /// The centre of <paramref name="values"/> as the fit takes an offset: the biweight M-estimate of location with
    /// each value in units of its σ, started from the median weighted by 1/σ²; and its standard error, as
    /// <see cref="Fit"/> gives one. NaN for no values; the standard error is NaN when it cannot be estimated.
    /// </summary>
    public static double Location(IReadOnlyList<double> values, IReadOnlyList<double> sigmas, out double standardError) {
        standardError = double.NaN;
        if (values.Count == 0) {
            return double.NaN;
        }
        var location = WeightedMedian(values, sigmas);
        for (var iteration = 0; iteration < MaximumIterations; iteration++) {
            var sum = 0d;
            var weights = 0d;
            for (var i = 0; i < values.Count; i++) {
                var weight = Biweight((values[i] - location) / sigmas[i]) / (sigmas[i] * sigmas[i]);
                sum += weight * values[i];
                weights += weight;
            }
            if (!(weights > 0d)) {
                break;
            }
            var next = sum / weights;
            var change = Math.Abs(next - location);
            location = next;
            if (change < ConvergencePpm) {
                break;
            }
        }

        var sumPsiSquared = 0d;
        var sumPsiDerivative = 0d;
        var information = 0d;
        var count = 0;
        for (var i = 0; i < values.Count; i++) {
            var u = (values[i] - location) / sigmas[i];
            if (Math.Abs(u) >= TuningConstant) {
                continue;
            }
            count++;
            var v = u / TuningConstant;
            var psi = u * (1d - v * v) * (1d - v * v);
            sumPsiSquared += psi * psi;
            sumPsiDerivative += (1d - v * v) * (1d - 5d * v * v);
            information += 1d / (sigmas[i] * sigmas[i]);
        }
        if (count > 1 && sumPsiDerivative > 0d) {
            var meanPsiDerivative = sumPsiDerivative / count;
            standardError = Math.Sqrt(sumPsiSquared / (count - 1) / (meanPsiDerivative * meanPsiDerivative) / information);
        }
        return location;
    }

    // The median of the values with each weighing 1/σ²: the smallest value at which the weights at or below it reach
    // half of all.
    private static double WeightedMedian(IReadOnlyList<double> values, IReadOnlyList<double> sigmas) {
        var order = Enumerable.Range(0, values.Count).OrderBy(i => values[i]).ToArray();
        var total = order.Sum(i => 1d / (sigmas[i] * sigmas[i]));
        var cumulative = 0d;
        foreach (var i in order) {
            cumulative += 1d / (sigmas[i] * sigmas[i]);
            if (cumulative >= 0.5d * total) {
                return values[i];
            }
        }
        return values[order[order.Length - 1]];
    }

    private static int IntensityClass(double intensity) {
        return intensity > 0d && !double.IsInfinity(intensity) ? (int)Math.Floor(Math.Log10(intensity)) : int.MinValue;
    }

    private static double Biweight(double u) {
        var v = u / TuningConstant;
        return Math.Abs(v) < 1d ? (1d - v * v) * (1d - v * v) : 0d;
    }

    private static double Predict(double[] coefficients, double[] features, int windowColumn) {
        var value = 0d;
        for (var j = 0; j < features.Length; j++) {
            value += features[j] * coefficients[j];
        }
        return windowColumn >= 0 ? value + coefficients[windowColumn] : value;
    }

    // Adds weight · x xᵀ and weight · x y for one row, x being the fixed features and a 1 in the window's column.
    private static void Accumulate(double[,] normal, double[] rhs, double[] features, int windowColumn, double weight, double y) {
        for (var j = 0; j < features.Length; j++) {
            var wx = weight * features[j];
            rhs[j] += wx * y;
            for (var k = 0; k < features.Length; k++) {
                normal[j, k] += wx * features[k];
            }
            if (windowColumn >= 0) {
                normal[j, windowColumn] += wx;
                normal[windowColumn, j] += wx;
            }
        }
        if (windowColumn >= 0) {
            normal[windowColumn, windowColumn] += weight;
            rhs[windowColumn] += weight * y;
        }
    }

    // The window prior, in the same units as the data's weights: both scale with the band.
    private static void AddPrior(double[,] normal, MassErrorDesign design, double bandScale = 1d) {
        var precision = 1d / (WindowPriorSdPpm * WindowPriorSdPpm * bandScale * bandScale);
        for (var j = design.FixedCount; j < design.Count; j++) {
            normal[j, j] += precision;
        }
    }

    // The lower triangular L with L Lᵀ = A, or null when A is not positive definite.
    private static double[,]? Cholesky(double[,] a) {
        var n = a.GetLength(0);
        var l = new double[n, n];
        for (var j = 0; j < n; j++) {
            var diagonal = a[j, j];
            for (var k = 0; k < j; k++) {
                diagonal -= l[j, k] * l[j, k];
            }
            if (!(diagonal > 1e-12 * Math.Max(1d, Math.Abs(a[j, j])))) {
                return null;
            }
            l[j, j] = Math.Sqrt(diagonal);
            for (var i = j + 1; i < n; i++) {
                var sum = a[i, j];
                for (var k = 0; k < j; k++) {
                    sum -= l[i, k] * l[j, k];
                }
                l[i, j] = sum / l[j, j];
            }
        }
        return l;
    }

    private static double[] Solve(double[,] l, double[] b) {
        var n = b.Length;
        var y = new double[n];
        for (var i = 0; i < n; i++) {
            var sum = b[i];
            for (var k = 0; k < i; k++) {
                sum -= l[i, k] * y[k];
            }
            y[i] = sum / l[i, i];
        }
        var x = new double[n];
        for (var i = n - 1; i >= 0; i--) {
            var sum = y[i];
            for (var k = i + 1; k < n; k++) {
                sum -= l[k, i] * x[k];
            }
            x[i] = sum / l[i, i];
        }
        return x;
    }

    private static double[,] Inverse(double[,] l) {
        var n = l.GetLength(0);
        var inverse = new double[n, n];
        for (var j = 0; j < n; j++) {
            var unit = new double[n];
            unit[j] = 1d;
            var column = Solve(l, unit);
            for (var i = 0; i < n; i++) {
                inverse[i, j] = column[i];
            }
        }
        return inverse;
    }
}
