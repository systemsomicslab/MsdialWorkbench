using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialCore.MSDec.Tests;

/// <summary>
/// GC-MS MS1Dec fits the target model together with the neighbouring models i-1, i-2, i+1 and i+2 (in peak-top order)
/// that overlap its range. When the second model on a side overlaps, the window reaches it and the first model on that
/// side lies inside the window, so the least-squares pattern fits both, whether or not the first overlaps the target.
/// </summary>
[TestClass]
public class MSDecHandlerGcmsPatternTests
{
    [DataTestMethod]
    [DataRow(false, false, false, false, MsDecPattern.C)]
    [DataRow(true, false, false, false, MsDecPattern.BC)]
    [DataRow(false, true, false, false, MsDecPattern.ABC)]
    [DataRow(true, true, false, false, MsDecPattern.ABC)]
    [DataRow(false, false, true, false, MsDecPattern.CD)]
    [DataRow(true, false, true, false, MsDecPattern.BCD)]
    [DataRow(false, true, true, false, MsDecPattern.ABCD)]
    [DataRow(true, true, true, false, MsDecPattern.ABCD)]
    [DataRow(false, false, false, true, MsDecPattern.CDE)]
    [DataRow(true, false, false, true, MsDecPattern.BCDE)]
    [DataRow(false, true, false, true, MsDecPattern.ABCDE)]
    [DataRow(true, true, false, true, MsDecPattern.ABCDE)]
    [DataRow(false, false, true, true, MsDecPattern.CDE)]
    [DataRow(true, false, true, true, MsDecPattern.BCDE)]
    [DataRow(false, true, true, true, MsDecPattern.ABCDE)]
    [DataRow(true, true, true, true, MsDecPattern.ABCDE)]
    public void EveryNeighbourOverlapCombinationFitsEveryModelInTheWindow(
        bool isOneLeftModel, bool isTwoLeftModel, bool isOneRightModel, bool isTwoRightModel, MsDecPattern expected) {
        Assert.AreEqual(expected, MSDecHandler.GetGcmsMsDecPattern(isOneLeftModel, isTwoLeftModel, isOneRightModel, isTwoRightModel));
    }

    private const int ScanCount = 400;
    private const double ScanIntervalMin = 0.005;
    private const double BackgroundMz = 40d;
    private const double BackgroundIntensity = 2000d;
    private const double NoiseLevel = 200d;
    private const double TargetBaseMz = 57d;
    private const double SharedMz = 73d;
    private const double TargetSharedIonRatio = 0.5;

    // A broad, tall component (i-2), a narrow one on its upper flank (i-1) and the narrow target (i). The broad
    // component's range reaches into the target's range; the narrow i-1 ends before the target starts. The broad
    // component and the target share m/z 73, and at the target's peak top the broad component's m/z 73 tail is about
    // half the target's own m/z 73 signal.
    private static readonly (int TopScan, double Sigma, double Height, (double Mz, double Ratio)[] Ions)[] Components = new[] {
        (150, 20d, 400000d, new[] { (60d, 1d), (SharedMz, 0.8), (89d, 0.4) }),
        (160, 2.5, 60000d, new[] { (55d, 1d), (77d, 0.5), (105d, 0.25) }),
        (200, 2.5, 60000d, new[] { (TargetBaseMz, 1d), (SharedMz, TargetSharedIonRatio), (117d, 0.3) }),
    };

    // Deterministic noise between NoiseLevel and 2 x NoiseLevel on every component ion, so that the peak edges end where
    // the signal reaches the noise instead of running far into the noise-free tails.
    private static double Noise(int scan, double mz) {
        var hash = unchecked((uint)(scan * 7919 + (int)mz * 104729) * 2654435761u);
        return NoiseLevel + NoiseLevel * ((hash >> 16) % 1000) / 1000d;
    }

    private static List<RawSpectrum> BuildSpectra() {
        var spectra = new List<RawSpectrum>(ScanCount);
        var componentMzs = Components.SelectMany(c => c.Ions).Select(ion => ion.Mz).Distinct().ToArray();
        for (int scan = 0; scan < ScanCount; scan++) {
            var intensities = new SortedDictionary<double, double> { [BackgroundMz] = BackgroundIntensity };
            foreach (var mz in componentMzs) {
                intensities[mz] = Noise(scan, mz);
            }
            foreach (var (topScan, sigma, height, ions) in Components) {
                var shape = Math.Exp(-0.5 * Math.Pow((scan - topScan) / sigma, 2));
                foreach (var (mz, ratio) in ions) {
                    intensities[mz] += height * ratio * shape;
                }
            }
            var array = intensities.Select(pair => new RawPeakElement { Mz = pair.Key, Intensity = pair.Value }).ToArray();
            spectra.Add(new RawSpectrum {
                Index = scan,
                ScanNumber = scan,
                MsLevel = 1,
                ScanPolarity = ScanPolarity.Positive,
                ScanStartTime = scan * ScanIntervalMin,
                ScanStartTimeUnit = Units.Minute,
                Spectrum = array,
                DefaultArrayLength = array.Length,
                LowestObservedMz = array.First().Mz,
                HighestObservedMz = array.Last().Mz,
                BasePeakMz = array.OrderByDescending(p => p.Intensity).First().Mz,
                BasePeakIntensity = array.Max(p => p.Intensity),
                TotalIonCurrent = array.Sum(p => p.Intensity),
            });
        }
        return spectra;
    }

    private static ParameterBase BuildParameter() {
        return new ParameterBase {
            IonMode = IonMode.Positive,
            MSDataType = MSDataType.Centroid,
            AccuracyType = AccuracyType.IsNominal,
            MassSliceWidth = 0.5f,
            CentroidMs1Tolerance = 0.5f,
            MassRangeBegin = 30f,
            MassRangeEnd = 200f,
            MinimumAmplitude = 1000d,
            MinimumDatapoints = 5d,
            SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage,
            SmoothingLevel = 3,
            AveragePeakWidth = 10f,
            SigmaWindowValue = 0.5f,
            AmplitudeCutoff = 0f,
        };
    }

    private static List<MSDecResult> Deconvolute(List<RawSpectrum> spectra) {
        var parameter = BuildParameter();
        var provider = new StandardDataProvider(spectra);
        var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA };
        var range = new ChromatogramRange(0d, ScanCount * ScanIntervalMin, ChromXType.RT, ChromXUnit.Min);
        var features = new PeakSpottingCore(parameter).Execute3DFeatureDetection(file, provider, 1, CancellationToken.None, null, range);
        Assert.IsTrue(features.Count > 0, "the synthetic data must give peak features");
        return MSDecHandler.GetMSDecResults(spectra, features, parameter, new ReportProgress(null, 0d, 100d));
    }

    // A result's model chromatogram spans its model's range. Its peak IDs are spectrum positions, which equal the MS1
    // chromatogram scans here because every scan is a positive MS1 scan.
    private static int RangeLeft(MSDecResult result) => result.ModelPeakChromatogram.First().ID;
    private static int RangeRight(MSDecResult result) => result.ModelPeakChromatogram.Last().ID;
    private static string Range(MSDecResult result) => $"{RangeLeft(result)}-{RangeRight(result)}";

    private static double IntensityAt(MSDecResult result, double mz) {
        return result.Spectrum.Where(p => Math.Abs(p.Mass - mz) < 0.5).Sum(p => p.Intensity);
    }

    [TestMethod]
    public void TargetFitsAnOverlappingSecondLeftModelWhenTheFirstLeftModelDoesNotOverlap() {
        var spectra = BuildSpectra();
        var results = Deconvolute(spectra);

        Assert.AreEqual(Components.Length, results.Count, "one deconvolution result per component");
        for (int i = 0; i < results.Count; i++) {
            Assert.AreEqual(Components[i].TopScan, results[i].RawSpectrumID, 1, $"result {i} is component {i}");
        }
        var (twoLeft, oneLeft, target) = (results[0], results[1], results[2]);

        // The case under test: model i-2 overlaps the target's range, model i-1 does not.
        Assert.IsTrue(RangeRight(twoLeft) > RangeLeft(target), $"model i-2 ({Range(twoLeft)}) overlaps the target ({Range(target)})");
        Assert.IsTrue(RangeRight(oneLeft) <= RangeLeft(target), $"model i-1 ({Range(oneLeft)}) ends before the target ({Range(target)})");

        // The raw m/z 73 at the target's top carries a large share of the broad i-2 component's tail.
        var raw = spectra[target.RawSpectrumID].Spectrum;
        var rawShared = raw.Single(p => p.Mz == SharedMz).Intensity;
        var rawTargetOnly = raw.Single(p => p.Mz == TargetBaseMz).Intensity * TargetSharedIonRatio;
        Assert.IsTrue(rawShared > 1.3 * rawTargetOnly, $"raw m/z 73 {rawShared} vs the target's own {rawTargetOnly}");

        // With model i-2 in the fit, the target keeps only its own m/z 73: its share of the target's base ion. Fitting
        // the target alone attributes part of the i-2 tail to it.
        var baseIon = IntensityAt(target, TargetBaseMz);
        var shared = IntensityAt(target, SharedMz);
        Assert.IsTrue(baseIon > 0d, "the target's base ion is in its deconvoluted spectrum");
        Assert.AreEqual(TargetSharedIonRatio, shared / baseIon, 0.05 * TargetSharedIonRatio, $"target m/z 73 / m/z 57 = {shared} / {baseIon}");
    }
}
