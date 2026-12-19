using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Tests;

[TestClass]
public class TailingPeakCleanupPipelineTests
{
    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DisabledPathMatchesTheUnmodifiedDetector(bool fast) {
        using var trace = Trace();
        using var smoothed = trace.ChromatogramSmoothing(SmoothingMethod.LinearWeightedMovingAverage, 3);
        var parameter = Parameter();
        var expected = fast ? new PeakDetection(3, 1000).PeakDetectionVS1(smoothed)
            : PeakDetection.PeakDetectionVS1(((Chromatogram)smoothed).AsPeakArray(), 3, 1000);
        var result = Detect(new PeakSpottingCore(parameter), trace, fast);
        Assert.IsTrue(expected.Count >= 2, "The synthetic trace must exercise a separate tail bump.");
        CollectionAssert.AreEqual(expected.Select(p => p.ScanNumAtPeakTop).ToArray(), result.Select(p => p.PeakFeature.ChromScanIdTop).ToArray());
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AnchorBypassKeepsTheUnfilteredListEvenWhenOrdinaryFeaturesAreCleaned(bool fast) {
        using var trace = Trace();
        var parameter = Parameter();
        var baseline = Detect(new PeakSpottingCore(parameter), trace, fast);
        parameter.RemoveTailingPeakArtifacts = true;
        var cleaned = Detect(new PeakSpottingCore(parameter), trace, fast);
        var anchors = Detect(new PeakSpottingCore(parameter, applyTailingCleanup: false), trace, fast);
        Assert.IsTrue(cleaned.Count < baseline.Count);
        CollectionAssert.AreEqual(baseline.Select(p => p.PeakFeature.ChromScanIdTop).ToArray(), anchors.Select(p => p.PeakFeature.ChromScanIdTop).ToArray());
        Assert.AreEqual(baseline[0].PeakFeature.PeakAreaAboveZero, cleaned[0].PeakFeature.PeakAreaAboveZero);
    }

    private static ParameterBase Parameter() => new() { MinimumAmplitude = 1000, MinimumDatapoints = 3,
        IonMode = IonMode.Positive, SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage, SmoothingLevel = 3 };

    private static List<ChromatogramPeakFeature> Detect(PeakSpottingCore core, ExtractedIonChromatogram trace, bool fast) =>
        fast ? core.GetChromatogramPeakFeatures(trace, new PeakDetection(3, 1000)) : core.GetChromatogramPeakFeatures((Chromatogram)trace);

    private static ExtractedIonChromatogram Trace() => new(Enumerable.Range(0, 600).Select(i => {
        var x = i - 100d;
        var g = (i - 169d) / 3d;
        var parent = 1e9 * Math.Exp(x < 0d ? -.5d * x * x / 64d : -x / 30d);
        var bump = 1e9 * Math.Exp(-69d / 30d) * .32d * Math.Exp(-.5d * g * g);
        return new ValuePeak(i, i * .01, 147.1128, parent + bump);
    }), ChromXType.RT, ChromXUnit.Min, 147.1128);
}
