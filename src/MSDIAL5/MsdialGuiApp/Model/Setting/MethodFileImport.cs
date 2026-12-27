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
    // a separate parameter object, and only explicitly read keys change the live editors, with
    // one exception: the maximum anchors of a file that switches the automatic RT correction on.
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
            Register(MethodParameterKeys.RetentionTimeBegin, () => peak.RetentionTimeBegin = parameter.RetentionTimeBegin);
            Register(MethodParameterKeys.RetentionTimeEnd, () => peak.RetentionTimeEnd = parameter.RetentionTimeEnd);
            Register(MethodParameterKeys.Ms1MassRangeBegin, () => peak.MassRangeBegin = parameter.MassRangeBegin);
            Register(MethodParameterKeys.Ms1MassRangeEnd, () => peak.MassRangeEnd = parameter.MassRangeEnd);
            if (parameter is not MsdialGcmsParameter) {
                Register(MethodParameterKeys.Ms2MassRangeBegin, () => peak.Ms2MassRangeBegin = parameter.Ms2MassRangeBegin);
                Register(MethodParameterKeys.Ms2MassRangeEnd, () => peak.Ms2MassRangeEnd = parameter.Ms2MassRangeEnd);
            }
            Register(MethodParameterKeys.SmoothingMethod, () => peak.SmoothingMethod = parameter.SmoothingMethod);
            Register(MethodParameterKeys.SmoothingLevel, () => peak.SmoothingLevel = parameter.SmoothingLevel);
            Register(MethodParameterKeys.MinimumPeakWidth, () => peak.MinimumDatapoints = parameter.MinimumDatapoints);
            Register(MethodParameterKeys.MinimumPeakHeight, () => peak.MinimumAmplitude = parameter.MinimumAmplitude);
            Register(MethodParameterKeys.MassSliceWidth, () => peak.MassSliceWidth = parameter.MassSliceWidth);
            Register(MethodParameterKeys.Ms1ToleranceForCentroid, () => peak.CentroidMs1Tolerance = parameter.CentroidMs1Tolerance);
            Register(MethodParameterKeys.Ms2ToleranceForCentroid, () => peak.CentroidMs2Tolerance = parameter.CentroidMs2Tolerance);
            Register(MethodParameterKeys.MaxChargeNumber, () => peak.MaxChargeNumber = parameter.MaxChargeNumber);
            if (parameter is MsdialLcmsParameter and not MsdialLcImMsParameter) {
                var pick = parameter.PeakPickBaseParam;
                Register(MethodParameterKeys.RemoveTailingPeakArtifacts, () => peak.RemoveTailingPeakArtifacts = pick.RemoveTailingPeakArtifacts);
                // The strength brings its limits and those the file gives by number, so the order of the lines does not matter.
                Register(MethodParameterKeys.TailingPeakCleanupStrength, () => peak.LoadTailingPeakCleanup(pick));
                Register(MethodParameterKeys.TailingPeakMaximumHeight, () => peak.TailingPeakMaxHeightPercent = pick.TailingPeakMaxHeightPercent);
                Register(MethodParameterKeys.TailingPeakMaximumProminence, () => peak.TailingPeakMaxProminencePercent = pick.TailingPeakMaxProminencePercent);
                Register(MethodParameterKeys.TailingPeakMaximumWidth, () => peak.TailingPeakMaxWidthPercent = pick.TailingPeakMaxWidthPercent);
                Register(MethodParameterKeys.TailingPeakMaximumDistance, () => peak.TailingPeakMaxDistance = pick.TailingPeakMaxDistance);
                Register(MethodParameterKeys.TailingPeakMinimumDecline, () => peak.TailingPeakMinDeclinePercent = pick.TailingPeakMinDeclinePercent);
                Register(MethodParameterKeys.TailingPeakMinimumRawSupport, () => peak.TailingPeakMinRawSupport = pick.TailingPeakMinRawSupport);
                Register(MethodParameterKeys.RemoveLadderNoise, () => peak.RemoveLadderNoise = pick.RemoveLadderNoise);
                Register(MethodParameterKeys.LadderNoiseMinimumRatioToRipples, () => peak.LadderNoiseMinRippleRatio = pick.LadderNoiseMinRippleRatio);
                Register(MethodParameterKeys.LadderNoiseMaximumProminence, () => peak.LadderNoiseMaxProminencePercent = pick.LadderNoiseMaxProminencePercent);
                Register(MethodParameterKeys.LadderNoiseRippleWindow, () => peak.LadderNoiseRippleWindow = pick.LadderNoiseRippleWindow);
                Register(MethodParameterKeys.LadderNoiseMinimumRipples, () => peak.LadderNoiseMinRipples = pick.LadderNoiseMinRipples);
                Register(MethodParameterKeys.RemoveRegularLadders, () => peak.RemoveRegularLadders = pick.RemoveRegularLadders);
                Register(MethodParameterKeys.RegularLadderMinimumPeaks, () => peak.RegularLadderMinPeaks = pick.RegularLadderMinPeaks);
                Register(MethodParameterKeys.RegularLadderMaximumSpacingVariation, () => peak.RegularLadderMaxSpacingVariationPercent = pick.RegularLadderMaxSpacingVariationPercent);
            }
            if (parameter is not MsdialDimsParameter) {
                Register(MethodParameterKeys.ExcludeMassList, () => peak.LoadExcludedMassList(parameter.ExcludedMassList));
            }
        }
        if (settings.PeakDetectionSettingModel is GcmsPeakDetectionSettingModel { IsReadOnly: false } gcPeak) {
            Register(MethodParameterKeys.AccuracyType, () => gcPeak.AccuracyType = parameter.AccuracyType);
        }

        if (settings.DataCollectionSettingModel is DataCollectionSettingModel { IsReadOnly: false } collection) {
            Register(MethodParameterKeys.NumberOfThreads, () => collection.NumberOfThreads = parameter.NumThreads);
            if (parameter is MsdialLcmsParameter and not MsdialLcImMsParameter) {
                Register(MethodParameterKeys.ExecuteRtCorrection, () => collection.ExcuteRtCorrection = parameter.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam.ExcuteRtCorrection);
            }
            if (collection.DataCollectionRangeSettings.OfType<DriftTimeCollectionRangeSetting>().FirstOrDefault() is { } drift) {
                if (parameter is MsdialImmsParameter imms) {
                    Register(MethodParameterKeys.DriftTimeBegin, () => drift.Begin = imms.DriftTimeBegin);
                    Register(MethodParameterKeys.DriftTimeEnd, () => drift.End = imms.DriftTimeEnd);
                }
                if (parameter is MsdialLcImMsParameter lcimms) {
                    Register(MethodParameterKeys.DriftTimeBegin, () => drift.Begin = lcimms.DriftTimeBegin);
                    Register(MethodParameterKeys.DriftTimeEnd, () => drift.End = lcimms.DriftTimeEnd);
                }
            }
            if (parameter is MsdialLcImMsParameter lcim
                && collection.DataCollectionRangeSettings.OfType<RetentionTimeCollectionRangeSetting>().FirstOrDefault() is { NeedAccumulation: true } rt) {
                Register(MethodParameterKeys.AccumulatedRtRange, () => rt.AccumulatedRange = lcim.AccumulatedRtRange);
            }
        }
        if (settings.DataCollectionSettingModel is GcmsDataCollectionSettingModel { IsReadOnly: false } gcCollection) {
            Register(MethodParameterKeys.NumberOfThreads, () => gcCollection.NumberOfThreads = parameter.NumThreads);
        }
        if (settings.MobilitySettingModel is { IsReadOnly: false } mobility) {
            if (parameter is MsdialImmsParameter imms) {
                Register(MethodParameterKeys.IonMobilityType, () => mobility.IonMobilityType = imms.IonMobilityType);
            }
            if (parameter is MsdialLcImMsParameter lcimms) {
                Register(MethodParameterKeys.IonMobilityType, () => mobility.IonMobilityType = lcimms.IonMobilityType);
            }
        }
        if (settings.DeconvolutionSettingModel is { IsReadOnly: false } deconvolution) {
            Register(MethodParameterKeys.SigmaWindowValue, () => deconvolution.SigmaWindowValue = parameter.SigmaWindowValue);
            Register(MethodParameterKeys.AmplitudeCutOff, () => deconvolution.AmplitudeCutoff = parameter.AmplitudeCutoff);
            Register(MethodParameterKeys.RelativeAmplitudeCutOff, () => deconvolution.RelativeAmplitudeCutoff = parameter.ChromDecBaseParam.RelativeAmplitudeCutoff);
            Register(MethodParameterKeys.KeepIsotopeRange, () => deconvolution.KeptIsotopeRange = parameter.KeptIsotopeRange);
            Register(MethodParameterKeys.ExcludeAfterPrecursor, () => deconvolution.RemoveAfterPrecursor = parameter.RemoveAfterPrecursor);
            Register(MethodParameterKeys.KeepOriginalPrecursorIsotopes, () => deconvolution.KeepOriginalPrecurosrIsotopes = parameter.KeepOriginalPrecursorIsotopes);
            if (deconvolution.SupportsMsmsEntropyCleanup) {
                Register(MethodParameterKeys.MsMsEntropyCleanup, () => deconvolution.IsDoMsmsEntropyCleanup = parameter.ChromDecBaseParam.IsDoMsmsEntropyCleanup);
                Register(MethodParameterKeys.MsMsMaximumSpectralEntropy, () => deconvolution.MsmsMaxSpectralEntropy = parameter.ChromDecBaseParam.MsmsMaxSpectralEntropy);
                Register(MethodParameterKeys.MsMsEntropyCleanupProtectedPercentOfBasePeak, () => deconvolution.MsmsEntropyCleanupProtectedPercentOfBasePeak = parameter.ChromDecBaseParam.MsmsEntropyCleanupProtectedPercentOfBasePeak);
            }
        }
        if (settings.MassRecalibrationSettingModel is { IsReadOnly: false } massRecalibration) {
            Register(MethodParameterKeys.MassRecalibration, () => massRecalibration.Recalibrate = parameter.MassRecalibrationParam.IsEnabled);
            Register(MethodParameterKeys.MassRecalibrationSearchWindowPpm, () => massRecalibration.SearchPpm = parameter.MassRecalibrationParam.SearchPpm);
            Register(MethodParameterKeys.MassRecalibrationMinimumCorrectionPpm, () => massRecalibration.MinimumCorrectionPpm = parameter.MassRecalibrationParam.MinimumCorrectionPpm);
        }
        if (settings.AdductIonSettingModel is { IsReadOnly: false } adducts) {
            Register(MethodParameterKeys.SearchedAdductIons, () => adducts.LoadSearchedAdducts(parameter.SearchedAdductIons));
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
                        Register(MethodParameterKeys.RetentionTimeToleranceForAlignment, () => rt.Tolerance = parameter.RetentionTimeAlignmentTolerance);
                        Register(MethodParameterKeys.RetentionTimeFactorForAlignment, () => rt.Factor = parameter.RetentionTimeAlignmentFactor);
                        break;
                    case Ms1EqualityParameterSetting ms1:
                        Register(MethodParameterKeys.Ms1ToleranceForAlignment, () => ms1.Tolerance = parameter.Ms1AlignmentTolerance);
                        Register(MethodParameterKeys.Ms1FactorForAlignment, () => ms1.Factor = parameter.Ms1AlignmentFactor);
                        break;
                    // The GC-MS alignment's EI similarity. A GC-MS file's generic spectrum similarity lines are
                    // skipped below (IsGcmsLegacySpectrumSimilarityKey).
                    case SpectrumSimilarityEqualityParameterSetting ei when parameter is MsdialGcmsParameter:
                        Register(MethodParameterKeys.EiSimilarityToleranceForGcmsAlignment, () => ei.Tolerance = parameter.SpectrumSimilarityAlignmentTolerance);
                        Register(MethodParameterKeys.EiSimilarityFactorForGcmsAlignment, () => ei.Factor = parameter.SpectrumSimilarityAlignmentFactor);
                        break;
                    case RetentionIndexEqualityParameterSetting ri when parameter is MsdialGcmsParameter gcms:
                        Register(MethodParameterKeys.RetentionIndexToleranceForAlignment, () => ri.Tolerance = gcms.RetentionIndexAlignmentTolerance);
                        break;
                    case DriftTimeEqualityParameterSetting drift when parameter is MsdialLcImMsParameter lcimms:
                        Register(MethodParameterKeys.DriftTimeAlignmentTolerance, () => drift.Tolerance = lcimms.DriftTimeAlignmentTolerance);
                        Register(MethodParameterKeys.DriftTimeAlignmentFactor, () => drift.Factor = lcimms.DriftTimeAlignmentFactor);
                        break;
                    case DriftTimeEqualityParameterSetting drift when parameter is MsdialImmsParameter imms:
                        Register(MethodParameterKeys.DriftTimeAlignmentTolerance, () => drift.Tolerance = imms.DriftTimeAlignmentTolerance);
                        Register(MethodParameterKeys.DriftTimeAlignmentFactor, () => drift.Factor = imms.DriftTimeAlignmentFactor);
                        break;
                }
            }
        }

        if (settings.AlignmentParameterSettingModel is { IsReadOnly: false } commonAlignment) {
            Register(MethodParameterKeys.TogetherWithAlignment, () => commonAlignment.ShouldRunAlignment = parameter.TogetherWithAlignment);
            Register(MethodParameterKeys.ForceInsertPeaksInGapFilling, () => commonAlignment.IsForceInsertForGapFilling = parameter.IsForceInsertForGapFilling);
            Register(MethodParameterKeys.PeakCountFilter, () => commonAlignment.PeakCountFilter = parameter.PeakCountFilter);
            Register(MethodParameterKeys.NPercentDetectedInOneGroup, () => commonAlignment.NPercentDetectedInOneGroup = parameter.NPercentDetectedInOneGroup);
            Register(MethodParameterKeys.BlankFiltering, () => commonAlignment.BlankFiltering = parameter.BlankFiltering);
            Register(MethodParameterKeys.FoldChangeForBlankFiltering, () => commonAlignment.FoldChangeForBlankFiltering = parameter.FoldChangeForBlankFiltering);
            Register(MethodParameterKeys.RemoveFeatureBasedOnPeakHeightFoldChange, () => commonAlignment.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = parameter.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange);
            Register(MethodParameterKeys.KeepReferenceMatchedMetabolites, () => commonAlignment.IsKeepRefMatchedMetaboliteFeatures = parameter.IsKeepRefMatchedMetaboliteFeatures);
            Register(MethodParameterKeys.KeepRemovableFeaturesAndAssignedTagForChecking, () => commonAlignment.IsKeepRemovableFeaturesAndAssignedTagForChecking = parameter.IsKeepRemovableFeaturesAndAssignedTagForChecking);
        }

        if (settings.AlignmentParameterSettingModel is AlignmentParameterSettingModel { IsReadOnly: false } alignment) {
            if (parameter is MsdialLcmsParameter and not MsdialLcImMsParameter) {
                Register(MethodParameterKeys.UseReferenceMatchedPeaksOnlyForAlignment, () => alignment.UseRefMatchedPeaksOnly = parameter.AlignmentBaseParam.UseRefMatchedPeaksOnly);
                Register(MethodParameterKeys.JoinDividedRowsAtAlignment, () => alignment.JoinDividedRows = parameter.AlignmentBaseParam.JoinDividedRows);
                var ladder = parameter.AlignmentBaseParam;
                Register(MethodParameterKeys.RemoveLadderNoiseAtAlignment, () => alignment.RemoveLadderNoise = ladder.RemoveLadderNoise);
                Register(MethodParameterKeys.AlignmentLadderNoiseMaximumRise, () => alignment.LadderNoiseMaxRisePercent = ladder.GetLadderNoiseRowCleanupOptions().MaxRisePercent);
                Register(MethodParameterKeys.AlignmentLadderNoiseMaximumFiles, () => alignment.LadderNoiseMaxFiles = ladder.GetLadderNoiseRowCleanupOptions().MaxFiles);
                Register(MethodParameterKeys.AlignmentLadderNoiseMinimumRows, () => alignment.LadderNoiseMinRows = ladder.GetLadderNoiseRowCleanupOptions().MinRows);
            }
            Register(MethodParameterKeys.KeepSuggestedMetabolites, () => alignment.IsKeepSuggestedMetaboliteFeatures = parameter.IsKeepSuggestedMetaboliteFeatures);
            RegisterEqualitySettings(alignment.EqualityParameterSettings);
            Register(MethodParameterKeys.AlignmentReferenceFileId, () => ReferenceFile(alignment.AnalysisFiles, file => file.AnalysisFileId, file => alignment.ReferenceFile = file));
            if (alignment.AutomaticRtCorrection is { IsAvailable: true } automatic) {
                var correction = parameter.AlignmentBaseParam.AutomaticRtCorrection;
                Register(MethodParameterKeys.ExecuteAutomaticRtCorrectionForAlignment, () => automatic.Execute = correction.Execute);
                Register(MethodParameterKeys.AutomaticRtCorrectionRtBinWidth, () => automatic.RtBinWidth = correction.RtBinWidth);
                Register(MethodParameterKeys.AutomaticRtCorrectionMatchRtTolerance, () => automatic.MatchRtTolerance = correction.MatchRtTolerance);
                Register(MethodParameterKeys.AutomaticRtCorrectionMinimumAnchors, () => automatic.MinimumAnchorCount = correction.MinimumAnchorCount);
                Register(MethodParameterKeys.AutomaticRtCorrectionMaximumAnchors, () => automatic.MaximumAnchorCount = correction.MaximumAnchorCount);
                Register(MethodParameterKeys.AutomaticRtCorrectionMinimumSampleCoverage, () => automatic.MinimumSampleCoverage = correction.MinimumSampleCoverage);
                Register(MethodParameterKeys.AutomaticRtCorrectionIntensityQuantile, () => automatic.IntensityQuantile = correction.IntensityQuantile);
                Register(MethodParameterKeys.AutomaticRtCorrectionMaximumPeakWidthQuantile, () => automatic.MaximumPeakWidthQuantile = correction.MaximumPeakWidthQuantile);
                Register(MethodParameterKeys.AutomaticRtCorrectionMinimumSignalToNoise, () => automatic.MinimumSignalToNoise = correction.MinimumSignalToNoise);
                Register(MethodParameterKeys.AutomaticRtCorrectionMinimumGaussianSimilarity, () => automatic.MinimumGaussianSimilarity = correction.MinimumGaussianSimilarity);
                Register(MethodParameterKeys.AutomaticRtCorrectionMinimumIdealSlope, () => automatic.MinimumIdealSlope = correction.MinimumIdealSlope);
                Register(MethodParameterKeys.AutomaticRtCorrectionOutlierMadThreshold, () => automatic.OutlierMadThreshold = correction.OutlierMadThreshold);
                Register(MethodParameterKeys.AutomaticRtCorrectionReferenceCentralityWeight, () => automatic.ReferenceCentralityWeight = correction.ReferenceCentralityWeight);
                Register(MethodParameterKeys.AutomaticRtCorrectionInterpolateBlanksByAnalyticalOrder, () => automatic.InterpolateBlankByAnalyticalOrder = correction.InterpolateBlankByAnalyticalOrder);
                Register(MethodParameterKeys.AutomaticRtCorrectionLocalSupportRtWindow, () => automatic.LocalSupportRtWindow = correction.LocalSupportRtWindow);
                Register(MethodParameterKeys.AutomaticRtCorrectionAnchorMode, () => automatic.AnchorMode = correction.AnchorMode);
                Register(MethodParameterKeys.AutomaticRtCorrectionAnchorPeakSelectionMode, () => automatic.AnchorPeakSelectionMode = correction.AnchorPeakSelectionMode);
                Register(MethodParameterKeys.AutomaticRtCorrectionAnchorPeakSelectionRtWeight, () => automatic.AnchorPeakSelectionRtWeight = correction.AnchorPeakSelectionRtWeight);
                Register(MethodParameterKeys.AutomaticRtCorrectionAnchorLibraryFilePath, () => automatic.AnchorLibraryFilePath = correction.AnchorLibraryFilePath);
                Register(MethodParameterKeys.AutomaticRtCorrectionReferenceFileId, () => {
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
            Register(MethodParameterKeys.UseReferenceMatchedPeaksOnlyForAlignment, () => gcAlignment.UseRefMatchedPeaksOnly = parameter.AlignmentBaseParam.UseRefMatchedPeaksOnly);
            Register(MethodParameterKeys.AlignmentReferenceFileId, () => ReferenceFile(gcAlignment.AnalysisFiles, file => file.AnalysisFileId, file => gcAlignment.ReferenceFile = file));
            RegisterEqualitySettings(new IPeakEqualityParameterSetting[] { gcAlignment.RtEqualityParameter, gcAlignment.RiEqualityParameter, gcAlignment.EiEqualityParameter });
            // The file has one factor for both alignment indexes.
            bindings[MethodParameterKeys.RetentionTimeFactorForAlignment] = () => gcAlignment.RtEqualityParameter.Factor = gcAlignment.RiEqualityParameter.Factor = gc.RetentionTimeAlignmentFactor;
            Register(MethodParameterKeys.AlignmentIndexType, () => gcAlignment.IndexType = gc.AlignmentIndexType);
            Register(MethodParameterKeys.IsQuantMassBasedOnBasePeakMz, () => gcAlignment.IsRepresentativeQuantMassBasedOnBasePeakMz = gc.IsRepresentativeQuantMassBasedOnBasePeakMz);
            Register(MethodParameterKeys.JoinSpotsSplitByRetentionDrift, () => gcAlignment.JoinSpotsSplitByRetentionDrift = gc.JoinSpotsSplitByRetentionDrift);
            Register(MethodParameterKeys.SplitSpotJoinWindow, () => gcAlignment.SplitSpotJoinWindow = gc.SplitSpotJoinWindow);
            Register(MethodParameterKeys.ExecuteAnnotationProcessOnlyForAlignmentFile, () => gcAlignment.IsIdentificationOnlyPerformedForAlignmentFile = gc.IsIdentificationOnlyPerformedForAlignmentFile);
        }
        if (bindings.TryGetValue(BlankFilteringKey, out var setBlankFiltering)) {
            void ApplyBlankRatio() {
                setBlankFiltering();
                bindings[FoldChangeForBlankFilteringKey]();
            }
            Register(SampleMaxOverBlankAverageKey, ApplyBlankRatio);
            Register(SampleAverageOverBlankAverageKey, ApplyBlankRatio);
        }

        // GC-MS lines of the keys MS-DIAL 5 releases wrote for the alignment's EI similarity. Their messages name the
        // GC-MS key's value when the file sets it, possibly on a later line, so they are completed after the file.
        var legacyEiLines = new List<(int Index, string Name, int LineNumber, string Key)>();
        void SkipLegacyEiLine(string name, int number, string key) {
            legacyEiLines.Add((skipped.Count, name, number, key));
            skipped.Add(string.Empty);
        }

        using var reader = new StreamReader(path);
        int lineNumber = 0;
        while (reader.ReadLine() is { } line) {
            ++lineNumber;
            ReadFieldValues(line, out var name, out var value, out var readable);
            var key = CanonicalKey(name);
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
            if (value.Length == 0 && key != MethodParameterKeys.SearchedAdductIons) {
                skipped.Add($"{name} (line {lineNumber}): no value was supplied.");
                continue;
            }
            if (IsGcmsLegacySpectrumSimilarityKey(parameter, key)) {
                SkipLegacyEiLine(name, lineNumber, key);
                continue;
            }
            if (!bindings.TryGetValue(key, out var update)) {
                if (IsGcmsReleaseEiSimilarityKey(parameter, key)) {
                    SkipLegacyEiLine(name, lineNumber, key);
                }
                else {
                    skipped.Add($"{name} (line {lineNumber}): this setting is unavailable or read-only for the current analysis.");
                }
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
                : ReadParameter(parameter, key, value);
            if (!result.IsApplied) {
                skipped.Add($"{name} (line {lineNumber}): the value '{value}' could not be applied.");
                continue;
            }
            values[key] = value;
            updates.Add((key, update));
        }
        foreach (var legacy in legacyEiLines) {
            var gcmsKey = CanonicalKey(GcmsEiSimilarityKeyReplacing(legacy.Key));
            var gcmsValue = values.TryGetValue(gcmsKey, out var applied) ? applied : null;
            skipped[legacy.Index] = $"{legacy.Name} (line {legacy.LineNumber}): {GcmsLegacyEiSimilarityReason(legacy.Key, gcmsValue)}.";
        }

        if (BlankFilteringConflict(key => values.TryGetValue(key, out var value) ? value : null) is { } conflict) {
            skipped.Add(conflict);
            var conflictingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                BlankFilteringKey, FoldChangeForBlankFilteringKey, SampleMaxOverBlankAverageKey, SampleAverageOverBlankAverageKey,
            };
            updates.RemoveAll(update => conflictingKeys.Contains(update.Key));
        }
        // The Console runs such a file with the built-in maximum, so the same file means the same here,
        // although a new project starts with more. The person is told when that changes the number shown.
        if (parameter.AlignmentBaseParam.AutomaticRtCorrection.Execute
            && !values.ContainsKey(MethodParameterKeys.AutomaticRtCorrectionMaximumAnchors)
            && bindings.TryGetValue(MethodParameterKeys.AutomaticRtCorrectionMaximumAnchors, out var setMaximumAnchors)) {
            updates.Add((MethodParameterKeys.AutomaticRtCorrectionMaximumAnchors, setMaximumAnchors));
            var maximum = parameter.AlignmentBaseParam.AutomaticRtCorrection.MaximumAnchorCount;
            if (settings.AlignmentParameterSettingModel is AlignmentParameterSettingModel { AutomaticRtCorrection.MaximumAnchorCount: var shown } && shown != maximum) {
                skipped.Add($"Automatic RT correction maximum anchors: the {shown} shown was not kept. The file switches the correction on without a usable number, so it is {maximum} now, as in the Console.");
            }
        }
        foreach (var update in updates.Select(update => update.Apply).Distinct()) {
            update();
        }
        return skipped;
    }

    private static MethodKeyOutcome ReadAdducts(ParameterBase parameter, ParameterBase current, string value) {
        // The console reader marks cached adducts as included. Import must leave the
        // current GUI selection intact until the entire file has been read.
        var adducts = value.Length == 0
            ? new List<AdductIon>()
            : value.Split(',').Select(name => AdductIon.GetAdductIon(name.Trim())).Distinct().ToList();
        if (adducts.Any(ion => !ion.FormatCheck || ion.IonMode != current.IonMode)) {
            return MethodKeyOutcome.UnusableValue;
        }
        parameter.SearchedAdductIons = adducts;
        return MethodKeyOutcome.Applied;
    }

    private static MethodKeyOutcome ReadParameter(ParameterBase parameter, string key, string value) {
        var common = ReadCommonParameter(parameter, key, value);
        return common.IsUnknownKey ? ReadModeParameter(parameter, key, value) : common;
    }
}
