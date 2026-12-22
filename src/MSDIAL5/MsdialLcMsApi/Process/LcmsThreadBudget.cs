using CompMs.MsdialCore.Parameter;
using System;

namespace CompMs.MsdialLcMsApi.Process;

/// <summary>
/// How LC-MS file processing shares "Number of threads": how many files it processes at once, and how many threads
/// each of those files' peak spotting, MS/MS deconvolution and annotation may use.
/// </summary>
/// <remarks>
/// Each file used to get two threads (one with "Number of threads: 1") however many threads were asked for, so a
/// project of fewer files than <see cref="FileWorkers"/> left the rest idle: a single DIA file at 16 threads
/// deconvoluted on two. The three stages write every result to its own index (the mass slice, the feature, the
/// peak), and their one-thread paths compute the same function, so the threads change when a result is computed and
/// never what it is.
///
/// Automatic (<see cref="ProcessBaseParameter.ThreadsPerFile"/> 0): the usable threads are shared among the files
/// processed at once, at least 2 per file, as GC-MS does. Peak spotting runs one producer of mass-slice chromatograms
/// and the other threads detect peaks in them, so it gains little beyond 3 or 4 threads; MS/MS deconvolution and
/// annotation take a feature per thread and gain further. The memory in flight grows with the threads: each
/// deconvolution thread holds one feature's chromatograms, which on dense all-ion data is large.
/// </remarks>
public static class LcmsThreadBudget
{
    /// <summary>
    /// How many files are processed at once: half the usable threads by default, or the usable threads divided by
    /// "Threads per file" when it is set. At least 1.
    /// </summary>
    public static int FileWorkers(ProcessBaseParameter parameter) {
        if (parameter is null) {
            throw new ArgumentNullException(nameof(parameter));
        }
        var usable = parameter.UsableNumThreads;
        if (parameter.NumThreads > 1 && parameter.ThreadsPerFile > 0) {
            return Math.Max(1, usable / Math.Min(parameter.ThreadsPerFile, usable));
        }
        return Math.Max(1, usable / 2);
    }

    /// <summary>
    /// The threads each file's peak spotting, MS/MS deconvolution and annotation may use when
    /// <paramref name="numParallel"/> of <paramref name="fileCount"/> files are processed at once.
    /// </summary>
    /// <param name="automaticCeiling">
    /// The most threads the automatic budget gives a file, at least 2; "Threads per file" is not limited by it. The GUI
    /// passes a ceiling, so that raising "Number of threads" on a computer with little memory does not multiply the
    /// memory a DIA file's deconvolution holds; the Console does not.
    /// </param>
    /// <returns>
    /// 1 for "Number of threads: 1", the one-thread paths. Otherwise "Threads per file" when it is set, at most the
    /// usable threads; or else the usable threads divided among the files processed at once, at least 2 and at most
    /// <paramref name="automaticCeiling"/>. The GUI's default of 2 threads with any number of files gives 2, as before.
    /// </returns>
    public static int ThreadsPerFile(ProcessBaseParameter parameter, int numParallel, int fileCount, int automaticCeiling = int.MaxValue) {
        if (parameter is null) {
            throw new ArgumentNullException(nameof(parameter));
        }
        if (parameter.NumThreads <= 1) {
            return 1;
        }
        var usable = parameter.UsableNumThreads;
        if (parameter.ThreadsPerFile > 0) {
            return Math.Min(parameter.ThreadsPerFile, usable);
        }
        var concurrentFiles = Math.Max(1, Math.Min(numParallel, fileCount));
        return Math.Max(2, Math.Min(usable / concurrentFiles, automaticCeiling));
    }

    /// <summary>
    /// The threads per file when the caller does not say how many files are processed at once: "Threads per file" when
    /// it is set, otherwise the 2 (1 for "Number of threads: 1") that every file used to get.
    /// </summary>
    public static int ThreadsPerFile(ProcessBaseParameter parameter) {
        return ThreadsPerFile(parameter, int.MaxValue, int.MaxValue);
    }
}
