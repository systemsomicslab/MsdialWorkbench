using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialLcMsApi.Algorithm.Tests;

/// <summary>
/// The deconvolution of a file builds the MS1 spectra of its DIA features once, for all of them, instead of once per
/// feature. Every feature's result must be the one a feature deconvoluted on its own gets, bit for bit, on the
/// single-thread path and with any number of workers sharing the spectra.
/// </summary>
[TestClass]
public sealed class Ms2DecSharedRawSpectraTests
{
    private static readonly double[] Energies = [10d, 30d];

    [TestMethod]
    [DataRow(AcquisitionType.AIF, 1)]
    [DataRow(AcquisitionType.AIF, 2)]
    [DataRow(AcquisitionType.SWATH, 1)]
    [DataRow(AcquisitionType.SWATH, 2)]
    [DataRow(AcquisitionType.AIF, 3)]
    [DataRow(AcquisitionType.SWATH, 8)]
    [DataRow(AcquisitionType.DDA, 2)]
    public void TheFileDeconvolutionGivesEachFeatureItsOwnResult(AcquisitionType acquisition, int numThreads) {
        // SWATH and DDA files here have one product-ion scan per cycle; the AIF file has one at each energy.
        var energies = acquisition == AcquisitionType.AIF ? Energies : [30d];
        var provider = Provider(energies);
        var features = Features(energies.Length);
        var parameter = new MsdialLcmsParameter { NumThreads = numThreads, IonMode = IonMode.Positive, };
        var summary = ChromatogramPeaksDataSummary.Summarize(provider, features);
        var file = new AnalysisFileBean { AnalysisFileName = "QC-01", AcquisitionType = acquisition, };
        foreach (var energy in acquisition == AcquisitionType.AIF ? Energies : [-1d]) {
            var ms2Dec = new Ms2Dec(30d, 30d, numThreads);
            var shared = ms2Dec.GetMS2DecResults(file, provider, features, parameter, summary, null!, null, CancellationToken.None, energy);
            var own = features.Select(feature => {
                var result = new Ms2Dec(30d, 30d).GetMS2DecResult(file, provider, feature, parameter, summary, null!, energy);
                result.ScanID = feature.PeakID;
                return result;
            }).ToList();

            Assert.AreEqual(features.Count, shared.Count);
            for (var i = 0; i < features.Count; i++) {
                CollectionAssert.AreEqual(Describe(own[i]), Describe(shared[i]), $"Feature {i} at {energy} eV differs.");
            }
            Assert.IsTrue(shared.All(result => result.Spectrum.Count > 0), "A test whose features are not deconvoluted proves nothing.");
            if (acquisition != AcquisitionType.DDA) {
                Assert.IsTrue(shared.All(result => result.ModelPeakChromatogram.Count > 0), "The DIA features must reach the MS1 chromatograms.");
            }
        }
    }

    // Every number of the result, bit for bit.
    private static string[] Describe(MSDecResult result) {
        static string Bits(double value) => BitConverter.DoubleToInt64Bits(value).ToString("X16");
        return new[] {
            result.ScanID.ToString(), result.RawSpectrumID.ToString(), Bits(result.PrecursorMz), Bits(result.ChromXs.Value),
            Bits(result.ModelPeakMz), Bits(result.ModelPeakHeight), Bits(result.ModelPeakArea), Bits(result.IntegratedHeight), Bits(result.IntegratedArea),
            Bits(result.ModelPeakPurity), Bits(result.ModelPeakQuality), Bits(result.SignalNoiseRatio), Bits(result.EstimatedNoise), Bits(result.AmplitudeScore),
        }
        .Concat(result.Spectrum.Select(peak => Bits(peak.Mass) + ":" + Bits(peak.Intensity)))
        .Concat(result.ModelPeakChromatogram.Select(peak => peak.ID + ":" + Bits(peak.ChromXs.Value) + ":" + Bits(peak.Mass) + ":" + Bits(peak.Intensity)))
        .Concat(result.ModelMasses.Select(Bits))
        .ToArray();
    }

    // One MS1 scan and one all-ion scan at each energy every 0.6 s. Three precursors elute as Gaussians, each with two
    // fragments whose ratio differs between the energies, and a fragment that follows none of them.
    private static StandardDataProvider Provider(double[] energies) {
        var spectra = new List<RawSpectrum>();
        for (var i = 0; i < 60; i++) {
            var rt = 1d + i * 0.01;
            double Height(double apex) => 1e5 * Math.Exp(-Math.Pow((rt - apex) / 0.03, 2) / 2);
            spectra.Add(new RawSpectrum {
                Index = spectra.Count, MsLevel = 1, ScanStartTime = rt, ScanPolarity = ScanPolarity.Positive,
                Spectrum = [
                    new RawPeakElement { Mz = 300d, Intensity = Height(1.15) },
                    new RawPeakElement { Mz = 400d, Intensity = Height(1.30) },
                    new RawPeakElement { Mz = 500d, Intensity = Height(1.45) },
                ],
            });
            foreach (var energy in energies) {
                var low = energy == 10d ? 0.6 : 0.2;
                spectra.Add(new RawSpectrum {
                    Index = spectra.Count, MsLevel = 2, ScanStartTime = rt + 0.001 * energy / 10d, ScanPolarity = ScanPolarity.Positive, CollisionEnergy = energy,
                    Precursor = new RawPrecursorIon { SelectedIonMz = 500d, IsolationTargetMz = 500d, IsolationWindowLowerOffset = 500d, IsolationWindowUpperOffset = 500d, },
                    Spectrum = [
                        new RawPeakElement { Mz = 120d, Intensity = low * Height(1.15) },
                        new RawPeakElement { Mz = 150d, Intensity = (1 - low) * Height(1.15) },
                        new RawPeakElement { Mz = 200d, Intensity = low * Height(1.30) },
                        new RawPeakElement { Mz = 250d, Intensity = (1 - low) * Height(1.30) },
                        new RawPeakElement { Mz = 260d, Intensity = 2e4 },
                        new RawPeakElement { Mz = 280d, Intensity = low * Height(1.45) },
                        new RawPeakElement { Mz = 290d, Intensity = (1 - low) * Height(1.45) },
                    ],
                });
            }
        }
        return new StandardDataProvider(spectra);
    }

    private static List<ChromatogramPeakFeature> Features(int energies) {
        var cycle = 1 + energies;
        return new[] { (300d, 15), (400d, 30), (500d, 45), }
            .Select((pair, id) => {
                var (mz, apex) = pair;
                return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
                    Mass = mz,
                    ChromScanIdLeft = cycle * (apex - 5), ChromScanIdTop = cycle * apex, ChromScanIdRight = cycle * (apex + 5),
                    ChromXsLeft = new ChromXs(1d + (apex - 5) * 0.01), ChromXsTop = new ChromXs(1d + apex * 0.01), ChromXsRight = new ChromXs(1d + (apex + 5) * 0.01),
                    PeakHeightTop = 1e5,
                }) {
                    PeakID = id,
                    MasterPeakID = id,
                    MS1RawSpectrumIdTop = cycle * apex,
                    MS2RawSpectrumID = cycle * apex + 1,
                    MS2RawSpectrumID2CE = Enumerable.Range(1, energies).ToDictionary(k => cycle * apex + k, k => energies == 1 ? 30d : Energies[k - 1]),
                };
            })
            .ToList();
    }
}
