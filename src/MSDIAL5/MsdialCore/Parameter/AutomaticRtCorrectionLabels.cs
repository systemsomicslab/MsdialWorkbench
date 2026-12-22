using CompMs.MsdialCore.DataObj;

namespace CompMs.MsdialCore.Parameter;

/// <summary>
/// What a person reads for the choices of the automatic RT correction, in the settings and in the
/// messages. Project, method and audit files hold the enums' own names, not these.
/// </summary>
public static class AutomaticRtCorrectionLabels {
    public static string ToLabel(this AutomaticRtCorrectionAnchorMode mode) => mode switch {
        AutomaticRtCorrectionAnchorMode.Automatic => "Automatic",
        AutomaticRtCorrectionAnchorMode.UserOnly => "User only",
        AutomaticRtCorrectionAnchorMode.Hybrid => "Hybrid",
        _ => mode.ToString(),
    };

    public static string ToLabel(this RetentionTimeCorrectionPeakSelectionMode mode) => mode switch {
        RetentionTimeCorrectionPeakSelectionMode.HighestIntensity => "Highest intensity",
        RetentionTimeCorrectionPeakSelectionMode.ClosestToReferenceRt => "Closest to the library RT",
        RetentionTimeCorrectionPeakSelectionMode.Weighted => "Weighted (intensity and RT)",
        _ => mode.ToString(),
    };
}
