using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole.Process;

/// <summary>
/// Starts the export of each file as soon as the file is processed, and lets it use the spectra the file was processed with.
/// </summary>
/// <remarks>
/// The peak list needs the MS1 spectrum of each peak. When all files were exported after the last one was processed, every
/// raw file was read a second time for it, which for some formats takes longer than all the rest of the processing.
/// The processor has to make its spectra with <paramref name="providers"/>.
/// </remarks>
/// <param name="processor">Processes one file and saves its results.</param>
/// <param name="providers">Remembers the spectra of each file until its export is done.</param>
/// <param name="numExports">
/// How many exports run at a time. The next file waits for a free place, so the spectra of no more than this number of
/// processed files are in memory.
/// </param>
/// <param name="export">Exports one file, with a factory that gives the spectra the file was processed with.</param>
internal sealed class ExportingFileProcessor(
    IFileProcessor processor,
    LastProviderFactory providers,
    int numExports,
    Func<AnalysisFileBean, IDataProviderFactory<AnalysisFileBean>, Task> export) : IFileProcessor
{
    private readonly SemaphoreSlim _places = new(numExports);
    private readonly ConcurrentQueue<Task> _exports = new();

    public async Task RunAsync(AnalysisFileBean file, ProcessOption option, IProgress<int>? reportAction, CancellationToken token) {
        await processor.RunAsync(file, option, reportAction, token).ConfigureAwait(false);
        await _places.WaitAsync(token).ConfigureAwait(false);
        var spectra = providers.Take(file);
        _exports.Enqueue(Task.Run(async () => {
            try {
                await export(file, spectra).ConfigureAwait(false);
            }
            finally {
                _places.Release();
            }
        }));
    }

    /// <summary>Waits for the exports of the files processed so far, and fails when one of them failed.</summary>
    public Task WaitForExportsAsync() => Task.WhenAll(_exports);
}

/// <summary>
/// Makes providers with another factory and remembers the last one of each file until it is taken.
/// </summary>
/// <remarks>
/// The last one: a file whose m/z are recalibrated is read again for that, and the later results belong to that reading.
/// </remarks>
internal sealed class LastProviderFactory(IDataProviderFactory<AnalysisFileBean> factory) : IDataProviderFactory<AnalysisFileBean>
{
    private readonly ConcurrentDictionary<AnalysisFileBean, IDataProvider> _providers = new();

    public IDataProvider Create(AnalysisFileBean file) => _providers[file] = factory.Create(file);

    /// <summary>
    /// A factory that gives the remembered provider for this file and makes every other one anew. The provider is no longer
    /// remembered here.
    /// </summary>
    public IDataProviderFactory<AnalysisFileBean> Take(AnalysisFileBean file) {
        return _providers.TryRemove(file, out var provider) ? new TakenProviderFactory(file, provider, factory) : factory;
    }

    private sealed class TakenProviderFactory(AnalysisFileBean takenFile, IDataProvider provider, IDataProviderFactory<AnalysisFileBean> factory) : IDataProviderFactory<AnalysisFileBean>
    {
        public IDataProvider Create(AnalysisFileBean file) => ReferenceEquals(file, takenFile) ? provider : factory.Create(file);
    }
}
