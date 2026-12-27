using CompMs.App.MsdialConsole.Process;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// IMMS file processing writes one .dcl per collision energy, and no unsuffixed one, for an AIF file with several
/// energies. The alignment export opened the unsuffixed file, so it stopped, or read what an earlier run had left there.
/// </summary>
[TestClass]
public sealed class ImmsProcessTests
{
    private string _scratch = null!;

    [TestInitialize]
    public void Initialize() {
        _scratch = Path.Combine(Path.GetTempPath(), $"msdial-imms-dcl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_scratch);
    }

    [TestCleanup]
    public void Cleanup() {
        if (Directory.Exists(_scratch)) {
            Directory.Delete(_scratch, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AMultiEnergyFileIsReadFromItsEnergyFiles(bool isStaleFileLeft) {
        var file = NewFile();
        if (isStaleFileLeft) {
            MsdecResultsWriter.Write(file.DeconvolutionFilePath, Results(marker: 9000d));
        }
        foreach (var energy in new[] { 10d, 20d }) {
            var collection = new MSDecResultCollection(Results(marker: energy * 100d), energy);
            var path = collection.GetDeconvolutionFilePathWithCE(file);
            MsdecResultsWriter.Write(path, collection.MSDecResults);
            file.DeconvolutionFilePathList.Add(path);
        }

        var results = ImmsProcess.LoadRepresentativeDeconvolutions([file], Spots()).ToList();

        CollectionAssert.AreEqual(new[] { 1002d, 1000d }, results.Select(result => result.PrecursorMz).ToArray());
    }

    [TestMethod]
    public void ASingleEnergyFileIsReadFromItsOnlyFile() {
        var file = NewFile();
        MsdecResultsWriter.Write(file.DeconvolutionFilePath, Results(marker: 500d));

        var results = ImmsProcess.LoadRepresentativeDeconvolutions([file], Spots()).ToList();

        CollectionAssert.AreEqual(new[] { 502d, 500d }, results.Select(result => result.PrecursorMz).ToArray());
    }

    private AnalysisFileBean NewFile() => new() {
        AnalysisFileId = 0,
        AnalysisFileName = "aif",
        AnalysisFilePath = Path.Combine(_scratch, "aif.d"),
        DeconvolutionFilePath = Path.Combine(_scratch, "aif_202612241.dcl"),
    };

    private static List<MSDecResult> Results(double marker) =>
        Enumerable.Range(0, 3).Select(i => new MSDecResult { ScanID = i, PrecursorMz = marker + i }).ToList();

    private static List<AlignmentSpotProperty> Spots() => new[] { 2, 0 }.Select((peak, id) => new AlignmentSpotProperty {
        MasterAlignmentID = id,
        RepresentativeFileID = 0,
        AlignedPeakProperties = [new AlignmentChromPeakFeature { FileID = 0, MasterPeakID = peak }],
    }).ToList();
}
