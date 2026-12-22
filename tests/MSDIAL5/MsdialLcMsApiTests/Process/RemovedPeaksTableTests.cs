using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Globalization;
using System.IO;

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
            Assert.AreEqual("1 of 10 detected peaks removed (tail spikes: 1)", RemovedPeakWriter.Describe([Removed()], 9));
            Assert.AreEqual("0 of 9 detected peaks removed", RemovedPeakWriter.Describe([], 9));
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
        Assert.AreEqual("2 of 11 detected peaks removed (tail spikes: 1, ladder noise: 1)", RemovedPeakWriter.Describe([Removed(), ladder], 9));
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
