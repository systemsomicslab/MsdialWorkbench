using CompMs.Common.DataObj;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Gcms;

internal sealed class GcmsTicDataCache(IDataProviderFactory<AnalysisFileBean> factory, Func<AnalysisFileBean, IDataProvider?>? findLoadedProvider = null) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private AnalysisFileBean? _file;
    private IDataProvider? _provider;
    private volatile bool _disposed;

    public IDataProvider CreateProxy(AnalysisFileBean file) => new FileProvider(this, file);

    internal bool IsCached(AnalysisFileBean file) {
        lock (_sync) {
            return !_disposed && ReferenceEquals(_file, file);
        }
    }

    internal async Task<ReadOnlyCollection<RawSpectrum>> LoadAsync(AnalysisFileBean file, int? level, CancellationToken token) {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try {
            token.ThrowIfCancellationRequested();
            IDataProvider? current;
            lock (_sync) {
                if (_disposed) {
                    throw new ObjectDisposedException(nameof(GcmsTicDataCache));
                }
                if (ReferenceEquals(_file, file)) {
                    current = _provider;
                }
                else {
                    // Sessions retain only proxies; replacing this entry releases the previous file's raw spectra.
                    _provider = null;
                    _file = null;
                    current = null;
                }
            }
            ReadOnlyCollection<RawSpectrum>? loadedAll = null;
            if (current is null) {
                var provider = findLoadedProvider?.Invoke(file)
                    ?? await Task.Run(() => factory is StandardDataProviderFactory standard
                        ? standard.Create(file, token)
                        : factory.Create(file), token).ConfigureAwait(false);
                loadedAll = await provider.LoadMsSpectrumsAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                lock (_sync) {
                    if (_disposed) {
                        throw new ObjectDisposedException(nameof(GcmsTicDataCache));
                    }
                    _provider = provider;
                    _file = file;
                    current = provider;
                }
            }
            var spectra = level is { } msLevel
                ? await current.LoadMsNSpectrumsAsync(msLevel, token).ConfigureAwait(false)
                : loadedAll ?? await current.LoadMsSpectrumsAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lock (_sync) {
                if (_disposed) {
                    throw new ObjectDisposedException(nameof(GcmsTicDataCache));
                }
            }
            return spectra;
        }
        finally {
            _gate.Release();
        }
    }

    public void Dispose() {
        lock (_sync) {
            _disposed = true;
            _provider = null;
            _file = null;
        }
        // An in-flight reader may still release the gate after window closure.
    }

    private sealed class FileProvider(GcmsTicDataCache cache, AnalysisFileBean file) : IDataProvider
    {
        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => cache.LoadAsync(file, null, default).GetAwaiter().GetResult();
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => cache.LoadAsync(file, 1, default).GetAwaiter().GetResult();
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => cache.LoadAsync(file, level, default).GetAwaiter().GetResult();
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => cache.LoadAsync(file, null, token);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => cache.LoadAsync(file, 1, token);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => cache.LoadAsync(file, level, token);
    }
}
