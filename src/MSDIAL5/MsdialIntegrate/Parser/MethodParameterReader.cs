using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Parser;
using CompMs.Common.Query;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CompMs.MsdialIntegrate.Parser
{
    public static class MethodParameterReader
    {
        /// <summary>
        /// Collects the method-file keys a run did not understand, and says so before the run
        /// starts.
        /// </summary>
        /// <remarks>
        /// WHAT THIS ENDS. Every dispatcher below used to read a line, hand it to the parameter
        /// readers, and DISCARD the boolean saying whether anything had matched -- under a comment
        /// reading "// write something if needed". GC-MS, IMMS and LC-IM-MS discarded it twice, once
        /// for the common reader and once for their own.
        ///
        /// So a misspelt key, a key from a newer MS-DIAL, a key copied from another mode's template:
        /// all were read, matched nothing, and vanished. The run then used the built-in default and
        /// said nothing, and the analyst had every reason to believe their value had been applied.
        /// For a reanalysis campaign that is a silently wrong scientific result with a method file
        /// that appears to document it correctly -- the author called it critical on 2026-09-16.
        ///
        /// REPORTED, NOT FATAL, and that is measured rather than assumed. Run against the shipped
        /// lipidomics template on 2026-09-16, this found TWENTY-SEVEN keys with no effect --
        /// including "Only report top hit for LBM-based annotation", "Sigma window value",
        /// "Process option" and "Replace true zero values with 1/2 of minimum peak height over all
        /// samples", every one of which an analyst would reasonably believe they had set. Failing
        /// the run would therefore reject every method file in existence, including MS-DIAL's own
        /// templates. Saying so on every run is what can be done today; making those keys work is a
        /// separate decision, because settings that have been ignored for years would start taking
        /// effect and change results.
        ///
        /// A BLANK VALUE IS NOT AN ERROR and is reported separately. "Msp file path:" with nothing
        /// after it is how a method file says there is no MSP library, and it is how the templates
        /// are written. But it is the same experience from the analyst's side when it was not
        /// deliberate, so it is named rather than passed over in silence.
        /// </remarks>
        /// <summary>
        /// What happened to one line of a method file.
        /// </summary>
        /// <remarks>
        /// The readers used to answer this with a bool, and every numeric arm was written
        ///     case MethodParameterKeys.MinimumPeakHeight: if (int.TryParse(v, out int x)) param.MinimumAmplitude = x; return true;
        /// with the `return true` OUTSIDE the `if`. A value the arm could not parse was therefore
        /// reported as applied, the property kept its constructor default, and nothing said so.
        /// That is not hypothetical: MinimumAmplitude is a double, ParameterBase writes it back as
        /// one, and MS-DIAL Interactive writes it as a Python float, so every method file on this
        /// machine carried "Minimum peak height: 500.0", int.TryParse rejected all of them, and
        /// every run silently peak-picked at the built-in 1000 while the audit trail recorded 500.
        ///
        /// Three outcomes are needed because two of them used to be one. A key no reader claims is
        /// a spelling mistake or a parameter this mode does not have. A value a reader claims and
        /// cannot read is a format mismatch between the writer and the reader, and it is the more
        /// dangerous of the two, because the key looks right to anyone reading the method file.
        ///
        /// It converts implicitly from bool so that the ~190 arms that genuinely answer
        /// applied-or-unknown stay exactly as they were.
        /// </remarks>
        public readonly struct MethodKeyOutcome
        {
            private const byte UNKNOWN = 0;
            private const byte APPLIED = 1;
            private const byte UNUSABLE = 2;
            private const byte NOT_APPLICABLE = 3;

            private readonly byte _state;

            private MethodKeyOutcome(byte state) {
                _state = state;
            }

            public static MethodKeyOutcome Applied => new MethodKeyOutcome(APPLIED);
            public static MethodKeyOutcome UnknownKey => new MethodKeyOutcome(UNKNOWN);
            public static MethodKeyOutcome UnusableValue => new MethodKeyOutcome(UNUSABLE);
            /// <summary>
            /// A key this Console knows and the mode being read has no use for: the automatic
            /// alignment RT correction's keys outside LC-MS, and those in <see cref="LcmsOnlyKeys"/>. Neither applied nor a misspelling.
            /// </summary>
            public static MethodKeyOutcome NotApplicable => new MethodKeyOutcome(NOT_APPLICABLE);

            public static implicit operator MethodKeyOutcome(bool applied) {
                return applied ? Applied : UnknownKey;
            }

            public bool IsApplied => _state == APPLIED;
            public bool IsUnknownKey => _state == UNKNOWN;
            public bool IsUnusableValue => _state == UNUSABLE;
            public bool IsNotApplicable => _state == NOT_APPLICABLE;
        }

        /// <summary>
        /// Read a real-valued parameter, or report that the value could not be read.
        /// </summary>
        /// <remarks>
        /// Parsed with the invariant culture, because a method file is a machine-written file
        /// format and not a document typed by a person: the same file must mean the same thing on
        /// a machine whose decimal separator is a comma.
        /// </remarks>
        public static MethodKeyOutcome Number(string text, Action<double> assign) {
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)) {
                return Assign(parsed, assign);
            }
            return MethodKeyOutcome.UnusableValue;
        }

        /// <summary>
        /// Read a number between two bounds, both included; any other number is unusable.
        /// </summary>
        private static MethodKeyOutcome NumberFrom(double lowerBound, double upperBound, string text, Action<double> assign) {
            return Number(text, v => {
                if (!(v >= lowerBound && v <= upperBound)) throw new FormatException($"The value must be from {lowerBound} to {upperBound}, not {v}.");
                assign(v);
            });
        }

        /// <summary>
        /// Read a whole number between two bounds, both included; any other number is unusable.
        /// </summary>
        private static MethodKeyOutcome CountFrom(int lowerBound, int upperBound, string text, Action<int> assign) {
            return Count(text, v => {
                if (v < lowerBound || v > upperBound) throw new FormatException($"The value must be from {lowerBound} to {upperBound}, not {v}.");
                assign(v);
            });
        }

        /// <summary>
        /// Apply a parsed value, treating a value the parameter refuses as an unusable value.
        /// </summary>
        /// <remarks>
        /// A few parameters accept only part of their type's range - a positive thread count, a
        /// weight between zero and one - and the old arms dropped an out-of-range value as
        /// silently as an unparseable one. Both are the same finding to whoever wrote the file:
        /// the number in the method file is not the number the run used.
        /// </remarks>
        private static MethodKeyOutcome Assign<T>(T parsed, Action<T> assign) {
            try {
                assign(parsed);
            }
            catch (FormatException) {
                return MethodKeyOutcome.UnusableValue;
            }
            catch (ArgumentOutOfRangeException) {
                return MethodKeyOutcome.UnusableValue;
            }
            return MethodKeyOutcome.Applied;
        }

        /// <summary>
        /// Read a whole-numbered parameter, accepting a value written as a real number when it
        /// names a whole number.
        /// </summary>
        /// <remarks>
        /// "5" and "5.0" are the same count and both are accepted, because the writers of these
        /// files disagree about which they emit. "5.7" is not a count and is refused rather than
        /// rounded: a smoothing level of 5.7 means whoever wrote it believed something this
        /// parameter cannot express, and silently choosing 6 for them hides that.
        /// </remarks>
        public static MethodKeyOutcome Count(string text, Action<int> assign) {
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) {
                return Assign(parsed, assign);
            }
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real)
                && Math.Abs(real - Math.Round(real)) < 1e-9
                && real >= int.MinValue && real <= int.MaxValue) {
                return Assign((int)Math.Round(real), assign);
            }
            return MethodKeyOutcome.UnusableValue;
        }

        /// <summary>
        /// Read an on/off parameter, accepting "true" and "false" in any letter case.
        /// </summary>
        /// <remarks>
        /// Several arms used to assign only one of the two values -
        ///     case MethodParameterKeys.KeepOriginalPrecursorIsotopes: if (valueLower == "false") param.X = false; return true;
        /// - so the other value was reported as applied and silently ignored. That was harmless
        /// only while the constructor default happened to equal the value the arm could not
        /// assign; KeepOriginalPrecursorIsotopes defaults to false, so "True" never took effect.
        /// Anything other than true or false ("yes", "1", "on") is refused rather than guessed
        /// at, because ParameterBase writes these keys with bool.ToString() and any other spelling
        /// came from somewhere that did not know the format.
        /// </remarks>
        public static MethodKeyOutcome TrueOrFalse(string text, Action<bool> assign) {
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) {
                return Assign(true, assign);
            }
            if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) {
                return Assign(false, assign);
            }
            return MethodKeyOutcome.UnusableValue;
        }

        /// <summary>
        /// Read a comma-separated list of adduct ions as the adducts the peak character
        /// estimation searches, or report that none of them could be read.
        /// </summary>
        /// <remarks>
        /// THE ADDUCTS MUST BE MARKED INCLUDED. PeakCharacterEstimator.SearchedAdductInitialize
        /// keeps only the adducts whose IsIncluded is true and, when none are, falls back to
        /// [M+H]+ or [M-H]-. Only the GUI's adduct setting ever set that flag. This arm used to
        /// store what AdductIon.GetAdductIon returned, whose IsIncluded is false, so a method file
        /// listing "[M+H]+,[M+Na]+,[M+NH4]+" was searched with the proton adduct alone while the
        /// key report said the key had been applied.
        ///
        /// THE FLAG IS SET ON THE CACHED INSTANCES. GetAdductIon hands out one shared instance per
        /// name from a process-wide cache, so an adduct listed here stays IsIncluded for every
        /// later caller in the process. That is deliberate: AdductIon is not constructed outside
        /// its own factory, and the GUI's AdductIonSettingModel already sets IsIncluded on a
        /// GetAdductIon instance the same way. A console run reads one method file per process.
        ///
        /// An entry that fails AdductIon.FormatCheck is dropped as before, so one mistyped adduct
        /// does not discard the rest. When NO entry can be read, nothing the file asked for would
        /// be searched, so the value is reported as unusable and the built-in list is kept.
        /// Entries are trimmed because "[M+H]+, [M+Na]+" is how a person types a list.
        /// </remarks>
        private static MethodKeyOutcome SearchedAdductIons(string text, Action<List<AdductIon>> assign) {
            var adducts = new List<AdductIon>();
            foreach (var adductString in text.Split(',')) {
                var adductObj = AdductIon.GetAdductIon(adductString.Trim());
                if (adductObj.FormatCheck) adducts.Add(adductObj);
            }
            if (adducts.Count == 0) {
                return MethodKeyOutcome.UnusableValue;
            }
            foreach (var adduct in adducts) {
                adduct.IsIncluded = true;
            }
            assign(adducts);
            return MethodKeyOutcome.Applied;
        }

        /// <summary>
        /// The masses whose peaks a run removes, read as the GUI's exclusion mass list holds them.
        /// </summary>
        /// <remarks>
        /// THE GUI'S LIST, NOW REACHABLE FROM A METHOD FILE. The peak-detection settings of every
        /// project type take a list of m/z values with a tolerance each, stored in
        /// PeakPickBaseParameter.ExcludedMassList. LC-MS, GC-MS, IM-MS and LC-IM-MS peak spotting
        /// drops every peak whose m/z lies within a tolerance of one of them, and GC-MS deconvolution
        /// also leaves those ions out of each deconvoluted spectrum. No method-file key set the list,
        /// so a Console run could not reproduce a GUI run that used one: a GC-MS user removing the
        /// phthalate ion 149 and the siloxane column-bleed ions 207 and 281 got other alignment
        /// results from the Console than from the GUI, and reported it.
        ///
        /// TWO SPELLINGS OF A LIST ARE READ, because two writers exist. Entries are separated by
        /// semicolons. Within an entry, the mass and its tolerance are separated by a colon or by
        /// white space:
        ///     149:0.5; 207:0.5; 281:0.5     as a person types it
        ///     149 0.5;207 0.5;281 0.5       as ParameterBase.ParametersAsText exports the GUI's list
        /// The key is the name that export writes, "Exclude mass list", so a parameter text the GUI
        /// exported is a method-file line the Console applies. A comma is not a separator: it is the
        /// list separator of the adduct key beside this one, and the decimal separator of that export
        /// on a machine with a decimal comma, where "149,5" read as two numbers would be the mass 149
        /// with a tolerance of 5.
        ///
        /// EVERY ENTRY IS AN m/z AND ITS TOLERANCE, IN THAT ORDER, WHATEVER THEIR SIZE. The GUI takes a
        /// mass of zero or more and a tolerance with no upper bound (Hiroshi Tsugawa, 2026-10-21: the
        /// earlier cap below 1 came from the GUI's input pattern, MS-DIAL 4 had none, and peak spotting
        /// only tests the distance). So "149 207" is the mass 149 with a tolerance of 207, which removes
        /// every peak below m/z 356; it is not two masses. The author asked for every entry to be read
        /// as such a pair rather than guessed at from the size of its numbers. Masses typed without
        /// tolerances are refused only where an entry holds one number ("149; 207") or three.
        ///
        /// A TOLERANCE BELOW 0.0001 IS REFUSED, zero included, as the GUI refuses a typed one, although
        /// the GUI still loads a zero it stored earlier: the author chose the typed rule (2026-10-21),
        /// so an exported list holding a zero tolerance is refused whole. A mass of zero is read, as the
        /// GUI takes it. Neither number may be infinite.
        ///
        /// A LIST IS READ WHOLE OR NOT AT ALL. Dropping the one entry that cannot be read, as the
        /// adduct reader does, would quietly keep the peaks that entry was meant to remove and change
        /// the results without a word. So one entry that is not two numbers in those ranges makes the
        /// whole value unusable: the run keeps the built-in empty list and the key report says the
        /// value had no effect. Numbers are read in the invariant culture; "149 0,5", which the GUI
        /// export writes on a machine with a decimal comma, is refused.
        ///
        /// The match is the GUI's: |m/z - mass| &lt; tolerance, strictly.
        /// </remarks>
        private static MethodKeyOutcome ExcludedMasses(string text, Action<List<MzSearchQuery>> assign) {
            var queries = new List<MzSearchQuery>();
            foreach (var entry in text.Split(';')) {
                var trimmed = entry.Trim();
                if (trimmed.Length == 0) {
                    continue;
                }
                var parts = trimmed.Split(new[] { ':', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2
                    || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double mass)
                    || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double tolerance)
                    || !(mass >= 0) || double.IsInfinity(mass)
                    || !(tolerance >= 0.0001) || double.IsInfinity(tolerance)) {
                    return MethodKeyOutcome.UnusableValue;
                }
                queries.Add(new MzSearchQuery { Mass = mass, MassTolerance = tolerance });
            }
            if (queries.Count == 0) {
                return MethodKeyOutcome.UnusableValue;
            }
            assign(queries);
            return MethodKeyOutcome.Applied;
        }

        /// <summary>
        /// Say what the exclusion mass list key does with one line.
        /// </summary>
        /// <remarks>
        /// Asked by the LC-MS, GC-MS, IM-MS and LC-IM-MS readers, the modes whose peak spotting
        /// consults the list. The DIMS GUI shows and exports the list too, but DIMS processing never
        /// reads it, so in a DIMS method file the key really has no effect and stays unrecognised
        /// rather than being recorded as applied.
        /// </remarks>
        private static MethodKeyOutcome ExcludedMassListLine(ParameterBase param, string method, string value) {
            switch (CanonicalKey(method)) {
                case MethodParameterKeys.ExcludeMassList:
                    return ExcludedMasses(value, list => param.ExcludedMassList = list);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        /// <summary>
        /// Read one setting of the automatic alignment RT correction, which only LC-MS runs.
        /// </summary>
        /// <remarks>
        /// These keys were read by ReadCommonParameter, which every mode calls, so a GC-MS, IMMS,
        /// LC-IM-MS or DIMS method file had them recorded as applied while nothing in those modes
        /// reads the setting. Only the LC-MS reader asks this; the other modes record the keys as
        /// not applicable (as skipped).
        /// </remarks>
        private static MethodKeyOutcome ReadAutomaticRtCorrectionParameter(ParameterBase param, string method, string value) {
            if (value.IsEmptyOrNull()) return false;
            if (method.IsEmptyOrNull()) return false;
            method = CanonicalKey(method);
            var valueLower = value.ToLowerInvariant();
            switch (method) {
                case MethodParameterKeys.ExecuteAutomaticRtCorrectionForAlignment: return TrueOrFalse(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.Execute = v);
                case MethodParameterKeys.AutomaticRtCorrectionReferenceFileId: return Count(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.ReferenceFileId = v);
                case MethodParameterKeys.AutomaticRtCorrectionRtBinWidth: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.RtBinWidth = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionMatchRtTolerance: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.MatchRtTolerance = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionMinimumAnchors: return Count(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.MinimumAnchorCount = v);
                case MethodParameterKeys.AutomaticRtCorrectionMaximumAnchors: return Count(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.MaximumAnchorCount = v);
                case MethodParameterKeys.AutomaticRtCorrectionMinimumSampleCoverage: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.MinimumSampleCoverage = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionIntensityQuantile: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.IntensityQuantile = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionMaximumPeakWidthQuantile: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.MaximumPeakWidthQuantile = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionMinimumSignalToNoise: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.MinimumSignalToNoise = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionMinimumGaussianSimilarity: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.MinimumGaussianSimilarity = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionMinimumIdealSlope: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.MinimumIdealSlope = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionOutlierMadThreshold: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.OutlierMadThreshold = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionReferenceCentralityWeight: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.ReferenceCentralityWeight = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionInterpolateBlanksByAnalyticalOrder: return TrueOrFalse(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.InterpolateBlankByAnalyticalOrder = v);
                case MethodParameterKeys.AutomaticRtCorrectionLocalSupportRtWindow: return Number(valueLower, v => param.AlignmentBaseParam.AutomaticRtCorrection.LocalSupportRtWindow = (float)v);
                case MethodParameterKeys.AutomaticRtCorrectionAnchorMode: return AnchorMode(value, v => param.AlignmentBaseParam.AutomaticRtCorrection.AnchorMode = v);
                case MethodParameterKeys.AutomaticRtCorrectionAnchorLibraryFilePath: return Assign(value, v => param.AlignmentBaseParam.AutomaticRtCorrection.AnchorLibraryFilePath = v);
                case MethodParameterKeys.AutomaticRtCorrectionAnchorPeakSelectionMode: return Named<RetentionTimeCorrectionPeakSelectionMode>(value, v => param.AlignmentBaseParam.AutomaticRtCorrection.AnchorPeakSelectionMode = v);
                case MethodParameterKeys.AutomaticRtCorrectionAnchorPeakSelectionRtWeight:
                    return Number(valueLower, v => {
                        if (v < 0d || v > 1d) throw new FormatException($"Anchor peak selection RT weight must be between 0 and 1, not {v}.");
                        param.AlignmentBaseParam.AutomaticRtCorrection.AnchorPeakSelectionRtWeight = (float)v;
                    });
                default: return false;
            }
        }

        /// <summary>
        /// The optional MS/MS entropy cleanup (MsmsEntropyCleanup), which only LC-MS deconvolution runs, so these are
        /// LC-MS keys: in another mode's method file they are reported as unrecognised. A maximum entropy that is not
        /// finite and positive, or a protected percentage outside 0 to 100, is unusable rather than applied.
        /// </summary>
        private static MethodKeyOutcome MsmsEntropyCleanupLine(ChromDecBaseParameter target, string method, string value) {
            switch (method.Trim().ToLowerInvariant()) {
                case MethodParameterKeys.MsMsEntropyCleanup:
                    return TrueOrFalse(value.Trim(), v => target.IsDoMsmsEntropyCleanup = v);
                case MethodParameterKeys.MsMsMaximumSpectralEntropy:
                    return Number(value.Trim(), v => {
                        if (!MsmsEntropyCleanup.IsValidMaxEntropy(v)) throw new FormatException($"The maximum spectral entropy must be a finite positive number, not {v}.");
                        target.MsmsMaxSpectralEntropy = v;
                    });
                case MethodParameterKeys.MsMsEntropyCleanupProtectedPercentOfBasePeak:
                    return Number(value.Trim(), v => {
                        if (!MsmsEntropyCleanup.IsValidProtectedPercentOfBasePeak(v)) throw new FormatException($"The protected percentage of the base peak must be from 0 to 100, not {v}.");
                        target.MsmsEntropyCleanupProtectedPercentOfBasePeak = v;
                    });
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        /// <summary>
        /// Read the automatic RT correction's anchor mode: Automatic, UserOnly or Hybrid, in any
        /// letter case, UserOnly also written user_only or "user only".
        /// </summary>
        private static MethodKeyOutcome AnchorMode(string text, Action<AutomaticRtCorrectionAnchorMode> assign) {
            return Named(text.Replace("_", string.Empty).Replace(" ", string.Empty), assign);
        }

        /// <summary>
        /// Read one of the named values of an enum, in any letter case; a number or an unknown name
        /// is unusable.
        /// </summary>
        public static MethodKeyOutcome Named<TEnum>(string text, Action<TEnum> assign) where TEnum : struct, Enum {
            var trimmed = text.Trim();
            foreach (var name in Enum.GetNames(typeof(TEnum))) {
                if (string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase)) {
                    return Assign((TEnum)Enum.Parse(typeof(TEnum), name), assign);
                }
            }
            return MethodKeyOutcome.UnusableValue;
        }

        public static MethodKeyOutcome MassRecalibrationLine(string method, string value, Action<bool> assign) {
            switch (CanonicalKey(method)) {
                case MethodParameterKeys.MassRecalibration:
                    return TrueOrFalse(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        public static MethodKeyOutcome MassRecalibrationSearchWindowLine(string method, string value, Action<double> assign) {
            switch (CanonicalKey(method)) {
                case MethodParameterKeys.MassRecalibrationSearchWindowPpm:
                    return Number(value, ppm => {
                        if (!(ppm > 0d) || double.IsInfinity(ppm)) {
                            throw new ArgumentOutOfRangeException(nameof(value), ppm, "The search window must be a positive number of ppm.");
                        }
                        assign(ppm);
                    });
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        public static MethodKeyOutcome MassRecalibrationMinimumCorrectionLine(string method, string value, Action<double> assign) {
            switch (CanonicalKey(method)) {
                case MethodParameterKeys.MassRecalibrationMinimumCorrectionPpm:
                    return Number(value, ppm => {
                        if (!(ppm >= 0d) || double.IsInfinity(ppm)) {
                            throw new ArgumentOutOfRangeException(nameof(value), ppm, "The minimum correction must be a number of ppm, zero or more.");
                        }
                        assign(ppm);
                    });
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        public static string CanonicalKey(string key) {
            var normalized = key.Trim().ToLowerInvariant();
            switch (normalized) {
                case "mass accuracy": return "ms1 tolerance for centroid";
                case "excluded mass list":
                case "exclusion mass list": return "exclude mass list";
                case "accumulated rt ragne": return "accumulated rt range";
                case "retention index alignment tolerance": return "retention index tolerance for alignment";
                case "execute annotation process only for alignment file for msp-based annotation":
                    return "execute annotation process only for alignment file";
                default: return normalized;
            }
        }

        public static void ReadFieldValues(string line, out string method, out string value, out bool isReadable) {
            method = string.Empty; value = string.Empty; isReadable = false;
            if (string.IsNullOrEmpty(line)) return;
            if (line.Length < 2) return;
            if (line.TrimStart().StartsWith("#", StringComparison.Ordinal)) return;

            var colonIndex = line.IndexOf(':');
            var equalsIndex = line.IndexOf('=');
            var separatorIndex = colonIndex < 0
                ? equalsIndex
                : equalsIndex < 0
                    ? colonIndex
                    : Math.Min(colonIndex, equalsIndex);
            if (separatorIndex < 0) return;

            method = line.Substring(0, separatorIndex).Trim();
            value = line.Substring(separatorIndex + 1).Trim();
            if (value.Length >= 2
                && ((value[0] == '"' && value[value.Length - 1] == '"')
                    || (value[0] == '\'' && value[value.Length - 1] == '\''))) {
                value = value.Substring(1, value.Length - 2).Trim();
            }
            isReadable = true;
        }

        private static MethodKeyOutcome ReadGcmsSpecificParameter(MsdialGcmsParameter param, string method, string value) {
            if (value.IsEmptyOrNull()) return false;
            if (method.IsEmptyOrNull()) return false;
            method = CanonicalKey(method);
            var valueLower = value.ToLowerInvariant();
            switch (method) {
                case "ri index file pathes":
                case "ri index file paths":
                case "ri dictionary file path":
                case "ri dictionary file paths":
                    param.RiDictionaryFilePath = value;
                    return true;
                case "retention type":
                    if (valueLower == "rt" || valueLower == "ri")
                        param.RetentionType = (RetentionType)Enum.Parse(typeof(RetentionType), valueLower, true);
                    return true;
                case "ri compound":
                case "ri compound type":
                    if (valueLower == "fames" || valueLower == "alkanes")
                        param.RiCompoundType = (RiCompoundType)Enum.Parse(typeof(RiCompoundType), valueLower, true);
                    return true;
                case MethodParameterKeys.AlignmentIndexType:
                    return Named<AlignmentIndexType>(value, v => param.AlignmentIndexType = v);
                case MethodParameterKeys.RetentionIndexToleranceForAlignment:
                    return Number(valueLower, v => param.RetentionIndexAlignmentTolerance = (float)v);
                // The generic "Spectrum similarity tolerance / factor for alignment" is not read for GC-MS; see
                // IsGcmsLegacySpectrumSimilarityKey.
                case MethodParameterKeys.EiSimilarityToleranceForGcmsAlignment:
                    return Number(valueLower, v => param.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = (float)v);
                case MethodParameterKeys.EiSimilarityFactorForGcmsAlignment:
                    return Number(valueLower, v => param.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor = (float)v);
                case MethodParameterKeys.EiCosineToleranceForGcmsAlignment:
                    return Number(valueLower, v => param.EiCosineAlignmentTolerance = (float)v);
                case "replace quant mass by user defined value":
                    return TrueOrFalse(valueLower, v => param.IsReplaceQuantmassByUserDefinedValue = v);
                case MethodParameterKeys.IsQuantMassBasedOnBasePeakMz:
                    return TrueOrFalse(valueLower, v => param.IsRepresentativeQuantMassBasedOnBasePeakMz = v);
                case MethodParameterKeys.JoinSpotsSplitByRetentionDrift:
                    return TrueOrFalse(valueLower, v => param.JoinSpotsSplitByRetentionDrift = v);
                case MethodParameterKeys.SplitSpotJoinWindow:
                    return Number(valueLower, v => param.SplitSpotJoinWindow = (float)v);
                default: return false;
            }
        }

        /// <summary>The GC-MS alignment's EI similarity threshold, as a method file writes its key.</summary>
        public const string GcmsEiSimilarityToleranceKey = "EI similarity tolerance for GC-MS alignment";

        /// <summary>The GC-MS alignment's EI similarity weight, as a method file writes its key.</summary>
        public const string GcmsEiSimilarityFactorKey = "EI similarity factor for GC-MS alignment";

        /// <summary>
        /// True for a "Spectrum similarity tolerance for alignment" or "Spectrum similarity factor for
        /// alignment" line read for GC-MS. A reader records such a line and reports it, and does not
        /// assign it.
        /// </summary>
        /// <remarks>
        /// In every MS-DIAL 5 release, ParameterBase.ParametersAsText wrote both keys, with
        /// AlignmentBaseParameter's 0.8 and 0.5, into every parameter text file the GUI wrote (after each
        /// processing, and by Export > Parameter), GC-MS projects' files included. No release applied either
        /// to GC-MS: the GC-MS alignment dialog wrote its EI similarity tolerance and factor into the MS1
        /// alignment settings, and those are what the releases' GC-MS alignment read. A value under these keys
        /// in a GC-MS file therefore does not say what its author chose, and the 0.8 splits most compounds of a
        /// GC-MS run over several spots. The GC-MS alignment reads <see cref="GcmsEiSimilarityToleranceKey"/>
        /// and <see cref="GcmsEiSimilarityFactorKey"/> instead, which no release wrote and which a GC-MS
        /// parameter export now writes in place of the generic keys. The other modes read the generic keys as
        /// before.
        /// </remarks>
        public static bool IsGcmsLegacySpectrumSimilarityKey(ParameterBase parameter, string key) {
            if (!(parameter is MsdialGcmsParameter) || key.IsEmptyOrNull()) {
                return false;
            }
            var canonical = CanonicalKey(key);
            return canonical == MethodParameterKeys.SpectrumSimilarityToleranceForAlignment
                || canonical == MethodParameterKeys.SpectrumSimilarityFactorForAlignment;
        }

        /// <summary>
        /// True for an "MS1 tolerance for alignment" or "MS1 factor for alignment" line read for GC-MS. The
        /// GC-MS alignment of MS-DIAL 5 releases read these as its EI similarity threshold and weight; it now
        /// reads <see cref="GcmsEiSimilarityToleranceKey"/> and <see cref="GcmsEiSimilarityFactorKey"/>. The
        /// MS1 tolerance is still the m/z tolerance of isotope label tracking, so a reader that applies it to
        /// that decides itself whether to report the line.
        /// </summary>
        public static bool IsGcmsReleaseEiSimilarityKey(ParameterBase parameter, string key) {
            if (!(parameter is MsdialGcmsParameter) || key.IsEmptyOrNull()) {
                return false;
            }
            var canonical = CanonicalKey(key);
            return canonical == MethodParameterKeys.Ms1ToleranceForAlignment
                || canonical == MethodParameterKeys.Ms1FactorForAlignment;
        }

        /// <summary>
        /// The GC-MS key that holds the setting a line <see cref="IsGcmsLegacySpectrumSimilarityKey"/> or
        /// <see cref="IsGcmsReleaseEiSimilarityKey"/> accepts was meant for: the weight for a factor key, the
        /// threshold otherwise.
        /// </summary>
        public static string GcmsEiSimilarityKeyReplacing(string key) {
            var canonical = CanonicalKey(key);
            return canonical == MethodParameterKeys.SpectrumSimilarityFactorForAlignment
                || canonical == MethodParameterKeys.Ms1FactorForAlignment
                ? GcmsEiSimilarityFactorKey
                : GcmsEiSimilarityToleranceKey;
        }

        /// <summary>
        /// Why the GC-MS alignment does not use a line <see cref="IsGcmsLegacySpectrumSimilarityKey"/> or
        /// <see cref="IsGcmsReleaseEiSimilarityKey"/> accepts, and what it uses instead.
        /// </summary>
        /// <param name="key">The key of the line.</param>
        /// <param name="gcmsValue">
        /// The value the file gives the key <see cref="GcmsEiSimilarityKeyReplacing"/> names, or null when the
        /// file does not set it.
        /// </param>
        public static string GcmsLegacyEiSimilarityReason(string key, string gcmsValue) {
            var canonical = CanonicalKey(key);
            var replacement = GcmsEiSimilarityKeyReplacing(key);
            string why;
            if (canonical == MethodParameterKeys.Ms1ToleranceForAlignment) {
                why = "MS-DIAL 5 releases used it as the GC-MS EI similarity threshold";
            }
            else if (canonical == MethodParameterKeys.Ms1FactorForAlignment) {
                why = "MS-DIAL 5 releases used it as the GC-MS EI similarity weight";
            }
            else {
                why = "written by MS-DIAL 5 releases without effect on GC-MS";
            }
            return gcmsValue is null
                ? $"{why}; set '{replacement}' instead"
                : $"{why}; this file's '{replacement}: {gcmsValue}' applies instead";
        }

        private static MethodKeyOutcome ReadLcImMsSpecificParameter(MsdialLcImMsParameter param, string method, string value) {
            if (value.IsEmptyOrNull()) return false;
            if (method.IsEmptyOrNull()) return false;
            method = CanonicalKey(method);
            value = value.ToLowerInvariant();
            switch (method) {
                case MethodParameterKeys.DriftTimeBegin: return Number(value, v => param.DriftTimeBegin = (float)v);
                case MethodParameterKeys.DriftTimeEnd: return Number(value, v => param.DriftTimeEnd = (float)v);
                case MethodParameterKeys.AccumulatedRtRange: return Number(value, v => param.AccumulatedRtRange = (float)v);
                case "accumulate ms2 spectra":
                    return TrueOrFalse(value, v => param.IsAccumulateMS2Spectra = v);
                case MethodParameterKeys.DriftTimeAlignmentTolerance: return Number(value, v => param.DriftTimeAlignmentTolerance = (float)v);
                case MethodParameterKeys.DriftTimeAlignmentFactor: return Number(value, v => param.DriftTimeAlignmentFactor = (float)v);
                case MethodParameterKeys.IonMobilityType:
                    return Named<IonMobilityType>(value, v => param.IonMobilityType = v);
                default: return false;
            }
        }

        private static MethodKeyOutcome ReadImmsSpecificParameter(MsdialImmsParameter param, string method, string value) {
            if (value.IsEmptyOrNull()) return false;
            if (method.IsEmptyOrNull()) return false;
            method = CanonicalKey(method);
            value = value.ToLowerInvariant();
            switch (method) {
                case MethodParameterKeys.DriftTimeBegin: return Number(value, v => param.DriftTimeBegin = (float)v);
                case MethodParameterKeys.DriftTimeEnd: return Number(value, v => param.DriftTimeEnd = (float)v);
                case MethodParameterKeys.DriftTimeAlignmentTolerance: return Number(value, v => param.DriftTimeAlignmentTolerance = (float)v);
                case MethodParameterKeys.DriftTimeAlignmentFactor: return Number(value, v => param.DriftTimeAlignmentFactor = (float)v);
                case MethodParameterKeys.IonMobilityType:
                    return Named<IonMobilityType>(value, v => param.IonMobilityType = v);
                default: return false;
            }
        }

        public static MethodKeyOutcome ReadModeParameter(ParameterBase parameter, string key, string value) {
            if (parameter is MsdialDimsParameter) {
                return MethodKeyOutcome.UnknownKey;
            }
            var exclusions = ExcludedMassListLine(parameter, key, value);
            if (!exclusions.IsUnknownKey) {
                return exclusions;
            }

            switch (parameter) {
                case MsdialGcmsParameter gcms:
                    return ReadGcmsSpecificParameter(gcms, key, value);
                case MsdialLcImMsParameter lcimms:
                    return ReadLcImMsSpecificParameter(lcimms, key, value);
                case MsdialImmsParameter imms:
                    return ReadImmsSpecificParameter(imms, key, value);
                case MsdialLcmsParameter lcms:
                    return ReadLcmsSpecificParameter(lcms, key, value);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome ReadLcmsSpecificParameter(MsdialLcmsParameter lcms, string key, string value) {
            var correction = ReadAutomaticRtCorrectionParameter(lcms, key, value);
            if (!correction.IsUnknownKey) {
                return correction;
            }
            var entropy = MsmsEntropyCleanupLine(lcms.ChromDecBaseParam, key, value);
            if (!entropy.IsUnknownKey) {
                return entropy;
            }
            switch (CanonicalKey(key)) {
                case MethodParameterKeys.MassRecalibration:
                    return MassRecalibrationLine(key, value, v => lcms.MassRecalibrationParam.IsEnabled = v);
                case MethodParameterKeys.MassRecalibrationSearchWindowPpm:
                    return MassRecalibrationSearchWindowLine(key, value, v => lcms.MassRecalibrationParam.SearchPpm = v);
                case MethodParameterKeys.MassRecalibrationMinimumCorrectionPpm:
                    return MassRecalibrationMinimumCorrectionLine(key, value, v => lcms.MassRecalibrationParam.MinimumCorrectionPpm = v);
                // LC-MS file processing alone sizes its per-file threads from this, so the other modes do not read it.
                // 0 is the automatic budget, as a file without the key gets; a negative count is refused.
                case MethodParameterKeys.ThreadsPerFile:
                    return Count(value, v => {
                        if (v < 0) throw new FormatException($"Threads per file must be 0 (automatic) or positive, not {v}.");
                        lcms.ProcessBaseParam.ThreadsPerFile = v;
                    });
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        public static string BlankFilteringConflict(Func<string, string> used) {
            var mode = used(BlankFilteringKey);
            var foldChange = used(FoldChangeForBlankFilteringKey);
            var sampleMax = used(SampleMaxOverBlankAverageKey);
            var sampleAverage = used(SampleAverageOverBlankAverageKey);
            if (sampleMax != null && sampleAverage != null) {
                return $"'{SampleMaxOverBlankAverageKey}: {sampleMax}' and '{SampleAverageOverBlankAverageKey}: {sampleAverage}' choose different blank filtering comparisons. Write only one of them.";
            }
            var (shorthandKey, shorthandValue, shorthandMode) = sampleMax != null
                ? (SampleMaxOverBlankAverageKey, sampleMax, BlankFiltering.SampleMaxOverBlankAve)
                : (SampleAverageOverBlankAverageKey, sampleAverage, BlankFiltering.SampleAveOverBlankAve);
            if (shorthandValue is null) {
                return null;
            }
            var meaning = $"'{shorthandKey}: {shorthandValue}' is shorthand for '{BlankFilteringKey}: {shorthandMode}' with '{FoldChangeForBlankFilteringKey}: {shorthandValue}'";
            if (mode != null && (BlankFiltering)Enum.Parse(typeof(BlankFiltering), mode, true) != shorthandMode) {
                return $"'{BlankFilteringKey}: {mode}' and '{shorthandKey}: {shorthandValue}' choose different blank filtering comparisons; {meaning}. Remove one of them.";
            }
            if (foldChange != null && ParseFloat(foldChange) != ParseFloat(shorthandValue)) {
                return $"'{FoldChangeForBlankFilteringKey}: {foldChange}' and '{shorthandKey}: {shorthandValue}' set different fold changes; {meaning}. Remove one of them.";
            }
            return null;

            float ParseFloat(string text) => (float)double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        public const string BlankFilteringKey = "Blank filtering";
        public const string FoldChangeForBlankFilteringKey = "Fold change for blank filtering";
        public const string SampleMaxOverBlankAverageKey = "Sample max / blank average";
        public const string SampleAverageOverBlankAverageKey = "Sample average / blank average";

        // Tail spikes and ladder noise are removed in LC-MS only (PeakSpottingCore, LadderNoiseRowCleanup), and divided rows
        // are joined there only (LcmsPeakJoiner).
        private static readonly HashSet<string> LcmsOnlyKeys = new HashSet<string>(StringComparer.Ordinal) {
            MethodParameterKeys.RemoveTailingPeakArtifacts,
            MethodParameterKeys.TailingPeakCleanupStrength,
            MethodParameterKeys.TailingPeakMaximumHeight,
            MethodParameterKeys.TailingPeakMaximumProminence,
            MethodParameterKeys.TailingPeakMaximumWidth,
            MethodParameterKeys.TailingPeakMaximumDistance,
            MethodParameterKeys.TailingPeakMinimumDecline,
            MethodParameterKeys.TailingPeakMinimumRawSupport,
            MethodParameterKeys.RemoveLadderNoise,
            MethodParameterKeys.LadderNoiseMinimumRatioToRipples,
            MethodParameterKeys.LadderNoiseMaximumProminence,
            MethodParameterKeys.LadderNoiseRippleWindow,
            MethodParameterKeys.LadderNoiseMinimumRipples,
            MethodParameterKeys.RemoveRegularLadders,
            MethodParameterKeys.RegularLadderMinimumPeaks,
            MethodParameterKeys.RegularLadderMaximumSpacingVariation,
            MethodParameterKeys.RemoveLadderNoiseAtAlignment,
            MethodParameterKeys.AlignmentLadderNoiseMaximumRise,
            MethodParameterKeys.AlignmentLadderNoiseMaximumFiles,
            MethodParameterKeys.AlignmentLadderNoiseMinimumRows,
            MethodParameterKeys.JoinDividedRowsAtAlignment,
        };

        public static MethodKeyOutcome ReadCommonParameter(ParameterBase param, string method, string value) {
            if (value.IsEmptyOrNull()) return false;
            if (method.IsEmptyOrNull()) return false;
            method = CanonicalKey(method);
            if (LcmsOnlyKeys.Contains(method) && (!(param is MsdialLcmsParameter) || param is MsdialLcImMsParameter)) {
                return MethodKeyOutcome.NotApplicable;
            }
            var valueLower = value.ToLowerInvariant();
            switch (method) {
                //Data type
                case "ms1 data type":
                    if (valueLower == "centroid" || valueLower == "profile")
                        param.MSDataType = (MSDataType)Enum.Parse(typeof(MSDataType), valueLower, true);
                    return true;

                case "ms2 data type":
                    if (valueLower == "centroid" || valueLower == "profile")
                        param.MS2DataType = (MSDataType)Enum.Parse(typeof(MSDataType), valueLower, true);
                    return true;

                case "ion mode":
                    if (valueLower == "positive" || valueLower == "negative")
                        param.IonMode = (IonMode)Enum.Parse(typeof(IonMode), valueLower, true);
                    return true;

                case "collision type":
                    // EAD is the instrument name for the EIEIO collision type in MS-DIAL.
                    var collisionName = value.Trim();
                    if (string.Equals(collisionName, "EAD", StringComparison.OrdinalIgnoreCase)) {
                        collisionName = nameof(CollisionType.EIEIO);
                    }
                    if (!Enum.TryParse(collisionName, true, out CollisionType collisionType)
                        || !Enum.IsDefined(typeof(CollisionType), collisionType)) {
                        return MethodKeyOutcome.UnusableValue;
                    }
                    param.CollistionType = collisionType;
                    param.LipidQueryContainer.CollisionType = collisionType;
                    return MethodKeyOutcome.Applied;

                case "target omics":
                    if (valueLower == "metabolomics" || valueLower == "lipidomics")
                        param.TargetOmics = (TargetOmics)Enum.Parse(typeof(TargetOmics), valueLower, true);
                    return true;

                case "acquisition type":
                    if (valueLower == "dda" || valueLower == "swath" || valueLower == "aif")
#pragma warning disable CS0618 // Type or member is obsolete
                        // ProjectBaseParameter.AcquisitionType is obsolete, but is used because it is not possible to set the AcquisitionType of individual files in the Console application.
                        param.ProjectParam.AcquisitionType = (AcquisitionType)Enum.Parse(typeof(AcquisitionType), valueLower, true);
#pragma warning restore CS0618 // Type or member is obsolete
                    return true;

                //{ GCMS, LCMS, IMMS, LCIMMS, IFMS, IIMMS, IDIMS, }
                case "machine category":
                    if (value == "GCMS" || value == "LCMS" || value == "IMMS" || value == "LCIMMS" || value == "IFMS" || value == "IIMMS" || value == "IDIMS")
                        param.ProjectParam.MachineCategory = (MachineCategory)Enum.Parse(typeof(MachineCategory), valueLower, true);
                    return true;

                case "solvent type":
                    if (value == "CH3COONH4" || value == "HCOONH4" || value == "NH4HCO3")
                        param.LipidQueryContainer.SolventType = (SolventType)Enum.Parse(typeof(SolventType), valueLower, true);
                    return true;

                case "searched lipid class":
                    if (!value.IsEmptyOrNull()) {
                        param.LipidQueryContainer = new LipidQueryBean() {
                            SolventType = SolventType.CH3COONH4,
                            LbmQueries = LbmQueryParcer.GetLbmQueries(isLabUseOnly: param.IsLabPrivate)
                        };

                        param.LipidQueryContainer.LbmQueries = param.LipidQueryContainer.LbmQueries.Where(n => n.IonMode == param.IonMode).ToList();
                        foreach (var l in param.LipidQueryContainer.LbmQueries) l.IsSelected = false;

                        var aStrings = value.Split(';');
                        foreach (var lipidString in aStrings) {
                            if (lipidString.Split(' ').Length >= 2) {
                                var lipidclass = lipidString.Split(' ')[0];
                                var adducttype = lipidString.Split(' ')[1];
                                if (!Enum.IsDefined(typeof(LbmClass), lipidclass)) continue;
                                var adductObj = AdductIon.GetAdductIon(adducttype);
                                if (!adductObj.FormatCheck) continue;

                                foreach (var l in param.LipidQueryContainer.LbmQueries) {
                                    if (l.LbmClass.ToString() == lipidclass && adductObj.ToString() == l.AdductType.ToString()) {
                                        l.IsSelected = true;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    return true;

                //File paths
                case "msp file path": param.MspFilePath = value; return true;
                case "lbm file path": param.LbmFilePath = value; return true;
                case "text db file path": param.TextDBFilePath = value; return true;
                case "isotope text db file path": param.IsotopeTextDBFilePath = value; return true;
                case "compounds library file path for target detection": param.CompoundListInTargetModePath = value; return true;
                // Only the path is read here. The library is loaded by RetentionTimeCorrectionProcess,
                // from the path as it stands when the run starts; see LoadStandards there for why.
                case "compounds library file path for rt correction": param.CompoundListForRtCorrectionPath = value; return true;
                case "rt correction peak selection file path": param.ReferenceFileParam.RtCorrectionPeakSelectionFilePath = value; return true;

                // Private version
                case "is private version of tada":
                    return TrueOrFalse(valueLower, v => param.IsLabPrivateVersionTada = v);
                case "is private version":
                    return TrueOrFalse(valueLower, v => param.IsLabPrivate = v);

                //Data correction
                case MethodParameterKeys.RetentionTimeBegin: return Number(valueLower, v => param.RetentionTimeBegin = (float)v);
                case MethodParameterKeys.RetentionTimeEnd: return Number(valueLower, v => param.RetentionTimeEnd = (float)v);
                case MethodParameterKeys.Ms1MassRangeBegin: return Number(valueLower, v => param.MassRangeBegin = (float)v);
                case MethodParameterKeys.Ms1MassRangeEnd: return Number(valueLower, v => param.MassRangeEnd = (float)v);
                case MethodParameterKeys.Ms2MassRangeBegin: return Number(valueLower, v => param.Ms2MassRangeBegin = (float)v);
                case MethodParameterKeys.Ms2MassRangeEnd: return Number(valueLower, v => param.Ms2MassRangeEnd = (float)v);
                case MethodParameterKeys.AccuracyType:
                    return Named<AccuracyType>(value, v => param.AccuracyType = v);

                //Centroid parameters
                case MethodParameterKeys.Ms1ToleranceForCentroid: return Number(valueLower, v => param.CentroidMs1Tolerance = (float)v);
                case MethodParameterKeys.Ms2ToleranceForCentroid: return Number(valueLower, v => param.CentroidMs2Tolerance = (float)v);

                //Peak detection param
                case MethodParameterKeys.SmoothingMethod:
                    return Named<SmoothingMethod>(value, v => param.SmoothingMethod = v);
                case MethodParameterKeys.SmoothingLevel: return Count(valueLower, v => param.SmoothingLevel = v);
                case "average peak width": return Count(valueLower, v => param.AveragePeakWidth = v);
                case MethodParameterKeys.MinimumPeakWidth: return Count(valueLower, v => param.MinimumDatapoints = v);
                case MethodParameterKeys.MinimumPeakHeight: return Count(valueLower, v => param.MinimumAmplitude = v);
                case MethodParameterKeys.RemoveTailingPeakArtifacts: return TrueOrFalse(valueLower, v => param.RemoveTailingPeakArtifacts = v);
                case MethodParameterKeys.TailingPeakCleanupStrength:
                    return Named<TailingPeakCleanupStrength>(value, v => param.TailingPeakCleanupStrength = v);
                case MethodParameterKeys.TailingPeakMaximumHeight: return NumberFrom(0d, TailingPeakCleanupOptions.PercentUpperBound, valueLower, v => param.PeakPickBaseParam.TailingPeakMaxHeightPercent = v);
                case MethodParameterKeys.TailingPeakMaximumProminence: return NumberFrom(0d, TailingPeakCleanupOptions.PercentUpperBound, valueLower, v => param.PeakPickBaseParam.TailingPeakMaxProminencePercent = v);
                case MethodParameterKeys.TailingPeakMaximumWidth: return NumberFrom(0d, TailingPeakCleanupOptions.WidthPercentUpperBound, valueLower, v => param.PeakPickBaseParam.TailingPeakMaxWidthPercent = v);
                case MethodParameterKeys.TailingPeakMaximumDistance: return NumberFrom(0d, TailingPeakCleanupOptions.DistanceUpperBound, valueLower, v => param.PeakPickBaseParam.TailingPeakMaxDistance = v);
                case MethodParameterKeys.TailingPeakMinimumDecline: return NumberFrom(0d, TailingPeakCleanupOptions.PercentUpperBound, valueLower, v => param.PeakPickBaseParam.TailingPeakMinDeclinePercent = v);
                case MethodParameterKeys.TailingPeakMinimumRawSupport: return NumberFrom(0d, TailingPeakCleanupOptions.RawSupportUpperBound, valueLower, v => param.PeakPickBaseParam.TailingPeakMinRawSupport = v);
                case MethodParameterKeys.RemoveLadderNoise: return TrueOrFalse(valueLower, v => param.PeakPickBaseParam.RemoveLadderNoise = v);
                case MethodParameterKeys.LadderNoiseMinimumRatioToRipples: return NumberFrom(LadderNoiseCleanupOptions.MinRippleRatioLowerBound, LadderNoiseCleanupOptions.MinRippleRatioUpperBound, valueLower, v => param.PeakPickBaseParam.LadderNoiseMinRippleRatio = v);
                case MethodParameterKeys.LadderNoiseMaximumProminence: return NumberFrom(LadderNoiseCleanupOptions.MaxProminencePercentLowerBound, LadderNoiseCleanupOptions.MaxProminencePercentUpperBound, valueLower, v => param.PeakPickBaseParam.LadderNoiseMaxProminencePercent = v);
                case MethodParameterKeys.LadderNoiseRippleWindow: return CountFrom(LadderNoiseCleanupOptions.RippleWindowLowerBound, LadderNoiseCleanupOptions.RippleWindowUpperBound, valueLower, v => param.PeakPickBaseParam.LadderNoiseRippleWindow = v);
                case MethodParameterKeys.LadderNoiseMinimumRipples: return CountFrom(LadderNoiseCleanupOptions.MinRipplesLowerBound, LadderNoiseCleanupOptions.MinRipplesUpperBound, valueLower, v => param.PeakPickBaseParam.LadderNoiseMinRipples = v);
                case MethodParameterKeys.RemoveRegularLadders: return TrueOrFalse(valueLower, v => param.PeakPickBaseParam.RemoveRegularLadders = v);
                case MethodParameterKeys.RegularLadderMinimumPeaks: return CountFrom(LadderNoiseCleanupOptions.MinRegularPeaksLowerBound, LadderNoiseCleanupOptions.MinRegularPeaksUpperBound, valueLower, v => param.PeakPickBaseParam.RegularLadderMinPeaks = v);
                case MethodParameterKeys.RegularLadderMaximumSpacingVariation: return NumberFrom(LadderNoiseCleanupOptions.MaxSpacingVariationPercentLowerBound, LadderNoiseCleanupOptions.MaxSpacingVariationPercentUpperBound, valueLower, v => param.PeakPickBaseParam.RegularLadderMaxSpacingVariationPercent = v);
                case MethodParameterKeys.MassSliceWidth: return Number(valueLower, v => param.MassSliceWidth = (float)v);
                case MethodParameterKeys.MaxChargeNumber: return Count(valueLower, v => param.MaxChargeNumber = v);
                case MethodParameterKeys.SearchedAdductIons: return SearchedAdductIons(value, adducts => param.SearchedAdductIons = adducts);




                //Deconvolution
                case MethodParameterKeys.SigmaWindowValue: return Number(valueLower, v => param.SigmaWindowValue = (float)v);
                case MethodParameterKeys.AmplitudeCutOff: return Number(valueLower, v => param.ChromDecBaseParam.AmplitudeCutoff = (float)v);
                case MethodParameterKeys.RelativeAmplitudeCutOff: return Number(valueLower, v => param.ChromDecBaseParam.RelativeAmplitudeCutoff = (float)v);
                case MethodParameterKeys.KeepIsotopeRange: return Number(valueLower, v => param.KeptIsotopeRange = (float)v);
                case MethodParameterKeys.ExcludeAfterPrecursor: return TrueOrFalse(valueLower, v => param.RemoveAfterPrecursor = v);
                case MethodParameterKeys.KeepOriginalPrecursorIsotopes: return TrueOrFalse(valueLower, v => param.KeepOriginalPrecursorIsotopes = v);
                case "target ce": return Number(valueLower, v => param.TargetCE = v);

                //Identification
                case "rt tolerance for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.RtTolerance = (float)v);
                case "ri tolerance for msp-based annotation":
                case "ri tolerance for identification":
                case "retention index tolerance for identification":
                    return Number(valueLower, v => param.MspSearchParam.RiTolerance = (float)v);
                case "ccs tolerance for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.CcsTolerance = (float)v);
                case "mass range begin for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.MassRangeBegin = (float)v);
                case "mass range end for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.MassRangeEnd = (float)v);
                // Percent of the base peak, as the GUI shows it (MsRefSearchParameterBaseViewModel stores value / 100) and as
                // this key meant when it was added in 2020, when DataAccess applied the cutoff times 0.01. Since 2021
                // DataAccess applies RelativeAmpCutoff as a fraction, so the key is divided here: read verbatim, the
                // 0.1 of the GC-MS demo methods cut every measured EI spectrum at 10% of its base peak.
                case "relative amplitude cutoff for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.RelativeAmpCutoff = (float)(v / 100d));
                case "absolute amplitude cutoff for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.AbsoluteAmpCutoff = (float)v);
                case "weighted dot product cutoff for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.SquaredWeightedDotProductCutOff = (float)v);
                case "simple dot product cutoff for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.SquaredSimpleDotProductCutOff = (float)v);
                case "reverse dot product cutoff for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.SquaredReverseDotProductCutOff = (float)v);
                case "weighted dot product cutoff":
                case "square root of weighted dot product cutoff for msp-based annotation":
                    return Number(valueLower, v => param.MspSearchParam.WeightedDotProductCutOff = (float)v);
                case "simple dot product cutoff":
                case "square root of simple dot product cutoff for msp-based annotation":
                    return Number(valueLower, v => param.MspSearchParam.SimpleDotProductCutOff = (float)v);
                case "reverse dot product cutoff":
                case "square root of reverse dot product cutoff for msp-based annotation":
                    return Number(valueLower, v => param.MspSearchParam.ReverseDotProductCutOff = (float)v);
                case "matched peaks percentage cutoff":
                case "matched peaks percentage cutoff for msp-based annotation":
                    return Number(valueLower, v => param.MspSearchParam.MatchedPeaksPercentageCutOff = (float)v);
                case "minimum spectrum match":
                case "minimum spectrum match for msp-based annotation":
                    return Number(valueLower, v => param.MspSearchParam.MinimumSpectrumMatch = (float)v);
                case "total score cutoff for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.TotalScoreCutoff = (float)v);
                case "ms1 tolerance for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.Ms1Tolerance = (float)v);
                case "ms2 tolerance for msp-based annotation": return Number(valueLower, v => param.MspSearchParam.Ms2Tolerance = (float)v);
                case "use retention information for msp-based annotation scoring": return TrueOrFalse(valueLower, v => param.MspSearchParam.IsUseTimeForAnnotationScoring = v);
                case "use retention information for msp-based annotation filtering": return TrueOrFalse(valueLower, v => param.MspSearchParam.IsUseTimeForAnnotationFiltering = v);
                case "use ccs for msp-based annotation scoring": return TrueOrFalse(valueLower, v => param.MspSearchParam.IsUseCcsForAnnotationScoring = v);
                case "use ccs for msp-based annotation filtering": return TrueOrFalse(valueLower, v => param.MspSearchParam.IsUseCcsForAnnotationFiltering = v);
                case "only report top hit for msp-based annotation": return TrueOrFalse(valueLower, v => param.OnlyReportTopHitInMspSearch = v);
                case MethodParameterKeys.ExecuteAnnotationProcessOnlyForAlignmentFile:
                    return TrueOrFalse(valueLower, v => param.IsIdentificationOnlyPerformedForAlignmentFile = v);

                //Identification
                case "rt tolerance for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.RtTolerance = (float)v);
                case "ri tolerance for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.RiTolerance = (float)v);
                case "ccs tolerance for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.CcsTolerance = (float)v);
                case "mass range begin for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.MassRangeBegin = (float)v);
                case "mass range end for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.MassRangeEnd = (float)v);
                // Percent of the base peak, as for the MSP key above.
                case "relative amplitude cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.RelativeAmpCutoff = (float)(v / 100d));
                case "absolute amplitude cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.AbsoluteAmpCutoff = (float)v);
                case "weighted dot product cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.SquaredWeightedDotProductCutOff = (float)v);
                case "simple dot product cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.SquaredSimpleDotProductCutOff = (float)v);
                case "reverse dot product cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.SquaredReverseDotProductCutOff = (float)v);
                case "square root of weighted dot product cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.WeightedDotProductCutOff = (float)v);
                case "square root of simple dot product cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.SimpleDotProductCutOff = (float)v);
                case "square root of reverse dot product cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.ReverseDotProductCutOff = (float)v);
                case "matched peaks percentage cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.MatchedPeaksPercentageCutOff = (float)v);
                case "minimum spectrum match for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.MinimumSpectrumMatch = (float)v);
                case "total score cutoff for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.TotalScoreCutoff = (float)v);
                case "ms1 tolerance for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.Ms1Tolerance = (float)v);
                case "ms2 tolerance for lbm-based annotation": return Number(valueLower, v => param.LbmSearchParam.Ms2Tolerance = (float)v);
                case "use retention information for lbm-based annotation scoring": return TrueOrFalse(valueLower, v => param.LbmSearchParam.IsUseTimeForAnnotationScoring = v);
                case "use retention information for lbm-based annotation filtering": return TrueOrFalse(valueLower, v => param.LbmSearchParam.IsUseTimeForAnnotationFiltering = v);
                case "use ccs for lbm-based annotation scoring": return TrueOrFalse(valueLower, v => param.LbmSearchParam.IsUseCcsForAnnotationScoring = v);
                case "use ccs for lbm-based annotation filtering": return TrueOrFalse(valueLower, v => param.LbmSearchParam.IsUseCcsForAnnotationFiltering = v);
                case "execute annotation process only for alignment file for lbm-based annotation": return TrueOrFalse(valueLower, v => param.IsIdentificationOnlyPerformedForAlignmentFile = v);


                //Post identification
                case "rt tolerance for text-based annotation": return Number(valueLower, v => param.TextDbSearchParam.RtTolerance = (float)v);
                case "ri tolerance for text-based annotation": return Number(valueLower, v => param.TextDbSearchParam.RiTolerance = (float)v);
                case "ccs tolerance for text-based annotation": return Number(valueLower, v => param.TextDbSearchParam.CcsTolerance = (float)v);
                case "total score cutoff for text-based annotation": return Number(valueLower, v => param.TextDbSearchParam.TotalScoreCutoff = (float)v);
                case "accurate ms1 tolerance for text-based annotation": return Number(valueLower, v => param.TextDbSearchParam.Ms1Tolerance = (float)v);
                case "use retention information for text-based annotation scoring": return TrueOrFalse(valueLower, v => param.TextDbSearchParam.IsUseTimeForAnnotationScoring = v);
                case "use retention information for text-based annotation filtering": return TrueOrFalse(valueLower, v => param.TextDbSearchParam.IsUseTimeForAnnotationFiltering = v);
                case "use ccs for text-based annotation scoring": return TrueOrFalse(valueLower, v => param.TextDbSearchParam.IsUseCcsForAnnotationScoring = v);
                case "use ccs for text-based annotation filtering": return TrueOrFalse(valueLower, v => param.TextDbSearchParam.IsUseCcsForAnnotationFiltering = v);
                case "only report top hit for text-based annotation": return TrueOrFalse(valueLower, v => param.OnlyReportTopHitInTextDBSearch = v);

                //Alignment parameters setting
                case MethodParameterKeys.AlignmentReferenceFileId: return Count(valueLower, v => param.AlignmentReferenceFileID = v);
                case MethodParameterKeys.RetentionTimeToleranceForAlignment: return Number(valueLower, v => param.RetentionTimeAlignmentTolerance = (float)v);
                case MethodParameterKeys.RetentionTimeFactorForAlignment: return Number(valueLower, v => param.RetentionTimeAlignmentFactor = (float)v);
                // Never assigned for GC-MS, whose alignment reads its own keys. A caller reports these lines by
                // IsGcmsLegacySpectrumSimilarityKey before it gets here; one that does not is told the key is
                // unknown rather than given the legacy value.
                case MethodParameterKeys.SpectrumSimilarityToleranceForAlignment:
                    return param is MsdialGcmsParameter
                        ? MethodKeyOutcome.UnknownKey
                        : Number(valueLower, v => param.SpectrumSimilarityAlignmentTolerance = (float)v);
                case MethodParameterKeys.SpectrumSimilarityFactorForAlignment:
                    return param is MsdialGcmsParameter
                        ? MethodKeyOutcome.UnknownKey
                        : Number(valueLower, v => param.SpectrumSimilarityAlignmentFactor = (float)v);
                case MethodParameterKeys.Ms1ToleranceForAlignment: return Number(valueLower, v => param.Ms1AlignmentTolerance = (float)v);
                case MethodParameterKeys.Ms1FactorForAlignment: return Number(valueLower, v => param.Ms1AlignmentFactor = (float)v);
                case MethodParameterKeys.ForceInsertPeaksInGapFilling: return TrueOrFalse(valueLower, v => param.IsForceInsertForGapFilling = v);
                case MethodParameterKeys.UseReferenceMatchedPeaksOnlyForAlignment: return TrueOrFalse(valueLower, v => param.AlignmentBaseParam.UseRefMatchedPeaksOnly = v);
                case MethodParameterKeys.JoinDividedRowsAtAlignment: return TrueOrFalse(valueLower, v => param.AlignmentBaseParam.JoinDividedRows = v);
                case MethodParameterKeys.RemoveLadderNoiseAtAlignment: return TrueOrFalse(valueLower, v => param.AlignmentBaseParam.RemoveLadderNoise = v);
                case MethodParameterKeys.AlignmentLadderNoiseMaximumRise: return NumberFrom(LadderNoiseRowCleanupOptions.MaxRisePercentLowerBound, LadderNoiseRowCleanupOptions.MaxRisePercentUpperBound, valueLower, v => param.AlignmentBaseParam.LadderNoiseMaxRisePercent = v);
                case MethodParameterKeys.AlignmentLadderNoiseMaximumFiles: return CountFrom(LadderNoiseRowCleanupOptions.MaxFilesLowerBound, LadderNoiseRowCleanupOptions.MaxFilesUpperBound, valueLower, v => param.AlignmentBaseParam.LadderNoiseMaxFiles = v);
                case MethodParameterKeys.AlignmentLadderNoiseMinimumRows: return CountFrom(LadderNoiseRowCleanupOptions.MinRowsLowerBound, LadderNoiseRowCleanupOptions.MinRowsUpperBound, valueLower, v => param.AlignmentBaseParam.LadderNoiseMinRows = v);
                case MethodParameterKeys.TogetherWithAlignment: return TrueOrFalse(valueLower, v => param.TogetherWithAlignment = v);
                case MethodParameterKeys.ExportAsMztabMFormat: return TrueOrFalse(valueLower, v => param.IsExportedAsMzTabM = v);

                //Filtering
                case MethodParameterKeys.PeakCountFilter: return Number(valueLower, v => param.PeakCountFilter = (float)v);
                case MethodParameterKeys.NPercentDetectedInOneGroup: return Number(valueLower, v => param.NPercentDetectedInOneGroup = (float)v);
                case MethodParameterKeys.RemoveFeatureBasedOnPeakHeightFoldChange: return TrueOrFalse(valueLower, v => param.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = v);
                // "Blank filtering" and "Fold change for blank filtering" are the settings. The two ratio keys are
                // shorthand for both at once; BlankFilteringConflict refuses a file whose lines disagree.
                case MethodParameterKeys.BlankFiltering:
                    return Enum.TryParse(value, true, out BlankFiltering blankFiltering) && Enum.IsDefined(typeof(BlankFiltering), blankFiltering)
                        ? Assign(blankFiltering, v => param.BlankFiltering = v)
                        : MethodKeyOutcome.UnusableValue;
                case MethodParameterKeys.FoldChangeForBlankFiltering: return Number(valueLower, v => param.FoldChangeForBlankFiltering = (float)v);
                case "sample max / blank average":
                    return Number(valueLower, v => {
                        param.BlankFiltering = BlankFiltering.SampleMaxOverBlankAve;
                        param.FoldChangeForBlankFiltering = (float)v;
                    });
                case "sample average / blank average":
                    return Number(valueLower, v => {
                        param.BlankFiltering = BlankFiltering.SampleAveOverBlankAve;
                        param.FoldChangeForBlankFiltering = (float)v;
                    });
                case MethodParameterKeys.KeepReferenceMatchedMetabolites: return TrueOrFalse(valueLower, v => param.IsKeepRefMatchedMetaboliteFeatures = v);
                case MethodParameterKeys.KeepSuggestedMetabolites: return TrueOrFalse(valueLower, v => param.IsKeepSuggestedMetaboliteFeatures = v);
                case MethodParameterKeys.KeepRemovableFeaturesAndAssignedTagForChecking: return TrueOrFalse(valueLower, v => param.IsKeepRemovableFeaturesAndAssignedTagForChecking = v);
                case "replace true zero values with 1/2 of minimum peak height over all samples": return TrueOrFalse(valueLower, v => param.IsReplaceTrueZeroValuesWithHalfOfMinimumPeakHeightOverAllSamples = v);

                //Retentiontime correction
                case MethodParameterKeys.ExecuteRtCorrection: return TrueOrFalse(valueLower, v => param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExcuteRtCorrection = v);
                case "rt correction with smoothing for rt diff": return TrueOrFalse(valueLower, v => param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.doSmoothing = v);
                case "user setting intercept": return Number(valueLower, v => param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.UserSettingIntercept = (float)v);
                case "rt diff calc method":
                    if (valueLower == "sampleminussampleaverage" || valueLower == "sampleminusreference")
                        param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.RtDiffCalcMethod = (RtDiffCalcMethod)Enum.Parse(typeof(RtDiffCalcMethod), valueLower, true);
                    return true;
                case "interpolation method":
                    if (valueLower == "linear")
                        param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.InterpolationMethod = InterpolationMethod.Linear;
                    return true;
                case "extrapolation method (begin)":
                    if (valueLower == "usersetting" || valueLower == "firstpoint" || valueLower == "linearextrapolation")
                        param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExtrapolationMethodBegin = (ExtrapolationMethodBegin)Enum.Parse(typeof(ExtrapolationMethodBegin), valueLower, true);
                    return true;
                case "extrapolation method (end)":
                    if (valueLower == "lastpoint" || valueLower == "linearextrapolation")
                        param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExtrapolationMethodEnd = (ExtrapolationMethodEnd)Enum.Parse(typeof(ExtrapolationMethodEnd), valueLower, true);
                    return true;
                case "rt correction peak selection mode":
                    if (Enum.TryParse(valueLower, true, out RetentionTimeCorrectionPeakSelectionMode peakSelectionMode))
                        param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.PeakSelectionMode = peakSelectionMode;
                    return true;
                case "rt correction peak selection rt weight":
                    return Number(valueLower, v => {
                        if (v < 0d || v > 1d) throw new FormatException($"Peak selection RT weight must be between 0 and 1, not {v}.");
                        param.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.PeakSelectionRtWeight = v;
                    });

                //Isotope tracking setting
                case "tracking isotope label": return TrueOrFalse(valueLower, v => param.TrackingIsotopeLabels = v);
                case "set fully labeled reference file": return TrueOrFalse(valueLower, v => param.SetFullyLabeledReferenceFile = v);
                case "non labeled reference id": return Count(valueLower, v => param.NonLabeledReferenceID = v);
                case "fully labeled reference id": return Count(valueLower, v => param.FullyLabeledReferenceID = v);
                // ParameterBase writes "Number of threads" into every exported method file,
                // but nothing read it back, so a method file could describe a thread count
                // it could never request and every Console run stayed on the default of 2.
                case MethodParameterKeys.NumberOfThreads:
                    // A thread count of zero or less is refused rather than ignored. ProcessRunner
                    // now throws on a non-positive count, so accepting it here only moves the
                    // failure to a place with less context about where the number came from.
                    return Count(valueLower, v => {
                        if (v <= 0) throw new FormatException($"Number of threads must be positive, not {v}.");
                        param.NumThreads = v;
                    });
                case "isotope tracking dictionary id": return Count(valueLower, v => param.IsotopeTrackingDictionary.SelectedID = v);

                //CorrDec settings
                case "corrdec execute":
                    return TrueOrFalse(valueLower, v => param.CorrDecParam.CanExcute = v);
                case "corrdec ms2 tolerance":
                    return Number(valueLower, v => param.CorrDecParam.MS2Tolerance = (float)v);
                case "corrdec minimum ms2 peak height":
                    return Count(valueLower, v => param.CorrDecParam.MinMS2Intensity = v);
                case "corrdec minimum number of detected samples":
                    return Count(valueLower, v => param.CorrDecParam.MinNumberOfSample = v);
                case "corrdec exclude highly correlated spots":
                    return Number(valueLower, v => param.CorrDecParam.MinCorr_MS1 = (float)v);
                case "corrdec minimum correlation coefficient (ms2)":
                    return Number(valueLower, v => param.CorrDecParam.MinCorr_MS2 = (float)v);
                case "corrdec margin 1 (target precursor)":
                    return Number(valueLower, v => param.CorrDecParam.CorrDiff_MS1 = (float)v);
                case "corrdec margin 2 (coeluted precursor)":
                    return Number(valueLower, v => param.CorrDecParam.CorrDiff_MS2 = (float)v);
                case "corrdec minimum detected rate":
                    return Number(valueLower, v => param.CorrDecParam.MinDetectedPercentToVisualize = (float)v);
                case "corrdec minimum ms2 relative intensity":
                    return Number(valueLower, v => param.CorrDecParam.MinMS2RelativeIntensity = (float)v);
                case "corrdec remove peaks larger than precursor":
                    return TrueOrFalse(valueLower, v => param.CorrDecParam.CorrDecRemoveAfterPrecursor = v);
                default: return false;
            }
        }
    }
}
