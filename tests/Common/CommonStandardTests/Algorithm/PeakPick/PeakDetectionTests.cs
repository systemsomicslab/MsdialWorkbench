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
