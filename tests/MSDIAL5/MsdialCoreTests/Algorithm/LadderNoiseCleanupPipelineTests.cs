using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialCore.Algorithm.Tests;

[TestClass]
public class LadderNoiseCleanupPipelineTests
{
    private const double BackgroundMz = 300.1, QuietMz = 500.2;

    [TestMethod]
    public void OnlyTheLadderGoesAndTheOthersKeepTheirMeasurements() {
        var parameter = Parameter();
        var all = Detect(parameter, threads: 1, out var none);
        Assert.IsNull(none, "No cleanup ran.");
        var ladder = all.Where(p => Math.Abs(p.PeakFeature.Mass - BackgroundMz) < .01).ToArray();
        var quiet = all.Where(p => Math.Abs(p.PeakFeature.Mass - QuietMz) < .01).ToArray();
        Assert.IsTrue(ladder.Length > 15, $"{ladder.Length} peaks at the background ion");
        Assert.AreEqual(3, quiet.Length);

        parameter.PeakPickBaseParam.RemoveLadderNoise = true;
        var cleaned = Detect(parameter, threads: 1, out var removed);

        Assert.AreEqual(all.Count, cleaned.Count + removed.Count);
        Assert.IsTrue(removed.All(p => p.Kind == PeakCleanupKind.LadderRipple && Math.Abs(p.Mz - BackgroundMz) < .01));
        Assert.IsTrue(removed.All(p => p.ProminencePercent < 30 && p.RippleRatio < 2.5 && p.Ripples >= 5));
        var left = cleaned.Where(p => Math.Abs(p.PeakFeature.Mass - BackgroundMz) < .01).ToArray();
        Assert.IsTrue(left.Length <= 5, $"{left.Length} of {ladder.Length} left");
        Assert.IsTrue(left.Any(p => Math.Abs(p.PeakFeature.ChromXsTop.Value - 14d) < .05), "The compound that shares the background ion's m/z stays.");
        // What stays is what was there, in order, with new IDs.
        var gone = new HashSet<(double, double)>(removed.Select(p => (p.Mz, p.Rt)));
        CollectionAssert.AreEqual(all.Where(p => !gone.Contains((p.PeakFeature.Mass, p.PeakFeature.ChromXsTop.Value))).Select(Measurements).ToArray(),
            cleaned.Select(Measurements).ToArray());
        CollectionAssert.AreEqual(Enumerable.Range(0, cleaned.Count).ToArray(), cleaned.Select(p => p.MasterPeakID).ToArray());
    }

    [DataTestMethod]
    [DataRow(2)]
    [DataRow(4)]
    public void TheResultDoesNotDependOnTheThreads(int threads) {
        var parameter = Parameter();
        parameter.PeakPickBaseParam.RemoveLadderNoise = true;
        var expected = Detect(parameter, threads: 1, out var expectedRemoved);
        var actual = Detect(parameter, threads, out var removed);
        CollectionAssert.AreEqual(expected.Select(Measurements).ToArray(), actual.Select(Measurements).ToArray());
        CollectionAssert.AreEqual(expectedRemoved.Select(p => (p.Mz, p.Rt, p.RippleRatio)).ToArray(), removed.Select(p => (p.Mz, p.Rt, p.RippleRatio)).ToArray());
    }

    [TestMethod]
    public void OtherModesAnchorsAndTargetedCompoundsKeepEveryPeak() {
        var parameter = Parameter();
        var expected = Detect(parameter, threads: 1, out _).Select(Measurements).ToArray();
        parameter.PeakPickBaseParam.RemoveLadderNoise = true;

        parameter.MachineCategory = MachineCategory.LCIMMS;
        CollectionAssert.AreEqual(expected, Detect(parameter, threads: 1, out var removed).Select(Measurements).ToArray());
        Assert.IsNull(removed);

        parameter.MachineCategory = MachineCategory.LCMS;
        CollectionAssert.AreEqual(expected, Detect(parameter, threads: 1, out removed, applyCleanups: false).Select(Measurements).ToArray());
        Assert.IsNull(removed);

        parameter.CompoundListInTargetMode = new List<MoleculeMsReference> { new MoleculeMsReference { PrecursorMz = BackgroundMz, MassTolerance = .01f } };
        var targeted = Detect(parameter, threads: 1, out removed);
        Assert.IsTrue(targeted.Count > 15);
        Assert.IsNull(removed);
    }

    [TestMethod]
    public void BothCleanupsAreListedTogether() {
        var parameter = Parameter();
        parameter.RemoveTailingPeakArtifacts = true;
        parameter.PeakPickBaseParam.RemoveLadderNoise = true;
        var all = Detect(Parameter(), threads: 1, out _);
        var cleaned = Detect(parameter, threads: 1, out var removed);
        Assert.AreEqual(all.Count, cleaned.Count + removed.Count);
    }

    private static List<ChromatogramPeakFeature> Detect(ParameterBase parameter, int threads, out IReadOnlyList<RemovedPeak> removed, bool applyCleanups = true) {
        var core = new PeakSpottingCore(parameter, applyCleanups);
        var peaks = core.Execute3DFeatureDetection(new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA }, new BackgroundProvider(), threads,
            CancellationToken.None, null, new ChromatogramRange(parameter.RetentionTimeBegin, parameter.RetentionTimeEnd, ChromXType.RT, ChromXUnit.Min));
        removed = core.RemovedPeaks;
        return peaks;
    }

    private static object Measurements(ChromatogramPeakFeature feature) {
        var p = feature.PeakFeature;
        return new {
            p.Mass, p.PeakHeightLeft, p.PeakHeightTop, p.PeakHeightRight, p.PeakAreaAboveZero, p.PeakAreaAboveBaseline,
            Left = p.ChromXsLeft.Value, Top = p.ChromXsTop.Value, Right = p.ChromXsRight.Value,
            feature.MS1RawSpectrumIdLeft, feature.MS1RawSpectrumIdTop, feature.MS1RawSpectrumIdRight, feature.PeakShape.SignalToNoise,
        };
    }

    private static ParameterBase Parameter() => new() {
        MinimumAmplitude = 300, MinimumDatapoints = 3, MachineCategory = MachineCategory.LCMS, CentroidMs1Tolerance = .01f,
        IonMode = IonMode.Positive, SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage, SmoothingLevel = 3,
        MassRangeBegin = 299, MassRangeEnd = 502, RetentionTimeBegin = 0, RetentionTimeEnd = 100,
    };

    // One scan per second for 20 min, with MS/MS scans between. One ion is always there. In the last 8 min it is
    // higher and swells at random times; in the larger part of the run it is quiet, so that the detection's own noise
    // estimate does not reject the swells. A compound of the same m/z elutes at 14 min; another m/z has three peaks and nothing else.
    private sealed class BackgroundProvider : BaseDataProvider {
        public BackgroundProvider() : base(Scans().ToArray()) { }

        private static IEnumerable<RawSpectrum> Scans() {
            var random = new Random(1);
            var swells = new List<(double Center, double Height)>();
            for (double center = 720d; center < 1190d; center += 14d + 12d * random.NextDouble()) swells.Add((center, 3000d + 1500d * random.NextDouble()));
            double Gauss(int i, double center, double sigma, double height) => height * Math.Exp(-.5 * Math.Pow((i - center) / sigma, 2));
            for (int i = 0; i < 1200; i++) {
                var ions = new List<RawPeakElement> {
                    new RawPeakElement { Mz = BackgroundMz, Intensity = 10000d + 30d * random.NextDouble() + 1000d / (1d + Math.Exp((660d - i) / 10d)) + swells.Sum(swell => Gauss(i, swell.Center, 3.5, swell.Height)) + Gauss(i, 840, 5, 15000d) },
                };
                var quiet = Gauss(i, 200, 5, 5000d) + Gauss(i, 230, 5, 3000d) + Gauss(i, 900, 8, 2000d);
                if (quiet > 10d) ions.Add(new RawPeakElement { Mz = QuietMz, Intensity = quiet });
                yield return new RawSpectrum {
                    Index = 2 * i, ScanStartTime = i / 60d, MsLevel = 1, ScanPolarity = ScanPolarity.Positive,
                    Spectrum = ions.ToArray(), DefaultArrayLength = ions.Count, LowestObservedMz = 299.5, HighestObservedMz = 501.5,
                };
                yield return new RawSpectrum {
                    Index = 2 * i + 1, ScanStartTime = (i + .5) / 60d, MsLevel = 2, ScanPolarity = ScanPolarity.Positive,
                    Spectrum = Array.Empty<RawPeakElement>(),
                };
            }
        }
    }
}
