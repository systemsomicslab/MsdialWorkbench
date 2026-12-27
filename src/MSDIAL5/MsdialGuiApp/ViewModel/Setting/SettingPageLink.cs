using System;
using System.Collections.Generic;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>A page of the settings window with the name that the list on its left shows.</summary>
internal sealed class SettingPageLink(ISettingViewModel page)
{
    private static readonly IReadOnlyDictionary<Type, string> _names = new Dictionary<Type, string>
    {
        [typeof(ProjectParameterSettingViewModel)] = "Project",
        [typeof(DatasetFileSettingViewModel)] = "Analysis files",
        [typeof(DatasetParameterSettingViewModel)] = "Measurement",
        [typeof(BasicSettingViewModel)] = "Peak",
        [typeof(DataCollectionSettingViewModel)] = "Configuration",
        [typeof(GcmsDataCollectionSettingViewModel)] = "Configuration",
        [typeof(PeakDetectionSettingViewModel)] = "Peak detection",
        [typeof(GcmsPeakDetectionSettingViewModel)] = "Peak detection",
        [typeof(DeconvolutionSettingViewModel)] = "Deconvolution",
        [typeof(GcmsDeconvolutionSettingViewModel)] = "Deconvolution",
        [typeof(IdentifySettingViewModel)] = "Annotation",
        [typeof(GcmsIdentificationSettingViewModel)] = "Annotation",
        [typeof(MassRecalibrationSettingViewModel)] = "Mass recalibration",
        [typeof(AdductIonSettingViewModel)] = "Ion form",
        [typeof(AlignmentParameterSettingViewModel)] = "Alignment",
        [typeof(GcmsAlignmentParameterSettingViewModel)] = "Alignment",
        [typeof(MobilitySettingViewModel)] = "Ion mobility",
        [typeof(IsotopeTrackSettingViewModel)] = "Isotope tracking",
    };

    public ISettingViewModel Page { get; } = page;

    public string Name { get; } = _names[page.GetType()];
}
