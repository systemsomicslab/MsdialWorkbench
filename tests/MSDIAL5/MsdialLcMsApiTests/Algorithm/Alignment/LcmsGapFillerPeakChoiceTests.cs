using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>
/// Which point of a chromatogram the LC-MS gap filler takes for a file without a detected peak. All chromatograms are
/// invented: 101 scans, one every 0.01 min from 4.50 to 5.50 min; the row's center is 5.00 min (scan 50) and the
/// tolerance 0.1 min (scans 40 to 60).
/// </summary>
[TestClass]
public class LcmsGapFillerPeakChoiceTests
{
    private const double Mz = 500d;
    private const double RtTolerance = 0.105d;
    private const int Scans = 101;
    private const int Center = 50;

    // A run of zeros at the center is no peak top: the peak within the tolerance is taken, on whichever side it lies.
    [TestMethod]
    [DataRow(55, true, 0)]
    [DataRow(55, false, 0)]
    [DataRow(45, true, 0)]
    [DataRow(45, false, 0)]
    [DataRow(56, true, 1)]
    [DataRow(56, false, 1)]
    public void ZerosAtTheCenter_ThePeakBesideThemIsTaken(int apex, bool isForceInsert, int smoothingLevel) {
        var intensities = Flat(0d);
        Put(intensities, apex - 2, 100d, 600d, 1000d, 600d, 100d);

        var filled = Fill(intensities, isForceInsert, smoothingLevel);

        Assert.AreEqual(Time(apex), filled.ChromXsTop.RT.Value, 1e-9);
        Assert.IsTrue(filled.PeakHeightTop >= 600d, $"height {filled.PeakHeightTop}");
        Assert.IsTrue(filled.PeakAreaAboveZero > 0d);
    }

    // The same with a constant background instead of zeros.
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FlatStretchAboveZeroAtTheCenter_ThePeakBesideItIsTaken(bool isForceInsert) {
        var intensities = Flat(50d);
        Put(intensities, 54, 100d, 600d, 1000d, 600d, 100d);

        var filled = Fill(intensities, isForceInsert);

        Assert.AreEqual(1000d, filled.PeakHeightTop);
        Assert.AreEqual(Time(56), filled.ChromXsTop.RT.Value, 1e-9);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AllZeros_StayZero(bool isForceInsert) {
        var filled = Fill(Flat(0d), isForceInsert);

        Assert.AreEqual(0d, filled.PeakHeightTop);
        Assert.AreEqual(0d, filled.PeakAreaAboveZero);
        // Without "force insert" a chromatogram without a peak gives a cell that says so, not a peak of height 0.
        Assert.AreEqual(isForceInsert ? Center - FirstScanOfTheWindow : -1, filled.ChromScanIdTop);
    }

    // A flat top of a few equal points is a peak top. The rule asks for a strict fall on one side only.
    [TestMethod]
    [DataRow(1, true)]
    [DataRow(1, false)]
    [DataRow(2, true)]
    [DataRow(2, false)]
    [DataRow(3, true)]
    [DataRow(3, false)]
    public void FlatTopOfAFewEqualPoints_IsTaken(int equalPoints, bool isForceInsert) {
        var intensities = Flat(0d);
        Put(intensities, 53, 100d, 600d);
        Put(intensities, 55, Enumerable.Repeat(1000d, equalPoints).ToArray());
        Put(intensities, 55 + equalPoints, 600d, 100d);

        var filled = Fill(intensities, isForceInsert);

        Assert.AreEqual(1000d, filled.PeakHeightTop);
        Assert.AreEqual(Time(55), filled.ChromXsTop.RT.Value, 1e-9, "the end of the flat top that is nearer to the center");
    }

    // A peak farther from the center than the tolerance does not belong to the row.
    [TestMethod]
    public void PeakOutsideTheTolerance_ForcedTakesTheScanAtTheCenter() {
        var intensities = Flat(0d);
        Put(intensities, 68, 100d, 600d, 1000d, 600d, 100d);

        var filled = Fill(intensities, isForceInsert: true);

        Assert.AreEqual(0d, filled.PeakHeightTop);
        Assert.AreEqual(Time(Center), filled.ChromXsTop.RT.Value, 1e-9);
    }

    [TestMethod]
    public void PeakOutsideTheTolerance_NotForcedFindsNoPeak() {
        var intensities = Flat(0d);
        Put(intensities, 68, 100d, 600d, 1000d, 600d, 100d);

        var filled = Fill(intensities, isForceInsert: false);

        Assert.AreEqual(0d, filled.PeakHeightTop);
        Assert.AreEqual(-1, filled.ChromScanIdTop);
    }

    // A window of one to four scans, as with a slow scan cycle, is too short for a peak top. "Force insert" then takes the
    // scan nearest to the center, also when it is the first or the last one or lies outside the tolerance. Here the
    // shared GapFiller takes the middle of the window instead.
    [TestMethod]
    [DataRow(1, 4.80, 0)]
    [DataRow(2, 4.96, 0)]
    [DataRow(2, 5.12, 0)]
    [DataRow(3, 4.71, 2)]
    [DataRow(4, 4.84, 1)]
    public void WindowOfOneToFourScans_ForcedTakesTheScanNearestToTheCenter(int scans, double first, int nearest) {
        var filled = Cell();

        Filler(isForceInsert: true, smoothingLevel: 0).GapFill(SlowScans(first, scans), filled, At(Time(Center), Mz), peakWidth: 0.1, estimatedNoise: 1f);

        Assert.AreEqual(nearest, filled.ChromScanIdTop);
        Assert.AreEqual(first + 0.15 * nearest, filled.ChromXsTop.RT.Value, 1e-9);
        Assert.AreEqual(1000d * (first + 0.15 * nearest), filled.PeakHeightTop, 1e-6);
        Assert.IsTrue(0 <= filled.ChromScanIdLeft && filled.ChromScanIdLeft <= nearest && nearest <= filled.ChromScanIdRight && filled.ChromScanIdRight < scans);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    public void WindowOfOneToFourScans_NotForcedFindsNoPeak(int scans) {
        var filled = Cell();

        Filler(isForceInsert: false, smoothingLevel: 0).GapFill(SlowScans(4.84, scans), filled, At(Time(Center), Mz), peakWidth: 0.1, estimatedNoise: 1f);

        Assert.AreEqual(-1, filled.ChromScanIdTop);
        Assert.AreEqual(0d, filled.PeakHeightTop);
    }

    // Two equal points on a falling flank are a step, not a top.
    [TestMethod]
    public void StepOnAFallingFlank_IsNoPeakTop() {
        var intensities = Enumerable.Range(0, Scans).Select(i => 5000d - 40d * i).ToArray();
        intensities[53] = intensities[52];

        var filled = Fill(intensities, isForceInsert: false);

        Assert.AreEqual(-1, filled.ChromScanIdTop);
    }

    // The choice is the one of the shared GapFiller (LC-IM-MS, IMMS and direct infusion), which LC-MS used as well until
    // it got a filler of its own. The intensities are small whole numbers, so that equal neighbors are frequent.
    [TestMethod]
    [DataRow(true, 0)]
    [DataRow(false, 0)]
    [DataRow(true, 3)]
    [DataRow(false, 3)]
    public void AnyChromatogram_GivesWhatTheSharedGapFillerGives(bool isForceInsert, int smoothingLevel) {
        var random = new Random(20261223);
        var shared = new SharedRuleGapFiller(RtTolerance, isForceInsert, smoothingLevel);
        for (int n = 0; n < 3000; n++) {
            var levels = random.Next(1, 6);
            var occupied = random.NextDouble();
            var intensities = Enumerable.Range(0, Scans).Select(_ => random.NextDouble() < occupied ? random.Next(0, levels + 1) * 16d : 0d).ToArray();

            var expected = Fill(shared, intensities);
            var actual = Fill(intensities, isForceInsert, smoothingLevel);

            var message = $"chromatogram {n}: {string.Join(" ", intensities)}";
            Assert.AreEqual(expected.ChromScanIdTop, actual.ChromScanIdTop, message);
            Assert.AreEqual(expected.ChromScanIdLeft, actual.ChromScanIdLeft, message);
            Assert.AreEqual(expected.ChromScanIdRight, actual.ChromScanIdRight, message);
            Assert.AreEqual(expected.PeakHeightTop, actual.PeakHeightTop, message);
            Assert.AreEqual(expected.PeakAreaAboveZero, actual.PeakAreaAboveZero, 1e-6, message);
        }
    }

    // Issue #1061: the chromatogram lies in a pooled array that can be longer than the chromatogram. The points behind it
    // are left over from the file filled before, and one of them lies closer to the center than every scan of this file.
    [TestMethod]
    public void PointsLeftInThePooledArrayByAnotherFile_AreNotUsed() {
        var filler = Filler(isForceInsert: true, smoothingLevel: 3);
        var before = Spectra(first: 4.000, interval: 0.010, count: 200, mz: 900d, _ => 1d);
        // The signal only rises, so there is no peak top and the scan nearest to the center is taken.
        var file = Spectra(first: 4.007, interval: 0.015, count: 140, mz: 600d, rt => 100000d * rt);

        filler.GapFill(before, Cell(), At(5.00, 500d), peakWidth: 0.1, estimatedNoise: 1f);
        var filled = Cell();
        filler.GapFill(file, filled, At(5.20, 600d), peakWidth: 0.1, estimatedNoise: 1f);

        Assert.AreEqual(5.207, filled.ChromXsTop.RT.Value, 1e-9, "a scan of the file itself");
        Assert.AreEqual(520700d, filled.PeakHeightTop, 1d);
    }

    // The window read around the center is 1.5 times the least width of 0.2 min on each side: scans 20 to 80.
    private const int FirstScanOfTheWindow = 20;

    private static double Time(int scan) => 4.5 + 0.01 * scan;

    private static double[] Flat(double intensity) => Enumerable.Repeat(intensity, Scans).ToArray();

    private static void Put(double[] intensities, int start, params double[] values) => values.CopyTo(intensities, start);

    private static ChromXs At(double rt, double mz) => new(new RetentionTime(rt, ChromXUnit.Min)) { Mz = new MzValue(mz) };

    private static AlignmentChromPeakFeature Cell() => new() { FileID = 1, MasterPeakID = -1, PeakID = -1, IonMode = IonMode.Positive };

    private static LcmsGapFiller Filler(bool isForceInsert, int smoothingLevel) {
        return new LcmsGapFiller(RtTolerance, 0.01, SmoothingMethod.LinearWeightedMovingAverage, smoothingLevel, isForceInsert);
    }

    private static AlignmentChromPeakFeature Fill(double[] intensities, bool isForceInsert, int smoothingLevel = 0) {
        var cell = Cell();
        Filler(isForceInsert, smoothingLevel).GapFill(Spectra(intensities), cell, At(Time(Center), Mz), peakWidth: 0.1, estimatedNoise: 1f);
        return cell;
    }

    private static AlignmentChromPeakFeature Fill(GapFiller filler, double[] intensities) {
        var detected = new AlignmentChromPeakFeature {
            FileID = 0, MasterPeakID = 0, PeakID = 0, Mass = Mz, PeakHeightTop = 1000d,
            ChromXsLeft = At(Time(Center - 5), Mz), ChromXsTop = At(Time(Center), Mz), ChromXsRight = At(Time(Center + 5), Mz),
        };
        var cell = Cell();
        var spot = new AlignmentSpotProperty { AlignedPeakProperties = [detected, cell] };
        filler.GapFill(Spectra(intensities), null!, null!, spot, fileID: 1);
        return cell;
    }

    // One scan every 0.15 min; every scan has another intensity.
    private static Ms1Spectra SlowScans(double first, int scans) => Spectra(first, 0.15, scans, Mz, rt => 1000d * rt);

    private static Ms1Spectra Spectra(double[] intensities) {
        return Spectra(4.5, 0.01, intensities.Length, Mz, rt => intensities[(int)Math.Round((rt - 4.5) / 0.01)]);
    }

    private static Ms1Spectra Spectra(double first, double interval, int count, double mz, Func<double, double> intensity) {
        var spectra = Enumerable.Range(0, count).Select(i => {
            var rt = first + interval * i;
            return new RawSpectrum {
                Index = i, MsLevel = 1, ScanPolarity = ScanPolarity.Positive, ScanStartTime = rt,
                Spectrum = [new RawPeakElement { Mz = mz, Intensity = intensity(rt) }],
            };
        }).ToList();
        return new Ms1Spectra(spectra, IonMode.Positive, AcquisitionType.DDA);
    }

    /// <summary>The LC-MS gap filler as it was when it still used the shared <see cref="GapFiller"/>.</summary>
    private sealed class SharedRuleGapFiller : GapFiller
    {
        public SharedRuleGapFiller(double rtTolerance, bool isForceInsert, int smoothingLevel)
            : base(SmoothingMethod.LinearWeightedMovingAverage, smoothingLevel, isForceInsert) {
            AxTol = rtTolerance;
        }

        protected override double AxTol { get; }

        protected override ChromXs GetCenter(AlignmentSpotProperty spot, IEnumerable<AlignmentChromPeakFeature> peaks) {
            return At(peaks.Average(peak => peak.ChromXsTop.RT.Value), peaks.Argmax(peak => peak.PeakHeightTop).Mass);
        }

        protected override double GetPeakWidth(IEnumerable<AlignmentChromPeakFeature> peaks) => peaks.Max(peak => peak.PeakWidth(ChromXType.RT));

        protected override List<ChromatogramPeak> GetPeaks(Ms1Spectra ms1Spectra, RawSpectra rawSpectra, IReadOnlyList<RawSpectrum> spectrum, ChromXs center, double peakWidth, int fileID, SmoothingMethod smoothingMethod, int smoothingLevel) {
            var width = Math.Max(peakWidth, 0.2f);
            var range = new ChromatogramRange(center.RT.Value - width * 1.5, center.RT.Value + width * 1.5, ChromXType.RT, ChromXUnit.Min);
            return ms1Spectra.GetMs1ExtractedChromatogram(center.Mz.Value, 0.01, range).ChromatogramSmoothing(smoothingMethod, smoothingLevel).AsPeakArray();
        }
    }
}
