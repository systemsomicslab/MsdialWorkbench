using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialLcMsApi.Algorithm.Tests;

/// <summary>
/// The DIA deconvolution's stage timing: one row per step, file and collision energy, summed over the peaks, and the
/// same results with the timing on as off.
/// </summary>
[TestClass]
public sealed class Ms2DecStageTimingTests
{
    private static readonly string[] Steps = [
        "ms2dec peak", "ms2dec rawspectra build", "ms2dec ms1 eic", "ms2dec ms2 value peaks",
        "ms2dec ms2 retrieve intensities", "ms2dec ms2 smoothing", "ms2dec msdec",
    ];

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void EveryStepIsARowPerFileAndEnergy_AndTheResultsDoNotChange(int numThreads) {
        var provider = Provider();
        var features = new[] { Feature(0, 300d), Feature(1, 400d) };
        var parameter = new MsdialLcmsParameter { NumThreads = numThreads, IonMode = IonMode.Positive, };
        var summary = ChromatogramPeaksDataSummary.Summarize(provider, features);
        var file = new AnalysisFileBean { AnalysisFileName = "QC-AIF-01", AcquisitionType = AcquisitionType.AIF, };

        var off = new Ms2Dec(30d, 30d).GetMS2DecResults(file, provider, features, parameter, summary, null!, null, CancellationToken.None, targetCE: 20d);
        var writer = new StringWriter();
        List<MSDecResult> on;
        using (StageTiming.CaptureForTesting(writer)) {
            on = new Ms2Dec(30d, 30d).GetMS2DecResults(file, provider, features, parameter, summary, null!, null, CancellationToken.None, targetCE: 20d);
        }

        Assert.AreEqual(off.Count, on.Count);
        for (var i = 0; i < off.Count; i++) {
            CollectionAssert.AreEqual(Describe(off[i]), Describe(on[i]), $"Feature {i} differs with the timing on.");
        }
        Assert.IsTrue(on.All(result => result.Spectrum.Count > 0), "A test whose features are not deconvoluted proves nothing.");

        var rows = writer.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(row => row.Split(',')).ToList();
        var header = StageTimingLog.Header.Split(',');
        string Field(string[] row, string name) => row[Array.IndexOf(header, name)];
        CollectionAssert.AreEquivalent(Steps, rows.Select(row => Field(row, "stage")).ToArray());
        foreach (var row in rows) {
            Assert.AreEqual("QC-AIF-01", Field(row, "file"));
            Assert.AreEqual("ce=20", Field(row, "detail"));
        }
        Assert.AreEqual("2", Field(rows.Single(row => Field(row, "stage") == "ms2dec peak"), "count"), "One run per feature.");
        // One trace per product ion per MS2 scan in the peak's range, so many more runs than features.
        Assert.IsTrue(long.Parse(Field(rows.Single(row => Field(row, "stage") == "ms2dec ms2 retrieve intensities"), "count")) > 2);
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

    // AIF: MS1 and 20 eV all-ion scans alternate every 0.6 s. Each precursor elutes as a Gaussian with two fragments
    // that follow it.
    private static StandardDataProvider Provider() {
        var spectra = new List<RawSpectrum>();
        for (var i = 0; i < 41; i++) {
            var rt = 1d + i * 0.01;
            double Height(double apex) => 1e5 * Math.Exp(-Math.Pow((rt - apex) / 0.03, 2) / 2);
            spectra.Add(new RawSpectrum {
                Index = spectra.Count, MsLevel = 1, ScanStartTime = rt, ScanPolarity = ScanPolarity.Positive,
                Spectrum = [new RawPeakElement { Mz = 300d, Intensity = Height(1.15) }, new RawPeakElement { Mz = 400d, Intensity = Height(1.25) }],
            });
            spectra.Add(new RawSpectrum {
                Index = spectra.Count, MsLevel = 2, ScanStartTime = rt + 0.005, ScanPolarity = ScanPolarity.Positive, CollisionEnergy = 20d,
                Precursor = new RawPrecursorIon { SelectedIonMz = 500d, IsolationTargetMz = 500d, IsolationWindowLowerOffset = 500d, IsolationWindowUpperOffset = 500d, },
                Spectrum = [
                    new RawPeakElement { Mz = 120d, Intensity = 0.3 * Height(1.15) },
                    new RawPeakElement { Mz = 150d, Intensity = 0.5 * Height(1.15) },
                    new RawPeakElement { Mz = 200d, Intensity = 0.4 * Height(1.25) },
                    new RawPeakElement { Mz = 250d, Intensity = 0.6 * Height(1.25) },
                ],
            });
        }
        return new StandardDataProvider(spectra);
    }

    private static ChromatogramPeakFeature Feature(int id, double mz) {
        var apex = mz == 300d ? 15 : 25;
        var feature = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            Mass = mz,
            ChromScanIdLeft = 2 * (apex - 5), ChromScanIdTop = 2 * apex, ChromScanIdRight = 2 * (apex + 5),
            ChromXsLeft = new ChromXs(1d + (apex - 5) * 0.01), ChromXsTop = new ChromXs(1d + apex * 0.01), ChromXsRight = new ChromXs(1d + (apex + 5) * 0.01),
            PeakHeightTop = 1e5,
        }) {
            PeakID = id,
            MasterPeakID = id,
            MS1RawSpectrumIdTop = 2 * apex,
            MS2RawSpectrumID = 2 * apex + 1,
            MS2RawSpectrumID2CE = new Dictionary<int, double> { [2 * apex + 1] = 20d, },
        };
        return feature;
    }
}
