using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace CompMs.Common.Components.Tests
{
    [TestClass()]
    public class ChroChroChromatogramTests
    {
        private const int Top = 30;
        private const int Start = 0;
        private const int End = 61; // exclusive

        [TestMethod()]
        public void GetPeakDetectionResult_FiniteGaussian_ReturnsPeakWithGivenBounds() {
            var intensities = Gaussian();

            var actual = GetPeakDetectionResult(intensities);

            Assert.IsNotNull(actual);
            Assert.AreEqual(Start, actual.ScanNumAtLeftPeakEdge);
            Assert.AreEqual(Top, actual.ScanNumAtPeakTop);
            Assert.AreEqual(End - 1, actual.ScanNumAtRightPeakEdge);
            Assert.AreEqual((float)intensities[Top], actual.IntensityAtPeakTop);
            Assert.AreEqual(1f, actual.SymmetryValue, 1e-3f);
        }

        [TestMethod()]
        public void GetPeakDetectionResult_NaNAtRightEdge_ReturnsNull() {
            var intensities = Gaussian();
            intensities[End - 1] = double.NaN;

            Assert.IsNull(GetPeakDetectionResult(intensities));
        }

        [TestMethod()]
        public void GetPeakDetectionResult_PositiveInfinityAtLeftEdge_ReturnsNull() {
            var intensities = Gaussian();
            intensities[Start] = double.PositiveInfinity;

            Assert.IsNull(GetPeakDetectionResult(intensities));
        }

        [TestMethod()]
        public void GetPeakDetectionResult_FiniteValuesWhoseDifferenceOverflows_ReturnsNull() {
            var intensities = Gaussian();
            intensities[Start] = -1e308;
            intensities[Top] = 1e308;
            Assert.IsTrue(intensities.All(v => !double.IsNaN(v) && !double.IsInfinity(v)));
            Assert.IsTrue(double.IsPositiveInfinity(intensities[Top] - intensities[Start]));

            Assert.IsNull(GetPeakDetectionResult(intensities));
        }

        // 61 points 0.01 min apart: a Gaussian (sigma 6 points, height 1e5) on a baseline of 1000, top at index 30.
        private static double[] Gaussian() {
            return Enumerable.Range(0, End).Select(i => 1000d + 1e5 * Math.Exp(-(i - Top) * (i - Top) / (2d * 6 * 6))).ToArray();
        }

        private static PeakDetectionResult GetPeakDetectionResult(double[] intensities) {
            var peaks = intensities.Select((intensity, i) => new ValuePeak(i, i * 0.01, 100d, intensity)).ToArray();
            using var chromatogram = new Chromatogram(peaks, ChromXType.RT, ChromXUnit.Min);
            using var chroChroChromatogram = ChroChroChromatogram.CreateFromChromatogram(chromatogram, NoiseEstimateParameter.GlobalParameter);
            return chroChroChromatogram.GetPeakDetectionResult(Top, Start, End, NoiseEstimateParameter.GlobalParameter.NoiseFactor, 1e5);
        }
    }
}
