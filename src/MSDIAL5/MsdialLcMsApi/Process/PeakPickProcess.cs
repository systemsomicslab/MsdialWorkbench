using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Algorithm;
using System;
using System.Threading;

namespace CompMs.MsdialLcMsApi.Process;

public sealed class PeakPickProcess
{
    private readonly IMsdialDataStorage<MsdialLcmsParameter> _storage;
    private readonly int _numThreads;

    /// <summary>
    /// Picks peaks on <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter)"/>
    /// threads: "Threads per file" when set, otherwise 2 (1 for "Number of threads: 1").
    /// </summary>
    public PeakPickProcess(IMsdialDataStorage<MsdialLcmsParameter> storage) : this(storage, numThreads: 0) {
    }

    /// <param name="numThreads">The threads of each file's peak spotting; 0 decides as the other constructor does.</param>
    public PeakPickProcess(IMsdialDataStorage<MsdialLcmsParameter> storage, int numThreads) {
        if (numThreads < 0) {
            throw new ArgumentOutOfRangeException(nameof(numThreads), numThreads, "The threads must be 0 (from the parameter) or more.");
        }
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _numThreads = numThreads;
    }

    public ChromatogramPeakFeatureCollection Pick(AnalysisFileBean file, IDataProvider provider, IProgress<int>? progress, CancellationToken token) {
        var peakSpotting = new PeakSpotting(file, 0, 30, _numThreads);
        var chromPeakFeatures = peakSpotting.Run(provider, _storage.Parameter, progress, token);
        IsotopeEstimator.Process(chromPeakFeatures, _storage.Parameter, _storage.IupacDatabase);
        return new ChromatogramPeakFeatureCollection(chromPeakFeatures, peakSpotting.RemovedPeaks);
    }
}
