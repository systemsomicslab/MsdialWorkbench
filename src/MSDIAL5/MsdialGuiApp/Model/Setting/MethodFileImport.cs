using CompMs.Common.DataObj.Property;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialIntegrate.Parser;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static CompMs.MsdialIntegrate.Parser.MethodParameterReader;

namespace CompMs.App.Msdial.Model.Setting;

internal static class MethodFileImport
{
    // A binding is registered only for a setting this screen can apply. Parsing populates
    // a separate parameter object, and only explicitly read keys change the live editors.
    internal static IReadOnlyList<string> Apply(string path, MethodSettingModel settings) {
        var current = settings.Storage.Parameter;
        ParameterBase parameter = current switch
        {
            MsdialGcmsParameter => new MsdialGcmsParameter(),
            MsdialLcImMsParameter => new MsdialLcImMsParameter(),
            MsdialLcmsParameter => new MsdialLcmsParameter(),
            MsdialImmsParameter => new MsdialImmsParameter(),
            MsdialDimsParameter => new MsdialDimsParameter(),
            _ => throw new InvalidDataException("This analysis mode does not support importing a method file."),
        };
        var bindings = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);
        var updates = new List<(string Key, Action Apply)>();
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();

        void Register(string name, Action update) => bindings.Add(name, update);

        string ResolvePath(string value) =>
            Path.IsPathRooted(value) ? value : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, value));

        var peak = settings.PeakDetectionSettingModel switch
        {
            PeakDetectionSettingModel { IsReadOnly: false } model => model.PeakPickSettingModel,
            GcmsPeakDetectionSettingModel { IsReadOnly: false } model => model.PeakPickSettingModel,
            _ => null,
        };
        if (peak is not null) {
            Register("retention time begin", () => peak.RetentionTimeBegin = parameter.RetentionTimeBegin);
            Register("retention time end", () => peak.RetentionTimeEnd = parameter.RetentionTimeEnd);
            Register("ms1 mass range begin", () => peak.MassRangeBegin = parameter.MassRangeBegin);
            Register("ms1 mass range end", () => peak.MassRangeEnd = parameter.MassRangeEnd);
            if (parameter is not MsdialGcmsParameter) {
                Register("ms2 mass range begin", () => peak.Ms2MassRangeBegin = parameter.Ms2MassRangeBegin);
                Register("ms2 mass range end", () => peak.Ms2MassRangeEnd = parameter.Ms2MassRangeEnd);
            }
            Register("smoothing method", () => peak.SmoothingMethod = parameter.SmoothingMethod);
            Register("smoothing level", () => peak.SmoothingLevel = parameter.SmoothingLevel);
            Register("minimum peak width", () => peak.MinimumDatapoints = parameter.MinimumDatapoints);
            Register("minimum peak height", () => peak.MinimumAmplitude = parameter.MinimumAmplitude);
            Register("mass slice width", () => peak.MassSliceWidth = parameter.MassSliceWidth);
            Register("mass accuracy", () => peak.CentroidMs1Tolerance = parameter.CentroidMs1Tolerance);
            Register("max charge number", () => peak.MaxChargeNumber = parameter.MaxChargeNumber);
            if (parameter is not MsdialDimsParameter) {
                Register("exclude mass list", () => peak.LoadExcludedMassList(parameter.ExcludedMassList));
                Register("excluded mass list", bindings["exclude mass list"]);
                Register("exclusion mass list", bindings["exclude mass list"]);
            }
        }
        if (settings.PeakDetectionSettingModel is GcmsPeakDetectionSettingModel { IsReadOnly: false } gcPeak) {
            Register("accuracy type", () => gcPeak.AccuracyType = parameter.AccuracyType);
        }

        if (settings.DataCollectionSettingModel is DataCollectionSettingModel { IsReadOnly: false } collection) {
            Register("number of threads", () => collection.NumberOfThreads = parameter.NumThreads);
            if (parameter is MsdialLcmsParameter and not MsdialLcImMsParameter) {
                Register("execute rt correction", () => collection.ExcuteRtCorrection = parameter.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExcuteRtCorrection);
            }
            if (collection.DataCollectionRangeSettings.OfType<DriftTimeCollectionRangeSetting>().FirstOrDefault() is { } drift) {
                if (parameter is MsdialImmsParameter imms) {
                    Register("drift time begin", () => drift.Begin = imms.DriftTimeBegin);
                    Register("drift time end", () => drift.End = imms.DriftTimeEnd);
                }
                if (parameter is MsdialLcImMsParameter lcimms) {
                    Register("drift time begin", () => drift.Begin = lcimms.DriftTimeBegin);
                    Register("drift time end", () => drift.End = lcimms.DriftTimeEnd);
                }
            }
            if (parameter is MsdialLcImMsParameter lcim
                && collection.DataCollectionRangeSettings.OfType<RetentionTimeCollectionRangeSetting>().FirstOrDefault() is { NeedAccumulation: true } rt) {
                Register("accumulated rt range", () => rt.AccumulatedRange = lcim.AccumulatedRtRange);
                Register("accumulated rt ragne", bindings["accumulated rt range"]);
            }
        }
        if (settings.DataCollectionSettingModel is GcmsDataCollectionSettingModel { IsReadOnly: false } gcCollection) {
            Register("number of threads", () => gcCollection.NumberOfThreads = parameter.NumThreads);
        }
        if (settings.MobilitySettingModel is { IsReadOnly: false } mobility) {
            if (parameter is MsdialImmsParameter imms) {
                Register("ion mobility type", () => mobility.IonMobilityType = imms.IonMobilityType);
            }
            if (parameter is MsdialLcImMsParameter lcimms) {
                Register("ion mobility type", () => mobility.IonMobilityType = lcimms.IonMobilityType);
            }
        }
        if (settings.DeconvolutionSettingModel is { IsReadOnly: false } deconvolution) {
            Register("sigma window value", () => deconvolution.SigmaWindowValue = parameter.SigmaWindowValue);
            Register("amplitude cut off", () => deconvolution.AmplitudeCutoff = parameter.AmplitudeCutoff);
            Register("relative amplitude cut off", () => deconvolution.RelativeAmplitudeCutoff = parameter.ChromDecBaseParam.RelativeAmplitudeCutoff);
            Register("keep isotope range", () => deconvolution.KeptIsotopeRange = parameter.KeptIsotopeRange);
            Register("exclude after precursor", () => deconvolution.RemoveAfterPrecursor = parameter.RemoveAfterPrecursor);
            Register("keep original precursor isotopes", () => deconvolution.KeepOriginalPrecurosrIsotopes = parameter.KeepOriginalPrecursorIsotopes);
            if (deconvolution.SupportsMsmsEntropyCleanup) {
                Register("ms/ms entropy cleanup", () => deconvolution.IsDoMsmsEntropyCleanup = parameter.ChromDecBaseParam.IsDoMsmsEntropyCleanup);
                Register("ms/ms maximum spectral entropy", () => deconvolution.MsmsMaxSpectralEntropy = parameter.ChromDecBaseParam.MsmsMaxSpectralEntropy);
                Register("ms/ms entropy cleanup protected percent of base peak", () => deconvolution.MsmsEntropyCleanupProtectedPercentOfBasePeak = parameter.ChromDecBaseParam.MsmsEntropyCleanupProtectedPercentOfBasePeak);
            }
        }
        if (settings.MassRecalibrationSettingModel is { IsReadOnly: false } massRecalibration) {
            Register("mass recalibration", () => massRecalibration.Recalibrate = parameter.MassRecalibrationParam.IsEnabled);
            Register("mass recalibration search window (ppm)", () => massRecalibration.SearchPpm = parameter.MassRecalibrationParam.SearchPpm);
            Register("mass recalibration minimum correction (ppm)", () => massRecalibration.MinimumCorrectionPpm = parameter.MassRecalibrationParam.MinimumCorrectionPpm);
        }
        if (settings.AdductIonSettingModel is { IsReadOnly: false } adducts) {
            Register("searched adduct ions", () => adducts.LoadSearchedAdducts(parameter.SearchedAdductIons));
        }

        void ReferenceFile<T>(IEnumerable<T> files, Func<T, int> id, Action<T> select) where T : class {
            if (files.FirstOrDefault(file => id(file) == parameter.AlignmentReferenceFileID) is { } match) {
                select(match);
            }
            else {
                skipped.Add($"Alignment reference file ID: file {parameter.AlignmentReferenceFileID} is not in the current dataset.");
            }
        }

        void RegisterEqualitySettings(IEnumerable<IPeakEqualityParameterSetting> equality) {
            foreach (var setting in equality) {
                switch (setting) {
                    case RetentionTimeEqualityParameterSetting rt:
                        Register("retention time tolerance for alignment", () => rt.Tolerance = parameter.RetentionTimeAlignmentTolerance);
                        Register("retention time factor for alignment", () => rt.Factor = parameter.RetentionTimeAlignmentFactor);
                        break;
                    case Ms1EqualityParameterSetting ms1:
                        Register("ms1 tolerance for alignment", () => ms1.Tolerance = parameter.Ms1AlignmentTolerance);
                        Register("ms1 factor for alignment", () => ms1.Factor = parameter.Ms1AlignmentFactor);
                        break;
                    case SpectrumSimilarityEqualityParameterSetting ei:
                        Register("spectrum similarity tolerance for alignment", () => ei.Tolerance = parameter.SpectrumSimilarityAlignmentTolerance);
                        Register("spectrum similarity factor for alignment", () => ei.Factor = parameter.SpectrumSimilarityAlignmentFactor);
                        break;
                    case RetentionIndexEqualityParameterSetting ri when parameter is MsdialGcmsParameter gcms:
                        Register("retention index tolerance for alignment", () => ri.Tolerance = gcms.RetentionIndexAlignmentTolerance);
                        Register("retention index alignment tolerance", bindings["retention index tolerance for alignment"]);
                        break;
                    case DriftTimeEqualityParameterSetting drift when parameter is MsdialLcImMsParameter lcimms:
                        Register("drift time alignment tolerance", () => drift.Tolerance = lcimms.DriftTimeAlignmentTolerance);
                        Register("drift time alignment factor", () => drift.Factor = lcimms.DriftTimeAlignmentFactor);
                        break;
                    case DriftTimeEqualityParameterSetting drift when parameter is MsdialImmsParameter imms:
                        Register("drift time alignment tolerance", () => drift.Tolerance = imms.DriftTimeAlignmentTolerance);
                        Register("drift time alignment factor", () => drift.Factor = imms.DriftTimeAlignmentFactor);
                        break;
                }
            }
        }

        if (settings.AlignmentParameterSettingModel is AlignmentParameterSettingModel { IsReadOnly: false } alignment) {
            Register("together with alignment", () => alignment.ShouldRunAlignment = parameter.TogetherWithAlignment);
            Register("force insert peaks in gap filling", () => alignment.IsForceInsertForGapFilling = parameter.IsForceInsertForGapFilling);
            Register("peak count filter", () => alignment.PeakCountFilter = parameter.PeakCountFilter);
            Register("n percent detected in one group", () => alignment.NPercentDetectedInOneGroup = parameter.NPercentDetectedInOneGroup);
            Register("blank filtering", () => alignment.BlankFiltering = parameter.BlankFiltering);
            Register("fold change for blank filtering", () => alignment.FoldChangeForBlankFiltering = parameter.FoldChangeForBlankFiltering);
            Register("remove feature based on peak height fold-change", () => alignment.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = parameter.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange);
            Register("keep reference matched metabolites", () => alignment.IsKeepRefMatchedMetaboliteFeatures = parameter.IsKeepRefMatchedMetaboliteFeatures);
            Register("keep removable features and assigned tag for checking", () => alignment.IsKeepRemovableFeaturesAndAssignedTagForChecking = parameter.IsKeepRemovableFeaturesAndAssignedTagForChecking);
            Register("keep suggested metabolites", () => alignment.IsKeepSuggestedMetaboliteFeatures = parameter.IsKeepSuggestedMetaboliteFeatures);
            RegisterEqualitySettings(alignment.EqualityParameterSettings);
            Register("alignment reference file id", () => ReferenceFile(alignment.AnalysisFiles, file => file.AnalysisFileId, file => alignment.ReferenceFile = file));
            if (alignment.AutomaticRtCorrection is { IsAvailable: true } automatic) {
                var correction = parameter.AlignmentBaseParam.AutomaticRtCorrection;
                Register("execute automatic rt correction for alignment", () => automatic.Execute = correction.Execute);
                Register("automatic rt correction rt bin width", () => automatic.RtBinWidth = correction.RtBinWidth);
                Register("automatic rt correction match rt tolerance", () => automatic.MatchRtTolerance = correction.MatchRtTolerance);
                Register("automatic rt correction minimum anchors", () => automatic.MinimumAnchorCount = correction.MinimumAnchorCount);
                Register("automatic rt correction maximum anchors", () => automatic.MaximumAnchorCount = correction.MaximumAnchorCount);
                Register("automatic rt correction minimum sample coverage", () => automatic.MinimumSampleCoverage = correction.MinimumSampleCoverage);
                Register("automatic rt correction intensity quantile", () => automatic.IntensityQuantile = correction.IntensityQuantile);
                Register("automatic rt correction maximum peak width quantile", () => automatic.MaximumPeakWidthQuantile = correction.MaximumPeakWidthQuantile);
                Register("automatic rt correction minimum signal to noise", () => automatic.MinimumSignalToNoise = correction.MinimumSignalToNoise);
                Register("automatic rt correction minimum gaussian similarity", () => automatic.MinimumGaussianSimilarity = correction.MinimumGaussianSimilarity);
                Register("automatic rt correction minimum ideal slope", () => automatic.MinimumIdealSlope = correction.MinimumIdealSlope);
                Register("automatic rt correction outlier mad threshold", () => automatic.OutlierMadThreshold = correction.OutlierMadThreshold);
                Register("automatic rt correction reference centrality weight", () => automatic.ReferenceCentralityWeight = correction.ReferenceCentralityWeight);
                Register("automatic rt correction interpolate blanks by analytical order", () => automatic.InterpolateBlankByAnalyticalOrder = correction.InterpolateBlankByAnalyticalOrder);
                Register("automatic rt correction local support rt window", () => automatic.LocalSupportRtWindow = correction.LocalSupportRtWindow);
                Register("automatic rt correction anchor mode", () => automatic.AnchorMode = correction.AnchorMode);
                Register("automatic rt correction anchor peak selection mode", () => automatic.AnchorPeakSelectionMode = correction.AnchorPeakSelectionMode);
                Register("automatic rt correction anchor peak selection rt weight", () => automatic.AnchorPeakSelectionRtWeight = correction.AnchorPeakSelectionRtWeight);
                Register("automatic rt correction anchor library file path", () => automatic.AnchorLibraryFilePath = correction.AnchorLibraryFilePath);
                Register("automatic rt correction reference file id", () => {
                    if (automatic.ReferenceChoices.FirstOrDefault(choice => choice.FileId == correction.ReferenceFileId) is { } reference) {
                        automatic.Reference = reference;
                    }
                    else {
                        skipped.Add($"Automatic RT correction reference file ID: file {correction.ReferenceFileId} is not in the current dataset.");
                    }
                });
            }
        }
        if (settings.AlignmentParameterSettingModel is GcmsAlignmentParameterSettingModel { IsReadOnly: false } gcAlignment
            && parameter is MsdialGcmsParameter gc) {
            Register("together with alignment", () => gcAlignment.ShouldRunAlignment = parameter.TogetherWithAlignment);
            Register("force insert peaks in gap filling", () => gcAlignment.IsForceInsertForGapFilling = parameter.IsForceInsertForGapFilling);
            Register("peak count filter", () => gcAlignment.PeakCountFilter = parameter.PeakCountFilter);
            Register("n percent detected in one group", () => gcAlignment.NPercentDetectedInOneGroup = parameter.NPercentDetectedInOneGroup);
            Register("blank filtering", () => gcAlignment.BlankFiltering = parameter.BlankFiltering);
            Register("fold change for blank filtering", () => gcAlignment.FoldChangeForBlankFiltering = parameter.FoldChangeForBlankFiltering);
            Register("remove feature based on peak height fold-change", () => gcAlignment.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = parameter.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange);
            Register("keep reference matched metabolites", () => gcAlignment.IsKeepRefMatchedMetaboliteFeatures = parameter.IsKeepRefMatchedMetaboliteFeatures);
            Register("keep removable features and assigned tag for checking", () => gcAlignment.IsKeepRemovableFeaturesAndAssignedTagForChecking = parameter.IsKeepRemovableFeaturesAndAssignedTagForChecking);
            Register("alignment reference file id", () => ReferenceFile(gcAlignment.AnalysisFiles, file => file.AnalysisFileId, file => gcAlignment.ReferenceFile = file));
            RegisterEqualitySettings(new IPeakEqualityParameterSetting[] { gcAlignment.RtEqualityParameter, gcAlignment.RiEqualityParameter, gcAlignment.EiEqualityParameter });
            Register("alignment index type", () => gcAlignment.IndexType = gc.AlignmentIndexType);
            Register("is quant mass based on base peak mz", () => gcAlignment.IsRepresentativeQuantMassBasedOnBasePeakMz = gc.IsRepresentativeQuantMassBasedOnBasePeakMz);
            Register("join spots split by retention drift", () => gcAlignment.JoinSpotsSplitByRetentionDrift = gc.JoinSpotsSplitByRetentionDrift);
            Register("split spot join window", () => gcAlignment.SplitSpotJoinWindow = gc.SplitSpotJoinWindow);
            Register("execute annotation process only for alignment file", () => gcAlignment.IsIdentificationOnlyPerformedForAlignmentFile = gc.IsIdentificationOnlyPerformedForAlignmentFile);
            Register("execute annotation process only for alignment file for msp-based annotation", bindings["execute annotation process only for alignment file"]);
        }
        if (bindings.TryGetValue(BlankFilteringKey, out var setBlankFiltering)) {
            void ApplyBlankRatio() {
                setBlankFiltering();
                bindings[FoldChangeForBlankFilteringKey]();
            }
            Register(SampleMaxOverBlankAverageKey, ApplyBlankRatio);
            Register(SampleAverageOverBlankAverageKey, ApplyBlankRatio);
        }

        using var reader = new StreamReader(path);
        int lineNumber = 0;
        while (reader.ReadLine() is { } line) {
            ++lineNumber;
            ReadFieldValues(line, out var name, out var value, out var readable);
            if (!readable || name.Length == 0) {
                if (!string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith("#", StringComparison.Ordinal)) {
                    skipped.Add($"Line {lineNumber}: expected a parameter name and value.");
                }
                continue;
            }
            if (name.Equals("machine category", StringComparison.OrdinalIgnoreCase) && value.Length > 0) {
                if (!string.Equals(value, current.MachineCategory.ToString(), StringComparison.OrdinalIgnoreCase)) {
                    throw new InvalidDataException($"Machine category '{value}' does not match the current analysis mode ({current.MachineCategory}).");
                }
                continue;
            }
            if (value.Length == 0) {
                skipped.Add($"{name} (line {lineNumber}): no value was supplied.");
                continue;
            }
            if (!bindings.TryGetValue(name, out var update)) {
                skipped.Add($"{name} (line {lineNumber}): this setting is unavailable or read-only for the current analysis.");
                continue;
            }

            if (name.Equals("automatic rt correction anchor library file path", StringComparison.OrdinalIgnoreCase)) {
                try {
                    value = ResolvePath(value);
                }
                catch (ArgumentException) {
                    skipped.Add($"{name} (line {lineNumber}): the path is invalid.");
                    continue;
                }
            }
            var result = name.Equals("searched adduct ions", StringComparison.OrdinalIgnoreCase)
                ? ReadAdducts(parameter, current, value)
                : ReadParameter(parameter, name, value);
            if (!result.IsApplied) {
                skipped.Add($"{name} (line {lineNumber}): the value '{value}' could not be applied.");
                continue;
            }
            values[name] = value;
            updates.Add((name, update));
        }

        if (BlankFilteringConflict(key => values.TryGetValue(key, out var value) ? value : null) is { } conflict) {
            skipped.Add(conflict);
            var conflictingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                BlankFilteringKey, FoldChangeForBlankFilteringKey, SampleMaxOverBlankAverageKey, SampleAverageOverBlankAverageKey,
            };
            updates.RemoveAll(update => conflictingKeys.Contains(update.Key));
        }
        foreach (var update in updates.Select(update => update.Apply).Distinct()) {
            update();
        }
        return skipped;
    }

    private static MethodKeyOutcome ReadAdducts(ParameterBase parameter, ParameterBase current, string value) {
        // The console reader marks cached adducts as included. Import must leave the
        // current GUI selection intact until the entire file has been read.
        var adducts = value.Split(',').Select(name => AdductIon.GetAdductIon(name.Trim())).Distinct().ToList();
        if (adducts.Any(ion => !ion.FormatCheck || ion.IonMode != current.IonMode)
            || !adducts.Any(ion => ion.AdductIonName is "[M+H]+" or "[M-H]-")) {
            return MethodKeyOutcome.UnusableValue;
        }
        parameter.SearchedAdductIons = adducts;
        return MethodKeyOutcome.Applied;
    }

    private static MethodKeyOutcome ReadParameter(ParameterBase parameter, string key, string value) {
        var common = ReadCommonParameter(parameter, key, value);
        if (!common.IsUnknownKey) {
            return common;
        }
        if (parameter is not MsdialDimsParameter) {
            var exclusions = ExcludedMassListLine(parameter, key, value);
            if (!exclusions.IsUnknownKey) {
                return exclusions;
            }
        }

        switch (parameter) {
            case MsdialGcmsParameter gcms:
                return ReadGcmsSpecificParameter(gcms, key, value);
            case MsdialLcImMsParameter lcimms:
                return ReadLcImMsSpecificParameter(lcimms, key, value);
            case MsdialImmsParameter imms:
                return ReadImmsSpecificParameter(imms, key, value);
            case MsdialLcmsParameter lcms:
                var correction = ReadAutomaticRtCorrectionParameter(lcms, key, value);
                if (!correction.IsUnknownKey) {
                    return correction;
                }
                var entropy = MsmsEntropyCleanupLine(lcms.ChromDecBaseParam, key, value);
                if (!entropy.IsUnknownKey) {
                    return entropy;
                }
                return key.ToLowerInvariant() switch
                {
                    "mass recalibration" => MassRecalibrationLine(key, value, v => lcms.MassRecalibrationParam.IsEnabled = v),
                    "mass recalibration search window (ppm)" => MassRecalibrationSearchWindowLine(key, value, v => lcms.MassRecalibrationParam.SearchPpm = v),
                    "mass recalibration minimum correction (ppm)" => MassRecalibrationMinimumCorrectionLine(key, value, v => lcms.MassRecalibrationParam.MinimumCorrectionPpm = v),
                    _ => MethodKeyOutcome.UnknownKey,
                };
            default:
                return MethodKeyOutcome.UnknownKey;
        }
    }
}
