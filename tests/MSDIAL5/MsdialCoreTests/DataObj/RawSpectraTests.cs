using CompMs.MsdialCore.DataObj;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.MsdialCore.DataObj.Tests
{
    [TestClass]
    public class RawSpectraTests
    {
        [TestMethod]
        [DataRow(15.20444, 0d, 1, 1, DisplayName = "Issue 890: drift match within the same RT frame")]
        [DataRow(59d, 0d, -1, -1, DisplayName = "No MS2 inside the drift peak")]
        [DataRow(15.20444, 35d, 5, 5, DisplayName = "Closer RT among candidates inside the drift peak")]
        [DataRow(15.20444, 45d, 1, 5, DisplayName = "One representative per collision energy")]
        [DataRow(59d, 45d, -1, 5, DisplayName = "No representative for an energy without an eligible candidate")]
        public void LcImAifAssignsDriftMatchedMs2(double firstScanDrift, double laterScanEnergy, int expected35Ev, int expectedRepresentative) {
            // Issue #890, feature 334. Compact the scan IDs while preserving their order.
            const int driftMatchedMs2 = 1; // Original scan 18368
            const int distantMs2 = 2; // Original scan 18740
            const int driftApexMs1 = 3; // Original scan 18838
            const int laterMs2 = 5; // Original scan 20254, with synthetic drift and CE variants
            const double peakDrift = 15.20444;
            const double ms2FrameRt = 0.92013333333333336;
            const double collisionEnergy = 35d;
            var precursor = new RawPrecursorIon {
                SelectedIonMz = 1000d,
                IsolationWindowLowerOffset = 1000d,
                IsolationWindowUpperOffset = 1000d,
            };
            var spectra = new RawSpectra(new[] {
                new RawSpectrum { Index = 0, OriginalIndex = 0, MsLevel = 1, ScanStartTime = 0.7286 },
                AifScan(driftMatchedMs2, firstScanDrift, ms2FrameRt, collisionEnergy),
                AifScan(distantMs2, 59.86, ms2FrameRt, collisionEnergy),
                new RawSpectrum {
                    Index = driftApexMs1, OriginalIndex = driftApexMs1, MsLevel = 1,
                    ScanStartTime = 0.9413167, DriftTime = peakDrift, ScanPolarity = ScanPolarity.Positive,
                },
                new RawSpectrum { Index = 4, OriginalIndex = 4, MsLevel = 1, ScanStartTime = 0.9837 },
                laterScanEnergy > 0d ? AifScan(laterMs2, 16.2, 1.004883, laterScanEnergy)
                    : new RawSpectrum { Index = laterMs2, OriginalIndex = laterMs2, MsLevel = 1, ScanStartTime = 1.004883 },
                new RawSpectrum { Index = 6, OriginalIndex = 6, MsLevel = 1, ScanStartTime = 1.19675 },
            }, IonMode.Positive, AcquisitionType.AIF);
            var rtPeak = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
                Mass = 128.06034,
                ChromXsLeft = new ChromXs(new RetentionTime(0.7286)),
                ChromXsTop = new ChromXs(new RetentionTime(0.9837)),
                ChromXsRight = new ChromXs(new RetentionTime(1.19675)),
            }) {
                IonMode = IonMode.Positive,
                MS1RawSpectrumIdLeft = 0,
                MS1RawSpectrumIdTop = 4,
                MS1RawSpectrumIdRight = 6,
            };
            var driftPeak = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
                ChromXsLeft = new ChromXs(new DriftTime(14.00724, ChromXUnit.Msec)),
                ChromXsTop = new ChromXs(new DriftTime(peakDrift, ChromXUnit.Msec)),
                ChromXsRight = new ChromXs(new DriftTime(16.88052, ChromXUnit.Msec)),
            }) {
                IonMode = IonMode.Positive,
                MS1RawSpectrumIdTop = driftApexMs1,
            };

            var candidates = spectra.GetPeakMs2SpectraForDriftPeak(rtPeak, driftPeak, 0.025);
            driftPeak.SetMs2SpectrumId(candidates);

            Assert.AreEqual(expectedRepresentative, driftPeak.MS2RawSpectrumID);
            var has35Ev = expected35Ev >= 0;
            var has45Ev = laterScanEnergy == 45d;
            Assert.AreEqual((has35Ev ? 1 : 0) + (has45Ev ? 1 : 0), driftPeak.MS2RawSpectrumID2CE.Count);
            if (has35Ev) {
                Assert.AreEqual(collisionEnergy, driftPeak.MS2RawSpectrumID2CE[expected35Ev]);
            }
            if (has45Ev) {
                Assert.AreEqual(45d, driftPeak.MS2RawSpectrumID2CE[laterMs2]);
            }

            RawSpectrum AifScan(int index, double driftTime, double rt, double energy) => new RawSpectrum {
                Index = index,
                OriginalIndex = index,
                MsLevel = 2,
                ScanPolarity = ScanPolarity.Positive,
                ScanStartTime = rt,
                DriftTime = driftTime,
                CollisionEnergy = energy,
                Precursor = precursor,
            };
        }

        [TestMethod]
        public void GetMs1ChromatogramRtTest() {
            var spectra = new RawSpectra(new[]
            {
                new RawSpectrum { Index = 0, ScanStartTime = 1d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 100d, Intensity = 1000d, } } },
                new RawSpectrum { Index = 1, ScanStartTime = 2d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 101d, Intensity = 1001d, } } },
                new RawSpectrum { Index = 2, ScanStartTime = 3d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 102d, Intensity = 1002d, } } },
                new RawSpectrum { Index = 3, ScanStartTime = 4d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 103d, Intensity = 1003d, } } },
                new RawSpectrum { Index = 4, ScanStartTime = 5d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 104d, Intensity = 1004d, } } },
            },
            IonMode.Positive, AcquisitionType.DDA);
            var chromatogramRange = new ChromatogramRange(2d, 4d, ChromXType.RT, ChromXUnit.Min);
            var chromatogram = spectra.GetMS1ExtractedChromatogram(new MzRange(102, 2d), chromatogramRange).AsPeakArray();
            Assert.AreEqual(3, chromatogram.Length);
            Assert.AreEqual(1, chromatogram[0].Id);
            Assert.AreEqual(101d, chromatogram[0].Mz);
            Assert.AreEqual(1001d, chromatogram[0].Intensity);
            Assert.AreEqual(2d, chromatogram[0].Time);
            Assert.AreEqual(2, chromatogram[1].Id);
            Assert.AreEqual(102d, chromatogram[1].Mz);
            Assert.AreEqual(1002d, chromatogram[1].Intensity);
            Assert.AreEqual(3d, chromatogram[1].Time);
            Assert.AreEqual(3, chromatogram[2].Id);
            Assert.AreEqual(103d, chromatogram[2].Mz);
            Assert.AreEqual(1003d, chromatogram[2].Intensity);
            Assert.AreEqual(4d, chromatogram[2].Time);
        }

        [TestMethod]
        public void GetMs1ChromatogramDtTest() {
            var spectra = new RawSpectra(new[]
            {
                new RawSpectrum { Index = 0, DriftTime = 1d, ScanPolarity = ScanPolarity.Negative, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 100d, Intensity = 1000d, } } },
                new RawSpectrum { Index = 1, DriftTime = 2d, ScanPolarity = ScanPolarity.Negative, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 101d, Intensity = 1001d, } } },
                new RawSpectrum { Index = 2, DriftTime = 3d, ScanPolarity = ScanPolarity.Negative, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 102d, Intensity = 1002d, } } },
                new RawSpectrum { Index = 3, DriftTime = 4d, ScanPolarity = ScanPolarity.Negative, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 103d, Intensity = 1003d, } } },
                new RawSpectrum { Index = 4, DriftTime = 5d, ScanPolarity = ScanPolarity.Negative, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 104d, Intensity = 1004d, } } },
            },
            IonMode.Negative, AcquisitionType.DDA);
            var chromatogramRange = new ChromatogramRange(2d, 4d, ChromXType.Drift, ChromXUnit.Msec);
            var chromatogram = spectra.GetMS1ExtractedChromatogram(new MzRange(102, 2d), chromatogramRange).AsPeakArray();
            Assert.AreEqual(3, chromatogram.Length);
            Assert.AreEqual(1, chromatogram[0].Id);
            Assert.AreEqual(101d, chromatogram[0].Mz);
            Assert.AreEqual(1001d, chromatogram[0].Intensity);
            Assert.AreEqual(2d, chromatogram[0].Time);
            Assert.AreEqual(2, chromatogram[1].Id);
            Assert.AreEqual(102d, chromatogram[1].Mz);
            Assert.AreEqual(1002d, chromatogram[1].Intensity);
            Assert.AreEqual(3d, chromatogram[1].Time);
            Assert.AreEqual(3, chromatogram[2].Id);
            Assert.AreEqual(103d, chromatogram[2].Mz);
            Assert.AreEqual(1003d, chromatogram[2].Intensity);
            Assert.AreEqual(4d, chromatogram[2].Time);
        }

        [TestMethod()]
        public void GetMs1TotalIonChromatogramTest() {
            var spectra = new RawSpectra(new[]
            {
                new RawSpectrum { Index = 0, ScanStartTime = 1d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 100d, Intensity = 1000d, }, new RawPeakElement{ Mz = 105d, Intensity = 1005d, }, } },
                new RawSpectrum { Index = 1, ScanStartTime = 2d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 101d, Intensity = 1001d, }, new RawPeakElement{ Mz = 106d, Intensity = 1006d, }, } },
                new RawSpectrum { Index = 2, ScanStartTime = 3d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 102d, Intensity = 1002d, }, new RawPeakElement{ Mz = 107d, Intensity = 1007d, }, } },
                new RawSpectrum { Index = 3, ScanStartTime = 4d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 103d, Intensity = 1003d, }, new RawPeakElement{ Mz = 108d, Intensity = 1008d, }, } },
                new RawSpectrum { Index = 4, ScanStartTime = 5d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 104d, Intensity = 1004d, }, new RawPeakElement{ Mz = 109d, Intensity = 1009d, }, } },
            },
            IonMode.Positive, AcquisitionType.DDA);
            var chromatogramRange = new ChromatogramRange(2d, 4d, ChromXType.RT, ChromXUnit.Min);
            var chromatogram = spectra.GetMS1TotalIonChromatogram(chromatogramRange).AsPeakArray();
            Assert.AreEqual(3, chromatogram.Count);
            Assert.AreEqual(1, chromatogram[0].ID);
            Assert.AreEqual(106d, chromatogram[0].Mass);
            Assert.AreEqual(2007d, chromatogram[0].Intensity);
            Assert.AreEqual(2d, chromatogram[0].ChromXs.RT.Value);
            Assert.AreEqual(2, chromatogram[1].ID);
            Assert.AreEqual(107d, chromatogram[1].Mass);
            Assert.AreEqual(2009d, chromatogram[1].Intensity);
            Assert.AreEqual(3d, chromatogram[1].ChromXs.RT.Value);
            Assert.AreEqual(3, chromatogram[2].ID);
            Assert.AreEqual(108d, chromatogram[2].Mass);
            Assert.AreEqual(2011d, chromatogram[2].Intensity);
            Assert.AreEqual(4d, chromatogram[2].ChromXs.RT.Value);
        }

        [TestMethod()]
        public void GetMs1BasePeakChromatogramTest() {
            var spectra = new RawSpectra(new[]
            {
                new RawSpectrum { Index = 0, ScanStartTime = 1d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 100d, Intensity = 1000d, }, new RawPeakElement{ Mz = 105d, Intensity = 1005d, }, } },
                new RawSpectrum { Index = 1, ScanStartTime = 2d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 101d, Intensity = 1001d, }, new RawPeakElement{ Mz = 106d, Intensity = 1006d, }, } },
                new RawSpectrum { Index = 2, ScanStartTime = 3d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 102d, Intensity = 1002d, }, new RawPeakElement{ Mz = 107d, Intensity = 1007d, }, } },
                new RawSpectrum { Index = 3, ScanStartTime = 4d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 103d, Intensity = 1003d, }, new RawPeakElement{ Mz = 108d, Intensity = 1008d, }, } },
                new RawSpectrum { Index = 4, ScanStartTime = 5d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 104d, Intensity = 1004d, }, new RawPeakElement{ Mz = 109d, Intensity = 1009d, }, } },
            },
            IonMode.Positive, AcquisitionType.DDA);
            var chromatogramRange = new ChromatogramRange(2d, 4d, ChromXType.RT, ChromXUnit.Min);
            var chromatogram = spectra.GetMS1BasePeakChromatogram(chromatogramRange).AsPeakArray();
            Assert.AreEqual(3, chromatogram.Count);
            Assert.AreEqual(1, chromatogram[0].ID);
            Assert.AreEqual(106d, chromatogram[0].Mass);
            Assert.AreEqual(1006d, chromatogram[0].Intensity);
            Assert.AreEqual(2d, chromatogram[0].ChromXs.RT.Value);
            Assert.AreEqual(2, chromatogram[1].ID);
            Assert.AreEqual(107d, chromatogram[1].Mass);
            Assert.AreEqual(1007d, chromatogram[1].Intensity);
            Assert.AreEqual(3d, chromatogram[1].ChromXs.RT.Value);
            Assert.AreEqual(3, chromatogram[2].ID);
            Assert.AreEqual(108d, chromatogram[2].Mass);
            Assert.AreEqual(1008d, chromatogram[2].Intensity);
            Assert.AreEqual(4d, chromatogram[2].ChromXs.RT.Value);
        }

        [TestMethod()]
        public void GetMs1ExtractedChromatogramByHighestBasePeakMzTest() {
            var spectra = new RawSpectra(new[]
            {
                new RawSpectrum { Index = 0, ScanStartTime = 1d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 100d, Intensity = 1000d, }, new RawPeakElement{ Mz = 105d, Intensity = 1005d, },  } },
                new RawSpectrum { Index = 1, ScanStartTime = 2d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 101d, Intensity = 1001d, }, new RawPeakElement{ Mz = 106d, Intensity = 1006d, },  } },
                new RawSpectrum { Index = 2, ScanStartTime = 3d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 102d, Intensity = 1002d, }, new RawPeakElement{ Mz = 107d, Intensity = 1007d, },  } },
                new RawSpectrum { Index = 3, ScanStartTime = 4d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 103d, Intensity = 1003d, }, new RawPeakElement{ Mz = 108d, Intensity = 1008d, },  } },
                new RawSpectrum { Index = 4, ScanStartTime = 5d, ScanPolarity = ScanPolarity.Positive, MsLevel = 1, Spectrum = new[] { new RawPeakElement{ Mz = 104d, Intensity = 1004d, }, new RawPeakElement{ Mz = 109d, Intensity = 1009d, },  } },
            },
            IonMode.Positive, AcquisitionType.DDA);
            var features = new[]
            {
                new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = 103d, PeakHeightTop = 1000d, }),
                new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = 102d, PeakHeightTop = 3000d, }),
                new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = 104d, PeakHeightTop = 2000d, }),
                new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = 101d, PeakHeightTop = 1000d, }),
            };
            var chromatogramRange = new ChromatogramRange(2d, 4d, ChromXType.RT, ChromXUnit.Min);
            var chromatogram = spectra.GetMS1ExtractedChromatogramByHighestBasePeakMz(features, 2d, chromatogramRange).AsPeakArray();
            Assert.AreEqual(3, chromatogram.Count);
            Assert.AreEqual(1, chromatogram[0].ID);
            Assert.AreEqual(101d, chromatogram[0].Mass);
            Assert.AreEqual(1001d, chromatogram[0].Intensity);
            Assert.AreEqual(2d, chromatogram[0].ChromXs.RT.Value);
            Assert.AreEqual(2, chromatogram[1].ID);
            Assert.AreEqual(102d, chromatogram[1].Mass);
            Assert.AreEqual(1002d, chromatogram[1].Intensity);
            Assert.AreEqual(3d, chromatogram[1].ChromXs.RT.Value);
            Assert.AreEqual(3, chromatogram[2].ID);
            Assert.AreEqual(103d, chromatogram[2].Mass);
            Assert.AreEqual(1003d, chromatogram[2].Intensity);
            Assert.AreEqual(4d, chromatogram[2].ChromXs.RT.Value);
        }
    }
}
