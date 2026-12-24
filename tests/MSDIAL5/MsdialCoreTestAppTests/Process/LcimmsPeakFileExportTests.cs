using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialLcImMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

[TestClass]
public sealed class LcimmsPeakFileExportTests {
    [TestMethod]
    public void ExportsDriftPeaksAndTheirOwnSpectraInBothFiles() {
        var directory = Path.Combine(Path.GetTempPath(), "lcimms-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            var file = new AnalysisFileBean { AnalysisFileName = "sample", DeconvolutionFilePath = Path.Combine(directory, "sample.dcl") };
            var parent = Peak(0);
            parent.DriftChromFeatures = [Peak(1, 0), Peak(2, 1)];
            var noDrift = Peak(3);
            var peaks = new ChromatogramPeakFeatureCollection([parent, noDrift]);
            MsdecResultsWriter.Write(file.DeconvolutionFilePath, Enumerable.Range(0, 4).Select(i => new MSDecResult {
                ScanID = i,
                Spectrum = i == 0 ? [] : [new SpectrumPeak { Mass = 100 + i, Intensity = 777 }],
            }).ToList());
            var refer = new NullRefer();
            var parameter = new MsdialLcImMsParameter();
            var table = new AnalysisCSVExporterFactory("\t");
            var msp = new AnalysisMspExporter(refer, parameter);

            LcimmsProcess.ExportPeakFile(file, peaks, directory, table, new NullProviderFactory(), new MarkerAccessor(), msp);

            CollectionAssert.AreEqual(new[] { "1\t101", "2\t102", "3\t103" }, File.ReadAllLines(Path.Combine(directory, "sample.mdpeak")).Skip(1).ToArray());
            var masses = File.ReadAllLines(Path.Combine(directory, "sample.mdmsp"))
                .Where(line => line.EndsWith("\t777", StringComparison.Ordinal))
                .Select(line => double.Parse(line.Split('\t')[0], CultureInfo.InvariantCulture)).ToArray();
            CollectionAssert.AreEqual(new[] { 101d, 102d, 103d }, masses);
        }
        finally {
            // AnalysisMspExporter does not dispose its loader; release the handle before deleting this fixture.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static ChromatogramPeakFeature Peak(int id, int? localId = null) {
        var peak = new ChromatogramPeakFeature { MasterPeakID = id, PeakID = localId ?? id, MSDecResultIdUsed = -1 };
        peak.SetAdductType(AdductIon.GetAdductIon("[M+H]+"));
        return peak;
    }

    private sealed class MarkerAccessor : IAnalysisMetadataAccessor {
        public string[] GetHeaders() => ["Peak", "MS2"];
        public Dictionary<string, string> GetContent(ChromatogramPeakFeature feature, MSDecResult msdec, IDataProvider provider, AnalysisFileBean file, ExportStyle style) => new() {
            ["Peak"] = feature.MasterPeakID.ToString(CultureInfo.InvariantCulture),
            ["MS2"] = msdec.Spectrum.Count == 0 ? "empty" : msdec.Spectrum[0].Mass.ToString(CultureInfo.InvariantCulture),
        };
    }

    private sealed class NullProviderFactory : IDataProviderFactory<AnalysisFileBean> {
        public IDataProvider Create(AnalysisFileBean source) => null!;
    }

    private sealed class NullRefer : IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?> {
        public string Key => string.Empty;
        public MoleculeMsReference? Refer(MsScanMatchResult? result) => null;
    }
}
