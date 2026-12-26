using CompMs.Common.Components;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.Common.Algorithm.PeakPick.Tests
{
    [TestClass()]
    public class PeakDetectionTests
    {
        [TestMethod()]
        public void PeakDetectionVS1Test1()
        {
            var actual = PeakDetection.PeakDetectionVS1(new List<ChromatogramPeak>(), 5, 1000);
            Assert.AreEqual(0, actual.Count);
        }

        [TestMethod()]
        public void PeakDetectionVS1Test2()
        {
            var peak1 = BuildPeak(0, 10, 700d, 10000d, 1000000d, 0.01);
            var peak2 = BuildPeak(21, 10, 800d, 10000d, 2000000d, peak1.Last().ChromXs.Value + 0.002);
            var actual = PeakDetection.PeakDetectionVS1(peak1.Concat(peak2).ToList(), 5, 1000);

            Assert.AreEqual(2, actual.Count);
            Assert.AreEqual(0, actual[0].PeakID);
            Assert.AreEqual(1, actual[1].PeakID);
            Assert.AreEqual(1000000d, actual[0].IntensityAtPeakTop);
            Assert.AreEqual(2000000d, actual[1].IntensityAtPeakTop);
            Assert.AreEqual(1000000d / 2000000d, actual[0].AmplitudeScoreValue);
            Assert.AreEqual(2000000d / 2000000d, actual[1].AmplitudeScoreValue);
            Assert.AreEqual(2, actual[0].AmplitudeOrderValue);
            Assert.AreEqual(1, actual[1].AmplitudeOrderValue);
            Assert.AreEqual(0, actual[0].ScanNumAtLeftPeakEdge);
            Assert.AreEqual(10, actual[0].ScanNumAtPeakTop);
            Assert.AreEqual(19, actual[0].ScanNumAtRightPeakEdge);
            Assert.AreEqual(20, actual[0].DataPointCount);
            Assert.AreEqual(19, actual[1].ScanNumAtLeftPeakEdge);
            Assert.AreEqual(31, actual[1].ScanNumAtPeakTop);
            Assert.AreEqual(41, actual[1].ScanNumAtRightPeakEdge);
            Assert.AreEqual(23, actual[1].DataPointCount);
        }

        [TestMethod()]
        public void PeakDetectionVS1FiltersPeaksNarrowerThanMinimumDatapoints()
        {
            var peak = BuildPeak(0, 10, 700d, 10000d, 1000000d, 0.01);
            var actual = PeakDetection.PeakDetectionVS1(peak.ToList(), 21, 1000);

            Assert.AreEqual(0, actual.Count);
        }

        [TestMethod()]
        public void PeakDetectionVS1ChromatogramFiltersPeaksNarrowerThanMinimumDatapoints()
        {
            var peak = BuildPeak(0, 10, 700d, 10000d, 1000000d, 0.01);
            using var chromatogram = new Chromatogram(peak, ChromXType.RT, ChromXUnit.Min);
            var detector = new PeakDetection(21, 1000);
            var actual = detector.PeakDetectionVS1(chromatogram);

            Assert.AreEqual(0, actual.Count);
        }

        [TestMethod()]
        public void GetPeakDetectionResult_FiniteGaussian_ReturnsPeakWithDatapointScanNumbers()
        {
            var datapoints = BuildDatapoints(Gaussian61());

            var actual = PeakDetection.GetPeakDetectionResult(datapoints, 30);

            Assert.IsNotNull(actual);
            Assert.AreEqual(100, actual.ScanNumAtLeftPeakEdge);
            Assert.AreEqual(130, actual.ScanNumAtPeakTop);
            Assert.AreEqual(160, actual.ScanNumAtRightPeakEdge);
            Assert.AreEqual((float)datapoints[30][3], actual.IntensityAtPeakTop);
            Assert.AreEqual(1f, actual.SymmetryValue, 1e-3f);
        }

        [TestMethod()]
        public void GetPeakDetectionResult_NaNAtRightEdge_ReturnsNull()
        {
            var intensities = Gaussian61();
            intensities[60] = double.NaN;

            Assert.IsNull(PeakDetection.GetPeakDetectionResult(BuildDatapoints(intensities), 30));
        }

        [TestMethod()]
        public void GetPeakDetectionResult_PositiveInfinityAtLeftEdge_ReturnsNull()
        {
            var intensities = Gaussian61();
            intensities[0] = double.PositiveInfinity;

            Assert.IsNull(PeakDetection.GetPeakDetectionResult(BuildDatapoints(intensities), 30));
        }

        [TestMethod()]
        public void GetPeakDetectionResult_FiniteValuesWhoseDifferenceOverflows_ReturnsNull()
        {
            var intensities = Gaussian61();
            intensities[0] = -1e308;
            intensities[30] = 1e308;
            Assert.IsTrue(intensities.All(v => !double.IsNaN(v) && !double.IsInfinity(v)));
            Assert.IsTrue(double.IsPositiveInfinity(intensities[30] - intensities[0]));

            Assert.IsNull(PeakDetection.GetPeakDetectionResult(BuildDatapoints(intensities), 30));
        }

        [TestMethod()]
        public void PeakDetectionVS1ChromatogramSkipsCandidateRunningIntoNaNTail()
        {
            var intensities = GaussianThenPeakCutByNaNTail();
            using var chromatogram = new Chromatogram(BuildPeaks(intensities), ChromXType.RT, ChromXUnit.Min);
            var detector = new PeakDetection(21, 1000);

            var actual = detector.PeakDetectionVS1(chromatogram);

            AssertOnlyTheGaussianIsDetected(intensities, actual);
        }

        [TestMethod()]
        public void PeakDetectionVS1PeakListSkipsCandidateRunningIntoNaNTail()
        {
            var intensities = GaussianThenPeakCutByNaNTail();

            var actual = PeakDetection.PeakDetectionVS1(BuildPeaks(intensities), 21, 1000);

            AssertOnlyTheGaussianIsDetected(intensities, actual);
        }

        [TestMethod()]
        public void PeakDetectionOptions_DefaultMatchesLegacyTwoArgConstructor()
        {
            using var chromatogram = BuildDenseHighNoiseChromatogram();
            var legacy = new PeakDetection(1, 0d).PeakDetectionVS1(chromatogram);
            var viaOptions = new PeakDetection(PeakDetectionOptions.Default).PeakDetectionVS1(chromatogram);

            Assert.AreEqual(legacy.Count, viaOptions.Count);
            for (var i = 0; i < legacy.Count; i++) {
                Assert.AreEqual(legacy[i].ScanNumAtLeftPeakEdge, viaOptions[i].ScanNumAtLeftPeakEdge);
                Assert.AreEqual(legacy[i].ScanNumAtPeakTop, viaOptions[i].ScanNumAtPeakTop);
                Assert.AreEqual(legacy[i].ScanNumAtRightPeakEdge, viaOptions[i].ScanNumAtRightPeakEdge);
                Assert.AreEqual(legacy[i].IntensityAtPeakTop, viaOptions[i].IntensityAtPeakTop);
            }
        }

        [TestMethod()]
        public void ManualNoiseThresholdReplacesAutoGlobalNoiseGateWithoutDoubleStacking()
        {
            using var chromatogram = BuildDenseHighNoiseChromatogram();
            var estimate = PeakDetection.EstimateNoise(chromatogram, PeakDetectionOptions.DefaultAutoNoiseFactor);
            Assert.IsTrue(estimate.Threshold > 110_000d && estimate.Threshold < 140_000d,
                $"Expected elevated auto noise gate (~122,900) on a peak-dense chromatogram, got {estimate.Threshold:F1}.");

            var autoPeaks = new PeakDetection(PeakDetectionOptions.Default).PeakDetectionVS1(chromatogram);
            Assert.IsTrue(HasPeakNearScan(autoPeaks, 154), "Strong neighbor peak at scan 154 should pass auto gate.");
            Assert.IsTrue(HasPeakNearScan(autoPeaks, 252), "Strong neighbor peak at scan 252 should pass auto gate.");
            Assert.IsFalse(HasPeakNearScan(autoPeaks, 181), "Medium peak (~60k above baseline) should be blocked by ~122.9k auto noise gate.");
            Assert.IsFalse(HasPeakNearScan(autoPeaks, 217), "Medium peak (~95k above baseline) should be blocked by ~122.9k auto noise gate.");

            var manual80k = new PeakDetection(new PeakDetectionOptions(
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: 80_000d)).PeakDetectionVS1(chromatogram);
            Assert.IsFalse(HasPeakNearScan(manual80k, 181), "Manual 80k must still reject the ~60k peak.");
            Assert.IsTrue(HasPeakNearScan(manual80k, 217), "Manual 80k must replace the ~122.9k auto gate and detect the ~95k peak.");

            var manual50k = new PeakDetection(new PeakDetectionOptions(
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: 50_000d)).PeakDetectionVS1(chromatogram);
            Assert.IsTrue(HasPeakNearScan(manual50k, 181), "Manual 50k must detect the ~60k peak without stacking the ~122.9k auto gate.");
            Assert.IsTrue(HasPeakNearScan(manual50k, 217), "Manual 50k must detect the ~95k peak.");

            var manualAtAutoThreshold = new PeakDetection(new PeakDetectionOptions(
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: estimate.Threshold)).PeakDetectionVS1(chromatogram);
            CollectionAssert.AreEqual(
                autoPeaks.Select(p => p.ScanNumAtPeakTop).ToArray(),
                manualAtAutoThreshold.Select(p => p.ScanNumAtPeakTop).ToArray(),
                "Manual mode set to the exact auto threshold must match automatic mode.");
        }

        [TestMethod()]
        public void ManualNoiseThresholdZeroDisablesOnlyGlobalGateAndKeepsOtherConditionsActive()
        {
            using var chromatogram = BuildDenseHighNoiseChromatogram();
            var manualZero = new PeakDetection(new PeakDetectionOptions(
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: 0d)).PeakDetectionVS1(chromatogram);

            Assert.IsTrue(HasPeakNearScan(manualZero, 181), "Manual 0 disables the global noise gate for the ~60k peak.");
            Assert.IsTrue(HasPeakNearScan(manualZero, 217), "Manual 0 disables the global noise gate for the ~95k peak.");
            Assert.IsFalse(HasPeakNearScan(manualZero, 315), "Micro-bump below 4x local AmplitudeNoise must still be rejected when manual threshold is 0.");

            var peak217 = manualZero.Single(p => Math.Abs(p.ScanNumAtPeakTop - 217) <= 2);
            var (peak217MinHeight, peak217MaxHeight) = chromatogram.PeakHeightFromBounds(
                peak217.ScanNumAtLeftPeakEdge, peak217.ScanNumAtRightPeakEdge + 1, peak217.ScanNumAtPeakTop);

            // Boundary check on ManualNoiseThreshold: exact maxPeakHeight passes, just above rejects.
            var atBoundary = new PeakDetection(new PeakDetectionOptions(
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: peak217MaxHeight)).PeakDetectionVS1(chromatogram);
            Assert.IsTrue(HasPeakNearScan(atBoundary, 217), "Exact maxPeakHeight boundary should pass.");

            var aboveBoundary = new PeakDetection(new PeakDetectionOptions(
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: peak217MaxHeight + 1d)).PeakDetectionVS1(chromatogram);
            Assert.IsFalse(HasPeakNearScan(aboveBoundary, 217), "Threshold just above maxPeakHeight should reject.");

            // MinimumAmplitudeCriteria still enforces prominence above the higher boundary when manual threshold is 0.
            var filteredByMinAmp = new PeakDetection(new PeakDetectionOptions(
                minimumAmplitudeCriteria: peak217MinHeight + 1d,
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: 0d)).PeakDetectionVS1(chromatogram);
            Assert.IsFalse(HasPeakNearScan(filteredByMinAmp, 217), "MinimumAmplitudeCriteria must remain active when manual noise threshold is 0.");

            // MinimumDatapointCriteria still filters peaks narrower than required.
            var filteredByWidth = new PeakDetection(new PeakDetectionOptions(
                minimumDatapointCriteria: peak217.DataPointCount + 2,
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: 0d)).PeakDetectionVS1(chromatogram);
            Assert.IsFalse(HasPeakNearScan(filteredByWidth, 217), "MinimumDatapointCriteria must remain active when manual noise threshold is 0.");

            // SlopeNoiseFoldCriteria still gates peak starts when raised high.
            var filteredBySlope = new PeakDetection(new PeakDetectionOptions(
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: 0d,
                slopeNoiseFoldCriteria: 100d)).PeakDetectionVS1(chromatogram);
            Assert.IsFalse(HasPeakNearScan(filteredBySlope, 217), "SlopeNoiseFoldCriteria must remain active when manual noise threshold is 0.");
        }

        [TestMethod()]
        public void EstimateNoiseAndEmptyChromatogramAndInvalidOptionsBehaveSafely()
        {
            using var empty = new Chromatogram(Array.Empty<ValuePeak>(), ChromXType.RT, ChromXUnit.Min);
            var emptyEstimate = PeakDetection.EstimateNoise(empty);
            Assert.AreEqual(0d, emptyEstimate.EstimatedNoise);
            Assert.AreEqual(0d, emptyEstimate.Threshold);
            Assert.AreEqual(0, new PeakDetection(PeakDetectionOptions.Default).PeakDetectionVS1(empty).Count);

            using var chromatogram = BuildDenseHighNoiseChromatogram();
            var e1 = PeakDetection.EstimateNoise(chromatogram, 1d);
            var e3 = PeakDetection.EstimateNoise(chromatogram, 3d);
            Assert.AreEqual(e1.EstimatedNoise, e3.EstimatedNoise, 1e-6);
            Assert.AreEqual(e1.EstimatedNoise * 3d, e3.Threshold, 1e-6);

            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new PeakDetectionOptions(minimumDatapointCriteria: -1d));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new PeakDetectionOptions(minimumAmplitudeCriteria: -1d));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new PeakDetectionOptions(autoNoiseFactor: 0d));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new PeakDetectionOptions(manualNoiseThreshold: -0.1d));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new PeakDetectionOptions(averagePeakWidth: 0));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new PeakDetectionOptions(amplitudeNoiseFoldCriteria: -1d));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new PeakDetectionOptions(slopeNoiseFoldCriteria: double.NaN));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => PeakDetection.EstimateNoise(chromatogram, 0d));
            Assert.AreEqual(PeakDetectionOptions.DefaultAveragePeakWidth, new PeakDetection(new PeakDetectionOptions()).Options.AveragePeakWidth);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new PeakDetection(default(PeakDetectionOptions)));
        }

        [TestMethod()]
        public void EstimatedNoiseMatchesPeakResultWhenAutomaticNoiseIsBelowTheSignalFloor()
        {
            var peaks = Enumerable.Range(0, 100).Select(i => new ValuePeak(
                i, i * 0.1d, 50d, 1000d * Math.Exp(-Math.Pow((i - 50) / 5d, 2)))).ToArray();
            using var chromatogram = new Chromatogram(peaks, ChromXType.RT, ChromXUnit.Min);

            var estimate = PeakDetection.EstimateNoise(chromatogram);
            var detected = new PeakDetection(PeakDetectionOptions.Default).PeakDetectionVS1(chromatogram).Single();

            Assert.AreEqual(1d, estimate.EstimatedNoise);
            Assert.AreEqual(detected.EstimatedNoise, estimate.EstimatedNoise,
                "The public estimate must use the same minimum noise floor as peak detection results.");
            Assert.AreEqual(1000f, detected.IntensityAtPeakTop);
            Assert.AreEqual(1000f, detected.SignalToNoise);
        }

        [TestMethod()]
        public void PeakDetectionAcceptsMaximumAveragePeakWidthWithoutIndexOverflow()
        {
            using var chromatogram = BuildDenseHighNoiseChromatogram();
            var detector = new PeakDetection(new PeakDetectionOptions(
                noiseThresholdMode: PeakDetectionNoiseThresholdMode.Manual,
                manualNoiseThreshold: 0d,
                averagePeakWidth: int.MaxValue));

            var detected = detector.PeakDetectionVS1(chromatogram);

            Assert.IsTrue(detected.Count > 0);
        }

        private static bool HasPeakNearScan(IEnumerable<PeakDetectionResult> results, int targetScan) =>
            results.Any(peak => Math.Abs(peak.ScanNumAtPeakTop - targetScan) <= 2);

        // 1,333 scans (~27 bins of 50 scans) mimicking the dense GC-MS TIC window (RT 10-15 min) where
        // over half the 50-scan bins contain real peaks so auto noise (median bin range * 3) lands near ~122,900.
        private static Chromatogram BuildDenseHighNoiseChromatogram()
        {
            var intensities = new double[1333];
            for (var i = 0; i < intensities.Length; i++) {
                // Multi-frequency low-amplitude baseline fluctuation that survives internal LWMA(1)x2 smoothing
                // (AmplitudeNoise ~1,000 => 4x local step-noise floor ~4,000, similar to the GC-MS TIC sample).
                intensities[i] = 40_000d + 1_800d * Math.Sin(i * 0.7d) + 900d * Math.Cos(i * 1.1d);
            }
            void AddGaussian(int center, double height, double sigma) {
                for (var i = Math.Max(0, center - (int)(sigma * 5)); i < Math.Min(intensities.Length, center + (int)(sigma * 5) + 1); i++) {
                    var z = (i - center) / sigma;
                    intensities[i] += height * Math.Exp(-0.5 * z * z);
                }
            }
            // Target peaks of varying heights near scans 154, 181, 217, and 252
            AddGaussian(154, 210_000d, 6d);
            AddGaussian(181, 60_000d, 6d);
            AddGaussian(217, 95_000d, 6d);
            AddGaussian(252, 260_000d, 7d);
            // Tiny micro-bump below 4x local AmplitudeNoise
            AddGaussian(315, 2_000d, 4d);
            // Dense peaks across remaining bins so median 50-scan bin range ~41,000 -> auto Noise ~122,900
            var extraPeaks = new (int center, double height)[] {
                (70, 38_000d), (120, 88_000d),
                (375, 95_000d), (402, 340_000d), (477, 1_400_000d),
                (560, 320_000d), (649, 330_000d), (710, 86_000d),
                (807, 1_280_000d), (900, 82_000d), (975, 980_000d),
                (1040, 86_000d), (1100, 92_000d), (1186, 550_000d),
                (1260, 86_000d),
            };
            foreach (var (center, height) in extraPeaks) {
                AddGaussian(center, height, 6d);
            }
            var peaks = intensities.Select((intensity, i) => new ValuePeak(i, 10d + i * 0.00375d, 50d, intensity)).ToArray();
            return new Chromatogram(peaks, ChromXType.RT, ChromXUnit.Min);
        }

        private const int NaNTailStart = 141;

        // 200 points 0.01 min apart on a baseline of 1000: a Gaussian (sigma 5 points, height 1e6) with its top at 60, then a second
        // one with its top at 140 whose right half is replaced by NaN from NaNTailStart to the end, as in a corrupt export.
        private static double[] GaussianThenPeakCutByNaNTail()
        {
            return Enumerable.Range(0, 200)
                .Select(i => i >= NaNTailStart
                    ? double.NaN
                    : 1000d + 1e6 * Math.Exp(-(i - 60) * (i - 60) / (2d * 5 * 5)) + 1e6 * Math.Exp(-(i - 140) * (i - 140) / (2d * 5 * 5)))
                .ToArray();
        }

        private static void AssertOnlyTheGaussianIsDetected(double[] intensities, List<PeakDetectionResult> actual)
        {
            Assert.AreEqual(1, actual.Count);
            Assert.AreEqual(60, actual[0].ScanNumAtPeakTop);
            Assert.AreEqual((float)intensities[60], actual[0].IntensityAtPeakTop);
            Assert.IsTrue(actual[0].ScanNumAtLeftPeakEdge < 60);
            Assert.IsTrue(actual[0].ScanNumAtRightPeakEdge > 60 && actual[0].ScanNumAtRightPeakEdge < NaNTailStart);
        }

        // 61 points 0.01 min apart: a Gaussian (sigma 6 points, height 1e5) on a baseline of 1000, top at index 30.
        private static double[] Gaussian61()
        {
            return Enumerable.Range(0, 61).Select(i => 1000d + 1e5 * Math.Exp(-(i - 30) * (i - 30) / (2d * 6 * 6))).ToArray();
        }

        // {scan number, time, m/z, intensity}; scan numbers start at 100 to tell them from list indices.
        private static List<double[]> BuildDatapoints(double[] intensities)
        {
            return intensities.Select((intensity, i) => new double[] { 100 + i, i * 0.01, 100d, intensity }).ToList();
        }

        private static ChromatogramPeak[] BuildPeaks(double[] intensities)
        {
            return intensities.Select((intensity, i) => ChromatogramPeak.Create(i, 100d, intensity, new RetentionTime(i * 0.01))).ToArray();
        }

        private ChromatogramPeak[] BuildPeak(int start, int radian, double mass, double baseIntensity, double topIntensity, double baseTime)
        {
            var results = Enumerable.Range(start, radian * 2 + 1).Select(i => ChromatogramPeak.Create(i, mass, baseIntensity, new RetentionTime(baseTime + i * 0.002))).ToArray();
            for (int i = 0; i <= radian; i++) {
                results[radian - i].Intensity = results[radian + i].Intensity = baseIntensity + (topIntensity - baseIntensity) / (i + 1) / (i + 1);
            }
            return results;
        }
    }
}
