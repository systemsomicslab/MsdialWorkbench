using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace CompMs.MsdialLcMsApi.Process.Tests;

/// <summary>
/// How LC-MS file processing shares "Number of threads" among files: "Number of threads: 1" stays on the one-thread
/// paths; the GUI's default of 2 keeps one file at a time on 2 threads; otherwise the usable threads are shared among the
/// files processed at once, at least 2 each, unless "Threads per file" sets them.
/// </summary>
[TestClass]
public sealed class LcmsThreadBudgetTests
{
    private static ProcessBaseParameter Threads(int numThreads, int threadsPerFile = 0) => new ProcessBaseParameter { NumThreads = numThreads, ThreadsPerFile = threadsPerFile, };

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(6)]
    public void OneThreadKeepsTheOneThreadPaths(int threadsPerFile) {
        var parameter = Threads(1, threadsPerFile);
        Assert.AreEqual(1, LcmsThreadBudget.FileWorkers(parameter));
        Assert.AreEqual(1, LcmsThreadBudget.ThreadsPerFile(parameter, numParallel: 1, fileCount: 1));
        Assert.AreEqual(1, LcmsThreadBudget.ThreadsPerFile(parameter, numParallel: 1, fileCount: 1, automaticCeiling: 4));
        Assert.AreEqual(1, LcmsThreadBudget.ThreadsPerFile(parameter));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(3)]
    [DataRow(100)]
    public void TheGuiDefaultProcessesOneFileAtATimeOnTwoThreads(int fileCount) {
        var parameter = new ProcessBaseParameter();
        var workers = LcmsThreadBudget.FileWorkers(parameter);
        Assert.AreEqual(1, workers);
        Assert.AreEqual(2, LcmsThreadBudget.ThreadsPerFile(parameter, workers, fileCount, automaticCeiling: 4));
        Assert.AreEqual(2, LcmsThreadBudget.ThreadsPerFile(parameter, workers, fileCount));
    }

    [TestMethod]
    public void ALoneFileGetsEveryUsableThread_UpToTheCeiling() {
        var parameter = Threads(Environment.ProcessorCount * 4);
        var workers = LcmsThreadBudget.FileWorkers(parameter);
        Assert.AreEqual(Math.Max(1, Environment.ProcessorCount / 2), workers);
        Assert.AreEqual(Math.Max(2, Environment.ProcessorCount), LcmsThreadBudget.ThreadsPerFile(parameter, workers, fileCount: 1));
        Assert.AreEqual(Math.Max(2, Math.Min(Environment.ProcessorCount, 4)), LcmsThreadBudget.ThreadsPerFile(parameter, workers, fileCount: 1, automaticCeiling: 4));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(1000)]
    public void FilesProcessedAtOnceShareTheUsableThreads(int fileCount) {
        var parameter = Threads(Math.Max(2, Environment.ProcessorCount));
        var workers = LcmsThreadBudget.FileWorkers(parameter);
        var concurrentFiles = Math.Min(workers, fileCount);
        var perFile = LcmsThreadBudget.ThreadsPerFile(parameter, workers, fileCount);
        Assert.AreEqual(Math.Max(2, parameter.UsableNumThreads / concurrentFiles), perFile);
        Assert.IsTrue(perFile * concurrentFiles <= Math.Max(parameter.UsableNumThreads, 2 * concurrentFiles));
    }

    [TestMethod]
    public void ACeilingBelowTwoStillGivesTwo() {
        Assert.AreEqual(2, LcmsThreadBudget.ThreadsPerFile(Threads(Environment.ProcessorCount * 4), numParallel: 1, fileCount: 1, automaticCeiling: 1));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(6)]
    [DataRow(1000)]
    public void ThreadsPerFileSetsTheThreadsAndTheFilesAtOnce(int threadsPerFile) {
        var parameter = Threads(Environment.ProcessorCount * 4, threadsPerFile);
        var expected = Math.Min(threadsPerFile, parameter.UsableNumThreads);
        Assert.AreEqual(expected, LcmsThreadBudget.ThreadsPerFile(parameter, numParallel: 1, fileCount: 1));
        Assert.AreEqual(expected, LcmsThreadBudget.ThreadsPerFile(parameter, numParallel: 8, fileCount: 100));
        Assert.AreEqual(expected, LcmsThreadBudget.ThreadsPerFile(parameter, numParallel: 1, fileCount: 1, automaticCeiling: 4), "the ceiling limits only the automatic budget");
        Assert.AreEqual(expected, LcmsThreadBudget.ThreadsPerFile(parameter));
        Assert.AreEqual(Math.Max(1, parameter.UsableNumThreads / expected), LcmsThreadBudget.FileWorkers(parameter));
    }

    [TestMethod]
    public void WithoutTheFilesAtOnceTheAutomaticBudgetIsTwo() {
        Assert.AreEqual(2, LcmsThreadBudget.ThreadsPerFile(Threads(2)));
        Assert.AreEqual(2, LcmsThreadBudget.ThreadsPerFile(Threads(Environment.ProcessorCount * 4)));
    }
}
