using CompMs.App.Msdial.Model.DataObj;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.Acquisition;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Information;

internal enum AcquisitionConditionsKind
{
    Lc,
    Ms,
}

/// <summary>
/// The LC or MS conditions of the analysis file selected in the main window, read again whenever the selection changes.
/// </summary>
internal sealed class AcquisitionConditionsModel : DisposableModelBase
{
    // RawDataHandler opens the file with the vendor's reader and reads every spectrum, which takes seconds, so the result is kept
    // until the file changes.
    private static readonly ConcurrentDictionary<(string Path, DateTime Modified), RawDataConditions> RawDataCache = new ConcurrentDictionary<(string, DateTime), RawDataConditions>();

    private readonly AcquisitionConditionsReader _reader;

    public AcquisitionConditionsModel(AcquisitionConditionsKind kind, IObservable<AnalysisFileBeanModel?> selectedFile, AcquisitionConditionsReader? reader = null) {
        Kind = kind;
        _reader = reader ?? AcquisitionConditionsReader.Shared;
        selectedFile
            .DistinctUntilChanged()
            .Select(file => Observable.FromAsync(token => LoadAsync(file, token)))
            .Switch()
            .Subscribe()
            .AddTo(Disposables);
    }

    public AcquisitionConditionsKind Kind { get; }

    public string FileName {
        get => _fileName;
        private set => SetProperty(ref _fileName, value);
    }
    private string _fileName = string.Empty;

    public string FilePath {
        get => _filePath;
        private set => SetProperty(ref _filePath, value);
    }
    private string _filePath = string.Empty;

    public AcquisitionConditions? Conditions {
        get => _conditions;
        private set => SetProperty(ref _conditions, value);
    }
    private AcquisitionConditions? _conditions;

    /// <summary>For MS conditions: what MS-DIAL's raw data reader tells, including the scan cycle; null while it is read.</summary>
    public RawDataConditions? RawData {
        get => _rawData;
        private set => SetProperty(ref _rawData, value);
    }
    private RawDataConditions? _rawData;

    public bool IsLoading {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }
    private bool _isLoading;

    public bool IsReadingRawData {
        get => _isReadingRawData;
        private set => SetProperty(ref _isReadingRawData, value);
    }
    private bool _isReadingRawData;

    private async Task LoadAsync(AnalysisFileBeanModel? file, CancellationToken token) {
        RawData = null;
        if (file is null) {
            FileName = string.Empty;
            FilePath = string.Empty;
            Conditions = AcquisitionConditions.Unavailable("Select an analysis file in the file navigator.");
            return;
        }
        var path = file.AnalysisFilePath;
        FileName = file.AnalysisFileName;
        FilePath = path;
        IsLoading = true;
        try {
            var result = await Task.Run(() => _reader.Read(path), token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            Conditions = Kind == AcquisitionConditionsKind.Lc ? result.Lc : result.Ms;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) {
            // The reader reports unreadable files itself; this catches only what it did not expect, so the window still shows why.
            Conditions = AcquisitionConditions.Unavailable($"The acquisition conditions could not be read: {ex.Message}");
            return;
        }
        finally {
            IsLoading = false;
        }

        if (Kind == AcquisitionConditionsKind.Ms) {
            var settings = Conditions?.EventSettings;
            IsReadingRawData = true;
            try {
                RawData = await Task.Run(() => RawDataCache.GetOrAdd((path, LastWriteTime(path)), key => RawDataConditionsReader.Read(key.Path, settings)), token).ConfigureAwait(true);
            }
            finally {
                IsReadingRawData = false;
            }
        }
    }

    private static DateTime LastWriteTime(string path) {
        try {
            return Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) {
            return DateTime.MinValue;
        }
    }
}
