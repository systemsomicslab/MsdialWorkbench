using CompMs.App.MsdialConsole.Process;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.IO;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// Every processing command exports the peak lists of its files through a semaphore sized from the
/// logical CPU count. It was ProcessorCount / 2, which is 0 on one CPU: no export could start and
/// the run waited forever. A container limited to one CPU reports one, so that is where it hung.
/// </summary>
[TestClass]
public sealed class PeakExportWorkersTests
{
    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(2, 1)]
    [DataRow(3, 1)]
    [DataRow(8, 4)]
    [DataRow(64, 32)]
    public void HalfTheLogicalCpusAndNeverFewerThanOne(int processorCount, int expected) {
        Assert.AreEqual(expected, CommonProcess.PeakExportWorkers(processorCount));
    }

    /// <summary>
    /// The Console runs in its own process with DOTNET_PROCESSOR_COUNT=1, which .NET reports as
    /// Environment.ProcessorCount. Before the fix this run never ended.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void AnLcmsRunOnOneLogicalCpuFinishesAndExportsItsPeakList() {
        var root = Path.Combine(Path.GetTempPath(), "msdial-one-cpu-" + Guid.NewGuid().ToString("N"));
        var input = Directory.CreateDirectory(Path.Combine(root, "raw")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        try {
            SyntheticLcmsMzml.Write(Path.Combine(input, "sample.mzML"), new[] { (200.1, 0.5, 100000d), (300.2, 1d, 100000d) }, end: 1.5);
            var method = Path.Combine(root, "method.txt");
            File.WriteAllText(method, "Number of threads: 2\nRetention time end: 1.5\n");
            var console = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "MSDIALCUI.exe" : "MSDIALCUI");
            Assert.IsTrue(File.Exists(console), console);

            var info = new ProcessStartInfo(console) {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in new[] { "lcms", "-i", input, "-o", output, "-m", method, "--acquisitiontype", "DDA" }) {
                info.ArgumentList.Add(arg);
            }
            info.Environment["DOTNET_PROCESSOR_COUNT"] = "1";
            using var process = System.Diagnostics.Process.Start(info)!;
            process.StandardInput.Close();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(180_000)) {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                Assert.Fail("The run did not finish on one logical CPU." + Environment.NewLine + stdout.Result + stderr.Result);
            }

            Assert.AreEqual(0, process.ExitCode, stdout.Result + stderr.Result);
            Assert.IsTrue(File.Exists(Path.Combine(output, "sample.mdpeak")), stdout.Result);
            Assert.IsTrue(File.Exists(Path.Combine(output, "sample.mdmsp")), stdout.Result);
        }
        finally {
            Directory.Delete(root, recursive: true);
        }
    }
}
