using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Process.Tests;

[TestClass]
public sealed class RemovedPeaksTableTests
{
    private string _scratch = null!;

    [TestInitialize]
    public void Initialize() {
        _scratch = Path.Combine(Path.GetTempPath(), $"msdial-removed-peaks-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_scratch);
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_scratch, recursive: true);

    [DataTestMethod]
    [DataRow(false, "sample_202612220000.mdremovedpeaks.tsv")]
    [DataRow(true, "sample.mdremovedpeaks.tsv")]
    public void TheTableFollowsTheLastRunOfTheFile(bool inOutputFolder, string expectedName) {
        var file = new AnalysisFileBean {
            AnalysisFileName = "sample",
            PeakAreaBeanInformationFilePath = Path.Combine(_scratch, "sample_202612220000.pai2"),
        };
        var folder = inOutputFolder ? Path.Combine(_scratch, "out") : null;
        if (folder is not null) Directory.CreateDirectory(folder);
        var expected = Path.Combine(folder ?? _scratch, expectedName);

        FileProcess.SaveRemovedPeaks(file, new ChromatogramPeakFeatureCollection([], [Removed()]), folder);
        Assert.AreEqual(2, File.ReadAllLines(expected).Length);

        FileProcess.SaveRemovedPeaks(file, new ChromatogramPeakFeatureCollection([], []), folder);
        Assert.AreEqual(1, File.ReadAllLines(expected).Length, "A cleanup that found nothing says so with an empty table.");

        FileProcess.SaveRemovedPeaks(file, new ChromatogramPeakFeatureCollection([]), folder);
        Assert.IsFalse(File.Exists(expected), "Without a cleanup the earlier table would describe other peaks.");
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ATableOpenInAnotherProgramDoesNotEndTheRun(bool cleanup) {
        var file = new AnalysisFileBean { AnalysisFileName = "sample", PeakAreaBeanInformationFilePath = Path.Combine(_scratch, "sample_202612220000.pai2") };
        var other = new AnalysisFileBean { AnalysisFileName = "other", PeakAreaBeanInformationFilePath = Path.Combine(_scratch, "other_202612220000.pai2") };
        var peaks = cleanup ? new ChromatogramPeakFeatureCollection([], []) : new ChromatogramPeakFeatureCollection([]);
        FileProcess.SaveRemovedPeaks(file, new ChromatogramPeakFeatureCollection([], [Removed()]), null);
        FileProcess.SaveRemovedPeaks(other, new ChromatogramPeakFeatureCollection([], [Removed()]), null);
        var path = RemovedPeakWriter.PathOf(file, null);
        Assert.AreEqual(0, RemovedPeakWriter.FindNotReplaceable([file, other], null).Count);

        // As a spreadsheet program holds it: others may read it only.
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {
            CollectionAssert.AreEqual(new[] { path }, RemovedPeakWriter.FindNotReplaceable([file, other], null).ToArray());
            var summary = FileProcess.SaveRemovedPeaks(file, peaks, null);
            Assert.AreEqual(cleanup, summary?.TableError is not null);
        }
        Assert.AreEqual(2, File.ReadAllLines(path).Length, "The table of the earlier run is as it was.");

        Assert.IsNull(FileProcess.SaveRemovedPeaks(file, peaks, null)?.TableError);
        Assert.AreEqual(cleanup, File.Exists(path));
    }

    [TestMethod]
    public void TheCountsOfAllFilesAreAddedUp() {
        var none = new PeakCleanupSummary("s1", 9, [], "s1.tsv", null);
        var one = new PeakCleanupSummary("s2", 9, [Removed()], "s2.tsv", null);
        Assert.AreEqual("0 of 9 detected peaks removed", none.Describe());
        Assert.AreEqual("1 of 10 detected peaks removed (tail spikes: 1)", one.Describe());
        Assert.AreEqual("2 of 29 detected peaks removed (tail spikes: 2)", PeakCleanupSummary.Describe([none, one, one]));
    }

    [TestMethod]
    public void ARowHasThePeakAndEveryMeasuredLimitWithADecimalPoint() {
        var culture = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            using var stream = new MemoryStream();
            RemovedPeakWriter.Write(stream, [Removed()]);
            stream.Position = 0;
            using var reader = new StreamReader(stream);
            var header = reader.ReadLine()!.Split('\t');
            var row = reader.ReadLine()!.Split('\t');
            Assert.AreEqual(header.Length, row.Length);
            CollectionAssert.AreEqual(new[] { "tail spikes", "5.125", "300.12346", "5.000", "5.250", "1200" }, row[..6]);
            CollectionAssert.AreEqual(new[] { "", "", "", "" }, row[^4..], "The columns of the other cleanup are empty.");
            Assert.AreEqual("4.500", row[Array.IndexOf(header, "Larger peak Rt(min)")]);
        }
        finally {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [TestMethod]
    public void ALadderRowLeavesTheColumnsOfTheTailCleanupEmpty() {
        var ladder = RemovedPeak.OnLadder(Peak(6d, 1500), new LadderNoiseEvidence());
        using var stream = new MemoryStream();
        RemovedPeakWriter.Write(stream, [Removed(), ladder]);
        stream.Position = 0;
        using var reader = new StreamReader(stream);
        var header = reader.ReadLine()!.Split('\t');
        reader.ReadLine();
        var row = reader.ReadLine()!.Split('\t');
        Assert.AreEqual(header.Length, row.Length);
        CollectionAssert.AreEqual(new[] { "ladder noise", "6.000", "300.12346" }, row[..3]);
        CollectionAssert.AreEqual(new[] { "", "", "", "", "", "", "" }, row[7..14]);
        Assert.AreEqual("2 of 11 detected peaks removed (tail spikes: 1, ladder noise: 1)", new PeakCleanupSummary("sample", 9, [ladder, Removed()], "", null).Describe());
    }

    private static RemovedPeak Removed() => RemovedPeak.OnTail(Peak(5.125, 1200), Peak(4.5, 10000), new TailingPeakEvidence());

    private static ChromatogramPeakFeature Peak(double rt, double height) {
        var peak = new ChromatogramPeakFeature();
        peak.PeakFeature.Mass = 300.123456;
        peak.PeakFeature.PeakHeightTop = height;
        peak.PeakFeature.ChromXsLeft = new ChromXs(rt - .125);
        peak.PeakFeature.ChromXsTop = new ChromXs(rt);
        peak.PeakFeature.ChromXsRight = new ChromXs(rt + .125);
        return peak;
    }
}
