using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Query;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Algorithm.Alignment.Tests;

[TestClass]
public class LadderNoiseRowCleanupTests
{
    private const int FileCount = 12;
    private const double Tolerance = 0.005d;

    [TestMethod]
    public void TheRowsOfALadderAreRemovedAndTheCompoundsAmongThemStay() {
        var ladder = Enumerable.Range(0, 12).Select(i => new LadderNoiseRow(200.1 + 0.0003 * i, 1 + i % 2, 10 + i)).ToArray();
        var others = new[] {
            new LadderNoiseRow(200.101, 3, 15),     // a shallow peak that three files show: a partly resolved isomer
            new LadderNoiseRow(200.101, 1, 40),     // a peak that one file only shows, and clearly
            new LadderNoiseRow(200.101, 0, 100),    // no peak detected
            new LadderNoiseRow(200.12, 1, 10),      // the same noise at another m/z, where it is alone
        };

        var removed = LadderNoiseRowCleanup.Select(ladder.Concat(others).ToArray(), FileCount, Tolerance, LadderNoiseRowCleanupOptions.Default);

        CollectionAssert.AreEqual(Enumerable.Repeat<int?>(13, 12).Concat(new int?[4]).ToArray(), removed);
    }

    [DataTestMethod]
    [DataRow(3, 0, DisplayName = "Too few files to tell")]
    [DataRow(4, 6, DisplayName = "One file of four")]
    [DataRow(7, 6, DisplayName = "One file of seven")]
    [DataRow(8, 12, DisplayName = "Two files of eight")]
    public void ARowFoundInMoreThanAQuarterOfTheFilesStays(int fileCount, int expected) {
        var rows = Enumerable.Range(0, 12).Select(i => new LadderNoiseRow(200.1, 1 + i % 2, 10)).ToArray();
        Assert.AreEqual(expected, LadderNoiseRowCleanup.Select(rows, fileCount, Tolerance, LadderNoiseRowCleanupOptions.Default).Count(count => count.HasValue));
    }

    [DataTestMethod]
    [DataRow(40d, 2, 10, 10)]
    [DataRow(40d, 2, 11, 0)]
    [DataRow(9d, 2, 3, 0)]
    [DataRow(40d, 1, 10, 5)]
    public void EachLimitDecides(double maxRise, int maxFiles, int minRows, int expected) {
        var rows = Enumerable.Range(0, 10).Select(i => new LadderNoiseRow(200.1, 1 + i % 2, 10)).ToArray();
        Assert.AreEqual(expected, LadderNoiseRowCleanup.Select(rows, FileCount, Tolerance, new LadderNoiseRowCleanupOptions(maxRise, maxFiles, minRows)).Count(count => count.HasValue));
    }

    [DataTestMethod]
    [DataRow(4.9, 2, 10)]
    [DataRow(80.1, 2, 10)]
    [DataRow(double.NaN, 2, 10)]
    [DataRow(40d, 0, 10)]
    [DataRow(40d, 101, 10)]
    [DataRow(40d, 2, 2)]
    [DataRow(40d, 2, 1001)]
    public void OptionsOutsideTheirRangesAreRefused(double maxRise, int maxFiles, int minRows) {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new LadderNoiseRowCleanupOptions(maxRise, maxFiles, minRows));
    }

    [TestMethod]
    public void TheRiseIsMeasuredFromTheHigherEdge() {
        Assert.AreEqual(30d, LadderNoiseRowCleanup.RisePercent(new AlignmentChromPeakFeature { PeakHeightTop = 1000, PeakHeightLeft = 100, PeakHeightRight = 700 }), 1e-9);
        Assert.AreEqual(0d, LadderNoiseRowCleanup.RisePercent(new AlignmentChromPeakFeature()));
    }

    [TestMethod]
    public void ItRunsForUntargetedLcmsOnlyAndWhenAskedFor() {
        Assert.IsFalse(LadderNoiseRowCleanup.IsEnabled(new ParameterBase { MachineCategory = Common.Enum.MachineCategory.LCMS }));
        Assert.IsTrue(LadderNoiseRowCleanup.IsEnabled(On(Common.Enum.MachineCategory.LCMS)));
        Assert.IsFalse(LadderNoiseRowCleanup.IsEnabled(On(Common.Enum.MachineCategory.LCIMMS)));
        Assert.IsFalse(LadderNoiseRowCleanup.IsEnabled(On(Common.Enum.MachineCategory.GCMS)));
        var targeted = On(Common.Enum.MachineCategory.LCMS);
        targeted.CompoundListInTargetMode = new List<MoleculeMsReference> { new() };
        Assert.IsFalse(LadderNoiseRowCleanup.IsEnabled(targeted));

        static ParameterBase On(Common.Enum.MachineCategory category) {
            var parameter = new ParameterBase { MachineCategory = category };
            parameter.AlignmentBaseParam.RemoveLadderNoise = true;
            return parameter;
        }
    }

    [TestMethod]
    public void TheTableListsTheRemovedRowsByMassWithTheReason() {
        static AlignmentSpotProperty Spot(double mz, double rt, string name) => new() { MassCenter = mz, TimesCenter = new ChromXs(rt), Name = name, HeightMax = 1234.4f };
        var rows = new[] {
            new RemovedLadderNoiseRow(Spot(300.2, 5.5, string.Empty), new LadderNoiseRow(300.2, 2, 12.34), 17, "file2"),
            new RemovedLadderNoiseRow(Spot(200.1, 7.25, "Compound"), new LadderNoiseRow(200.1, 1, 3), 10, null),
        };
        using var stream = new MemoryStream();
        RemovedLadderNoiseRowWriter.Write(stream, rows);

        var lines = Encoding.UTF8.GetString(stream.ToArray()).TrimEnd('\n').Split('\n');
        Assert.AreEqual(3, lines.Length);
        Assert.AreEqual(8, lines[0].Split('\t').Length);
        Assert.AreEqual("7.250\t200.10000\tCompound\t1234\t\t1\t3.0\t10", lines[1]);
        Assert.AreEqual("5.500\t300.20000\tUnknown\t1234\tfile2\t2\t12.3\t17", lines[2]);
        StringAssert.EndsWith(RemovedLadderNoiseRowWriter.PathFor("folder", "alignment"), "alignment.mdremovedrows.tsv");
    }
}
