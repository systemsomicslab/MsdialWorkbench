using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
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
    public void DirectSliceDetectionNeverAppliesCleanup(bool fast) {
        using var trace = Trace();
        var parameter = Parameter();
        var baseline = Detect(new PeakSpottingCore(parameter), trace, fast);
        parameter.RemoveTailingPeakArtifacts = true;
        var cleaned = Detect(new PeakSpottingCore(parameter), trace, fast);
        var anchors = Detect(new PeakSpottingCore(parameter, applyTailingCleanup: false), trace, fast);
        Assert.IsTrue(baseline.Count >= 2);
        CollectionAssert.AreEqual(baseline.Select(Measurements).ToArray(), cleaned.Select(Measurements).ToArray());
        CollectionAssert.AreEqual(baseline.Select(p => p.PeakFeature.ChromScanIdTop).ToArray(), anchors.Select(p => p.PeakFeature.ChromScanIdTop).ToArray());
        Assert.AreEqual(baseline[0].PeakFeature.PeakAreaAboveZero, cleaned[0].PeakFeature.PeakAreaAboveZero);
    }

    [DataTestMethod]
    [DataRow(MachineCategory.LCMS, true, true, true)]
    [DataRow(MachineCategory.LCMS, true, false, false)]
    [DataRow(MachineCategory.LCMS, false, true, false)]
    [DataRow(MachineCategory.LCIMMS, true, true, false)]
    [DataRow(MachineCategory.GCMS, true, true, false)]
    public void FinalizationOnlyDropsWeakTailAfterQuantification(MachineCategory mode, bool apply, bool noisy, bool remove) {
        using var source = Trace();
        var provider = new TailProvider(source, noisy);
        var parameter = Parameter();
        parameter.MachineCategory = mode;
        var core = new PeakSpottingCore(parameter, applyTailingCleanup: apply);
        var spectra = new RawSpectra(provider.LoadMs1Spectrums(), parameter.IonMode, AcquisitionType.DDA);
        using var trace = spectra.GetMS1ExtractedChromatogram(new MzRange(147.1128, .01),
            new ChromatogramRange(0, 6, ChromXType.RT, ChromXUnit.Min));
        List<ChromatogramPeakFeature> DetectSlice() => core.GetChromatogramPeakFeatures_Temp2(
            provider, new PeakDetection(3, 1000), trace, AcquisitionType.DDA);
        var baseline = core.FinalizePeakSpottingResult(new[] { DetectSlice() }, .01f, provider, AcquisitionType.DDA);
        Assert.AreEqual(2, baseline.Count);
        Assert.AreEqual(2 * 167, baseline[1].MS1RawSpectrumIdTop);
        Assert.IsNull(core.RemovedPeaks, "No cleanup ran.");

        parameter.RemoveTailingPeakArtifacts = true;
        parameter.TailingPeakCleanupStrength = TailingPeakCleanupStrength.Strong;
        var input = DetectSlice();
        Assert.AreEqual(baseline.Count, input.Count);
        var original = input.ToArray();
        var actual = core.FinalizePeakSpottingResult(new[] { input }, .01f, provider, AcquisitionType.DDA);
        Assert.AreEqual(remove ? 1 : baseline.Count, actual.Count);
        if (!apply || mode != MachineCategory.LCMS) {
            Assert.IsNull(core.RemovedPeaks);
        }
        else {
            Assert.AreEqual(remove ? 1 : 0, core.RemovedPeaks.Count);
        }
        if (remove) {
            var removed = core.RemovedPeaks[0];
            Assert.AreEqual(PeakCleanupKind.TailSpike, removed.Kind);
            Assert.AreEqual(original[1].PeakFeature.Mass, removed.Mz);
            Assert.AreEqual(original[1].PeakFeature.ChromXsTop.Value, removed.Rt);
            Assert.AreEqual(original[1].PeakFeature.PeakHeightTop, removed.Height);
            Assert.AreEqual(original[0].PeakFeature.ChromXsTop.Value, removed.LargerPeakRt);
            Assert.IsTrue(removed.RawSupport < 3);
        }
        for (int i = 0; i < actual.Count; i++) {
            Assert.AreSame(original[i], actual[i]);
            Assert.AreEqual(Measurements(baseline[i]), Measurements(actual[i]));
            Assert.AreEqual(i, actual[i].PeakID);
            Assert.AreEqual(i, actual[i].MasterPeakID);
        }
    }

    [DataTestMethod]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public void CandidateMassRequiresRealParentAndMatchesGenerousPadding(bool interference, bool noisy) {
        using var source = Trace();
        var provider = new TailProvider(source, noisy, interference);
        var parameter = Parameter();
        parameter.TailingPeakCleanupStrength = TailingPeakCleanupStrength.Strong;
        var spectra = new RawSpectra(provider.LoadMs1Spectrums(), parameter.IonMode, AcquisitionType.DDA);
        var range = new ChromatogramRange(0, 3.5, ChromXType.RT, ChromXUnit.Min);
        using var raw = spectra.GetMS1ExtractedChromatogram(new MzRange(147.1128, .01), range);
        using var smooth = raw.ChromatogramSmoothing(parameter.SmoothingMethod, parameter.SmoothingLevel);
        int mappedTop = interference ? 100 : 102;
        var parent = Feature(147.1048, 75, mappedTop, 140, 1e9);
        var candidate = Feature(147.1128, 164, 167, 174, 1.31e8);
        var features = new List<ChromatogramPeakFeature> { parent, candidate };
        var before = features.Select(Measurements).ToArray();
        var actual = FinalTailingPeakCleanup.Filter(features, provider, AcquisitionType.DDA, parameter);
        CollectionAssert.AreEqual(before, features.Select(Measurements).ToArray());

        if (interference) {
            using var own = spectra.GetMS1ExtractedChromatogram(new MzRange(147.1048, .01), range);
            using var ownSmooth = own.ChromatogramSmoothing(parameter.SmoothingMethod, parameter.SmoothingLevel);
            Assert.IsTrue(ownSmooth.Intensity(100) > ownSmooth.Intensity(99) && ownSmooth.Intensity(100) > ownSmooth.Intensity(101));
            Assert.AreEqual(smooth.Intensity(100), smooth.Intensity(101), .001);
            CollectionAssert.AreEqual(features, actual, "The parent-only ion must not turn a plateau into tail evidence.");
            return;
        }

        int top = Enumerable.Range(mappedTop - 3, 7).OrderByDescending(i => smooth.Intensity(i)).First();
        Assert.AreNotEqual(mappedTop, top, "Exercise temporary apex adjustment.");
        var reference = new List<PeakDetectionResult> {
            new() { ScanNumAtLeftPeakEdge = 75, ScanNumAtPeakTop = top, ScanNumAtRightPeakEdge = 140 },
            new() { ScanNumAtLeftPeakEdge = 164, ScanNumAtPeakTop = 167, ScanNumAtRightPeakEdge = 174 },
        };
        var expected = TailingPeakCleanup.RemoveArtifacts(reference, smooth, parameter.TailingPeakCleanupStrength, raw);
        Assert.AreEqual(noisy ? 1 : 2, expected.Count);
        CollectionAssert.AreEqual(features.Take(expected.Count).ToArray(), actual);
        if (noisy) {
            var clipped = new List<ChromatogramPeakFeature> { Feature(147.1048, 75, 100, 112, 1e9), candidate };
            var retained = FinalTailingPeakCleanup.Filter(clipped, provider, AcquisitionType.DDA, parameter);
            CollectionAssert.AreEqual(clipped, retained, "Missing right half-height crossing.");
        }
    }

    private static ChromatogramPeakFeature Feature(double mass, int left, int top, int right, double height) {
        var feature = new ChromatogramPeakFeature {
            MS1RawSpectrumIdLeft = 2 * left, MS1RawSpectrumIdTop = 2 * top, MS1RawSpectrumIdRight = 2 * right,
        };
        feature.PeakFeature.Mass = mass;
        feature.PeakFeature.PeakHeightTop = height;
        feature.PeakFeature.ChromXsLeft = new ChromXs(left * .01);
        feature.PeakFeature.ChromXsTop = new ChromXs(top * .01);
        feature.PeakFeature.ChromXsRight = new ChromXs(right * .01);
        return feature;
    }

    private static object Measurements(ChromatogramPeakFeature feature) {
        var p = feature.PeakFeature;
        return new {
            p.Mass, p.PeakHeightLeft, p.PeakHeightTop, p.PeakHeightRight, p.PeakAreaAboveZero, p.PeakAreaAboveBaseline,
            Left = p.ChromXsLeft.Value, Top = p.ChromXsTop.Value, Right = p.ChromXsRight.Value,
            p.ChromScanIdLeft, p.ChromScanIdTop, p.ChromScanIdRight,
            feature.MS1RawSpectrumIdLeft, feature.MS1RawSpectrumIdTop, feature.MS1RawSpectrumIdRight,
            feature.MS2RawSpectrumID, feature.PeakShape.SignalToNoise, feature.PeakShape.EstimatedNoise,
        };
    }

    private sealed class TailProvider : BaseDataProvider {
        public TailProvider(Chromatogram trace, bool noisy, bool interference = false) : base(Scans(trace, noisy, interference).ToArray()) { }

        private static IEnumerable<RawSpectrum> Scans(Chromatogram trace, bool noisy, bool interference) {
            // Four-scan noise cancels under the level-three triangular smoother but remains in raw support.
            double[] noise = { -.5, 1, .5, -1 };
            for (int i = 0; i < trace.Length; i++) {
                var intensity = trace.Intensity(i);
                if (interference && i >= 92 && i <= 108) intensity = 1e9;
                if (noisy) intensity += noise[i % 4] * Math.Min(6e6, .23 * intensity);
                var ion = new RawPeakElement { Mz = 147.1128, Intensity = intensity };
                var ions = interference
                    ? new[] { new RawPeakElement { Mz = 147.0968, Intensity = 1e9 * Math.Exp(-.05 * (i - 100) * (i - 100)) }, ion }
                    : new[] { ion };
                yield return new RawSpectrum {
                    Index = 2 * i, ScanStartTime = trace.Time(i), MsLevel = 1, ScanPolarity = ScanPolarity.Positive,
                    Spectrum = ions, DefaultArrayLength = ions.Length,
                };
                yield return new RawSpectrum {
                    Index = 2 * i + 1, ScanStartTime = trace.Time(i) + .005, MsLevel = 2, ScanPolarity = ScanPolarity.Positive,
                    Spectrum = Array.Empty<RawPeakElement>(),
                };
            }
        }
    }

    private static ParameterBase Parameter() => new() { MinimumAmplitude = 1000, MinimumDatapoints = 3,
        MachineCategory = MachineCategory.LCMS, CentroidMs1Tolerance = .01f,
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
