using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Lipidomics;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialCore.Algorithm.MassCalibration;

/// <summary>
/// A library searched for calibrants: its annotator, the search settings it is used with, and what its m/z are.
/// </summary>
public sealed class CalibrationLibrary
{
    public CalibrationLibrary(
        IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult> annotator,
        MsRefSearchParameterBase parameter,
        TargetOmics omics,
        DataBaseSource dataBaseSource,
        IReadOnlyList<MoleculeMsReference>? references = null) {
        Annotator = annotator ?? throw new ArgumentNullException(nameof(annotator));
        Parameter = parameter ?? throw new ArgumentNullException(nameof(parameter));
        Omics = omics;
        DataBaseSource = dataBaseSource;
        References = references;
    }

    public IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult> Annotator { get; }

    /// <summary>The library's own search settings; the collector widens its m/z windows and keeps the rest.</summary>
    public MsRefSearchParameterBase Parameter { get; }

    public TargetOmics Omics { get; }

    public DataBaseSource DataBaseSource { get; }

    /// <summary>
    /// The library's records, from which <see cref="AnnotationCalibrantCollector"/> judges once per run how near the
    /// fragment m/z of an acquired library lie to their subformulas; null when the library was built without them, in
    /// which case it is not judged and each of its records is taken or refused on its own accuracy alone.
    /// </summary>
    public IReadOnlyList<MoleculeMsReference>? References { get; }

    public string Id => Annotator.Id;

    /// <summary>
    /// The libraries of a project's databases that can be searched for calibrants, each with the very annotator and
    /// search settings its annotation uses, and with the database's records: every MSP and LBM annotator. Text libraries
    /// are left out, since without a spectrum a match could be chosen only by its m/z, and so are the in silico
    /// EAD/OAD/EID lipid libraries, which annotate in a second step from a first match rather than from the feature.
    /// </summary>
    /// <param name="dataBases">The project's databases, with their annotators built (as for processing).</param>
    /// <param name="targetOmics">The project's target omics, which scores the MSP matches; an LBM's are lipids.</param>
    public static List<CalibrationLibrary> FromDataBases(DataBaseStorage dataBases, TargetOmics targetOmics) {
        if (dataBases is null) {
            throw new ArgumentNullException(nameof(dataBases));
        }
        var libraries = new List<CalibrationLibrary>();
        foreach (var item in dataBases.MetabolomicsDataBases) {
            var source = item.DataBase.DataBaseSource;
            if (source == DataBaseSource.Text || item.DataBase.Database.Count == 0) {
                continue;
            }
            foreach (var pair in item.Pairs) {
                if (pair.AnnotationQueryFactory is AnnotationQueryFactory factory
                    && factory.Annotator is IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult> annotator) {
                    var parameter = ((IAnnotationQueryFactory<MsScanMatchResult>)factory).PrepareParameter();
                    var omics = source == DataBaseSource.Lbm ? TargetOmics.Lipidomics : targetOmics;
                    libraries.Add(new CalibrationLibrary(annotator, parameter, omics, source, item.DataBase.Database));
                }
            }
        }
        return libraries;
    }

    /// <summary>
    /// Whether the library's fragment m/z are computed, so that a product ion can be measured against them: LBM and
    /// the in silico libraries. An acquired spectrum's fragment m/z carry the error of the instrument that recorded it.
    /// </summary>
    public bool FragmentMzAreTheoretical => DataBaseSource == DataBaseSource.Lbm || AnnotationEvidence.SpectraArePredicted(DataBaseSource);

    /// <summary>Whether some of the library's records may carry acquired fragment m/z: an acquired library, or an LBM.</summary>
    internal bool MayHoldAcquiredSpectra => !FragmentMzAreTheoretical || DataBaseSource == DataBaseSource.Lbm;

    /// <summary>
    /// Whether this record's fragment m/z are computed. An LBM can carry acquired spectra beside its generated lipids
    /// (a converted MSP), so of an LBM only the records that read as a lipid of a known class are taken.
    /// </summary>
    public bool FragmentMzAreTheoreticalFor(MoleculeMsReference reference) {
        if (!FragmentMzAreTheoretical) {
            return false;
        }
        return DataBaseSource != DataBaseSource.Lbm || IsGeneratedLipid(reference);
    }

    internal static bool IsGeneratedLipid(MoleculeMsReference reference) {
        try {
            var lipid = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
            return lipid is { IsValidatedFormat: true } && lipid.LipidClass != LbmClass.Undefined;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IndexOutOfRangeException or NullReferenceException) {
            return false;
        }
    }
}

/// <summary>
/// How near the fragment m/z of an acquired library lie to the subformulas they are assigned, and its records' own
/// precursor-ion peaks to their precursor ions' m/z, over an evenly spaced sample of the library's own records, and
/// whether the library's records may give subformula calibrants: the verdict <see cref="AnnotationCalibrantCollector"/>
/// reaches once per run; or the report that no file needed the library (<see cref="NotNeeded"/>), or that judging it
/// failed (<see cref="Failed"/>).
/// </summary>
public sealed class AcquiredLibraryAccuracy
{
    private readonly List<string> _refusals = new List<string>();

    // Why the library was not judged although its records could have been, no file having needed it or judging it
    // having failed; null for a library judged from its records, or with too few of them.
    private readonly string? _unjudged;
    private readonly bool _isNotNeeded;

    public AcquiredLibraryAccuracy(
        string annotatorId, DataBaseSource dataBaseSource, int libraryRecordCount, int sampledRecordCount, int assignedRecordCount, int accurateRecordCount,
        int deviationCount, double medianPpm, double robustSdPpm, int precursorPeakRecordCount, double precursorPeakMedianPpm) {
        AnnotatorId = annotatorId;
        DataBaseSource = dataBaseSource;
        LibraryRecordCount = libraryRecordCount;
        SampledRecordCount = sampledRecordCount;
        AssignedRecordCount = assignedRecordCount;
        AccurateRecordCount = accurateRecordCount;
        DeviationCount = deviationCount;
        MedianPpm = medianPpm;
        RobustSdPpm = robustSdPpm;
        PrecursorPeakRecordCount = precursorPeakRecordCount;
        PrecursorPeakMedianPpm = precursorPeakMedianPpm;
        var invariant = CultureInfo.InvariantCulture;
        if (IsSubformulaPoolJudged && !(Math.Abs(medianPpm) <= AnnotationCalibrantCollector.LibraryOffsetPpm)) {
            _refusals.Add($"median more than {AnnotationCalibrantCollector.LibraryOffsetPpm.ToString("0.0", invariant)} ppm from zero");
        }
        if (IsPrecursorPeakJudged && !(Math.Abs(precursorPeakMedianPpm) <= AnnotationCalibrantCollector.LibraryPrecursorOffsetPpm)) {
            _refusals.Add($"precursor-ion peaks more than {AnnotationCalibrantCollector.LibraryPrecursorOffsetPpm.ToString("0.0", invariant)} ppm from zero");
        }
    }

    private AcquiredLibraryAccuracy(string annotatorId, DataBaseSource dataBaseSource, int libraryRecordCount, string unjudged, bool isNotNeeded)
        : this(annotatorId, dataBaseSource, libraryRecordCount, 0, 0, 0, 0, double.NaN, double.NaN, 0, double.NaN) {
        _unjudged = unjudged;
        _isNotNeeded = isNotNeeded;
    }

    /// <summary>
    /// Why a library that no file needed was not judged: a library is judged the first time an accurate record of it is
    /// chosen to give a feature's product ions, so none of its records was, whether none matched or every one that did
    /// failed the record gate.
    /// </summary>
    public const string NotNeededReason = "no file chose an accurate record of it";

    /// <summary>The report on a library that no file of the run needed, and that was therefore not judged.</summary>
    public static AcquiredLibraryAccuracy NotNeeded(string annotatorId, DataBaseSource dataBaseSource, int libraryRecordCount) {
        return new AcquiredLibraryAccuracy(annotatorId, dataBaseSource, libraryRecordCount, NotNeededReason, isNotNeeded: true);
    }

    /// <summary>
    /// The report on a library whose judging failed: it is not judged, and each of its records is taken or refused on its
    /// own accuracy alone.
    /// </summary>
    public static AcquiredLibraryAccuracy Failed(string annotatorId, DataBaseSource dataBaseSource, int libraryRecordCount, Exception error) {
        if (error is null) {
            throw new ArgumentNullException(nameof(error));
        }
        return new AcquiredLibraryAccuracy(annotatorId, dataBaseSource, libraryRecordCount,
            $"judging it failed ({error.GetType().Name}: {error.Message}); its records are taken or refused on their own accuracy alone", isNotNeeded: false);
    }

    /// <summary>Whether no file of the run needed the library, so that it was not judged.</summary>
    public bool IsNotNeeded => _isNotNeeded;

    /// <summary>Whether judging the library failed, so that each of its records is taken or refused on its own accuracy alone.</summary>
    public bool HasFailed => _unjudged is not null && !_isNotNeeded;

    public string AnnotatorId { get; }

    public DataBaseSource DataBaseSource { get; }

    /// <summary>The number of records in the library.</summary>
    public int LibraryRecordCount { get; }

    /// <summary>
    /// The records assessed: evenly spaced over the library's records whose fragment m/z may be acquired and whose
    /// formula and adduct give a precursor ion, at most <see cref="AnnotationCalibrantCollector.MaximumSampledRecords"/>.
    /// </summary>
    public int SampledRecordCount { get; }

    /// <summary>Of those, the records with at least one fragment assigned a subformula: the records the pooled deviations weigh.</summary>
    public int AssignedRecordCount { get; }

    /// <summary>Of the sampled records, those whose own fragment m/z are accurate enough for their fragments to become calibrants.</summary>
    public int AccurateRecordCount { get; }

    /// <summary>The number of fragments of the sampled records, accurate records or not, that were assigned a subformula.</summary>
    public int DeviationCount { get; }

    /// <summary>
    /// The median of the fragments' deviations from their subformulas, in ppm, each record weighing the same whatever its
    /// number of fragments; NaN when there is none.
    /// </summary>
    public double MedianPpm { get; }

    /// <summary>
    /// 1.4826 times the median absolute deviation of those deviations about their median, weighed alike, in ppm; NaN when
    /// there is none. Reported, not judged: it does not tell a library recorded on a miscalibrated instrument from a sound
    /// one (see <see cref="AnnotationCalibrantCollector"/>).
    /// </summary>
    public double RobustSdPpm { get; }

    /// <summary>Of the sampled records, those with a precursor-ion peak of their own in their spectrum.</summary>
    public int PrecursorPeakRecordCount { get; }

    /// <summary>The median of those peaks' deviations from their precursor ions' m/z, one per record, in ppm; NaN when there is none.</summary>
    public double PrecursorPeakMedianPpm { get; }

    /// <summary>
    /// Whether enough records had a fragment assigned (<see cref="AnnotationCalibrantCollector.MinimumLibraryRecords"/>), or
    /// a precursor-ion peak (<see cref="AnnotationCalibrantCollector.MinimumPrecursorPeakRecords"/>), for the library to be
    /// judged by them.
    /// </summary>
    public bool IsJudged => IsSubformulaPoolJudged || IsPrecursorPeakJudged;

    /// <summary>Whether the library's records give no subformula calibrants, its fragment m/z being biased or scattered.</summary>
    public bool IsRefused => _refusals.Count > 0;

    /// <summary>"Kept", "Refused" or "Not judged".</summary>
    public string Verdict => !IsJudged ? "Not judged" : IsRefused ? "Refused" : "Kept";

    /// <summary>Why the library was kept, refused or not judged, in the thresholds' terms.</summary>
    public string Reason {
        get {
            var invariant = CultureInfo.InvariantCulture;
            if (_unjudged is not null) {
                return _unjudged;
            }
            if (!IsJudged) {
                return $"{AssignedRecordCount.ToString(invariant)} sampled record(s) with a fragment assigned a subformula, fewer than {AnnotationCalibrantCollector.MinimumLibraryRecords.ToString(invariant)}, "
                    + $"and {PrecursorPeakRecordCount.ToString(invariant)} with a precursor-ion peak, fewer than {AnnotationCalibrantCollector.MinimumPrecursorPeakRecords.ToString(invariant)}";
            }
            if (IsRefused) {
                return string.Join(" and ", _refusals);
            }
            var passed = new List<string>();
            if (IsSubformulaPoolJudged) {
                passed.Add($"median within {AnnotationCalibrantCollector.LibraryOffsetPpm.ToString("0.0", invariant)} ppm of zero");
            }
            if (IsPrecursorPeakJudged) {
                passed.Add($"precursor-ion peaks within {AnnotationCalibrantCollector.LibraryPrecursorOffsetPpm.ToString("0.0", invariant)} ppm of zero");
            }
            return string.Join("; ", passed);
        }
    }

    /// <summary>One line for a log: the library, its sample, its deviations and the verdict.</summary>
    public string Describe() {
        var invariant = CultureInfo.InvariantCulture;
        if (_unjudged is not null) {
            return $"{AnnotatorId}: {LibraryRecordCount.ToString(invariant)} records, not judged ({Reason}).";
        }
        var verdict = !IsJudged ? "not judged" : IsRefused ? "refused, its records give no product ions" : "kept";
        return $"{AnnotatorId}: {SampledRecordCount.ToString(invariant)} of its {LibraryRecordCount.ToString(invariant)} records sampled, {AccurateRecordCount.ToString(invariant)} of them accurate; "
            + $"fragments {FormatPpm(MedianPpm)} ppm from their subformulas (median; robust SD {FormatPpm(RobustSdPpm)} ppm, {DeviationCount.ToString(invariant)} fragments of {AssignedRecordCount.ToString(invariant)} records), "
            + $"precursor-ion peaks {FormatPpm(PrecursorPeakMedianPpm)} ppm from their ions' m/z (median of {PrecursorPeakRecordCount.ToString(invariant)} records): {verdict} ({Reason}).";
    }

    private bool IsSubformulaPoolJudged => AssignedRecordCount >= AnnotationCalibrantCollector.MinimumLibraryRecords;

    private bool IsPrecursorPeakJudged => PrecursorPeakRecordCount >= AnnotationCalibrantCollector.MinimumPrecursorPeakRecords;

    private static string FormatPpm(double value) => double.IsNaN(value) ? "n/a" : MassAccuracySummary.WithoutNegativeZero(value.ToString("0.00", CultureInfo.InvariantCulture));
}

/// <summary>
/// Annotates each feature once more with m/z windows wide enough to hold a calibration error, and turns the matches
/// into calibrants: the feature's MS1 m/z against the matched compound's theoretical precursor m/z, and the product
/// ions of its deconvoluted spectrum against the fragments of a library whose fragment m/z are computed, or, when no
/// such library matches, against the subformulas that the fragments of an acquired match are assigned.
/// </summary>
/// <remarks>
/// <para>
/// A library with computed fragments is preferred: when one matches, the product ions come from its best match
/// whatever the acquired libraries match. Otherwise the best acquired match is taken, and when its formula and adduct
/// give its precursor ion's elements (<see cref="FragmentFormulaAssigner"/>) and its own precursor m/z agrees with them,
/// each of its fragments that one subformula explains is given that subformula's m/z, and is paired with the observed
/// product ions as a computed fragment is, provided the record and its library pass the gates below. A library fragment
/// one <sup>13</sup>C above a more intense one is left out, since it may be that fragment's isotope; the step is matched
/// within 0.002 Da, so that a fragment one hydrogen heavier, 0.0045 Da farther, is kept.
/// </para>
/// <para>
/// A subformula is looked for within <see cref="FragmentFormulaAssigner.DefaultTolerancePpm"/> of the library's
/// fragment m/z, so it is the right one only when the library's m/z lie near the truth; a library's offset harms only
/// through the wrong subformulas it gives, since the reference m/z of a calibrant is its subformula's, not the
/// library's. Two gates keep inaccurate records and libraries out. A record is refused when every fragment m/z it gives
/// sits on a 0.01 Da grid: at two decimals the nearest subformula is often a wrong one, 10 to 30 ppm from the truth.
/// One fragment m/z with more decimals lets the record through. Its own precursor-ion peak (below) is left out of that
/// test, since a library may write it with the precursor m/z's decimals: one precise peak would otherwise let the
/// two-decimal fragments through, and of adenosine's subformulas rounded to two decimals, 447 of 4193 are given a wrong
/// one within 3 ppm. A record whose only fragment is its precursor-ion peak is judged on that peak.
/// Otherwise each of its fragments is assigned its subformula, and the record is used only when at least one is
/// assigned, the median distance of the assigned fragments from their subformulas is at most
/// <see cref="RecordAccuracyPpm"/>, and its own precursor-ion peak, when it has one, lies within
/// <see cref="RecordPrecursorPeakPpm"/> of its precursor ion's m/z. A record measured 7 ppm off is refused, since at that
/// distance a wrong subformula may be the nearest; and a record measured beyond the tolerance may still pass the first
/// test by chance, its fragments lying near wrong subformulas, which its precursor-ion peak, having no other subformula
/// near it, shows. The verdict is kept per record.
/// </para>
/// <para>
/// A library recorded on the instrument being calibrated may be as far off as the sample: its fragments then lie beyond
/// the tolerance from their true subformulas and are given wrong ones, whose m/z scatter over the tolerance, and the
/// error measured against them would shrink toward zero; some of its records still pass the record gate by chance. So
/// each library that may hold acquired spectra is judged once, from its own records, the first time one of its records
/// would give product ions (or when <see cref="JudgeAcquiredLibraries"/> asks): an evenly spaced sample of at most
/// <see cref="MaximumSampledRecords"/> of its records whose fragment m/z may be acquired and whose formula and adduct give
/// a precursor ion is assessed (<see cref="AcquiredLibraryAccuracy"/>), and no record of the library gives product ions
/// when either of two medians lies off. First, many records carry the precursor ion itself among their fragments; it has
/// no other subformula near its m/z, so its peak's deviation from the precursor ion's m/z, looked for within
/// ±<see cref="PrecursorPeakSearchPpm"/>, measures the library's error directly, also beyond the tolerance of the
/// subformulas. When at least <see cref="MinimumPrecursorPeakRecords"/> records have such a peak, its median must lie
/// within ±<see cref="LibraryPrecursorOffsetPpm"/>. Second, the deviations of the fragments from their subformulas are
/// pooled, each record weighing the same whatever its number of fragments, and when at least
/// <see cref="MinimumLibraryRecords"/> records have a fragment assigned, the pooled median must lie within
/// ±<see cref="LibraryOffsetPpm"/>. The pool takes the records the record gate refuses as well: the accepted ones lie
/// within <see cref="RecordAccuracyPpm"/> by construction, so their deviations alone look alike for a sound library and
/// for one recorded on a miscalibrated instrument. The library is judged from its own records rather than from those
/// one file's features offer, so that every file of a run sees the same verdict and the chance of which few records a
/// file offers cannot refuse a sound library. A library built without its records
/// (<see cref="CalibrationLibrary.References"/>) is not judged, nor is one whose judging fails: its records are taken or
/// refused on their own accuracy alone. Libraries over the same records (one database searched with several annotator
/// settings) share one assessment of them.
/// </para>
/// <para>
/// The limits were chosen by the harm a library's offset does: the share of the subformulas that the records passing the
/// record gate give their fragments that differ from those the same records give before the offset. It was measured on
/// the public MS-DIAL positive and negative MS/MS libraries and their instrument subsets: TOF and Q-TOF, Orbitrap,
/// Q-Orbitrap, ion-trap Orbitrap and FT, and the records without an instrument type. Their triple-quadrupole and linear
/// ion-trap subsets have too few records with a fragment assigned or a precursor-ion peak to be judged, and two small
/// subsets of the negative library are left out of what follows: a Q-TOF subset of 386 records of oxidized
/// phospholipids, whose precursor-ion peaks read 5.5 ppm high though its fragments read 0.4 ppm from their subformulas,
/// and which is refused, and an ion-trap subset of 377 records, kept at 1.3 ppm, whose few precursor-ion peaks read
/// 10 ppm low. Of the others, copies whose product-ion m/z were moved 3 ppm do 0 to 2.5% harm, 5 ppm 0.2 to 6.4% (up to
/// 13% for Q-Orbitrap, ion-trap Orbitrap and FT subsets), 7 ppm 3 to 37%, 10 ppm 11 to 60% and 25 ppm 33 to 87% (both
/// libraries are written mostly to three decimals; their copies were moved both as written and as values spread over
/// their last digit would be, which reads a little more harm at small offsets). The libraries and subsets themselves read
/// their precursor-ion peaks at most 2.2 ppm from zero and their pooled medians at most 3.7 ppm (4.0 ppm without their
/// precursor-ion peaks); their copies moved 10 or 25 ppm read their precursor-ion peaks at least 7.7 ppm off. Limits of
/// 5 ppm therefore keep every one of them, with margins of 2.8 and 1.3 ppm (1.0 ppm), and refuse every copy moved 10 or
/// 25 ppm that carries precursor-ion peaks, with a margin of 2.7 ppm. Random sets of 100 to 400 of their records sit
/// nearer the limits: one of 300 sets of 100 records of a sound TOF subset reads its precursor-ion peaks 5.0 ppm off and
/// is refused, and sets of 200 records of a sound Q-Orbitrap subset read pooled medians up to 4.9 ppm without their
/// precursor-ion peaks (4.5 ppm with them). Copies moved in ppm whose precursor-ion peaks read 4 to 5 ppm off are kept,
/// at 0 to 12% harm, and so is a Q-TOF subset of the negative library moved 7 ppm, whose peaks, some 2 ppm low before the
/// move, read 4.3 ppm, at 17% harm; a limit of 4 ppm would refuse them, but also more of the small sound sets. The robust
/// SD of the pooled deviations is reported but not judged: sound TOF and Q-TOF subsets read 5.0 to 5.5 ppm, more than
/// copies of the positive library moved 25 ppm without their precursor-ion peaks (4.7 and 5.0 ppm).
/// </para>
/// <para>
/// Three kinds of offset pass the gates. A library whose spectra lack the precursor ion and whose fragments are 10 ppm or
/// more off reads its pooled median at most 4.9 ppm from zero, wrong subformulas pulling it toward zero (Q-Orbitrap and
/// ion-trap Orbitrap subsets moved 10 ppm read 5.2 to 6.6 ppm and are refused), and is kept, though 13 to 92% of its
/// accepted records' subformulas are wrong. The share of its fragments below m/z 200 that are assigned a subformula
/// falls with the offset (from 0.57 to 0.20 per record for the positive library moved 25 ppm), but does not tell such a
/// library from a sound one: a sound Q-Orbitrap subset of the negative library assigns 0.35 of them and a sound Q-TOF
/// subset of the positive library 0.36, where copies moved 25 ppm assign 0.08 to 0.31 and copies moved 10 ppm up to
/// 0.63, so it is not a criterion. A library too small to be judged has the record gate alone: it refuses a record whose
/// own precursor-ion peak lies off, but not one recorded without that peak whose fragments lie near wrong subformulas by
/// chance (of sets of 100 records drawn from a Q-TOF subset of the positive library moved 25 ppm, 85 to 90 in 100 are too
/// small to judge, and the records of them that pass give about 70% wrong subformulas). And an offset of a constant mass,
/// larger in ppm at low m/z, reads less at the precursor ions: copies moved 1 or 2 mDa read their precursor-ion peaks 0.1
/// to 8.4 ppm off at 0 to 54% harm, and many are kept: every copy moved 1 mDa, at up to 26% harm (a Q-Orbitrap subset of
/// the positive library), and some moved 2 mDa, at up to 28%. Such libraries are best judged by the person, from
/// <see cref="AcquiredLibraryAccuracy"/>.
/// </para>
/// <para>
/// The reference is chosen without the precursor m/z. MS-DIAL's total score rewards the candidate nearest the
/// observed m/z, so among candidates of different formulas within a wide window it would pick, more often than chance,
/// the one with the smallest error, and the error measured from those picks would be pulled toward zero. Here the
/// candidates are ranked by the spectrum terms of the total score (and the retention time term when the library scores
/// it), and only candidates whose spectrum passes the library's own cut-offs at the widened MS2 tolerance are taken.
/// When the best candidates tie, the feature gives no MS1 calibrant unless they share a precursor m/z, and no MS2
/// calibrant at all, with one exception: acquired matches whose precursor ions have the same elements do not tie, since
/// the subformulas are those of the precursor ion whichever record gives the fragments (the same record loaded from two
/// libraries, or an isomer), and the first of them in library order is taken; a tie with a match of other elements, or
/// of elements unknown, gives none. The acquired reference is chosen among every acquired match before the gates are
/// applied, whether or not it has a precursor ion: leaving out the matches without one would let a lower match of
/// another formula give the subformulas. When the best match has no formula, or no singly charged adduct, that gives
/// its elements, the feature gives no product ions. When it has, but fails the gates (its precursor m/z contradicts its
/// formula, say), the best match of the same elements that they pass (the same compound in another library, or an
/// isomer) gives the product ions, and when there is none, the feature gives none: a match of other elements is another
/// compound, and its subformulas would be paired with the feature's product ions as though they were its own.
/// </para>
/// <para>
/// A wrong match costs little: an isomer has the same formula and therefore the right m/z, and a match to another
/// formula falls anywhere in the window, among the background that <see cref="MassErrorEstimate"/> measures and sets
/// aside.
/// </para>
/// <para>
/// A product ion is paired with the most intense peak within the window of a reference fragment. A fragment with
/// another fragment of the same reference within two windows of it is left out, since either could take the peak. So
/// is a peak that may be, or may hold, the M+2 isotope of an ion with one more double bond: two <sup>13</sup>C lie
/// 0.0089 Da below two hydrogens, 19 ppm at m/z 476, which a TOF does not resolve. Lipid fragments that differ by one
/// double bond are common, and their isotopes would otherwise make a second peak of errors 0.0089 Da below the true one.
/// The lighter ion is looked for in the raw product-ion scan the spectrum was deconvoluted at, when it is given: in a
/// SWATH window it often comes from a neighbouring lipid, and deconvolution leaves it out of this feature's spectrum
/// while its isotope, unresolved from the fragment, stays in. Against a subformula, a peak is also left out when an ion
/// 1.0030 to 1.0083 Da below it, one <sup>13</sup>C or one hydrogen lighter, is at least half as intense: the M+1
/// isotope of an ion one hydrogen lighter lies 0.0045 Da below the peak (16 ppm at m/z 285, where a radical aglycone
/// ion stands beside the even-electron one), which neither a TOF nor an Orbitrap at a resolution of 35,000 resolves.
/// </para>
/// <para>
/// In SWATH and other data-independent acquisition, co-eluting features of one isolation window share a raw product-ion
/// scan, and their deconvoluted spectra carry its m/z unchanged, so a fragment they share would be paired once per
/// feature with the very same ion. Once a file's calibrants are collected, the product-ion calibrants read from one raw
/// scan at one observed m/z are kept once, the one of the highest score: each ion then counts once in the fit, and no
/// ion stands both in a held-out fold and in the folds the model is fitted to.
/// </para>
/// </remarks>
public sealed class AnnotationCalibrantCollector
{
    /// <summary>The half width, in ppm, of the m/z windows of the search and of the fragment pairing.</summary>
    public const double DefaultSearchPpm = 100d;

    /// <summary>
    /// How far the m/z computed from a record's formula and adduct may lie from the record's own precursor m/z before
    /// the record is taken to be inconsistent and gives no MS1 calibrant.
    /// </summary>
    public const double FormulaConsistencyPpm = 10d;

    /// <summary>
    /// How far, in ppm, an acquired record's fragment m/z may lie from their subformulas, as the median over the
    /// fragments assigned one, for its fragments to become calibrants.
    /// </summary>
    public const double RecordAccuracyPpm = 3d;

    /// <summary>
    /// How many of an acquired library's sampled records must have a fragment assigned a subformula for the library to be
    /// judged by their pooled deviations. Of random sets of 200 to 400 records drawn from the public MS-DIAL positive and
    /// negative MS/MS libraries and their instrument subsets, 300 of each size, none read beyond
    /// <see cref="LibraryOffsetPpm"/>: the farthest read 4.9 ppm, from a Q-Orbitrap subset of the negative library whose
    /// own median is -4.0 ppm without its precursor-ion peaks. That is a sample's maximum, not a bound: of 3,000 sets of
    /// 200 records of that subset, 2 read beyond 5 ppm.
    /// </summary>
    public const int MinimumLibraryRecords = 100;

    /// <summary>
    /// How many of an acquired library's sampled records must carry their own precursor-ion peak for the library to be
    /// judged by those peaks. Their median is not hidden by wrong subformulas: of random sets of 100 to 400 records drawn
    /// from the public MS-DIAL libraries and their instrument subsets that hold this many peaks, one reads beyond
    /// <see cref="LibraryPrecursorOffsetPpm"/> (one in 300 sets of 100 records of a TOF subset, at 5.0 ppm) and the
    /// others read within 4.4 ppm, leaving aside a Q-TOF subset whose peaks read 5.5 ppm high as a whole (see
    /// <see cref="LibraryPrecursorOffsetPpm"/>), and of the sets of their copies moved 10 or 25 ppm, 98 to 100 in 100 do.
    /// </summary>
    public const int MinimumPrecursorPeakRecords = 30;

    /// <summary>
    /// The most records of an acquired library that are assessed to judge it. So many judge a library as all its records
    /// would: of the 500,000 records of the public MS-DIAL positive MS/MS library, 2,000 read -0.42 ppm where 40,000
    /// random ones read -0.34 ppm, and their precursor-ion peaks -0.21 ppm where those read -0.24 ppm; of the 44,000 of the
    /// negative one, 2,000 read -0.99 and -0.50 ppm where 40,000 read -1.06 and -0.53 ppm. They are assessed in less than
    /// a second.
    /// </summary>
    public const int MaximumSampledRecords = 2000;

    /// <summary>
    /// How far from zero, in ppm, the median deviation of an acquired library's fragments from their subformulas may lie.
    /// The public MS-DIAL positive MS/MS library reads -0.4 ppm and the negative one -1.0 ppm; their instrument subsets
    /// read at most 3.7 ppm from zero (a Q-Orbitrap subset of the negative library, 4.0 ppm without its precursor-ion
    /// peaks), and random sets of 200 to 400 of their records 4.9 ppm, so a limit of 5 ppm keeps them all with a margin of
    /// 1.0 ppm or more (0.1 ppm for the small sets, a few of which, about one in 1,500, are refused). Beyond the subformulas' tolerance the wrong subformulas pull the median
    /// toward zero: copies moved 10 and 25 ppm read -6.3 to 6.6 ppm and -3.5 to 2.7 ppm. Where
    /// <see cref="LibraryPrecursorOffsetPpm"/> cannot judge a library, its spectra lacking the precursor ion, this median
    /// refuses few of the copies that do harm: of those measured, a Q-Orbitrap subset of the negative library moved
    /// 5 ppm down (-5.4 ppm, at 11% harm) and Q-Orbitrap and ion-trap Orbitrap subsets moved 10 ppm (5.2 to 6.6 ppm from
    /// zero, at 38 to 57% harm); see <see cref="AnnotationCalibrantCollector"/>.
    /// </summary>
    public const double LibraryOffsetPpm = 5d;

    /// <summary>
    /// How far, in ppm, from the precursor ion's m/z a record's own precursor-ion peak is looked for: farther than a library
    /// recorded on a miscalibrated instrument is likely to be off, and nearer than another ion is likely to lie.
    /// </summary>
    public const double PrecursorPeakSearchPpm = 50d;

    /// <summary>
    /// How far from zero, in ppm, the median deviation of an acquired library's own precursor-ion peaks from their
    /// precursor ions' m/z may lie. The public MS-DIAL positive MS/MS library's peaks read -0.2 ppm and the negative one's
    /// -0.5 ppm, their instrument subsets at most 2.2 ppm from zero (but for a Q-TOF subset of 386 records of the negative
    /// library, whose peaks read 5.5 ppm high and which is refused; see <see cref="AnnotationCalibrantCollector"/>), and
    /// random sets of 100 to 400 of their records within 4.4 ppm but one. Copies whose product-ion m/z were moved 5 ppm
    /// read 2.3 to 6.9 ppm and do 0.2 to 6.4% harm (the share of the accepted records' subformulas that are wrong; up to
    /// 13% for Q-Orbitrap, ion-trap Orbitrap and FT subsets), copies moved 7 ppm read 4.3 to 8.5 ppm at 3 to 37% harm, and
    /// copies moved 10 and 25 ppm read 7.7 ppm or more at 11 to 87% harm. A limit of 5 ppm keeps every other sound library
    /// and subset with a margin of 2.8 ppm or more, and refuses every copy moved 10 or 25 ppm with a margin of 2.7 ppm or
    /// more; see <see cref="MinimumPrecursorPeakRecords"/> for small sets.
    /// </summary>
    public const double LibraryPrecursorOffsetPpm = 5d;

    /// <summary>
    /// How far, in ppm, an acquired record's own precursor-ion peak may lie from its precursor ion's m/z for its fragments
    /// to become calibrants, when it has such a peak. Of the records of the public MS-DIAL positive and negative MS/MS
    /// libraries and their instrument subsets that pass the rest of the record gate, 0 to 11% have a peak beyond 7 ppm
    /// (TOF and Q-TOF subsets, whose peaks scatter most, a Q-TOF subset the most); beyond 5 ppm 0.1 to 13%,
    /// beyond 10 ppm 0 to 9%. Of the records of copies moved 10 ppm that pass it and have the peak, 21 to 57% lie within
    /// 7 ppm (17 to 57% within 5 ppm, 26 to 74% within 10 ppm), and of copies moved 25 ppm 14% or fewer within any of
    /// these. So 7 ppm refuses little more of a sound library than 10 ppm does and lets through less of an offset one. A
    /// record of a library recorded 25 ppm off is refused by it whenever the record carries its precursor-ion peak, even
    /// when the library is too small to be judged; a record without that peak is not (see
    /// <see cref="AnnotationCalibrantCollector"/>).
    /// </summary>
    public const double RecordPrecursorPeakPpm = 7d;

    // The most records of a library that are looked at to find the ones to sample: a library larger than this, an LBM
    // of generated lipids say, is looked at in evenly spaced records, so that judging it takes a bounded time.
    internal const int MaximumExaminedRecords = 100000;

    private const double TieTolerance = 1e-6;
    private const double C13 = 1.0033548378d;
    private const double TwoC13 = 2d * C13;
    private const double TwoH = 2d * 1.00782503207d;
    private const double IsotopeParentToleranceDa = 0.005d;

    // How near one 13C step a library fragment must lie above a more intense one to be taken for its isotope: one 13C
    // and one hydrogen differ by 0.0045 Da.
    private const double C13StepToleranceDa = 0.002d;

    // The distances below a peak, from one 13C less a margin to one hydrogen more a margin, at which a lighter ion's
    // unresolved M+1 isotope may pull the peak, and how intense that ion must be, relative to the peak, to be feared.
    private const double LighterIonLowerDa = 1.0030d;
    private const double LighterIonUpperDa = 1.0083d;
    private const double LighterIonRelativeIntensity = 0.5d;

    private const double SamePrecursorPpm = 1d;
    private const double MadToSd = 1.4826d;

    private readonly IReadOnlyList<CalibrationLibrary> _libraries;
    private readonly ConcurrentDictionary<MoleculeMsReference, AcquiredRecord?> _records = new();
    private readonly ConcurrentDictionary<MoleculeMsReference, FragmentFormulaAssigner?> _compositions = new();

    // Each library's verdict, reached at most once, whichever file's thread asks first, from the assessment of its
    // records, which the libraries over the same list of records share (one database searched with several annotator
    // settings). Both dictionaries are filled in the constructor and only read after.
    private readonly Dictionary<CalibrationLibrary, Lazy<AcquiredLibraryAccuracy?>> _verdicts = new();
    private readonly Dictionary<CalibrationLibrary, Lazy<LibrarySample?>> _samples = new();
    private int _assessments;

    public AnnotationCalibrantCollector(IReadOnlyList<CalibrationLibrary> libraries, double searchPpm = DefaultSearchPpm) {
        _libraries = libraries ?? throw new ArgumentNullException(nameof(libraries));
        if (!(searchPpm > 0d)) {
            throw new ArgumentOutOfRangeException(nameof(searchPpm), searchPpm, "The search window must be positive.");
        }
        SearchPpm = searchPpm;
        foreach (var library in libraries) {
            if (library is null || _verdicts.ContainsKey(library)) {
                continue;
            }
            if (library.References is not null) {
                var sharing = _samples.Keys.FirstOrDefault(other => ReferenceEquals(other.References, library.References) && other.DataBaseSource == library.DataBaseSource);
                _samples.Add(library, sharing is not null ? _samples[sharing] : new Lazy<LibrarySample?>(() => SampleLibrary(library), LazyThreadSafetyMode.ExecutionAndPublication));
            }
            _verdicts.Add(library, new Lazy<AcquiredLibraryAccuracy?>(() => JudgeLibrary(library), LazyThreadSafetyMode.ExecutionAndPublication));
        }
    }

    /// <summary>The libraries searched.</summary>
    public IReadOnlyList<CalibrationLibrary> Libraries => _libraries;

    public double SearchPpm { get; }

    /// <summary>How many times the records of a library have been assessed to judge it: once per list of records at most.</summary>
    internal int AssessmentCount => Volatile.Read(ref _assessments);

    /// <summary>
    /// The verdict on each library that may hold acquired spectra and was built with its records, in library order: how
    /// near its fragment m/z lie to their subformulas and its own precursor-ion peaks to their ions' m/z, and whether its
    /// records may give product ions. A library not yet judged is judged now; none is judged twice. An LBM none of whose
    /// records is acquired has no verdict.
    /// </summary>
    public IReadOnlyList<AcquiredLibraryAccuracy> JudgeAcquiredLibraries() {
        var verdicts = new List<AcquiredLibraryAccuracy>();
        var seen = new HashSet<CalibrationLibrary>();
        foreach (var library in _libraries) {
            if (library is not null && seen.Add(library) && _verdicts[library].Value is { } verdict) {
                verdicts.Add(verdict);
            }
        }
        return verdicts;
    }

    /// <summary>
    /// The verdicts reached so far, in library order, without judging any library: the verdict on each library a file
    /// needed (or <see cref="JudgeAcquiredLibraries"/> judged), and, for each acquired library built with its records that
    /// none needed, a report that it was not needed (<see cref="AcquiredLibraryAccuracy.NotNeeded"/>). An LBM that none
    /// needed is left out, since only judging it tells whether it holds acquired records at all.
    /// </summary>
    public IReadOnlyList<AcquiredLibraryAccuracy> VerdictsReached() {
        var verdicts = new List<AcquiredLibraryAccuracy>();
        var seen = new HashSet<CalibrationLibrary>();
        foreach (var library in _libraries) {
            if (library is null || !seen.Add(library)) {
                continue;
            }
            // A library whose records were assessed for another over the same records is judged at no further cost.
            if (_verdicts[library].IsValueCreated || _samples.TryGetValue(library, out var sample) && sample.IsValueCreated) {
                if (_verdicts[library].Value is { } verdict) {
                    verdicts.Add(verdict);
                }
            }
            else if (library.References is { } references && !library.FragmentMzAreTheoretical) {
                verdicts.Add(AcquiredLibraryAccuracy.NotNeeded(library.Id, library.DataBaseSource, references.Count));
            }
        }
        return verdicts;
    }

    /// <summary>
    /// The calibrants of one file: its features and their deconvoluted spectra, one for one in the same order, and the
    /// file's raw spectra, in which each deconvoluted spectrum's <see cref="MSDecResult.RawSpectrumID"/> is a position.
    /// Isotope peaks and features without a spectrum give none.
    /// </summary>
    public List<AnnotationCalibrant> Collect(IReadOnlyList<ChromatogramPeakFeature> features, IReadOnlyList<MSDecResult> spectra, IReadOnlyList<RawSpectrum>? rawSpectra = null, CancellationToken token = default) {
        if (features is null) {
            throw new ArgumentNullException(nameof(features));
        }
        if (spectra is null) {
            throw new ArgumentNullException(nameof(spectra));
        }
        var calibrants = new List<AnnotationCalibrant>();
        for (var i = 0; i < features.Count && i < spectra.Count; i++) {
            token.ThrowIfCancellationRequested();
            Collect(calibrants, features[i], spectra[i], RawScan(rawSpectra, spectra[i]));
        }
        return KeepEachProductIonOnce(calibrants);
    }

    private static RawSpectrum? RawScan(IReadOnlyList<RawSpectrum>? rawSpectra, MSDecResult spectrum) {
        var id = spectrum.RawSpectrumID;
        if (rawSpectra is null || id < 0 || id >= rawSpectra.Count) {
            return null;
        }
        return rawSpectra[id] is { MsLevel: >= 2, Spectrum.Length: > 0 } scan ? scan : null;
    }

    private void Collect(List<AnnotationCalibrant> calibrants, ChromatogramPeakFeature feature, MSDecResult spectrum, RawSpectrum? rawScan) {
        if (feature.PeakCharacter.IsotopeWeightNumber > 0 || spectrum.Spectrum.IsEmptyOrNull()) {
            return;
        }

        var candidates = new List<Candidate>();
        foreach (var library in _libraries) {
            var parameter = Widen(library.Parameter, feature.PrecursorMz, SearchPpm);
            var query = new AnnotationQuery(feature, spectrum, Array.Empty<IsotopicPeak>(), feature.PeakCharacter, parameter, finder: null);
            foreach (var result in library.Annotator.FindCandidates(query)) {
                if (!result.IsSpectrumMatch) {
                    continue;
                }
                var reference = library.Annotator.Refer(result);
                if (reference is null) {
                    continue;
                }
                candidates.Add(new Candidate(library, reference, ScoreWithoutPrecursorMz(result, library.Omics, parameter.IsUseTimeForAnnotationScoring)));
            }
        }

        var precursor = Best(candidates, out var precursorTies);
        if (precursor is not null && precursorTies.All(tie => SamePrecursor(tie.Reference, precursor.Reference))) {
            var referenceMz = TheoreticalPrecursorMz(precursor.Reference, out var source);
            var observedMz = feature.PrecursorMz;
            if (!double.IsNaN(referenceMz) && Math.Abs(observedMz - referenceMz) / referenceMz * 1e6 <= SearchPpm) {
                calibrants.Add(new AnnotationCalibrant(
                    feature.MasterPeakID, feature.ChromXs.RT.Value, 1, observedMz, referenceMz, source, feature.PeakFeature.PeakHeightTop,
                    observedMz, isPrecursorIon: true, precursor.Reference.Name, precursor.Library.Id, precursor.Library.DataBaseSource, precursor.Score, feature.MS1RawSpectrumIdTop));
            }
        }

        var observed = spectrum.Spectrum.Where(peak => peak.Intensity > 0d).OrderBy(peak => peak.Mass).ToArray();
        var (isolationLower, isolationUpper) = PrecursorCalibrantCollector.IsolationWindow(rawScan?.Precursor);
        var computed = candidates.Where(candidate => candidate.Library.FragmentMzAreTheoreticalFor(candidate.Reference)).ToList();
        if (computed.Count > 0) {
            var fragments = Best(computed, out var fragmentTies);
            if (fragments is not null && fragmentTies.Count == 0) {
                var reference = fragments.Reference;
                foreach (var (referencePeak, observedPeak) in PairFragments(observed, reference.Spectrum, SearchPpm, rawScan?.Spectrum)) {
                    var window = referencePeak.Mass * SearchPpm * 1e-6;
                    calibrants.Add(new AnnotationCalibrant(
                        feature.MasterPeakID, feature.ChromXs.RT.Value, 2, observedPeak.Mass, referencePeak.Mass, AnnotationCalibrant.FromLibraryFragment, observedPeak.Intensity,
                        feature.PrecursorMz, Math.Abs(referencePeak.Mass - reference.PrecursorMz) <= window, reference.Name, fragments.Library.Id, fragments.Library.DataBaseSource, fragments.Score, spectrum.RawSpectrumID,
                        isolationLower, isolationUpper));
                }
            }
            return;
        }

        // No library with computed fragments matched, so every candidate is an acquired record: the product ions are
        // measured against the subformulas of the best of them, chosen before the gates whether or not it has a precursor
        // ion. When the gates refuse it, or it has none, only an accurate record of the same ion composition may stand in.
        var chosen = FirstOfTheBest(candidates, out var composition);
        if (chosen is null) {
            return;
        }
        if (!PassesTheGates(chosen)) {
            chosen = FirstOfTheBest(candidates.Where(candidate => Composition(candidate.Reference) is { } other && SameElements(other, composition!) && PassesTheGates(candidate)).ToList(), out _);
            if (chosen is null) {
                return;
            }
        }
        var record = Record(chosen.Reference)!;
        foreach (var (referencePeak, observedPeak) in PairFragments(observed, chosen.Reference.Spectrum, SearchPpm, rawScan?.Spectrum)) {
            if (!record.Subformulas.TryGetValue(referencePeak.Mass, out var theoretical)
                || MayHoldTheM1IsotopeOfALighterIon(observedPeak, observed, rawScan?.Spectrum)) {
                continue;
            }
            calibrants.Add(new AnnotationCalibrant(
                feature.MasterPeakID, feature.ChromXs.RT.Value, 2, observedPeak.Mass, theoretical, AnnotationCalibrant.FromFragmentFormula, observedPeak.Intensity,
                feature.PrecursorMz, Math.Abs(theoretical - record.Assigner.PrecursorIonMz) <= SamePrecursorPpm * 1e-6 * theoretical, chosen.Reference.Name, chosen.Library.Id, chosen.Library.DataBaseSource, chosen.Score, spectrum.RawSpectrumID,
                isolationLower, isolationUpper));
        }
    }

    // The best of the acquired candidates and its ion composition, which gives the subformulas: of the best and those
    // that tie with it, the first in library order. Null when there is none, when the best has no ion composition (no
    // usable formula, or no singly charged adduct), or when a candidate of another or an unknown composition ties with it.
    private Candidate? FirstOfTheBest(List<Candidate> acquired, out FragmentFormulaAssigner? composition) {
        composition = null;
        var best = Best(acquired, out var ties);
        if (best is null || Composition(best.Reference) is not { } elements) {
            return null;
        }
        if (ties.Any(tie => Composition(tie.Reference) is not { } other || !SameElements(other, elements))) {
            return null;
        }
        composition = elements;
        return acquired.First(candidate => ReferenceEquals(candidate, best) || ties.Contains(candidate));
    }

    // Whether an acquired candidate's record and its library pass the gates: the record has a precursor ion, its own
    // fragment m/z are accurate, and its library is not refused. The library is judged here the first time it is asked.
    private bool PassesTheGates(Candidate candidate) {
        return Record(candidate.Reference) is { IsAccurate: true }
            && !(_verdicts.TryGetValue(candidate.Library, out var verdict) && verdict.Value is { IsRefused: true });
    }

    // The subformulas of an acquired record whose precursor m/z agrees with its formula and adduct, and how near its
    // fragment m/z lie to them; null for any other record, and for one whose assessment fails, which then gives no
    // product ions and leaves the rest of its library to be judged without it.
    private AcquiredRecord? Record(MoleculeMsReference reference) {
        return _records.GetOrAdd(reference, AssessOrNone);
    }

    private static AcquiredRecord? AssessOrNone(MoleculeMsReference reference) {
        try {
            return AcquiredRecord.Assess(reference);
        }
        catch (Exception) {
            return null;
        }
    }

    // The elements and charge of a record's precursor ion as its formula and a singly charged adduct give them, whether
    // or not its own precursor m/z agrees with them; null when they give none, or cannot be read.
    private FragmentFormulaAssigner? Composition(MoleculeMsReference reference) {
        if (_records.TryGetValue(reference, out var record) && record is not null) {
            return record.Assigner;
        }
        return _compositions.GetOrAdd(reference, CompositionOrNone);
    }

    private static FragmentFormulaAssigner? CompositionOrNone(MoleculeMsReference reference) {
        try {
            return FragmentFormulaAssigner.FromReference(reference);
        }
        catch (Exception) {
            return null;
        }
    }

    // The library's verdict, from its share of the assessed records; null for a library without records or without
    // acquired spectra. It never throws: a library whose judging fails is not judged, and the failure is named.
    private AcquiredLibraryAccuracy? JudgeLibrary(CalibrationLibrary library) {
        if (!_samples.TryGetValue(library, out var lazy)) {
            return null;
        }
        var sample = lazy.Value;
        try {
            return sample switch
            {
                null => null,
                { Error: { } error } => AcquiredLibraryAccuracy.Failed(library.Id, library.DataBaseSource, sample.LibraryRecordCount, error),
                _ => Judge(library.Id, library.DataBaseSource, sample.LibraryRecordCount, sample.Records),
            };
        }
        catch (Exception ex) {
            return AcquiredLibraryAccuracy.Failed(library.Id, library.DataBaseSource, sample?.LibraryRecordCount ?? 0, ex);
        }
    }

    // An evenly spaced sample of the library's records whose fragment m/z may be acquired and whose formula and adduct
    // give a precursor ion, assessed; null for a library without acquired spectra. An exception is kept with the sample
    // rather than thrown, so that a library that cannot be judged leaves its records to the record gate.
    private LibrarySample? SampleLibrary(CalibrationLibrary library) {
        var references = library.References;
        if (references is null || !library.MayHoldAcquiredSpectra) {
            return null;
        }
        Interlocked.Increment(ref _assessments);
        var count = 0;
        try {
            count = references.Count;
            var offered = new List<MoleculeMsReference>();
            foreach (var index in EvenlySpaced(count, MaximumExaminedRecords)) {
                var reference = references[index];
                if (reference is not null && MayBeSampled(library, reference)) {
                    offered.Add(reference);
                }
            }
            if (offered.Count == 0 && library.FragmentMzAreTheoretical) {
                // An LBM of generated lipids only: nothing of it is measured against subformulas.
                return null;
            }
            // A record whose assessment fails has no Record and is left out of the sample.
            var sample = EvenlySpaced(offered.Count, MaximumSampledRecords).Select(index => Record(offered[index])).OfType<AcquiredRecord>().ToList();
            return new LibrarySample(count, sample, null);
        }
        catch (Exception ex) {
            return new LibrarySample(count, Array.Empty<AcquiredRecord>(), ex);
        }
    }

    // Whether a record may be sampled: its fragment m/z may be acquired and its formula and adduct give a precursor ion.
    // A record that cannot be read that far is not sampled, rather than stopping the library's judgement.
    private static bool MayBeSampled(CalibrationLibrary library, MoleculeMsReference reference) {
        try {
            return AcquiredRecord.PrecursorIon(reference) is not null && !library.FragmentMzAreTheoreticalFor(reference);
        }
        catch (Exception) {
            return false;
        }
    }

    /// <summary>
    /// The verdict on a library from its sampled records: their fragments' deviations from their subformulas pooled with
    /// each record weighing the same (<see cref="PoolByRecord"/>), and the median of their own precursor-ion peaks'
    /// deviations from their precursor ions' m/z.
    /// </summary>
    internal static AcquiredLibraryAccuracy Judge(string annotatorId, DataBaseSource dataBaseSource, int libraryRecordCount, IReadOnlyList<AcquiredRecord> sample) {
        var assigned = sample.Where(record => record.DeviationsPpm.Count > 0).ToList();
        var (median, robustSd) = PoolByRecord(assigned.Select(record => record.DeviationsPpm).ToList());
        var precursorPeaks = sample.Select(record => record.PrecursorPeakDeviationPpm).Where(deviation => !double.IsNaN(deviation)).ToList();
        return new AcquiredLibraryAccuracy(
            annotatorId, dataBaseSource, libraryRecordCount, sample.Count, assigned.Count, sample.Count(record => record.IsAccurate),
            assigned.Sum(record => record.DeviationsPpm.Count), median, robustSd, precursorPeaks.Count, Median(precursorPeaks));
    }

    /// <summary>
    /// The median of deviations pooled over records and the robust SD (1.4826 times their median absolute deviation about
    /// it), each record weighing one whatever its number of deviations, so that a record of hundreds of fragments does not
    /// outweigh hundreds of records; NaN when there is no deviation.
    /// </summary>
    internal static (double MedianPpm, double RobustSdPpm) PoolByRecord(IReadOnlyList<IReadOnlyList<double>> deviationsByRecord) {
        var weighted = deviationsByRecord
            .Where(deviations => deviations.Count > 0)
            .SelectMany(deviations => deviations.Select(deviation => (Value: deviation, Weight: 1d / deviations.Count)))
            .ToList();
        if (weighted.Count == 0) {
            return (double.NaN, double.NaN);
        }
        var median = WeightedMedian(weighted);
        var mad = WeightedMedian(weighted.Select(pair => (Math.Abs(pair.Value - median), pair.Weight)).ToList());
        return (median, MadToSd * mad);
    }

    // The value at which the weights below and above are equal: the mean of the two values about it when the halves meet
    // between them, as the median of an even number of equal weights is.
    private static double WeightedMedian(List<(double Value, double Weight)> values) {
        var sorted = values.OrderBy(pair => pair.Value).ToArray();
        var half = 0.5d * sorted.Sum(pair => pair.Weight);
        var cumulative = 0d;
        for (var i = 0; i < sorted.Length; i++) {
            cumulative += sorted[i].Weight;
            if (i + 1 < sorted.Length && Math.Abs(cumulative - half) <= 1e-9 * half) {
                return 0.5d * (sorted[i].Value + sorted[i + 1].Value);
            }
            if (cumulative > half) {
                return sorted[i].Value;
            }
        }
        return sorted[sorted.Length - 1].Value;
    }

    /// <summary>At most <paramref name="maximum"/> positions of 0 to <paramref name="count"/> - 1, evenly spaced from the first: all of them when there are no more.</summary>
    internal static IEnumerable<int> EvenlySpaced(int count, int maximum) {
        if (count <= maximum) {
            for (var i = 0; i < count; i++) {
                yield return i;
            }
            yield break;
        }
        for (var i = 0; i < maximum; i++) {
            yield return (int)((long)i * count / maximum);
        }
    }

    // Whether two precursor ions have the same elements and the same charge: an anion of a cation's elements lies two
    // electron masses from it, and so do its subformulas.
    private static bool SameElements(FragmentFormulaAssigner a, FragmentFormulaAssigner b) {
        return a.ChargeSign == b.ChargeSign
            && a.Ion.Count == b.Ion.Count && a.Ion.All(pair => b.Ion.TryGetValue(pair.Key, out var count) && count == pair.Value);
    }

    // Whether a library fragment lies one 13C above a more intense fragment of the same spectrum: its subformula would
    // be found for an ion that is not there. The fragments are given in order of m/z, with their m/z alone, so that those
    // one 13C below are found by bisection: some records of public libraries hold about 20,000 peaks.
    private static bool MayBeAnIsotopeOfAnotherFragment(SpectrumPeak peak, SpectrumPeak[] byMz, double[] mzs) {
        var lowest = peak.Mass - C13 - C13StepToleranceDa - 1e-9;
        var index = Array.BinarySearch(mzs, lowest);
        if (index < 0) {
            index = ~index;
        }
        while (index > 0 && mzs[index - 1] >= lowest) {
            index--;
        }
        for (var highest = peak.Mass - C13 + C13StepToleranceDa + 1e-9; index < mzs.Length && mzs[index] <= highest; index++) {
            var other = byMz[index];
            if (other.Intensity > peak.Intensity && Math.Abs(peak.Mass - other.Mass - C13) <= C13StepToleranceDa) {
                return true;
            }
        }
        return false;
    }

    private static double Median(IReadOnlyList<double> values) {
        if (values.Count == 0) {
            return double.NaN;
        }
        var sorted = values.OrderBy(value => value).ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : 0.5d * (sorted[middle - 1] + sorted[middle]);
    }

    // The product-ion calibrants read from one raw scan at one observed m/z, kept once: the one of the highest score
    // (the first of equal scores), at the place of the first.
    private static List<AnnotationCalibrant> KeepEachProductIonOnce(List<AnnotationCalibrant> calibrants) {
        var kept = new List<AnnotationCalibrant>(calibrants.Count);
        var positions = new Dictionary<(int ScanIndex, double ObservedMz), int>();
        foreach (var calibrant in calibrants) {
            if (calibrant.MsLevel != 2 || calibrant.ScanIndex < 0) {
                kept.Add(calibrant);
                continue;
            }
            var key = (calibrant.ScanIndex, calibrant.ObservedMz);
            if (positions.TryGetValue(key, out var position)) {
                if (calibrant.Score > kept[position].Score) {
                    kept[position] = calibrant;
                }
                continue;
            }
            positions[key] = kept.Count;
            kept.Add(calibrant);
        }
        return kept;
    }

    // The best candidate, and the others that tie with it.
    private static Candidate? Best(List<Candidate> candidates, out List<Candidate> ties) {
        ties = new List<Candidate>();
        if (candidates.Count == 0) {
            return null;
        }
        var best = candidates[0];
        foreach (var candidate in candidates.Skip(1)) {
            if (candidate.Score > best.Score) {
                best = candidate;
            }
        }
        foreach (var candidate in candidates) {
            if (!ReferenceEquals(candidate, best) && candidate.Score >= best.Score - TieTolerance && !ReferenceEquals(candidate.Reference, best.Reference)) {
                ties.Add(candidate);
            }
        }
        return best;
    }

    private static bool SamePrecursor(MoleculeMsReference a, MoleculeMsReference b) {
        var mzA = TheoreticalPrecursorMz(a, out _);
        var mzB = TheoreticalPrecursorMz(b, out _);
        return !double.IsNaN(mzA) && !double.IsNaN(mzB) && Math.Abs(mzA - mzB) / mzA * 1e6 <= SamePrecursorPpm;
    }

    /// <summary>
    /// The library's search settings with the MS1 window set to ±<paramref name="searchPpm"/> at the feature's m/z, and
    /// the MS2 tolerance widened to the same window at that m/z, which holds every fragment below it.
    /// </summary>
    /// <remarks>
    /// The annotators read the MS1 tolerance through <see cref="CompMs.Common.FormulaGenerator.Function.MolecularFormulaUtility.FixMassTolerance"/>,
    /// which keeps a tolerance in Da up to m/z 500 and scales it as ppm above, so the tolerance is the window in Da at
    /// the feature's m/z, or at m/z 500 above it.
    /// </remarks>
    internal static MsRefSearchParameterBase Widen(MsRefSearchParameterBase parameter, double precursorMz, double searchPpm) {
        return new MsRefSearchParameterBase(parameter)
        {
            Ms1Tolerance = (float)(searchPpm * 1e-6 * Math.Min(precursorMz, 500d)),
            Ms2Tolerance = (float)Math.Max(parameter.Ms2Tolerance, searchPpm * 1e-6 * precursorMz),
        };
    }

    /// <summary>
    /// MS-DIAL's total score (<see cref="MsReferenceScorer"/>, collision-induced dissociation) without its precursor m/z
    /// term: the spectrum terms, and the retention time term when the library scores it.
    /// </summary>
    internal static double ScoreWithoutPrecursorMz(MsScanMatchResult result, TargetOmics omics, bool useRetentionTime) {
        double dotProduct = 3d, reverseDotProduct = 2d, presence = 1d, rtFactor = 1d;
        if (omics == TargetOmics.Lipidomics) {
            dotProduct = 1d; reverseDotProduct = 2d; presence = 3d; rtFactor = 0.5d;
        }
        // The metabolomics weights for a one-peak reference are these halved, which leaves their ratio as it is.
        const double msmsFactor = 3d;
        var msms = (result.WeightedDotProduct * dotProduct + result.SimpleDotProduct * dotProduct + result.ReverseDotProduct * reverseDotProduct + result.MatchedPeaksPercentage * presence)
            / (2d * dotProduct + reverseDotProduct + presence);
        var scores = new List<double> { msms * msmsFactor };
        if (useRetentionTime && result.RtSimilarity >= 0) {
            scores.Add(result.RtSimilarity * rtFactor);
        }
        var score = scores.Average();
        return result.InChIKey.IsEmptyOrNull() ? score * 0.9d : score;
    }

    /// <summary>
    /// The record's precursor m/z as its formula and adduct give it, or the record's own precursor m/z when it has no
    /// usable formula or adduct; NaN when the two disagree by more than <see cref="FormulaConsistencyPpm"/>, or when the
    /// record has neither.
    /// </summary>
    internal static double TheoreticalPrecursorMz(MoleculeMsReference reference, out string source) {
        var library = reference.PrecursorMz;
        if (reference.Formula is { Mass: > 0d } formula && reference.AdductType is { FormatCheck: true, ChargeNumber: > 0, AdductIonXmer: > 0 } adduct) {
            var computed = adduct.ConvertToMz(formula.Mass);
            if (library > 0d && Math.Abs(computed - library) / computed * 1e6 > FormulaConsistencyPpm) {
                source = string.Empty;
                return double.NaN;
            }
            source = AnnotationCalibrant.FromFormula;
            return computed;
        }
        source = AnnotationCalibrant.FromLibraryPrecursor;
        return library > 0d ? library : double.NaN;
    }

    /// <summary>
    /// Each reference fragment with the most intense observed peak within ±<paramref name="searchPpm"/> of it; none for a
    /// fragment with no peak there, with another reference fragment within two windows of it, or whose peak has an ion
    /// at least as intense 2H to 2<sup>13</sup>C below it, whose M+2 isotope it may be or hold.
    /// </summary>
    /// <param name="observed">The observed peaks, in ascending m/z.</param>
    /// <param name="rawScan">
    /// The raw product-ion scan, in ascending m/z, in which the lighter ion and the peak are compared; the observed
    /// peaks when it is not given.
    /// </param>
    internal static List<(SpectrumPeak Reference, SpectrumPeak Observed)> PairFragments(IReadOnlyList<SpectrumPeak> observed, IReadOnlyList<SpectrumPeak> reference, double searchPpm, RawPeakElement[]? rawScan = null) {
        var pairs = new List<(SpectrumPeak, SpectrumPeak)>();
        if (reference is null || observed.Count == 0) {
            return pairs;
        }
        var fragments = reference.Where(peak => peak.Mass > 0d && peak.Intensity > 0d).OrderBy(peak => peak.Mass).ToArray();
        for (var j = 0; j < fragments.Length; j++) {
            var mz = fragments[j].Mass;
            var window = mz * searchPpm * 1e-6;
            if (j > 0 && mz - fragments[j - 1].Mass <= 2d * window || j + 1 < fragments.Length && fragments[j + 1].Mass - mz <= 2d * window) {
                continue;
            }
            var best = MostIntense(observed, mz - window, mz + window);
            if (best < 0) {
                continue;
            }
            var peak = observed[best];
            if (MayHoldTheM2IsotopeOfALighterIon(peak, observed, rawScan)) {
                continue;
            }
            pairs.Add((fragments[j], peak));
        }
        return pairs;
    }

    // Whether an ion 2H to 2 13C below the peak is at least as intense as the peak, in the raw scan when there is one.
    private static bool MayHoldTheM2IsotopeOfALighterIon(SpectrumPeak peak, IReadOnlyList<SpectrumPeak> observed, RawPeakElement[]? rawScan) {
        var lower = peak.Mass - TwoH - IsotopeParentToleranceDa;
        var upper = peak.Mass - TwoC13 + IsotopeParentToleranceDa;
        if (rawScan is { Length: > 0 }) {
            var parent = PrecursorCalibrantCollector.MostIntense(rawScan, lower, upper);
            if (parent < 0) {
                return false;
            }
            var self = PrecursorCalibrantCollector.MostIntense(rawScan, peak.Mass - IsotopeParentToleranceDa, peak.Mass + IsotopeParentToleranceDa);
            return self < 0 || rawScan[parent].Intensity >= rawScan[self].Intensity;
        }
        var lighter = MostIntense(observed, lower, upper);
        return lighter >= 0 && observed[lighter].Intensity >= peak.Intensity;
    }

    /// <summary>
    /// Whether an ion 1.0030 to 1.0083 Da below the peak, one <sup>13</sup>C or one hydrogen lighter, is at least half as
    /// intense as the peak, in the raw scan when there is one and among the observed peaks otherwise: its M+1 isotope, at
    /// most 0.0045 Da from the peak, would not be resolved from it and would pull its m/z.
    /// </summary>
    /// <param name="observed">The observed peaks, in ascending m/z.</param>
    /// <param name="rawScan">The raw product-ion scan, in ascending m/z, or null.</param>
    internal static bool MayHoldTheM1IsotopeOfALighterIon(SpectrumPeak peak, IReadOnlyList<SpectrumPeak> observed, RawPeakElement[]? rawScan) {
        var lower = peak.Mass - LighterIonUpperDa;
        var upper = peak.Mass - LighterIonLowerDa;
        if (rawScan is { Length: > 0 }) {
            var parent = PrecursorCalibrantCollector.MostIntense(rawScan, lower, upper);
            if (parent < 0) {
                return false;
            }
            var self = PrecursorCalibrantCollector.MostIntense(rawScan, peak.Mass - IsotopeParentToleranceDa, peak.Mass + IsotopeParentToleranceDa);
            return self < 0 || rawScan[parent].Intensity >= LighterIonRelativeIntensity * rawScan[self].Intensity;
        }
        var lighter = MostIntense(observed, lower, upper);
        return lighter >= 0 && observed[lighter].Intensity >= LighterIonRelativeIntensity * peak.Intensity;
    }

    // Index of the most intense peak with lower <= m/z <= upper in peaks sorted by m/z, or -1.
    private static int MostIntense(IReadOnlyList<SpectrumPeak> peaks, double lower, double upper) {
        int lo = 0, hi = peaks.Count;
        while (lo < hi) {
            var mid = (lo + hi) / 2;
            if (peaks[mid].Mass < lower) {
                lo = mid + 1;
            }
            else {
                hi = mid;
            }
        }
        var best = -1;
        for (var i = lo; i < peaks.Count && peaks[i].Mass <= upper; i++) {
            if (best < 0 || peaks[i].Intensity > peaks[best].Intensity) {
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// An acquired record whose precursor m/z agrees with its formula and adduct: the subformulas of its precursor ion
    /// that its fragments were assigned, and how near its own fragment m/z lie to them.
    /// </summary>
    internal sealed class AcquiredRecord
    {
        private AcquiredRecord(FragmentFormulaAssigner assigner, bool isWrittenToTwoDecimals, Dictionary<double, double> subformulas, double[] deviationsPpm, double precursorPeakDeviationPpm) {
            Assigner = assigner;
            IsWrittenToTwoDecimals = isWrittenToTwoDecimals;
            Subformulas = subformulas;
            DeviationsPpm = deviationsPpm;
            PrecursorPeakDeviationPpm = precursorPeakDeviationPpm;
            MedianAbsoluteDeviationPpm = Median(deviationsPpm.Select(Math.Abs).ToList());
            IsAccurate = !isWrittenToTwoDecimals && deviationsPpm.Length > 0 && MedianAbsoluteDeviationPpm <= RecordAccuracyPpm
                && (double.IsNaN(precursorPeakDeviationPpm) || Math.Abs(precursorPeakDeviationPpm) <= RecordPrecursorPeakPpm);
        }

        public FragmentFormulaAssigner Assigner { get; }

        /// <summary>
        /// Whether every fragment m/z of the record but its own precursor-ion peak (see
        /// <see cref="PrecursorPeakDeviationPpm"/>) sits on a 0.01 Da grid, or that peak does when it is the only fragment;
        /// its fragments are then not assigned.
        /// </summary>
        public bool IsWrittenToTwoDecimals { get; }

        /// <summary>Each library fragment m/z that one subformula explains, with that subformula's m/z.</summary>
        public IReadOnlyDictionary<double, double> Subformulas { get; }

        /// <summary>Each assigned fragment's library m/z less its subformula's, in ppm of the subformula's.</summary>
        public IReadOnlyList<double> DeviationsPpm { get; }

        /// <summary>
        /// The m/z of the record's own precursor-ion peak, its most intense fragment within
        /// <see cref="PrecursorPeakSearchPpm"/> of the precursor ion's m/z, less that m/z, in ppm of it; NaN when there is
        /// none, or when the record is written to two decimals.
        /// </summary>
        public double PrecursorPeakDeviationPpm { get; }

        /// <summary>The median of the absolute deviations, in ppm; NaN when no fragment was assigned.</summary>
        public double MedianAbsoluteDeviationPpm { get; }

        /// <summary>
        /// Whether the record's fragments may become calibrants: they are not written to two decimals, at least one is
        /// assigned a subformula, the median distance of the assigned ones from their subformulas is at most
        /// <see cref="RecordAccuracyPpm"/>, and the record's own precursor-ion peak, if it has one, lies within
        /// <see cref="RecordPrecursorPeakPpm"/> of the precursor ion's m/z.
        /// </summary>
        public bool IsAccurate { get; }

        /// <summary>
        /// The record's subformulas and their deviations, or null when the record has no precursor ion to take them from:
        /// no usable formula or adduct, a precursor m/z that contradicts them, or elements the adduct does not agree with.
        /// A fragment that may be the <sup>13</sup>C isotope of a more intense one is not assigned.
        /// </summary>
        public static AcquiredRecord? Assess(MoleculeMsReference reference) {
            var assigner = PrecursorIon(reference);
            if (assigner is null) {
                return null;
            }
            var fragments = (reference.Spectrum ?? new List<SpectrumPeak>()).Where(peak => peak.Mass > 0d && peak.Intensity > 0d).ToList();
            var subformulas = new Dictionary<double, double>();
            var deviations = new List<double>();
            var precursorPeakDeviation = double.NaN;
            var ionMz = assigner.PrecursorIonMz;
            var precursorPeak = fragments.Where(peak => Math.Abs(peak.Mass - ionMz) <= PrecursorPeakSearchPpm * 1e-6 * ionMz).OrderByDescending(peak => peak.Intensity).FirstOrDefault();
            // The grid is judged on the fragments other than the precursor-ion peak, which a library may write with the
            // precursor m/z's decimals while the rest have two; a record whose only fragment is that peak, on that peak.
            var others = fragments.Where(peak => !ReferenceEquals(peak, precursorPeak)).ToList();
            var judged = others.Count > 0 ? others : fragments;
            var coarse = judged.Count > 0 && judged.All(peak => IsOnHundredthGrid(peak.Mass));
            if (!coarse) {
                var byMz = fragments.OrderBy(peak => peak.Mass).ToArray();
                var mzs = byMz.Select(peak => peak.Mass).ToArray();
                foreach (var peak in fragments) {
                    if (subformulas.ContainsKey(peak.Mass)
                        || MayBeAnIsotopeOfAnotherFragment(peak, byMz, mzs)
                        || !assigner.TryAssign(peak.Mass, FragmentFormulaAssigner.DefaultTolerancePpm, out var theoretical)) {
                        continue;
                    }
                    subformulas[peak.Mass] = theoretical;
                    deviations.Add((peak.Mass - theoretical) / theoretical * 1e6);
                }
                if (precursorPeak is not null) {
                    precursorPeakDeviation = (precursorPeak.Mass - ionMz) / ionMz * 1e6;
                }
            }
            return new AcquiredRecord(assigner, coarse, subformulas, deviations.ToArray(), precursorPeakDeviation);
        }

        /// <summary>
        /// The elements of the record's precursor ion, or null when its formula and adduct give none, or a precursor m/z
        /// other than the record's own.
        /// </summary>
        public static FragmentFormulaAssigner? PrecursorIon(MoleculeMsReference reference) {
            TheoreticalPrecursorMz(reference, out var source);
            if (source != AnnotationCalibrant.FromFormula || !(reference.PrecursorMz > 0d)) {
                return null;
            }
            return FragmentFormulaAssigner.FromReference(reference);
        }

        // Whether an m/z has two decimals or fewer. MSP m/z are read in single precision, so the comparison is made there.
        private static bool IsOnHundredthGrid(double mz) => (float)Math.Round(mz, 2) == (float)mz;
    }

    // A library's records, assessed once for every library over the same records: their number, the sample, and the
    // exception that stopped the assessment, if any.
    private sealed class LibrarySample
    {
        public LibrarySample(int libraryRecordCount, IReadOnlyList<AcquiredRecord> records, Exception? error) {
            LibraryRecordCount = libraryRecordCount;
            Records = records;
            Error = error;
        }

        public int LibraryRecordCount { get; }
        public IReadOnlyList<AcquiredRecord> Records { get; }
        public Exception? Error { get; }
    }

    private sealed class Candidate
    {
        public Candidate(CalibrationLibrary library, MoleculeMsReference reference, double score) {
            Library = library;
            Reference = reference;
            Score = score;
        }

        public CalibrationLibrary Library { get; }
        public MoleculeMsReference Reference { get; }
        public double Score { get; }
    }
}
