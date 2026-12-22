using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Alignment.Tests;

[TestClass]
public class LadderNoiseRowMeterTests
{
    private const double Mz = 200.1, Cycle = .02;

    // A peak of 1000 at 1.00 min on a background of 100, with a shoulder of 700 at 0.90 min whose foot is at 0.82 min.
    private static readonly (double Rt, double Intensity)[] Shoulder = { (0d, 100), (.82, 100), (.88, 700), (.92, 700), (1d, 1000), (1.1, 100), (3d, 100) };

    [TestMethod]
    public void AClearPeakWhoseEdgeIsOnItsShoulderIsClear() {
        // The edges at 0.92 and 1.08 min have 700 and 280 of the 1000: 30 % above the higher edge, 90 % above the valley.
        Assert.AreEqual(30d, LadderNoiseRowCleanup.RisePercent(Peak(.92, 1d, 1.08, 700, 1000, 280)), 1e-9);
        Assert.AreEqual(90d, Rise(Shoulder, .92, 1d, 1.08), 1e-3);
    }

    [TestMethod]
    public void AValleyIsSoughtNoFartherThanThePeakIsWide() {
        // The tail starts at 0.5 min, and the peak is 0.16 min wide.
        var tail = new[] { (0d, 0d), (.5, 0), (.6, 800), (.92, 800), (1d, 1000), (1.08, 800), (3d, 600) };
        Assert.AreEqual(20d, Rise(tail, .92, 1d, 1.08), 1e-3);
        // Twice as wide, and the same signal: the start of the tail is within reach now, but the higher valley counts, which
        // is 0.32 min behind the right edge.
        Assert.AreEqual((200 + 200 * (1.48 - 1.08) / (3 - 1.08)) / 10, Rise(tail, .84, 1d, 1.16), 1e-3);
    }

    [TestMethod]
    public void AValleyEndsWhereTheSignalRisesAboveThePeak() {
        var beforeALargerPeak = new[] { (0d, 0d), (.9, 600), (1d, 1000), (1.06, 700), (1.1, 5000), (1.14, 0), (3d, 0) };
        Assert.AreEqual(30d, Rise(beforeALargerPeak, .94, 1d, 1.06), 1e-3);
    }

    [TestMethod]
    public void TheRowHasTheRiseOfItsClearestPeakWhateverTheRetentionTimesAre() {
        var shallow = new[] { (0d, 800d), (.92, 800), (1d, 1000), (1.08, 800), (3d, 800) };
        var spots = Enumerable.Range(0, 4).Select(_ => new AlignmentSpotProperty()).ToArray();
        var meter = new LadderNoiseRowMeter(Parameter());
        foreach (var (spot, file) in new[] { (0, 0), (1, 0), (1, 1), (2, 1), }) {
            meter.Add(spots[spot], Peak(.92, 1d, 1.08, 800, 1000, 800, file));
        }
        meter.Add(spots[3], Peak(.92, 1d, 1.08, 800, 1000, 800, file: 1, detected: false));
        meter.Add(spots[2], Peak(.92, 1d, 1.08, 400, 1000, 400));
        Assert.AreEqual(60d, meter.RisePercent(spots[2]), 1e-9, "Clear of its edges in one file, which no measurement changes.");

        Measure(meter, 0, shallow);
        Measure(meter, 1, Shoulder);

        Assert.AreEqual(20d, meter.RisePercent(spots[0]), 1e-3);
        Assert.AreEqual(90d, meter.RisePercent(spots[1]), 1e-3);
        Assert.AreEqual(60d, meter.RisePercent(spots[2]), 1e-9);
        Assert.AreEqual(100d, meter.RisePercent(spots[3]), "Nothing detected, nothing to judge.");
    }

    [DataTestMethod]
    [DataRow(false, DisplayName = "No spectra")]
    [DataRow(true, DisplayName = "Spectra of another run")]
    public void ARowWhosePeakIsNotInTheRawDataStays(bool hasSpectra) {
        var spot = new AlignmentSpotProperty();
        var meter = new LadderNoiseRowMeter(Parameter());
        var peak = Peak(.92, 1d, 1.08, 800, 1000, 800);
        if (hasSpectra) peak.MS1RawSpectrumIdRight = 99999;
        meter.Add(spot, peak);

        Measure(meter, 0, hasSpectra ? Shoulder : Array.Empty<(double, double)>());

        Assert.AreEqual(100d, meter.RisePercent(spot));
    }

    private static double Rise((double, double)[] trace, double left, double top, double right) {
        var spot = new AlignmentSpotProperty();
        var meter = new LadderNoiseRowMeter(Parameter());
        meter.Add(spot, Peak(left, top, right, 900, 1000, 900));
        Measure(meter, 0, trace);
        return meter.RisePercent(spot);
    }

    private static ParameterBase Parameter() => new() { SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage, SmoothingLevel = 0, CentroidMs1Tolerance = .01f, IonMode = IonMode.Positive };

    // Its retention times are those of a corrected axis; the scans are 2, 4, 6... because of the MS/MS scans between.
    private static AlignmentChromPeakFeature Peak(double left, double top, double right, double leftHeight, double height, double rightHeight, int file = 0, bool detected = true) => new() {
        PeakID = detected ? 1 : -1, FileID = file, Mass = Mz,
        PeakHeightLeft = leftHeight, PeakHeightTop = height, PeakHeightRight = rightHeight,
        ChromXsLeft = new ChromXs(left + 5), ChromXsTop = new ChromXs(top + 5), ChromXsRight = new ChromXs(right + 5),
        MS1RawSpectrumIdLeft = Scan(left), MS1RawSpectrumIdTop = Scan(top), MS1RawSpectrumIdRight = Scan(right),
    };

    private static int Scan(double rt) => 2 * (int)Math.Round(rt / Cycle);

    private static void Measure(LadderNoiseRowMeter meter, int file, (double Rt, double Intensity)[] trace) {
        var spectra = new List<RawSpectrum>();
        for (int i = 0; trace.Length > 0 && i * Cycle <= trace[trace.Length - 1].Rt + 1e-9; i++) {
            var rt = i * Cycle;
            var next = Math.Max(1, Array.FindIndex(trace, point => point.Rt >= rt - 1e-9));
            var (from, to) = (trace[next - 1], trace[next]);
            var intensity = from.Intensity + (to.Intensity - from.Intensity) * (rt - from.Rt) / (to.Rt - from.Rt);
            spectra.Add(new RawSpectrum { Index = 2 * i, ScanStartTime = rt, MsLevel = 1, ScanPolarity = ScanPolarity.Positive, Spectrum = new[] { new RawPeakElement { Mz = Mz, Intensity = intensity } } });
        }
        meter.Measure(file, new Ms1Spectra(spectra, IonMode.Positive, AcquisitionType.DDA), spectra, 2);
    }
}
