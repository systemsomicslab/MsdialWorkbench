using CompMs.App.Msdial.Model.Setting;
using CompMs.MsdialCore.Algorithm.Alignment;
using Reactive.Bindings.Extensions;
using System;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>
/// What the peak detection page and the alignment page say about the two steps of the ladder noise cleanup, each of which
/// has its switch on one of them: which of the two will run, and where the other one is.
/// </summary>
internal static class LadderNoiseStepsHint
{
    private const string FirstStep = "'Remove ladder noise' on the Peak detection page";
    private const string SecondStepPlace = "the Advanced panel of the Alignment parameters page";

    /// <summary>The texts of the two pages; null where the analysis mode does not have both steps.</summary>
    public static (IObservable<string>? OnPeakDetectionPage, IObservable<string>? OnAlignmentPage) Create(MethodSettingModel model) =>
        model.PeakDetectionSettingModel is PeakDetectionSettingModel { SupportsPeakCleanup: true } peakDetection
            && model.AlignmentParameterSettingModel is AlignmentParameterSettingModel { SupportsLadderNoiseCleanup: true } alignment
            ? (Observe(peakDetection, alignment, DescribeOnPeakDetectionPage), Observe(peakDetection, alignment, DescribeOnAlignmentPage))
            : (null, null);

    /// <param name="first">The switch on the peak detection page.</param>
    /// <param name="second">The switch on the alignment page.</param>
    /// <param name="isDetectionFinished">Whether the peak lists of an earlier run are used, so that the first step cannot run.</param>
    /// <param name="canClean">Whether enough files will be aligned for the second step.</param>
    private static string DescribeOnPeakDetectionPage(bool first, bool second, bool isDetectionFinished, bool canClean) {
        if (isDetectionFinished) {
            return $"The peak lists were made with this step {OnOff(first)}. The second step will {(second && canClean ? "run" : "not run")}. "
                + $"{NeedsFiles(second, canClean)}Its switch is in {SecondStepPlace}.";
        }
        var runs = (first, second && canClean) switch
        {
            (true, true) => "Both steps will run. ",
            (true, false) => "Only this step will run. ",
            (false, true) => "Only the second step will run. ",
            _ => string.Empty,
        };
        return runs + NeedsFiles(second, canClean) + "This switch sets both steps of the cleanup. The second one removes the rows that such noise "
            + $"still has after the alignment, and can be changed by itself in {SecondStepPlace}.";
    }

    /// <inheritdoc cref="DescribeOnPeakDetectionPage"/>
    private static string DescribeOnAlignmentPage(bool first, bool second, bool isDetectionFinished, bool canClean) {
        if (isDetectionFinished) {
            return $"This step will {(second && canClean ? "run" : "not run")}. {NeedsFiles(second, canClean)}"
                + $"The peak lists were made with the first step {OnOff(first)} ({FirstStep}).";
        }
        var runs = (first, second && canClean) switch
        {
            (true, true) => "Both steps will run. ",
            (true, false) => "Only the first step will run. ",
            (false, true) => "Only this step will run. ",
            _ => string.Empty,
        };
        return $"{runs}{NeedsFiles(second, canClean)}The first step, {FirstStep}, is {OnOff(first)}. Switching it switches this step too.";
    }

    private static string OnOff(bool value) => value ? "on" : "off";

    private static string NeedsFiles(bool second, bool canClean) =>
        second && !canClean ? $"The second step needs an alignment of {LadderNoiseRowCleanup.FilesPerDetection} files or more. " : string.Empty;

    private static IObservable<string> Observe(PeakDetectionSettingModel peakDetection, AlignmentParameterSettingModel alignment, Func<bool, bool, bool, bool, string> describe) {
        var hasFiles = alignment.AnalysisFiles.Count >= LadderNoiseRowCleanup.FilesPerDetection;
        return peakDetection.PeakPickSettingModel.ObserveProperty(m => m.RemoveLadderNoise).CombineLatest(
            alignment.ObserveProperty(m => m.RemoveLadderNoise),
            alignment.ObserveProperty(m => m.ShouldRunAlignment),
            (first, second, aligns) => describe(first, second, peakDetection.IsReadOnly, aligns && hasFiles));
    }
}
