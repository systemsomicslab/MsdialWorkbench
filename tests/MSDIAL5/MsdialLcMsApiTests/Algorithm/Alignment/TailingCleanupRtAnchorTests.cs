using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

[TestClass]
public class TailingCleanupRtAnchorTests {
    private const double Mass = 147.1128d;
    private const double AnchorRt = 1.67d;

    [TestMethod]
    public void DetectStdPeaks_KeepsTailAnchorWhenCleanupIsEnabled() {
        var provider = new TailProvider();
        var parameter = CreateParameter();
        var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA };
        var anchor = CreateAnchor();
        var settings = new RetentionTimeCorrectionParam {
            PeakSelectionMode = RetentionTimeCorrectionPeakSelectionMode.ClosestToReferenceRt,
        };

        ChromatogramPeakFeature Detect() => RetentionTimeCorrection
            .DetectStdPeaks(provider, parameter, new() { anchor }, file, settings)
            .StandardList.Single().SamplePeakAreaBean;

        Assert.IsFalse(parameter.RemoveTailingPeakArtifacts);
        var baseline = Detect();
        Assert.AreEqual(AnchorRt, baseline.PeakFeature.ChromXsTop.RT.Value, 1e-6d);
        Assert.IsTrue(baseline.PeakFeature.PeakHeightTop > anchor.MinimumPeakHeight);

        parameter.RemoveTailingPeakArtifacts = true;
        var actual = Detect();
        Assert.AreEqual(baseline.PeakFeature.ChromScanIdTop, actual.PeakFeature.ChromScanIdTop);
        Assert.AreEqual(baseline.PeakFeature.ChromXsTop.RT.Value, actual.PeakFeature.ChromXsTop.RT.Value);
        Assert.AreEqual(baseline.PeakFeature.PeakHeightTop, actual.PeakFeature.PeakHeightTop);
        Assert.AreEqual(baseline.PeakFeature.PeakAreaAboveZero, actual.PeakFeature.PeakAreaAboveZero);
    }

    [TestMethod]
    public void DetectUserAnchors_KeepsTailAnchorWhenCleanupIsEnabled() {
        var provider = new TailProvider();
        var parameter = CreateParameter();
        var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA };
        var anchor = CreateAnchor();

        AutomaticRtCorrectionUserAnchorObservation? Detect() => AutomaticRtCorrectionUserAnchorDetector
            .Detect(file, provider, parameter, new[] { anchor },
                RetentionTimeCorrectionPeakSelectionMode.ClosestToReferenceRt, 0.5d)
            .Observations.Single();

        Assert.IsFalse(parameter.RemoveTailingPeakArtifacts);
        var baseline = Detect();
        Assert.IsNotNull(baseline);
        Assert.AreEqual(AnchorRt, baseline!.Rt, 1e-6d);
        Assert.IsTrue(baseline.Height > anchor.MinimumPeakHeight);

        parameter.RemoveTailingPeakArtifacts = true;
        var actual = Detect();
        Assert.IsNotNull(actual);
        Assert.AreEqual(baseline.Rt, actual!.Rt);
        Assert.AreEqual(baseline.Mz, actual.Mz);
        Assert.AreEqual(baseline.Height, actual.Height);
    }

    private static ParameterBase CreateParameter() => new() {
        MachineCategory = MachineCategory.LCMS,
        TailingPeakCleanupStrength = TailingPeakCleanupStrength.Strong,
        IonMode = IonMode.Positive,
        RetentionTimeBegin = 0f,
        RetentionTimeEnd = 6f,
        MinimumAmplitude = 1000d,
        MinimumDatapoints = 3d,
        SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage,
        SmoothingLevel = 3,
    };

    private static MoleculeMsReference CreateAnchor() => new() {
        Name = "Synthetic tail anchor",
        PrecursorMz = Mass,
        ChromXs = new ChromXs(AnchorRt),
        MassTolerance = 0.01f,
        RetentionTimeTolerance = 0.1f,
        MinimumPeakHeight = 1000f,
        IsTargetMolecule = true,
    };

    private sealed class TailProvider : IDataProvider {
        private readonly ReadOnlyCollection<RawSpectrum> _scans =
            Array.AsReadOnly(Enumerable.Range(0, 600).Select(CreateScan).ToArray());

        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _scans;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => _scans;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) =>
            level == 1 ? _scans : Array.AsReadOnly(Array.Empty<RawSpectrum>());
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) =>
            Task.FromResult(_scans);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) =>
            Task.FromResult(_scans);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) =>
            Task.FromResult(LoadMsNSpectrums(level));

        private static RawSpectrum CreateScan(int i) {
            double x = i - 100d;
            double g = (i - 169d) / 3d;
            double parent = 1e9 * Math.Exp(x < 0d ? -0.5d * x * x / 64d : -x / 30d);
            double bump = 1e9 * Math.Exp(-69d / 30d) * 0.32d * Math.Exp(-0.5d * g * g);
            // Weak raw support despite a reproducible smoothed apex.
            double noise = (i % 4) switch { 0 => -.5, 1 => 1, 2 => .5, _ => -1 };
            double intensity = parent + bump + noise * Math.Min(6e6, .23 * (parent + bump));
            return new RawSpectrum {
                Index = i,
                OriginalIndex = i,
                ScanNumber = i,
                ScanStartTime = i * 0.01d,
                ScanStartTimeUnit = Units.Minute,
                MsLevel = 1,
                ScanPolarity = ScanPolarity.Positive,
                Spectrum = new[] { new RawPeakElement { Mz = Mass, Intensity = intensity } },
                DefaultArrayLength = 1,
                LowestObservedMz = Mass,
                HighestObservedMz = Mass,
                BasePeakMz = Mass,
                BasePeakIntensity = intensity,
                TotalIonCurrent = intensity,
            };
        }
    }
}
