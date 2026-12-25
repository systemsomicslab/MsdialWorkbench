using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The cleanup of ladder noise at alignment in complete Console runs of eight files: what it removes, that the light
/// alignment mode removes the same, and that nothing changes when it is off.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class AlignmentLadderNoiseProductionTests
{
    private const int Files = 8;
    private const double Ladder = 200.1, Compound = 300.2;
    private string _scratch = null!;

    [TestInitialize]
    public void Initialize() {
        _scratch = Path.Combine(Path.GetTempPath(), $"msdial-ladder-rows-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_scratch, "raw"));
        for (int file = 0; file < Files; file++) {
            // An intense ion and an even background after it, with two bumps in every file, each at a time of its own.
            var background = Enumerable.Range(0, 371).Select(i => (Ladder, .7 + i * .05, 20000d + 400d * Math.Sin(i))).Prepend((Ladder, .4, 500000d));
            var bumps = new[] { 2 + .9 * file, 10 + .9 * file }.Select(rt => (Ladder, rt, 15000d));
            // One file has a clear peak at that m/z as well, and every file has the compound.
            var peak = file == 3 ? new[] { (Ladder, 18d, 200000d) } : Array.Empty<(double, double, double)>();
            SyntheticLcmsMzml.Write(Path.Combine(_scratch, "raw", $"s{file}.mzML"), background.Concat(bumps).Concat(peak).Append((Compound, 5d, 100000d)).ToArray(), end: 20);
        }
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_scratch, recursive: true);

    [TestMethod]
    public void BothAlignmentModesRemoveTheSameRowsAndTheOptionOffRemovesNone() {
        var off = Run("off", isOn: false, isLight: false);
        var full = Run("full", isOn: true, isLight: false);
        var light = Run("light", isOn: true, isLight: true);

        Assert.IsNull(off.Removed);
        Assert.IsTrue(full.Removed!.Length > 10, $"{full.Removed.Length} rows removed, off: {string.Join("; ", off.Rows)}");
        CollectionAssert.AreEqual(full.Removed, light.Removed);
        CollectionAssert.AreEqual(full.Rows, light.Rows);
        CollectionAssert.AreEquivalent(off.Rows, full.Rows.Concat(full.Removed.Select(row => row.Substring(0, row.IndexOf(' ', row.IndexOf(' ') + 1)))).ToArray());
        Assert.IsTrue(full.Removed.All(row => row.StartsWith("200.1000 ")), "The compound's row stays.");
        Assert.AreEqual(1, full.Rows.Count(row => row.StartsWith("300.2000 5.000")));
        Assert.IsTrue(full.Rows.Any(row => row.StartsWith("200.1000 18.0")), "The clear peak that one file has stays.");
    }

    // The rows as "m/z RT", and the removed ones with what the table says of them.
    private (string[] Rows, string[]? Removed) Run(string name, bool isOn, bool isLight) {
        var output = Path.Combine(_scratch, name);
        Directory.CreateDirectory(output);
        var method = Path.Combine(_scratch, name + ".txt");
        File.WriteAllText(method, $"Remove ladder noise at alignment: {isOn}\nAlignment light mode: {isLight}\nMinimum peak height: 3000\nRetention time tolerance for alignment: 0.05\nNumber of threads: 2\n");
        var (originalOut, originalError) = (Console.Out, Console.Error);
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        try {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var result = new LcmsProcess().Run(Path.Combine(_scratch, "raw"), output, method, isProjectSaved: false, targetMz: -1f, acquisitionType: AcquisitionType.DDA);
            Assert.AreEqual(0, result, stderr.ToString() + stdout);
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
        var lines = File.ReadAllLines(Directory.GetFiles(output, "*_Height.txt").Single());
        var header = Array.FindIndex(lines, line => line.StartsWith("Alignment ID\t"));
        var rows = Read(lines.Skip(header)).Select(row => $"{Format(row["Average Mz"])} {row["Average Rt(min)"]}").OrderBy(row => row, StringComparer.Ordinal).ToArray();
        var table = Directory.GetFiles(output, "*.mdremovedrows.tsv").SingleOrDefault();
        if (table is not null) {
            StringAssert.Contains(stdout.ToString(), $"Alignment rows removed as ladder noise: {File.ReadAllLines(table).Length - 1}, listed in {table}");
        }
        return (rows, table is null ? null : Read(File.ReadAllLines(table)).Select(row => $"{Format(row["Average Mz"])} {row["Average Rt(min)"]} {string.Join(" ", row.Values.Skip(3))}").ToArray());
    }

    private static string Format(string mz) => double.Parse(mz, CultureInfo.InvariantCulture).ToString("F4", CultureInfo.InvariantCulture);

    private static IEnumerable<Dictionary<string, string>> Read(IEnumerable<string> lines) {
        var header = lines.First().Split('\t');
        return lines.Skip(1).Select(line => line.Split('\t')).Select(cells => header.Zip(cells, (key, value) => (key, value)).GroupBy(pair => pair.key).ToDictionary(pair => pair.Key, pair => pair.First().value));
    }
}
