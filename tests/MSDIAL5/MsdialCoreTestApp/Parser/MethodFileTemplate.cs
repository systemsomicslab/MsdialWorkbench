using CompMs.Common;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm.MassCalibration;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CompMs.App.MsdialConsole.Parser;

/// <summary>
/// The processing modes a method file can be written for, one per Console command.
/// </summary>
public enum MethodFileMode
{
    Gcms,
    Lcms,
    Dims,
    Imms,
    Lcimms,
}

/// <summary>
/// Writes a method file that the Console reads back without a single key reported as having no
/// effect.
/// </summary>
/// <remarks>
/// WHY THIS EXISTS. The only list of the keys a method file may contain is the set of case labels
/// in <see cref="ConfigParser"/>, and the only examples were files kept outside the repository. An
/// analyst started from somebody else's file, and the key report then told them which of its lines
/// had never worked. This hands them a file that works before they change anything.
///
/// THE VALUES ARE THE BUILT-IN DEFAULTS, taken from a freshly constructed parameter object for the
/// mode rather than typed here, so the template cannot claim a default the run does not use. Reading
/// the template back therefore changes nothing, and MethodFileTemplateTests hold it to that: a key
/// written here that the reader does not claim, or claims and assigns somewhere else, fails a test.
///
/// SOME VALUES ARE THE ONES A CONSOLE RUN USES RATHER THAN THE ONES THE GUI OBJECT HOLDS. mzTab-M
/// export defaults to True in the Console. The ion mode is the one
/// asked for, and the searched adducts are the proton adduct of that ion mode. The parameter starts
/// with no adducts, and PeakCharacterEstimator falls back to [M+H]+ or [M-H]- when it finds none, so
/// writing the fallback out states what the run would do and gives the analyst a line to extend.
///
/// ONE VALUE IS NOT THE BUILT-IN DEFAULT. The automatic RT correction starts with 12 anchors at most in
/// a new method file, as in a new project of the GUI. A file without the line keeps 6, so that the
/// method files written before run as they did; the template says so at the line.
///
/// NOT EVERY KEY THE READER ACCEPTS IS WRITTEN. Aliases, lab-internal switches and keys the mode's
/// processing does not use are left out, so that the template stays a list of settings worth
/// choosing.
/// So are the features that do not work from the Console yet - CorrDec, the
/// isotope text DB - and the target-detection compound list, which is read and then used by no
/// process. Each library path sits in the section of the annotation that uses it.
/// Choices are listed only as the reader accepts them: several arms take a subset of their enum and
/// silently keep the default for the rest, so offering the whole enum would invite exactly that.
/// </remarks>
public static class MethodFileTemplate
{
    public static string Create(MethodFileMode mode, IonMode ionMode = IonMode.Positive) {
        if (ionMode != IonMode.Positive && ionMode != IonMode.Negative) {
            // The method-file reader understands only these two, and would run anything else as Positive.
            throw new ArgumentOutOfRangeException(nameof(ionMode), ionMode, "A method file's ion mode is Positive or Negative.");
        }
        var w = new Writer();
        w.Header(mode);
        switch (mode) {
            case MethodFileMode.Gcms: WriteGcms(w, WithIonMode(new MsdialGcmsParameter(), ionMode)); break;
            case MethodFileMode.Lcms: WriteLcms(w, WithIonMode(new MsdialLcmsParameter(), ionMode)); break;
            case MethodFileMode.Dims: WriteDims(w, WithIonMode(new MsdialDimsParameter(), ionMode)); break;
            case MethodFileMode.Imms: WriteImms(w, WithIonMode(new MsdialImmsParameter(), ionMode)); break;
            case MethodFileMode.Lcimms: WriteLcimms(w, WithIonMode(new MsdialLcImMsParameter(), ionMode)); break;
            default: throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
        }
        w.Section("Result export");
        w.Comment("Written only when the run aligns. False suppresses the mzTab-M file.");
        w.Value("Export as mztabM format", "True");
        return w.ToString();
    }

    public static string CommandName(MethodFileMode mode) => mode.ToString().ToLowerInvariant();

    /// <summary>
    /// The adduct a run searches for when the method file names none.
    /// </summary>
    /// <remarks>
    /// Mirrors the fallback in PeakCharacterEstimator.SearchedAdductInitialize.
    /// </remarks>
    public static string DefaultAdduct(IonMode ionMode) => ionMode == IonMode.Positive ? "[M+H]+" : "[M-H]-";

    private static T WithIonMode<T>(T parameter, IonMode ionMode) where T : ParameterBase {
        parameter.IonMode = ionMode;
        return parameter;
    }

    private static void WriteGcms(Writer w, MsdialGcmsParameter p) {
        w.Section("Data type");
        DataType(w, p, ms2: false);
        w.Section("Data collection");
        w.Choice("Accuracy type", p.AccuracyType.ToString(), "IsNominal", "IsAccurate");
        w.Comment("IsNominal fixes Mass slice width and MS1 tolerance for centroid at 0.5 regardless of the values below.");
        RetentionRange(w, p);
        w.Value("MS1 mass range begin", F(p.MassRangeBegin));
        w.Value("MS1 mass range end", F(p.MassRangeEnd));
        w.Value("MS1 tolerance for centroid", F(p.CentroidMs1Tolerance));
        Threads(w, p);
        w.Section("Peak detection");
        PeakDetection(w, p);
        ExcludedMasses(w, gcms: true);
        w.Section("Deconvolution");
        w.Value("Sigma window value", F(p.SigmaWindowValue));
        w.Value("Amplitude cut off", F(p.ChromDecBaseParam.AmplitudeCutoff));
        w.Section("Retention index");
        w.Blank("RI dictionary file path", "Tab-separated carbon number and retention time, used when Retention type is RI.");
        w.Choice("Retention type", p.RetentionType.ToString(), "RT", "RI");
        w.Choice("RI compound type", p.RiCompoundType.ToString(), "Alkanes", "Fames");
        w.Section("MSP-based annotation");
        w.Blank("MSP file path", "EI spectral library (.msp). Leave blank to skip MSP-based annotation.");
        w.Value("RT tolerance for MSP-based annotation", F(p.MspSearchParam.RtTolerance));
        w.Comment("On the Kovats scale (Alkanes) 20 is a fifth of a carbon; on the Fiehn scale (Fames) a comparable window is about 20000.");
        w.Value("RI tolerance for MSP-based annotation", F(p.MspSearchParam.RiTolerance));
        w.Value("Mass range begin for MSP-based annotation", F(p.MspSearchParam.MassRangeBegin));
        w.Value("Mass range end for MSP-based annotation", F(p.MspSearchParam.MassRangeEnd));
        w.Value("MS1 tolerance for MSP-based annotation", F(p.MspSearchParam.Ms1Tolerance));
        w.Comment("Percent of the base peak (0.1 means 0.1%), as in the GUI.");
        w.Value("Relative amplitude cutoff for MSP-based annotation", Percent(p.MspSearchParam.RelativeAmpCutoff));
        w.Value("Absolute amplitude cutoff for MSP-based annotation", F(p.MspSearchParam.AbsoluteAmpCutoff));
        SpectrumScores(w, p.MspSearchParam, "MSP");
        w.Value("Total score cutoff for MSP-based annotation", F(p.MspSearchParam.TotalScoreCutoff));
        w.Value("Use retention information for MSP-based annotation scoring", B(p.MspSearchParam.IsUseTimeForAnnotationScoring));
        w.Value("Use retention information for MSP-based annotation filtering", B(p.MspSearchParam.IsUseTimeForAnnotationFiltering));
        w.Value("Only report top hit for MSP-based annotation", B(p.OnlyReportTopHitInMspSearch));
        w.Value("Execute annotation process only for alignment file", B(p.IsIdentificationOnlyPerformedForAlignmentFile));
        w.Section("Text-based annotation");
        w.Blank("Text DB file path", "Tab-separated compound list matched by m/z and retention. Leave blank to skip Text-based annotation.");
        w.Value("RT tolerance for Text-based annotation", F(p.TextDbSearchParam.RtTolerance));
        w.Value("RI tolerance for Text-based annotation", F(p.TextDbSearchParam.RiTolerance));
        w.Value("Accurate MS1 tolerance for Text-based annotation", F(p.TextDbSearchParam.Ms1Tolerance));
        w.Value("Total score cutoff for Text-based annotation", F(p.TextDbSearchParam.TotalScoreCutoff));
        w.Value("Use retention information for Text-based annotation scoring", B(p.TextDbSearchParam.IsUseTimeForAnnotationScoring));
        w.Value("Use retention information for Text-based annotation filtering", B(p.TextDbSearchParam.IsUseTimeForAnnotationFiltering));
        w.Section("Alignment");
        w.Choice("Alignment index type", p.AlignmentIndexType.ToString(), "RT", "RI");
        w.Value("Alignment reference file ID", I(p.AlignmentReferenceFileID));
        w.Value("Retention time tolerance for alignment", F(p.RetentionTimeAlignmentTolerance));
        w.Value("Retention index tolerance for alignment", F(p.RetentionIndexAlignmentTolerance));
        w.Value("Retention time factor for alignment", F(p.RetentionTimeAlignmentFactor));
        w.Comment("GC-MS alignment reads its EI similarity threshold and weight from these two keys, not from the MS1 or the");
        w.Comment("'Spectrum similarity' alignment keys that parameter files written by MS-DIAL 5 releases carry.");
        w.Value("EI similarity tolerance for GC-MS alignment", F(p.SpectrumSimilarityAlignmentTolerance));
        w.Value("EI similarity factor for GC-MS alignment", F(p.SpectrumSimilarityAlignmentFactor));
        w.Comment("The least cosine of two EI spectra, asked in addition to the EI similarity above; 0 asks nothing.");
        w.Value("EI cosine tolerance for GC-MS alignment", F(p.EiCosineAlignmentTolerance));
        w.Value("Force insert peaks in gap filling", B(p.IsForceInsertForGapFilling));
        RefMatchedPeaksOnly(w, p);
        w.Value("Replace quant mass by user defined value", B(p.IsReplaceQuantmassByUserDefinedValue));
        w.Value("Is quant mass based on base peak mz", B(p.IsRepresentativeQuantMassBasedOnBasePeakMz));
        w.Comment("Joins the two spots of a compound that retention drift split: their EI spectra match, no file has a peak in both,");
        w.Comment("and their centres are within the window, in multiples of the retention time or retention index tolerance above.");
        w.Value("Join spots split by retention drift", B(p.JoinSpotsSplitByRetentionDrift));
        w.Value("Split spot join window", F(p.SplitSpotJoinWindow));
        Filtering(w, p);
    }

    private static void WriteLcms(Writer w, MsdialLcmsParameter p) {
        w.Section("Data type");
        DataType(w, p, ms2: true);
        TargetAndAcquisition(w, p, collisionType: true);
        w.Section("Data collection");
        RetentionRange(w, p);
        MassRanges(w, p);
        Threads(w, p);
        w.Comment("0 shares Number of threads among the files processed at once, at least 2 per file. A positive value gives");
        w.Comment("each file that many threads and processes Number of threads / Threads per file files at once. Results do not change.");
        w.Value(MsdialLcmsParameter.ThreadsPerFileKey, I(p.ProcessBaseParam.ThreadsPerFile));
        w.Section("Peak detection");
        PeakDetection(w, p);
        ExcludedMasses(w, gcms: false);
        w.Value("Max charge number", I(p.MaxChargeNumber));
        Adducts(w, p);
        w.Section("Deconvolution");
        LiquidDeconvolution(w, p);
        // Read into the parameter but consulted by no process yet (2026-09); kept so the setting
        // has its place in the template when it is made to work.
        w.Value("Target CE", D(p.TargetCE));
        MsmsEntropyCleanup(w, p.ChromDecBaseParam);
        LiquidAnnotation(w, p, retention: true, mobility: false, annotatorTables: true, generatedLipid: true);
        MassRecalibration(w, p.MassRecalibrationParam);
        w.Section("Alignment");
        LiquidAlignment(w, p, retention: true);
        RefMatchedPeaksOnly(w, p);
        DividedRows(w, p);
        LadderNoiseRows(w, p);
        Filtering(w, p);
        IsotopeTracking(w, p.IsotopeTrackingBaseParam);
        w.Section("Retention time correction");
        w.Blank("Compounds library file path for RT correction", "Reference compounds whose retention times anchor the correction.");
        w.Blank("RT correction peak selection file path", "Reviewed anchor-peak selection (TSV), the file rtcorrection takes as --selection.");
        w.Value("Execute RT correction", B(p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExcuteRtCorrection));
        w.Value("RT correction with smoothing for RT diff", B(p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.doSmoothing));
        w.Value("User setting intercept", D(p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.UserSettingIntercept));
        w.Choice("RT diff calc method", p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.RtDiffCalcMethod.ToString(), "SampleMinusSampleAverage", "SampleMinusReference");
        w.Choice("Interpolation method", p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.InterpolationMethod.ToString(), "Linear");
        w.Choice("Extrapolation method (begin)", p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExtrapolationMethodBegin.ToString(), "UserSetting", "FirstPoint", "LinearExtrapolation");
        w.Choice("Extrapolation method (end)", p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExtrapolationMethodEnd.ToString(), "LastPoint", "LinearExtrapolation");
        w.Choice("RT correction peak selection mode", p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.PeakSelectionMode.ToString(), Enum.GetNames(typeof(RetentionTimeCorrectionPeakSelectionMode)));
        w.Comment("Between 0 and 1.");
        w.Value("RT correction peak selection RT weight", D(p.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.PeakSelectionRtWeight));
        w.Section("Automatic retention time correction for alignment");
        w.Comment("Learned from the detected peaks and used by the alignment only. Not together with Execute RT correction.");
        w.Value("Execute automatic RT correction for alignment", B(p.AlignmentBaseParam.AutomaticRtCorrection.Execute));
        w.Comment("Automatic anchors, spread over the run, are chosen until there are this many; anchors you name count and are always used.");
        w.Comment("12 is the value of a new method file; a file without this line uses 6.");
        w.Value("Automatic RT correction maximum anchors", I(AutomaticAlignmentRetentionTimeCorrectionParameter.MaximumAnchorCountOfNewProject));
        LipidRtCheck(w, p.LipidRtCheckParam);
        w.Section("Console output");
        w.Value("Alignment light mode", "False");
        w.Value("Detailed alignment provenance", "False");
        w.Value("Export annotation candidates", "False");
    }

    private static void WriteDims(Writer w, MsdialDimsParameter p) {
        w.Section("Data type");
        DataType(w, p, ms2: true);
        TargetAndAcquisition(w, p, collisionType: true);
        w.Section("Data collection");
        MassRanges(w, p);
        Threads(w, p);
        w.Section("Peak detection");
        PeakDetection(w, p);
        w.Value("Max charge number", I(p.MaxChargeNumber));
        Adducts(w, p);
        w.Section("Deconvolution");
        // DIMS MS2 deconvolution does not read KeepOriginalPrecursorIsotopes.
        LiquidDeconvolution(w, p, keepOriginalPrecursorIsotopes: false);
        LiquidAnnotation(w, p, retention: false, mobility: false, generatedLipid: true);
        w.Section("Alignment");
        LiquidAlignment(w, p, retention: false);
        Filtering(w, p);
    }

    private static void WriteImms(Writer w, MsdialImmsParameter p) {
        w.Section("Data type");
        DataType(w, p, ms2: true);
        TargetAndAcquisition(w, p);
        w.Section("Data collection");
        MassRanges(w, p);
        Threads(w, p);
        w.Section("Ion mobility");
        IonMobility(w, p.IonMobilityType, p.DriftTimeBegin, p.DriftTimeEnd, p.DriftTimeAlignmentTolerance, p.DriftTimeAlignmentFactor);
        w.Section("Peak detection");
        PeakDetection(w, p);
        ExcludedMasses(w, gcms: false);
        w.Value("Max charge number", I(p.MaxChargeNumber));
        Adducts(w, p);
        w.Section("Deconvolution");
        LiquidDeconvolution(w, p);
        LiquidAnnotation(w, p, retention: false, mobility: true);
        w.Section("Alignment");
        LiquidAlignment(w, p, retention: false);
        Filtering(w, p);
    }

    private static void WriteLcimms(Writer w, MsdialLcImMsParameter p) {
        w.Section("Data type");
        DataType(w, p, ms2: true);
        TargetAndAcquisition(w, p);
        w.Section("Data collection");
        RetentionRange(w, p);
        MassRanges(w, p);
        Threads(w, p);
        w.Section("Ion mobility");
        IonMobility(w, p.IonMobilityType, p.DriftTimeBegin, p.DriftTimeEnd, p.DriftTimeAlignmentTolerance, p.DriftTimeAlignmentFactor);
        w.Value("Accumulated RT range", F(p.AccumulatedRtRange));
        w.Value("Accumulate MS2 spectra", B(p.IsAccumulateMS2Spectra));
        w.Section("Peak detection");
        PeakDetection(w, p);
        ExcludedMasses(w, gcms: false);
        w.Value("Max charge number", I(p.MaxChargeNumber));
        Adducts(w, p);
        w.Section("Deconvolution");
        LiquidDeconvolution(w, p);
        LiquidAnnotation(w, p, retention: true, mobility: true);
        w.Section("Alignment");
        LiquidAlignment(w, p, retention: true);
        Filtering(w, p);
    }

    private static void DataType(Writer w, ParameterBase p, bool ms2) {
        w.Choice("MS1 data type", p.MSDataType.ToString(), "Centroid", "Profile");
        if (ms2) {
            w.Choice("MS2 data type", p.MS2DataType.ToString(), "Centroid", "Profile");
        }
        w.Choice("Ion mode", p.IonMode.ToString(), "Positive", "Negative");
    }

    private static void TargetAndAcquisition(Writer w, ParameterBase p, bool collisionType = false) {
        w.Choice("Target omics", p.TargetOmics.ToString(), "Metabolomics", "Lipidomics");
        // Not a method setting: each raw file's acquisition type is given where the files are
        // listed (ConfigParser.IsAcquisitionTypeKey), so the template no longer writes the key.
        w.Comment("Acquisition type is not set here: give DDA, SWATH or AIF in the acquisition_type column of the analysis-files CSV, or with --acquisitiontype for a raw-data folder.");
        if (collisionType) {
            // Only the modes that build the generated lipid library write it: elsewhere the key is
            // read but changes nothing a run does. EAD is the reader's name for EIEIO.
            // Left blank: a fresh parameter holds HCD for the run but CID for its lipid queries, and
            // the key sets both, so no value written here reads back as the built-in default.
            w.Comment("EAD, OAD and EID with Target omics: Lipidomics add the generated lipid library (see its section).");
            w.Blank("Collision type", "CID | EAD | OAD | EID. Blank keeps the built-in default.");
        }
    }

    private static void RetentionRange(Writer w, ParameterBase p) {
        w.Value("Retention time begin", F(p.RetentionTimeBegin));
        w.Value("Retention time end", F(p.RetentionTimeEnd));
    }

    private static void MassRanges(Writer w, ParameterBase p) {
        w.Value("MS1 mass range begin", F(p.MassRangeBegin));
        w.Value("MS1 mass range end", F(p.MassRangeEnd));
        w.Value("MS2 mass range begin", F(p.Ms2MassRangeBegin));
        w.Value("MS2 mass range end", F(p.Ms2MassRangeEnd));
        w.Value("MS1 tolerance for centroid", F(p.CentroidMs1Tolerance));
        w.Value("MS2 tolerance for centroid", F(p.CentroidMs2Tolerance));
    }

    private static void Threads(Writer w, ParameterBase p) {
        w.Value("Number of threads", I(p.NumThreads));
    }

    private static void PeakDetection(Writer w, ParameterBase p) {
        w.Choice("Smoothing method", p.SmoothingMethod.ToString(), Enum.GetNames(typeof(SmoothingMethod)));
        w.Value("Smoothing level", I(p.SmoothingLevel));
        w.Value("Minimum peak width", D(p.MinimumDatapoints));
        w.Value("Minimum peak height", D(p.MinimumAmplitude));
        if (p is MsdialLcmsParameter and not MsdialLcImMsParameter) {
            w.Comment("LC-MS: remove small spike peaks on the unresolved tail of a larger peak. Off keeps every detected peak. May remove weak coeluting peaks.");
            w.Value("Remove tailing peak artifacts", B(p.RemoveTailingPeakArtifacts));
            w.Comment("Preset of the limits below: Conservative, Balanced or Strong. Ignored when the cleanup is off.");
            w.Value("Tailing peak cleanup strength", p.TailingPeakCleanupStrength.ToString());
            w.Comment("The limits, all of which a removed peak meets. Blank uses the preset's number, given as Conservative / Balanced / Strong; a number here wins over it.");
            w.Blank("Tailing peak maximum height", "% of the larger peak's height: 20 / 30 / 50");
            w.Blank("Tailing peak maximum prominence", "rise above the valley, % of the spike's own height: 20 / 40 / 60");
            w.Blank("Tailing peak maximum width", "at half of its rise, % of the larger peak's half-height width: 50 / 100 / 150");
            w.Blank("Tailing peak maximum distance", "from the larger peak's top, in its half-height widths: 6 / 8 / 10");
            w.Blank("Tailing peak minimum decline", "fall of the tail before the spike, % of the spike's height: 10 / 8 / 4");
            w.Blank("Tailing peak minimum raw support", "a spike whose raw signal stands out by this many times the noise is kept: 3 / 3 / 3");
            var ladder = p.PeakPickBaseParam.GetLadderNoiseCleanupOptions();
            w.Comment("LC-MS: remove ladder noise, small peaks repeated at one m/z by the fluctuation of a persistent ion. Off keeps every detected peak.");
            w.Comment("This is the first of two steps and does not switch on the second one: see Remove ladder noise at alignment.");
            w.Value("Remove ladder noise", B(p.PeakPickBaseParam.RemoveLadderNoise));
            w.Comment("A peak rises above the higher of its valleys by its prominence. The reference ripple is the Nth most prominent of the");
            w.Comment("other shallow maxima in the window, N being the minimum number of ripples. With fewer ripples every peak stays.");
            w.Comment("A shallow peak less prominent than this many times the reference ripple is removed (1 to 10)");
            w.Value("Ladder noise minimum ratio to ripples", D(ladder.MinRippleRatio));
            w.Comment("A peak at least this prominent, in % of its height, always stays, except in a regular ladder (5 to 80)");
            w.Value("Ladder noise maximum prominence", D(ladder.MaxProminencePercent));
            w.Comment("Window in MS1 scans on each side of the peak (30 to 1000)");
            w.Value("Ladder noise ripple window", I(ladder.RippleWindow));
            w.Comment("Minimum number of ripples in the window (3 to 20)");
            w.Value("Ladder noise minimum ripples", I(ladder.MinRipples));
            w.Comment("Also remove deeper peaks that belong to a long run of equally spaced peaks (a pulsation of the pump or the spray)");
            w.Value("Remove regular ladders", B(ladder.RemoveRegularLadders));
            w.Comment("Minimum number of peaks in the run (6 to 50)");
            w.Value("Regular ladder minimum peaks", I(ladder.MinRegularPeaks));
            w.Comment("Largest standard deviation of their distances, in % of the mean distance (1 to 30)");
            w.Value("Regular ladder maximum spacing variation", D(ladder.MaxSpacingVariationPercent));
        }
        w.Value("Average peak width", F(p.AveragePeakWidth));
        w.Value("Mass slice width", F(p.MassSliceWidth));
    }

    /// <summary>
    /// The exclusion mass list, blank: the built-in list is empty. DIMS processing does not read it,
    /// so its template leaves it out.
    /// </summary>
    private static void ExcludedMasses(Writer w, bool gcms) {
        w.Comment("Peaks whose m/z lies within the tolerance of one of these masses are removed, as the GUI's exclusion mass list does.");
        if (gcms) {
            w.Comment("In GC-MS those ions are also left out of every deconvoluted spectrum.");
        }
        w.Comment("Every entry is an m/z and then its tolerance in Da, 0.0001 or more: 149 207 removes every peak within 207 of m/z 149.");
        w.Blank("Exclude mass list", "m/z and tolerance pairs separated by semicolons, e.g. 149:0.5; 207:0.5; 281:0.5. Leave blank to keep every peak.");
    }

    private static void Adducts(Writer w, ParameterBase p) {
        w.Comment(p.IonMode == IonMode.Positive
            ? "Comma-separated and of the same polarity as Ion mode, e.g. [M+H]+,[M+Na]+,[M+NH4]+"
            : "Comma-separated and of the same polarity as Ion mode, e.g. [M-H]-,[M+Cl]-,[M+HCOO]-");
        w.Value("Searched adduct ions", DefaultAdduct(p.IonMode));
    }

    private static void LiquidDeconvolution(Writer w, ParameterBase p, bool keepOriginalPrecursorIsotopes = true) {
        w.Value("Sigma window value", F(p.SigmaWindowValue));
        w.Value("Amplitude cut off", F(p.ChromDecBaseParam.AmplitudeCutoff));
        w.Value("Keep isotope range", F(p.KeptIsotopeRange));
        w.Value("Exclude after precursor", B(p.RemoveAfterPrecursor));
        if (keepOriginalPrecursorIsotopes) {
            w.Value("Keep original precursor isotopes", B(p.KeepOriginalPrecursorIsotopes));
        }
    }

    private static void LiquidAnnotation(Writer w, ParameterBase p, bool retention, bool mobility, bool annotatorTables = false, bool generatedLipid = false) {
        w.Section("MSP-based annotation");
        w.Blank("MSP file path", "MS/MS spectral library (.msp). Leave blank to skip MSP-based annotation.");
        if (annotatorTables) {
            w.Blank("MSP annotator settings file path", "Tab-separated table of MSP libraries, each with its own search settings and priority. When it has usable rows, they replace MSP file path, and the settings below fill any column the table leaves out.");
        }
        SearchWindow(w, p.MspSearchParam, "MSP", retention, mobility);
        w.Value("Mass range begin for MSP-based annotation", F(p.MspSearchParam.MassRangeBegin));
        w.Value("Mass range end for MSP-based annotation", F(p.MspSearchParam.MassRangeEnd));
        w.Comment("Percent of the base peak (0.1 means 0.1%), as in the GUI.");
        w.Value("Relative amplitude cutoff for MSP-based annotation", Percent(p.MspSearchParam.RelativeAmpCutoff));
        w.Value("Absolute amplitude cutoff for MSP-based annotation", F(p.MspSearchParam.AbsoluteAmpCutoff));
        SpectrumScores(w, p.MspSearchParam, "MSP");
        w.Value("Total score cutoff for MSP-based annotation", F(p.MspSearchParam.TotalScoreCutoff));
        SearchSwitches(w, p.MspSearchParam, "MSP", retention, mobility);
        w.Value("Only report top hit for MSP-based annotation", B(p.OnlyReportTopHitInMspSearch));

        w.Section("LBM-based annotation (Target omics: Lipidomics)");
        w.Blank("LBM file path", "Lipid library (.lbm). Leave blank to skip LBM-based annotation.");
        if (annotatorTables) {
            w.Comment("Breaks a tie between an LBM match and an MSP match of equal evidence: the larger priority is reported.");
            w.Value("LBM annotator priority", "1");
        }
        SearchWindow(w, p.LbmSearchParam, "LBM", retention, mobility);
        w.Value("Mass range begin for LBM-based annotation", F(p.LbmSearchParam.MassRangeBegin));
        w.Value("Mass range end for LBM-based annotation", F(p.LbmSearchParam.MassRangeEnd));
        w.Comment("Percent of the base peak (0.1 means 0.1%), as in the GUI.");
        w.Value("Relative amplitude cutoff for LBM-based annotation", Percent(p.LbmSearchParam.RelativeAmpCutoff));
        w.Value("Absolute amplitude cutoff for LBM-based annotation", F(p.LbmSearchParam.AbsoluteAmpCutoff));
        if (generatedLipid) {
            // ConfigParser.ApplyGeneratedLipidLbmDefaults lowers only the cut-offs a file leaves
            // unset, and this template sets them all: without this line an EAD run started from the
            // template keeps the CID cut-offs and passes far fewer peaks to the generated library
            // than the GUI does.
            w.Comment("With Collision type EAD, OAD or EID, leave the next five cut-offs blank to get the GUI's values for those modes (0.05, 0.05, 0.05, 0 and 1); the values written here are for CID.");
        }
        w.Value("Square root of weighted dot product cutoff for LBM-based annotation", F(p.LbmSearchParam.WeightedDotProductCutOff));
        w.Value("Square root of simple dot product cutoff for LBM-based annotation", F(p.LbmSearchParam.SimpleDotProductCutOff));
        w.Value("Square root of reverse dot product cutoff for LBM-based annotation", F(p.LbmSearchParam.ReverseDotProductCutOff));
        w.Value("Matched peaks percentage cutoff for LBM-based annotation", F(p.LbmSearchParam.MatchedPeaksPercentageCutOff));
        w.Value("Minimum spectrum match for LBM-based annotation", F(p.LbmSearchParam.MinimumSpectrumMatch));
        w.Value("Total score cutoff for LBM-based annotation", F(p.LbmSearchParam.TotalScoreCutoff));
        SearchSwitches(w, p.LbmSearchParam, "LBM", retention, mobility);
        w.Choice("Solvent type", p.LipidQueryContainer.SolventType.ToString(), "CH3COONH4", "HCOONH4", "NH4HCO3");

        if (generatedLipid) {
            GeneratedLipidAnnotation(w, GeneratedLipidAnnotatorSetting.CreateDefaultSearchParameter(), retention);
        }

        w.Section("Text-based annotation");
        w.Blank("Text DB file path", "Tab-separated compound list matched by m/z. Leave blank to skip Text-based annotation.");
        if (annotatorTables) {
            w.Blank("Text annotator settings file path", "Tab-separated table of text libraries, each with its own search settings and priority. When it has usable rows, they replace Text DB file path, and the settings below fill any column the table leaves out.");
        }
        if (retention) {
            w.Value("RT tolerance for Text-based annotation", F(p.TextDbSearchParam.RtTolerance));
        }
        if (mobility) {
            w.Value("CCS tolerance for Text-based annotation", F(p.TextDbSearchParam.CcsTolerance));
        }
        w.Value("Accurate MS1 tolerance for Text-based annotation", F(p.TextDbSearchParam.Ms1Tolerance));
        w.Value("Total score cutoff for Text-based annotation", F(p.TextDbSearchParam.TotalScoreCutoff));
        if (retention) {
            w.Value("Use retention information for Text-based annotation scoring", B(p.TextDbSearchParam.IsUseTimeForAnnotationScoring));
            w.Value("Use retention information for Text-based annotation filtering", B(p.TextDbSearchParam.IsUseTimeForAnnotationFiltering));
        }
        if (mobility) {
            w.Value("Use CCS for Text-based annotation scoring", B(p.TextDbSearchParam.IsUseCcsForAnnotationScoring));
            w.Value("Use CCS for Text-based annotation filtering", B(p.TextDbSearchParam.IsUseCcsForAnnotationFiltering));
        }
    }

    internal static string GeneratedLipidAnnotation(MsRefSearchParameterBase search) {
        var w = new Writer();
        GeneratedLipidAnnotation(w, search, retention: true);
        return w.ToString();
    }

    private static void GeneratedLipidAnnotation(Writer w, MsRefSearchParameterBase s, bool retention) {
        w.Section("Generated lipid library (Target omics: Lipidomics, Collision type: EAD, OAD or EID)");
        w.Comment("Spectra generated for each lipid the LBM or MSP library matches, which resolve chain, sn-position and double-bond positions.");
        w.Blank("Use generated lipid library", "True | False. Blank follows Target omics and Collision type, as the GUI does.");
        w.Blank("Generated lipid annotator priority", "Blank ranks it above every other annotator, as the GUI does.");
        if (retention) {
            w.Value("RT tolerance for generated lipid annotation", F(s.RtTolerance));
        }
        w.Value("MS1 tolerance for generated lipid annotation", F(s.Ms1Tolerance));
        w.Value("MS2 tolerance for generated lipid annotation", F(s.Ms2Tolerance));
        w.Value("Mass range begin for generated lipid annotation", F(s.MassRangeBegin));
        w.Value("Mass range end for generated lipid annotation", F(s.MassRangeEnd));
        w.Value("Relative amplitude cutoff for generated lipid annotation", Percent(s.RelativeAmpCutoff));
        w.Value("Absolute amplitude cutoff for generated lipid annotation", F(s.AbsoluteAmpCutoff));
        w.Value("Square root of weighted dot product cutoff for generated lipid annotation", F(s.WeightedDotProductCutOff));
        w.Value("Square root of simple dot product cutoff for generated lipid annotation", F(s.SimpleDotProductCutOff));
        w.Value("Square root of reverse dot product cutoff for generated lipid annotation", F(s.ReverseDotProductCutOff));
        w.Value("Matched peaks percentage cutoff for generated lipid annotation", F(s.MatchedPeaksPercentageCutOff));
        w.Value("Minimum spectrum match for generated lipid annotation", F(s.MinimumSpectrumMatch));
        w.Value("Total score cutoff for generated lipid annotation", F(s.TotalScoreCutoff));
        if (retention) {
            w.Value("Use retention information for generated lipid annotation scoring", B(s.IsUseTimeForAnnotationScoring));
            w.Value("Use retention information for generated lipid annotation filtering", B(s.IsUseTimeForAnnotationFiltering));
        }
    }

    private static void SearchWindow(Writer w, MsRefSearchParameterBase s, string kind, bool retention, bool mobility) {
        if (retention) {
            w.Value($"RT tolerance for {kind}-based annotation", F(s.RtTolerance));
        }
        if (mobility) {
            w.Value($"CCS tolerance for {kind}-based annotation", F(s.CcsTolerance));
        }
        w.Value($"MS1 tolerance for {kind}-based annotation", F(s.Ms1Tolerance));
        w.Value($"MS2 tolerance for {kind}-based annotation", F(s.Ms2Tolerance));
    }

    private static void SpectrumScores(Writer w, MsRefSearchParameterBase s, string kind) {
        w.Value($"Square root of weighted dot product cutoff for {kind}-based annotation", F(s.WeightedDotProductCutOff));
        w.Value($"Square root of simple dot product cutoff for {kind}-based annotation", F(s.SimpleDotProductCutOff));
        w.Value($"Square root of reverse dot product cutoff for {kind}-based annotation", F(s.ReverseDotProductCutOff));
        w.Value($"Matched peaks percentage cutoff for {kind}-based annotation", F(s.MatchedPeaksPercentageCutOff));
        w.Value($"Minimum spectrum match for {kind}-based annotation", F(s.MinimumSpectrumMatch));
    }

    private static void SearchSwitches(Writer w, MsRefSearchParameterBase s, string kind, bool retention, bool mobility) {
        if (retention) {
            w.Value($"Use retention information for {kind}-based annotation scoring", B(s.IsUseTimeForAnnotationScoring));
            w.Value($"Use retention information for {kind}-based annotation filtering", B(s.IsUseTimeForAnnotationFiltering));
        }
        if (mobility) {
            w.Value($"Use CCS for {kind}-based annotation scoring", B(s.IsUseCcsForAnnotationScoring));
            w.Value($"Use CCS for {kind}-based annotation filtering", B(s.IsUseCcsForAnnotationFiltering));
        }
    }

    private static void IonMobility(Writer w, IonMobilityType type, float begin, float end, float tolerance, float factor) {
        w.Choice("Ion mobility type", type.ToString(), "Tims", "Dtims", "Twims", "CCS");
        w.Value("Drift time begin", F(begin));
        w.Value("Drift time end", F(end));
        w.Value("Drift time alignment tolerance", F(tolerance));
        w.Value("Drift time alignment factor", F(factor));
    }

    private static void LiquidAlignment(Writer w, ParameterBase p, bool retention) {
        w.Value("Alignment reference file ID", I(p.AlignmentReferenceFileID));
        if (retention) {
            w.Value("Retention time tolerance for alignment", F(p.RetentionTimeAlignmentTolerance));
            w.Value("Retention time factor for alignment", F(p.RetentionTimeAlignmentFactor));
        }
        w.Value("MS1 tolerance for alignment", F(p.Ms1AlignmentTolerance));
        w.Value("MS1 factor for alignment", F(p.Ms1AlignmentFactor));
        w.Value("Force insert peaks in gap filling", B(p.IsForceInsertForGapFilling));
    }

    // Only the LC-MS and GC-MS peak joiners read it, so only their templates write it.
    private static void RefMatchedPeaksOnly(Writer w, ParameterBase p) {
        w.Comment("True: only peaks matched to a reference spectrum start an aligned spot. Other peaks still join those spots, and gap");
        w.Comment("filling fills the files without one, but a feature matched in no file gets no spot. This keeps a large study small.");
        w.Choice("Use reference matched peaks only for alignment", B(p.AlignmentBaseParam.UseRefMatchedPeaksOnly), "True", "False");
    }

    private static void DividedRows(Writer w, ParameterBase p) {
        w.Comment("LC-MS: join two aligned rows of one ion that were divided because its retention time moved between the files. The two");
        w.Comment("have nearly the same m/z and retention time and the same charge, few files have a peak in both, and they are not matched to");
        w.Comment("different references. One sample class must have a file with a peak of the one row only and a file with a peak of the other");
        w.Comment("row only, so give the files their classes. Nothing is joined when no two files have the same class.");
        w.Comment("Off keeps the rows as they are. A run in alignment light mode is refused when it is on.");
        w.Value("Join divided rows at alignment", B(p.AlignmentBaseParam.JoinDividedRows));
    }

    private static void LadderNoiseRows(Writer w, ParameterBase p) {
        var options = p.AlignmentBaseParam.GetLadderNoiseRowCleanupOptions();
        w.Comment("LC-MS: remove aligned spots that are ladder noise, many shallow ones at one m/z, each found in a few files only.");
        w.Comment("A weak compound that only one injection shows can be removed too. Needs four files or more. Off keeps every spot.");
        w.Comment("This is the second step after Remove ladder noise. Each of the two runs only when its own key is True; the application switches them on together.");
        w.Value("Remove ladder noise at alignment", B(p.AlignmentBaseParam.RemoveLadderNoise));
        w.Comment("A spot stays when a peak of it rises above the higher of the two valleys beside it by this much, in % of its height (5 to 80)");
        w.Value("Alignment ladder noise maximum rise", D(options.MaxRisePercent));
        w.Comment("A spot stays when more files than this have the peak, or more than a quarter of the files (1 to 100). 2 only where every sample was injected three times or more");
        w.Value("Alignment ladder noise maximum files", I(options.MaxFiles));
        w.Comment("A spot stays when there are fewer such shallow spots at its m/z (3 to 1000)");
        w.Value("Alignment ladder noise minimum rows", I(options.MinRows));
    }

    private static void IsotopeTracking(Writer w, IsotopeTrackingBaseParameter p) {
        w.Section("Isotope label tracking");
        w.Comment("For samples grown or fed with a stable isotope. The alignment table then gives each spot its number of labels (Isotope tracking");
        w.Comment("weight number) and the ID of the first spot of its group (Isotope tracking parent ID). That is the spot without label or, where");
        w.Comment("there is one, a low ion one or two mass units below it, numbered -1 or -2.");
        w.Comment("Natural isotopes are not told apart from labels. One of the spot without label is counted as a label where its mass fits one, and");
        w.Comment("stays as a spot of its own with 0 labels where it does not, or where the compound is not labeled. A number from 1000 on is a");
        w.Comment("natural isotope above the fully labeled form.");
        w.Value("Tracking isotope label", B(p.TrackingIsotopeLabels));
        w.Comment(string.Join(", ", p.IsotopeTrackingDictionary.IsotopeElements.Select((element, id) => $"{I(id)}: {element.ElementName}")));
        w.Comment("A label of two or three elements is tracked for identified compounds only: its forms are calculated from the formula. Without a");
        w.Comment("formula, a spot gets up to 6 labels of 15N and 4 of 34S for each charge.");
        w.Value("Isotope tracking dictionary ID", I(p.IsotopeTrackingDictionary.SelectedID));
        w.Comment("File IDs count from 0 in the order of the analysis-files CSV. The files of a raw-data folder come in the order that the disk gives,");
        w.Comment("so use a CSV. The run names the reference files before it reads them.");
        w.Comment("Names and MS/MS spectra are taken from the non-labeled reference file and the other files of its class. When the class holds all");
        w.Comment("samples or the fully labeled reference, only the reference counts: choose the unlabeled file with the best MS/MS spectra.");
        w.Value("Non labeled reference ID", I(p.NonLabeledReferenceID));
        w.Comment("With a fully labeled sample, spots that are higher there are not taken as spots without label, and 1000 is added to the number of");
        w.Comment("a spot above the fully labeled form of an unidentified compound, too. It must be another file.");
        w.Value("Set fully labeled reference file", B(p.SetFullyLabeledReferenceFile));
        w.Value("Fully labeled reference ID", I(p.FullyLabeledReferenceID));
    }

    private static void MsmsEntropyCleanup(Writer w, ChromDecBaseParameter c) {
        w.Comment("Optional MS/MS cleanup after deconvolution (DDA and DIA): drop each spectrum's weakest ions, equal intensities together,");
        w.Comment("until its spectral entropy (natural logarithm) is at most the maximum. A spectrum that would keep fewer than 3 ions is kept");
        w.Comment("as it is. Annotation, alignment and exports all use the cleaned spectra.");
        w.Choice("MS/MS entropy cleanup", B(c.IsDoMsmsEntropyCleanup), "True", "False");
        w.Comment("A finite positive number.");
        w.Value("MS/MS maximum spectral entropy", D(c.MsmsMaxSpectralEntropy));
        w.Comment("Ions at or above this percentage of the base peak are never dropped; 0 turns this protection off.");
        w.Value("MS/MS entropy cleanup protected percent of base peak", D(c.MsmsEntropyCleanupProtectedPercentOfBasePeak));
    }

    private static void MassRecalibration(Writer w, MassRecalibrationParameter c) {
        w.Section("Mass recalibration");
        w.Comment("Recalibrates each file's MS1 and MS2 m/z before its peaks are picked for good. The features are first annotated against");
        w.Comment("the MSP and LBM libraries above with wide m/z windows. MS1 errors are those of the matched precursors against their formula");
        w.Comment("and adduct, or the record's own precursor m/z when it has no usable formula or adduct; MS2 errors those of their product");
        w.Comment("ions, against the computed fragment m/z of an LBM lipid or an in silico MSP or, for an MSP of acquired spectra or the");
        w.Comment("acquired records of an LBM, against the nearest subformula of the record's formula and singly charged adduct within 10 ppm of");
        w.Comment("each library fragment (records or libraries whose fragment m/z disagree with their subformulas are not used). An MS1 or");
        w.Comment("MS2 error model (offset, 1/sqrt(m/z), a curve bent at up to four m/z, retention time, isolation window) is chosen by");
        w.Comment("cross-validation and taken out of the file's spectra when it improves the held-out points, its error reaches the minimum");
        w.Comment($"correction and {MassCalibrationDecision.SignificanceFactor.ToString("0", CultureInfo.InvariantCulture)} standard errors, and it does not widen the scatter of the errors as read and leaves their bulk");
        w.Comment("centred on zero and their median within its noise of zero or no farther from it than as read. A model that does not");
        w.Comment("improve the held-out points, or is refused for what it leaves of the errors (too few points above the background, a wider");
        w.Comment("scatter, a bulk or median off zero), gives way to the best model with fewer of its terms that passes, if any; one below");
        w.Comment("the minimum correction or not significant is not replaced. Needs an MSP or LBM library. The models and the reasons are");
        w.Comment("written to mass_recalibration/ in the output folder.");
        w.Choice(MassRecalibrationParameter.IsEnabledKey, B(c.IsEnabled), "True", "False");
        w.Comment("Half width of the first annotation's m/z windows, in ppm; it must hold the largest error expected.");
        w.Value(MassRecalibrationParameter.SearchPpmKey, D(c.SearchPpm));
        w.Comment("A modelled error smaller than this, in ppm, is not corrected; 0 removes this limit, and the other conditions still apply.");
        w.Value(MassRecalibrationParameter.MinimumCorrectionPpmKey, D(c.MinimumCorrectionPpm));
    }

    private static void LipidRtCheck(Writer w, LipidRtCheckParameter c) {
        w.Section("Lipid retention-time check (Target omics: Lipidomics)");
        w.Comment("Confirms a lipid annotation whose class, total carbons, double bonds and oxygens elute in reversed-phase order");
        w.Comment("among the run's other MS/MS-backed annotations of the class. It only ever sets the Confirmed tag; conflicts go to");
        w.Comment("<alignment>_lipidrt_review.tsv. Auto runs it when Target omics is Lipidomics; False turns it off.");
        w.Choice("Lipid RT check", c.IsEnabled is bool enabled ? B(enabled) : "Auto", "Auto", "True", "False");
        w.Comment("Strict also requires corroboration (in a single-polarity run, a second adduct of the same feature); Mid and Balanced accept weaker support.");
        w.Choice("Lipid RT check operating point", c.OperatingPoint.ToString(), Enum.GetNames(typeof(LipidRtOperatingPoint)));
        w.Comment("Other (HILIC, SFC, direct infusion) evaluates nothing; Auto and ReversedPhase both test the data for reversed-phase order.");
        w.Choice("Lipid RT check chromatography", c.Chromatography.ToString(), Enum.GetNames(typeof(LipidRtChromatography)));
        w.Comment("Mammalian adds the chain rules: no fatty chain with 7 or more double bonds; sphingolipid N-acyl and base limits. No lipid class is excluded.");
        w.Choice("Lipid RT check plausibility profile", c.PlausibilityProfile.ToString(), Enum.GetNames(typeof(LipidRtPlausibilityProfileKind)));
        w.Comment("A class-level-only match: Confirmed with its feature (Consistent), only when corroborated (Corroborated; in a single-polarity run, by a second adduct), or never (Never).");
        w.Choice("Lipid RT check class-level matches", c.ClassLevelPolicy.ToString(), Enum.GetNames(typeof(LipidRtClassLevelPolicy)));
        w.Comment("Block withholds a less intense feature of the same species name at another RT.");
        w.Choice("Lipid RT check minor duplicates", c.MinorDuplicatePolicy.ToString(), Enum.GetNames(typeof(LipidRtMinorDuplicatePolicy)));
        w.Comment("Block withholds a feature seen only as Na, K, Li or multiply charged ions.");
        w.Choice("Lipid RT check secondary-only features", c.SecondaryOnlyPolicy.ToString(), Enum.GetNames(typeof(LipidRtSecondaryOnlyPolicy)));
    }

    private static void Filtering(Writer w, ParameterBase p) {
        w.Section("Filtering");
        w.Value("Peak count filter", F(p.PeakCountFilter));
        w.Value("N percent detected in one group", F(p.NPercentDetectedInOneGroup));
        w.Value("Remove feature based on peak height fold-change", B(p.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange));
        // The two settings blank filtering reads. "Sample max / blank average" and "Sample average /
        // blank average" are shorthand for both at once, and the reader refuses a file in which they
        // disagree with these, so the template writes only these.
        w.Choice("Blank filtering", p.BlankFiltering.ToString(), "SampleMaxOverBlankAve", "SampleAveOverBlankAve");
        w.Value("Fold change for blank filtering", F(p.FoldChangeForBlankFiltering));
        w.Value("Keep reference matched metabolites", B(p.IsKeepRefMatchedMetaboliteFeatures));
        w.Value("Keep suggested metabolites", B(p.IsKeepSuggestedMetaboliteFeatures));
        w.Value("Keep removable features and assigned tag for checking", B(p.IsKeepRemovableFeaturesAndAssignedTagForChecking));
        w.Value("Replace true zero values with 1/2 of minimum peak height over all samples", B(p.IsReplaceTrueZeroValuesWithHalfOfMinimumPeakHeightOverAllSamples));
    }

    // Invariant culture throughout: the reader parses with it, and a template written on a machine
    // whose decimal separator is a comma must still read back as the same numbers.
    // "R" because .NET Framework's default float formatting keeps only 7 significant digits and
    // does not always read back as the same value.
    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    // A fraction of the base peak written as the percent the method key is read in.
    private static string Percent(float fraction) => F((float)Math.Round(fraction * 100d, 6));
    private static string D(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string B(bool value) => value ? "True" : "False";

    private sealed class Writer
    {
        private readonly StringBuilder _text = new StringBuilder();

        public void Header(MethodFileMode mode) {
            Comment($"MS-DIAL console method file for the '{CommandName(mode)}' command.");
            Comment($"Written by MS-DIAL {MsdialBuildIdentity.DisplayVersion}. Every value below is the built-in default{(mode == MethodFileMode.Lcms ? ", unless a comment says otherwise" : string.Empty)}.");
            Comment("One 'Key: value' per line. Keys are not case-sensitive, and lines starting with # are ignored.");
            Comment("A comment must be on its own line: text after a value is read as part of the value.");
            Comment("A key left blank, or deleted, keeps its built-in default.");
            Comment("Relative file paths are resolved against the folder of this method file.");
            Comment($"When the run starts, what happened to each key is written beside this file as <name>.keys.json.");
            Comment($"To check this file without processing anything: MSDIALCUI validate {CommandName(mode)} -m <this file>");
            Comment("Its exit code is 0 when the run would start; 1 when it would start, but a key has no effect, a named file is missing, or the key record could not be written to --output; and 2 when it would be refused.");
        }

        public void Section(string title) {
            _text.Append('\n');
            Comment(title);
        }

        public void Comment(string text) {
            _text.Append("# ").Append(text).Append('\n');
        }

        public void Value(string key, string value) {
            _text.Append(key).Append(": ").Append(value).Append('\n');
        }

        public void Choice(string key, string value, params string[] choices) {
            if (choices.Length > 1) {
                Comment(string.Join(" | ", choices));
            }
            Value(key, value);
        }

        public void Blank(string key, string? description = null) {
            if (description is not null) {
                Comment(description);
            }
            _text.Append(key).Append(":\n");
        }

        public override string ToString() => _text.ToString();
    }
}
