using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Query;
using CompMs.CommonSourceGenerator.MVVM;
using CompMs.MsdialCore.Parameter;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace CompMs.App.Msdial.Model.DataObj;


[BufferedBindableType(typeof(PeakPickBaseParameter))]
public partial class PeakPickBaseParameterModel
{
    private readonly ObservableCollection<MzSearchQuery> _excludedMzQueries = new();

    public ReadOnlyObservableCollection<MzSearchQuery> ExcludedMzQueries { get; private set; } = default!;

    partial void Initialized() {
        ExcludedMzQueries = new ReadOnlyObservableCollection<MzSearchQuery>(_excludedMzQueries);
        LoadExcludedMassList(_innerModel.ExcludedMassList);
        LoadTailingPeakCleanup(_innerModel);
        LoadLadderNoiseCleanup(_innerModel);
    }

    partial void Committed() {
        _innerModel.ExcludedMassList = ExcludedMzQueries.ToList();
    }

    public void LoadParameter(PeakPickBaseParameter parameter) {
        SmoothingMethod = parameter.SmoothingMethod;
        SmoothingLevel = parameter.SmoothingLevel;
        MinimumAmplitude = parameter.MinimumAmplitude;
        MinimumDatapoints = parameter.MinimumDatapoints;
        RemoveTailingPeakArtifacts = parameter.RemoveTailingPeakArtifacts;
        LoadTailingPeakCleanup(parameter);
        RemoveLadderNoise = parameter.RemoveLadderNoise;
        LoadLadderNoiseCleanup(parameter);
        MassSliceWidth = parameter.MassSliceWidth;
        RetentionTimeBegin = parameter.RetentionTimeBegin;
        RetentionTimeEnd = parameter.RetentionTimeEnd;
        MassRangeBegin = parameter.MassRangeBegin;
        MassRangeEnd = parameter.MassRangeEnd;
        Ms2MassRangeBegin = parameter.Ms2MassRangeBegin;
        Ms2MassRangeEnd = parameter.Ms2MassRangeEnd;
        CentroidMs1Tolerance = parameter.CentroidMs1Tolerance;
        CentroidMs2Tolerance = parameter.CentroidMs2Tolerance;
        MaxChargeNumber = parameter.MaxChargeNumber;
        IsBrClConsideredForIsotopes = parameter.IsBrClConsideredForIsotopes;

        LoadExcludedMassList(parameter.ExcludedMassList);
        MaxIsotopesDetectedInMs1Spectrum = parameter.MaxIsotopesDetectedInMs1Spectrum;
    }

    /// <summary>
    /// Shows every limit as a number, also those the parameter leaves to its strength, so that nothing the cleanup
    /// uses is hidden. Committing them does not change what the parameter does.
    /// </summary>
    internal void LoadTailingPeakCleanup(PeakPickBaseParameter parameter) {
        TailingPeakCleanupStrength = parameter.TailingPeakCleanupStrength;
        SetTailingPeakCleanup(parameter.GetTailingPeakCleanupOptions());
    }

    /// <summary>Fills in the limits of a preset, which can be changed afterwards.</summary>
    public void ApplyTailingPeakCleanupPreset(TailingPeakCleanupStrength strength) {
        TailingPeakCleanupStrength = strength;
        SetTailingPeakCleanup(TailingPeakCleanupOptions.ForStrength(strength));
    }

    /// <summary>The preset the numbers are, or null when they are of no preset.</summary>
    public TailingPeakCleanupStrength? FindTailingPeakCleanupPreset() {
        if (TailingPeakMaxHeightPercent is not { } height || TailingPeakMaxProminencePercent is not { } prominence
            || TailingPeakMaxWidthPercent is not { } width || TailingPeakMaxDistance is not { } distance
            || TailingPeakMinDeclinePercent is not { } decline || TailingPeakMinRawSupport is not { } support) {
            return null;
        }
        return new TailingPeakCleanupOptions(height, prominence, width, distance, decline, support).FindPreset();
    }

    private void SetTailingPeakCleanup(TailingPeakCleanupOptions options) {
        TailingPeakMaxHeightPercent = options.MaxHeightPercent;
        TailingPeakMaxProminencePercent = options.MaxProminencePercent;
        TailingPeakMaxWidthPercent = options.MaxWidthPercent;
        TailingPeakMaxDistance = options.MaxDistance;
        TailingPeakMinDeclinePercent = options.MinDeclinePercent;
        TailingPeakMinRawSupport = options.MinRawSupport;
    }

    /// <summary>Shows every setting as a value, also those a project made before them leaves to the default.</summary>
    private void LoadLadderNoiseCleanup(PeakPickBaseParameter parameter) {
        var options = parameter.GetLadderNoiseCleanupOptions();
        LadderNoiseMinRippleRatio = options.MinRippleRatio;
        LadderNoiseMaxProminencePercent = options.MaxProminencePercent;
        LadderNoiseRippleWindow = options.RippleWindow;
        LadderNoiseMinRipples = options.MinRipples;
        RemoveRegularLadders = options.RemoveRegularLadders;
        RegularLadderMinPeaks = options.MinRegularPeaks;
        RegularLadderMaxSpacingVariationPercent = options.MaxSpacingVariationPercent;
    }

    internal void LoadExcludedMassList(IEnumerable<MzSearchQuery> queries) {
        _excludedMzQueries.Clear();
        foreach (var query in queries) {
            _excludedMzQueries.Add(new MzSearchQuery {
                Mass = query.Mass,
                RelativeIntensity = query.RelativeIntensity,
                SearchType = query.SearchType,
                MassTolerance = query.MassTolerance,
            });
        }
        ExcludedMassList = _excludedMzQueries.ToList();
    }

    public void AddQuery(double mass, double tolerance) {
        var query = new MzSearchQuery { Mass = mass, MassTolerance = tolerance };
        _excludedMzQueries.Add(query);
        ExcludedMassList.Add(query);
    }

    public void RemoveQuery(MzSearchQuery query) {
        _excludedMzQueries.Remove(query);
        ExcludedMassList.Remove(query);
    }
}
