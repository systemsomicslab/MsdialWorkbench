using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.MsdialGcMsApi.Algorithm.Tests
{
    /// <summary>
    /// The quant-mass step (<see cref="Ms1Dec.GetSpectrumFeaturesByQuantMassInformation"/>) leaves out a feature whose
    /// quant-mass chromatogram gives no peak. The .dcl file then holds only the kept features, in order, and GC-MS
    /// alignment reads a feature's deconvoluted spectrum back at the position its ScanID gives
    /// (<see cref="CompMs.MsdialCore.Utility.DataObjConverter"/> sets MSDecResultIdUsed to the ScanID), so the kept
    /// features' ScanIDs must be their positions.
    /// </summary>
    [TestClass]
    public class Ms1DecQuantMassTests
    {
        private const int ScanCount = 300;
        private const double ScanIntervalMin = 0.01;
        private const double Sigma = 4d;
        private const double Height = 100000d;
        private const int ModelHalfWidth = 15;

        // Three components, each with its own quant ion.
        private static readonly (int TopScan, double Mz)[] Components = new[] { (60, 50d), (150, 60d), (240, 70d) };

        private static double Intensity(int scan, int topScan) => 100d + Height * Math.Exp(-0.5 * Math.Pow((scan - topScan) / Sigma, 2));

        /// <summary>
        /// Positive MS1 scans, Index = position. With <paramref name="nanScan"/> &gt;= 0 the ion at
        /// <paramref name="nanMz"/> is NaN in that scan.
        /// </summary>
        private static List<RawSpectrum> BuildSpectra(int nanScan = -1, double nanMz = 0d) {
            var spectra = new List<RawSpectrum>(ScanCount);
            for (int scan = 0; scan < ScanCount; scan++) {
                var peaks = Components
                    .Select(c => new RawPeakElement { Mz = c.Mz, Intensity = scan == nanScan && c.Mz == nanMz ? double.NaN : Intensity(scan, c.TopScan) })
                    .ToArray();
                spectra.Add(new RawSpectrum {
                    Index = scan,
                    ScanNumber = scan,
                    MsLevel = 1,
                    ScanPolarity = ScanPolarity.Positive,
                    ScanStartTime = scan * ScanIntervalMin,
                    ScanStartTimeUnit = Units.Minute,
                    Spectrum = peaks,
                    DefaultArrayLength = peaks.Length,
                    LowestObservedMz = peaks.First().Mz,
                    HighestObservedMz = peaks.Last().Mz,
                });
            }
            return spectra;
        }

        /// <summary>An MS1Dec result for a component, as MSDecHandler gives it: ScanID is its position in the list.</summary>
        private static AnnotatedMSDecResult Deconvoluted(int scanId) {
            var (topScan, mz) = Components[scanId];
            var model = Enumerable.Range(topScan - ModelHalfWidth, 2 * ModelHalfWidth + 1)
                .Select(scan => ChromatogramPeak.Create(scan, mz, Intensity(scan, topScan), new RetentionTime(scan * ScanIntervalMin)))
                .ToList();
            var result = new MSDecResult {
                ScanID = scanId,
                RawSpectrumID = topScan,
                IonMode = IonMode.Positive,
                ChromXs = new ChromXs(new RetentionTime(topScan * ScanIntervalMin)),
                ModelPeakMz = mz,
                ModelPeakHeight = Height,
                ModelPeakChromatogram = model,
                Spectrum = new List<SpectrumPeak> { new SpectrumPeak(mz, Height) },
                ModelMasses = new List<double> { mz },
            };
            return new AnnotatedMSDecResult(result, new MsScanMatchResultContainer());
        }

        private static IReadOnlyList<SpectrumFeature> QuantMassStep(List<RawSpectrum> spectra) {
            var parameter = new MsdialGcmsParameter {
                IonMode = IonMode.Positive,
                CentroidMs1Tolerance = 0.5f,
                SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage,
                SmoothingLevel = 3,
            };
            var file = new AnalysisFileBean { AcquisitionType = AcquisitionType.DDA };
            var msdecResults = Enumerable.Range(0, Components.Length).Select(Deconvoluted).ToArray();
            return new Ms1Dec(parameter).GetSpectrumFeaturesByQuantMassInformation(file, spectra, msdecResults).Items;
        }

        /// <summary>
        /// Saves the features' results the way FileProcess does (in collection order) and reads each one back the way
        /// alignment does (at its ScanID).
        /// </summary>
        private static void AssertDclReadsBackByScanId(IReadOnlyList<SpectrumFeature> features) {
            var path = Path.GetTempFileName();
            try {
                MsdecResultsWriter.Write(path, features.Select(f => f.AnnotatedMSDecResult.MSDecResult).ToList(), isAnnotationInfoIncluded: true);
                using var loader = new MSDecLoader(path, new List<string>());
                foreach (var feature in features) {
                    var scan = feature.AnnotatedMSDecResult.MSDecResult;
                    var loaded = loader.LoadMSDecResult(scan.ScanID);
                    Assert.AreEqual(scan.ScanID, loaded.ScanID, "ScanID of the record read at that ScanID");
                    Assert.AreEqual(scan.ModelPeakMz, loaded.ModelPeakMz, $"ScanID {scan.ScanID}: model peak m/z of the record read at that ScanID");
                }
            }
            finally {
                File.Delete(path);
            }
        }

        [TestMethod]
        public void EveryFeatureKeptKeepsItsScanId() {
            var features = QuantMassStep(BuildSpectra());

            Assert.AreEqual(Components.Length, features.Count);
            for (int i = 0; i < features.Count; i++) {
                Assert.AreEqual(i, features[i].AnnotatedMSDecResult.MSDecResult.ScanID);
                Assert.AreEqual(Components[i].Mz, features[i].AnnotatedMSDecResult.MSDecResult.ModelPeakMz);
            }
            AssertDclReadsBackByScanId(features);
        }

        [TestMethod]
        public void FeatureLeftOutShiftsLaterScanIdsToTheirPositions() {
            // The second component's quant ion is NaN at the last scan of its model chromatogram, so the
            // difference between its quant peak's top and right edge is NaN and that feature gets no quant peak.
            var (topScan, mz) = Components[1];
            var features = QuantMassStep(BuildSpectra(nanScan: topScan + ModelHalfWidth, nanMz: mz));

            Assert.AreEqual(Components.Length - 1, features.Count);
            Assert.AreEqual(Components[0].Mz, features[0].AnnotatedMSDecResult.MSDecResult.ModelPeakMz);
            Assert.AreEqual(Components[2].Mz, features[1].AnnotatedMSDecResult.MSDecResult.ModelPeakMz);
            for (int i = 0; i < features.Count; i++) {
                Assert.AreEqual(i, features[i].AnnotatedMSDecResult.MSDecResult.ScanID, $"feature {i}: ScanID is its position");
            }
            AssertDclReadsBackByScanId(features);
        }
    }
}
