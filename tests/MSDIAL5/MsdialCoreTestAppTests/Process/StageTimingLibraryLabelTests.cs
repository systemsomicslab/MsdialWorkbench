using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The stage timing rows of a run's libraries name each library by its kind and ordinal, never by its file name.
/// </summary>
/// <remarks>
/// With more than one MSP file, the Console makes each library's id from its file name
/// (CommonProcess.GetSafeDataBaseId), and the production libraries are private: their file names must not reach the
/// timing CSV, which is shared with benchmark reports. So every row a library writes, from the parse through the
/// annotators and the searcher to its entry in the project's .dbs, is labelled msp#1, msp#2, ...
/// </remarks>
[TestClass]
public sealed class StageTimingLibraryLabelTests
{
    private const string FirstStem = "PrivateAcquiredLibraryQx7";
    private const string SecondStem = "PrivatePredictedLibraryZk3";

    [TestMethod]
    public void TwoMspLibraries_NoStageRowNamesEitherFile() {
        var folder = Path.Combine(Path.GetTempPath(), "msdial-stage-labels-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            var first = Path.Combine(folder, FirstStem + ".msp");
            var second = Path.Combine(folder, SecondStem + ".msp");
            WriteMsp(first, "Alanine", 90.0550, "C3H7NO2", (44.0495, 100), (90.0550, 40));
            WriteMsp(second, "Serine", 106.0499, "C3H7NO3", (60.0444, 100), (88.0393, 30));
            var parameter = new MsdialLcmsParameter { IonMode = IonMode.Positive };
            var settings = new[] {
                new MspAnnotatorSetting(first, first, 1, parameter.MspSearchParam),
                new MspAnnotatorSetting(second, second, 2, parameter.MspSearchParam, dataBaseSource: DataBaseSource.PredictedMsp),
            };

            var writer = new StringWriter();
            List<MspDataBaseAnnotatorSetting> mspDBs;
            using (StageTiming.CaptureForTesting(writer)) {
                CommonProcess.ParseLibraries(parameter, -1f, settings, Array.Empty<TextAnnotatorSetting>(),
                    out _, out mspDBs, out _, out _, out _, out _);
                var mapper = new DataBaseMapper();
                var storage = LcmsProcess.CreateDataBaseStorage(parameter, mspDBs, null, 1, [], new GeneratedLipidAnnotatorSetting { Enabled = false }, mapper);
                storage.SetDataBaseMapper(mapper);
                // Each annotator builds its searcher on the first search.
                foreach (var factory in storage.CreateQueryFactories().MoleculeQueryFactories) {
                    var (peak, msdec) = Peak(90.0550);
                    factory.Create(peak, msdec, new List<RawPeakElement>(), peak.PeakCharacter, factory.PrepareParameter()).FindCandidates().ToList();
                }
                using (var stream = new MemoryStream()) {
                    storage.Save(stream);
                }
            }

            // The hazard is real: the ids carry the file names.
            Assert.AreEqual(2, mspDBs.Count);
            StringAssert.Contains(mspDBs[0].DataBase.Id, FirstStem);
            StringAssert.Contains(mspDBs[1].DataBase.Id, SecondStem);

            var rows = writer.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var row in rows) {
                foreach (var forbidden in new[] { FirstStem, SecondStem, folder, mspDBs[0].DataBase.Id, mspDBs[1].DataBase.Id }) {
                    Assert.IsFalse(row.IndexOf(forbidden, StringComparison.OrdinalIgnoreCase) >= 0, $"A stage row names a library file: {row}");
                }
            }

            var labelled = rows.Select(row => row.Split(',')).Select(fields => (Label: fields[0], Stage: fields[1])).ToList();
            foreach (var label in new[] { "msp#1", "msp#2" }) {
                foreach (var stage in new[] {
                    "library parse", "library compact", "annotator build", "searcher build",
                    "dbs entry", "dbs entry serialize", "dbs entry lz4", "dbs entry deflate+write", "dbs entry annotators",
                }) {
                    Assert.IsTrue(labelled.Contains((label, stage)), $"No '{stage}' row for {label}.");
                }
            }
            Assert.IsTrue(labelled.Contains((string.Empty, "console library load")));
            Assert.IsTrue(labelled.Contains((string.Empty, "console library live heap")));
            Assert.IsTrue(labelled.Contains((string.Empty, "dbs storage entry")));
        }
        finally {
            try {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException) {
            }
        }
    }

    private static void WriteMsp(string path, string name, double precursorMz, string formula, params (double Mz, double Intensity)[] peaks) {
        var lines = new List<string> {
            "NAME: " + name,
            "PRECURSORMZ: " + precursorMz.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "PRECURSORTYPE: [M+H]+",
            "IONMODE: Positive",
            "FORMULA: " + formula,
            "Num Peaks: " + peaks.Length,
        };
        lines.AddRange(peaks.Select(p => p.Mz.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\t" + p.Intensity.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        lines.Add(string.Empty);
        File.WriteAllLines(path, lines);
    }

    private static (ChromatogramPeakFeature, MSDecResult) Peak(double mz) {
        var peak = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            Mass = mz,
            ChromXsLeft = new ChromXs(4.9), ChromXsTop = new ChromXs(5), ChromXsRight = new ChromXs(5.1),
            PeakHeightTop = 1e6,
        }) {
            MS1RawSpectrumIdTop = 0,
            IonMode = IonMode.Positive,
        };
        peak.PeakCharacter.AdductType = AdductIon.GetAdductIon("[M+H]+");
        peak.PeakCharacter.IsotopeWeightNumber = 0;
        var msdec = new MSDecResult {
            Spectrum = [new SpectrumPeak(44.0495, 100)],
            PrecursorMz = mz,
            ChromXs = new ChromXs(5),
        };
        return (peak, msdec);
    }
}
