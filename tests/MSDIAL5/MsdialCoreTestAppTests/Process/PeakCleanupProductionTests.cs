using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

/// <summary>The peak cleanups in a complete Console run: what it says, and the table of an earlier run.</summary>
[TestClass]
[TestCategory("Integration")]
public sealed class PeakCleanupProductionTests
{
    private string _scratch = null!;

    [TestInitialize]
    public void Initialize() {
        _scratch = Path.Combine(Path.GetTempPath(), $"msdial-peak-cleanup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_scratch, "raw"));
        Directory.CreateDirectory(Path.Combine(_scratch, "out"));
        SyntheticLcmsMzml.Write(Path.Combine(_scratch, "raw", "s1.mzML"), [(200.1, 2d, 100000d), (300.2, 5d, 100000d)]);
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_scratch, recursive: true);

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ATableOpenInAnotherProgramIsSaidBeforeAnythingIsProcessed(bool cleanupInTheNextRun) {
        var (result, stdout, stderr) = Run(cleanup: true);
        Assert.AreEqual(0, result, stderr + stdout);
        var table = Path.Combine(_scratch, "out", "s1.mdremovedpeaks.tsv");
        Assert.AreEqual(1, File.ReadAllLines(table).Length, "Two clear peaks: nothing is removed, and the table says so.");
        StringAssert.Contains(stdout, "Peak cleanup (s1): 0 of 2 detected peaks removed; listed in s1.mdremovedpeaks.tsv");
        var peaks = Directory.GetFiles(Path.Combine(_scratch, "raw"), "*.pai*").Single();
        var written = File.GetLastWriteTimeUtc(peaks);

        using (File.Open(table, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {
            (result, stdout, stderr) = Run(cleanupInTheNextRun);
            Assert.AreNotEqual(0, result);
            StringAssert.Contains(stderr, table);
            StringAssert.Contains(stderr, "Close it and run again");
            Assert.AreEqual(written, File.GetLastWriteTimeUtc(peaks), "Nothing was processed.");
        }

        (result, stdout, stderr) = Run(cleanupInTheNextRun);
        Assert.AreEqual(0, result, stderr + stdout);
        Assert.AreEqual(cleanupInTheNextRun, File.Exists(table));
    }

    private (int Result, string Output, string Error) Run(bool cleanup) {
        var method = Path.Combine(_scratch, "method.txt");
        File.WriteAllText(method, $"Remove tailing peak artifacts: {cleanup}\nMinimum peak height: 1000\nNumber of threads: 2\n");
        var (originalOut, originalError) = (Console.Out, Console.Error);
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        try {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var result = new LcmsProcess().Run(Path.Combine(_scratch, "raw"), Path.Combine(_scratch, "out"), method, isProjectSaved: false, targetMz: -1f, acquisitionType: AcquisitionType.DDA);
            return (result, stdout.ToString(), stderr.ToString());
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
}
