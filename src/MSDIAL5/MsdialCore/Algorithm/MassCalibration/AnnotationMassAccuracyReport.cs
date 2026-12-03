using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.MassCalibration;

/// <summary>
/// Measures, and writes down, how far a file's MS1 and MS2 m/z lie from the theoretical m/z of what they were
/// annotated as: the calibrants of each file, and their error overall and by m/z, retention time, intensity, library
/// and, for the product ions, whether the ion is the unfragmented precursor; and, once per run, how near each acquired
/// library's fragment m/z lie to their subformulas.
/// </summary>
/// <remarks>
/// It reports and changes nothing: no m/z is corrected, and no annotation is kept.
/// </remarks>
public static class AnnotationMassAccuracyReport
{
    public const string FolderName = "annotation_mass_accuracy";
    public const string SummaryFileName = "annotation_mass_accuracy_summary.tsv";
    public const string CalibrantsFileSuffix = ".annotation_calibrants.tsv";
    public const string Ms1Pairs = "MS1 precursor";
    public const string Ms2Pairs = "MS2 product ion";
    public const string ModelsFileName = "annotation_mass_error_models.tsv";

    /// <summary>The run's verdict on each acquired library (<see cref="WriteAcquiredLibraries"/>).</summary>
    public const string AcquiredLibrariesFileName = "acquired_library_accuracy.tsv";

    private static readonly string[] CalibrantsHeader =
    {
        "Peak ID", "RT (min)", "MS level", "Observed m/z", "Reference m/z", "Reference m/z from", "Error (ppm)", "Observed intensity",
        "Precursor m/z", "Precursor ion", "Reference", "Library", "Library kind", "Score", "Scan index",
        "Isolation lower m/z", "Isolation upper m/z",
    };

    private static readonly string[] AcquiredLibrariesHeader =
    {
        "Library", "Library kind", "Library records", "Records sampled", "Records assigned", "Records accurate", "Fragments assigned",
        "Median (ppm)", "Robust SD (ppm)", "Records with precursor peak", "Precursor peak median (ppm)", "Verdict", "Reason",
    };

    public static string CalibrantsFileName(string analysisFileName) => analysisFileName + CalibrantsFileSuffix;

    public static void WriteCalibrants(TextWriter writer, IEnumerable<AnnotationCalibrant> calibrants) {
        writer.WriteLine(string.Join("\t", CalibrantsHeader));
        foreach (var calibrant in calibrants) {
            writer.WriteLine(string.Join("\t", new[]
            {
                calibrant.PeakId.ToString(CultureInfo.InvariantCulture),
                Format(calibrant.RetentionTime, "0.0000"),
                calibrant.MsLevel.ToString(CultureInfo.InvariantCulture),
                Format(calibrant.ObservedMz, "0.00000"),
                Format(calibrant.ReferenceMz, "0.00000"),
                calibrant.ReferenceMzSource,
                Format(calibrant.ErrorPpm, "0.00"),
                Format(calibrant.ObservedIntensity, "0"),
                Format(calibrant.PrecursorMz, "0.00000"),
                calibrant.IsPrecursorIon ? "True" : "False",
                Cell(calibrant.ReferenceName),
                Cell(calibrant.AnnotatorId),
                calibrant.DataBaseSource.ToString(),
                Format(calibrant.Score, "0.000"),
                calibrant.ScanIndex.ToString(CultureInfo.InvariantCulture),
                Format(calibrant.IsolationLowerMz, "0.0000"),
                Format(calibrant.IsolationUpperMz, "0.0000"),
            }));
        }
    }

    /// <summary>
    /// The run's verdict on each acquired library (<see cref="AcquiredLibraryAccuracy"/>), one row each: its records and
    /// the sample of them assessed, how near their fragment m/z lie to their subformulas (the robust SD for information
    /// only) and their own precursor-ion peaks to their ions' m/z, and whether the library's records give product ions
    /// ("Kept", "Refused" or "Not judged") and why; a library no file needed, or whose judging failed, is not judged, and
    /// its reason says so.
    /// </summary>
    public static void WriteAcquiredLibraries(TextWriter writer, IEnumerable<AcquiredLibraryAccuracy> libraries) {
        writer.WriteLine(string.Join("\t", AcquiredLibrariesHeader));
        foreach (var library in libraries) {
            writer.WriteLine(string.Join("\t", new[]
            {
                Cell(library.AnnotatorId),
                library.DataBaseSource.ToString(),
                library.LibraryRecordCount.ToString(CultureInfo.InvariantCulture),
                library.SampledRecordCount.ToString(CultureInfo.InvariantCulture),
                library.AssignedRecordCount.ToString(CultureInfo.InvariantCulture),
                library.AccurateRecordCount.ToString(CultureInfo.InvariantCulture),
                library.DeviationCount.ToString(CultureInfo.InvariantCulture),
                Format(library.MedianPpm, "0.00"),
                Format(library.RobustSdPpm, "0.00"),
                library.PrecursorPeakRecordCount.ToString(CultureInfo.InvariantCulture),
                Format(library.PrecursorPeakMedianPpm, "0.00"),
                library.Verdict,
                Cell(library.Reason),
            }));
        }
    }

    /// <summary>
    /// The error of one file's calibrants: overall, then by m/z, RT, intensity and library, first for the precursors in
    /// the MS1 survey and then for the product ions, which are also split into the precursor left unfragmented and the
    /// fragments. A group without calibrants is left out.
    /// </summary>
    public static List<MassAccuracyRow> Summarize(string fileName, IReadOnlyList<AnnotationCalibrant> calibrants, double searchPpm = AnnotationCalibrantCollector.DefaultSearchPpm) {
        if (calibrants is null) {
            throw new ArgumentNullException(nameof(calibrants));
        }
        var rows = new List<MassAccuracyRow>();

        var ms1 = new MassAccuracyGroups<AnnotationCalibrant>(rows, fileName, Ms1Pairs, calibrants.Where(c => c.MsLevel == 1).ToList(), c => c.ErrorPpm, searchPpm);
        ms1.Overall();
        ms1.ByMz("m/z", c => c.ReferenceMz);
        ms1.ByRetentionTime(c => c.RetentionTime);
        ms1.ByDecade("MS1 intensity", c => c.ObservedIntensity);
        ms1.By("Library", c => c.AnnotatorId, id => id);

        var ms2 = new MassAccuracyGroups<AnnotationCalibrant>(rows, fileName, Ms2Pairs, calibrants.Where(c => c.MsLevel == 2).ToList(), c => c.ErrorPpm, searchPpm);
        ms2.Overall();
        ms2.ByMz("Product ion m/z", c => c.ReferenceMz);
        ms2.ByRetentionTime(c => c.RetentionTime);
        ms2.ByDecade("MS2 intensity", c => c.ObservedIntensity);
        ms2.By("Library", c => c.AnnotatorId, id => id);
        ms2.By("Ion", c => c.IsPrecursorIon, isPrecursor => isPrecursor ? "Precursor" : "Fragment");
        return rows;
    }

    /// <summary>One line for the console: the overall error of the MS1 precursors and of the MS2 product ions.</summary>
    public static string Describe(IReadOnlyList<MassAccuracyRow> rows) {
        return $"MS1 {Describe(rows, Ms1Pairs, "annotated precursors")}; MS2 {Describe(rows, Ms2Pairs, "product ions with computed reference m/z")}.";
    }

    private static string Describe(IReadOnlyList<MassAccuracyRow> rows, string pairs, string what) {
        var overall = rows.FirstOrDefault(row => row.Pairs == pairs && row.Group == "Overall");
        if (overall is null || !overall.Estimate.IsEstimated) {
            return $"no {what}";
        }
        var count = overall.Estimate.PairCount.ToString(CultureInfo.InvariantCulture);
        if (!overall.Estimate.IsReliable) {
            return $"{count} {what}, fewer than {MassErrorEstimate.MinimumSignalPairs.ToString(CultureInfo.InvariantCulture)} of them above the background: no offset";
        }
        return $"{MassAccuracySummary.Describe(overall.Estimate)} from {count} {what}";
    }

    /// <summary>
    /// The mass error model of the MS1 precursors and that of the MS2 product ions, each chosen and judged on its own
    /// points (<see cref="MassCalibrationDecision"/>), labelled <see cref="Ms1Pairs"/> and <see cref="Ms2Pairs"/>.
    /// </summary>
    public static List<(string Points, MassCalibrationDecision Decision)> DecideModels(
        IReadOnlyList<AnnotationCalibrant> calibrants,
        double searchPpm = AnnotationCalibrantCollector.DefaultSearchPpm,
        double minimumCorrectionPpm = MassCalibrationDecision.DefaultMinimumCorrectionPpm) {
        if (calibrants is null) {
            throw new ArgumentNullException(nameof(calibrants));
        }
        return new List<(string, MassCalibrationDecision)>
        {
            (Ms1Pairs, MassCalibrationDecision.Decide(MassCalibrationPoint.FromAnnotation(calibrants, 1), searchPpm, minimumCorrectionPpm)),
            (Ms2Pairs, MassCalibrationDecision.Decide(MassCalibrationPoint.FromAnnotation(calibrants, 2), searchPpm, minimumCorrectionPpm)),
        };
    }

    /// <summary>One line for the console: "MS1 …; MS2 …." from <see cref="MassCalibrationReport.Describe"/>.</summary>
    public static string DescribeModels(IReadOnlyList<(string Points, MassCalibrationDecision Decision)> models) {
        return string.Join("; ", models.Select(model => $"{(model.Points == Ms1Pairs ? "MS1" : model.Points == Ms2Pairs ? "MS2" : model.Points)} {MassRecalibrationOutcome.WithoutFullStop(MassCalibrationReport.Describe(model.Decision))}")) + ".";
    }

    // A library name or a compound name with a tab or a line break in it would shift every later column.
    private static string Cell(string text) {
        return text is null ? string.Empty : text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    private static string Format(double value, string format) => MassAccuracySummary.Format(value, format);
}
