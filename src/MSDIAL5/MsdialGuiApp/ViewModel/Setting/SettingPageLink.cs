using System;
using System.Collections.Generic;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>A page of the settings window with the name that the list on its left shows.</summary>
internal sealed class SettingPageLink(ISettingViewModel page)
{
    private static readonly IReadOnlyDictionary<Type, string> _names = new Dictionary<Type, string>
    {
        [typeof(ProjectParameterSettingViewModel)] = "Project parameters",
        [typeof(DatasetFileSettingViewModel)] = "Raw measurement files",
        [typeof(DatasetParameterSettingViewModel)] = "Measurement parameters",
        [typeof(BasicSettingViewModel)] = "Basic settings",
        [typeof(DataCollectionSettingViewModel)] = "Data collection",
        [typeof(GcmsDataCollectionSettingViewModel)] = "Data collection",
        [typeof(PeakDetectionSettingViewModel)] = "Peak detection",
        [typeof(GcmsPeakDetectionSettingViewModel)] = "Peak detection",
        [typeof(DeconvolutionSettingViewModel)] = "Spectrum deconvolution",
        [typeof(GcmsDeconvolutionSettingViewModel)] = "Spectrum deconvolution",
        [typeof(IdentifySettingViewModel)] = "Identification",
        [typeof(GcmsIdentificationSettingViewModel)] = "Identification",
        [typeof(MassRecalibrationSettingViewModel)] = "Mass recalibration",
        [typeof(AdductIonSettingViewModel)] = "Adduct ion",
        [typeof(AlignmentParameterSettingViewModel)] = "Alignment parameters",
        [typeof(GcmsAlignmentParameterSettingViewModel)] = "Alignment parameters",
        [typeof(MobilitySettingViewModel)] = "Mobility parameters",
        [typeof(IsotopeTrackSettingViewModel)] = "Isotope tracking",
    };

    public ISettingViewModel Page { get; } = page;

    public string Name { get; } = _names[page.GetType()];
}
