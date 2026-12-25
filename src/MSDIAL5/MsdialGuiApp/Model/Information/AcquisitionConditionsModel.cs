using CompMs.App.Msdial.Model.DataObj;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.Acquisition;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Concurrent;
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
    // RawDataHandler opens the file with the vendor's reader, which is slower than reading the method, so its summary is kept too.
    private static readonly ConcurrentDictionary<string, ConditionSection?> SummaryCache = new ConcurrentDictionary<string, ConditionSection?>(StringComparer.OrdinalIgnoreCase);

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

    /// <summary>For MS conditions: the summary from MS-DIAL's raw data reader, or null while it is read or when it is not available.</summary>
    public ConditionSection? RawDataSummary {
        get => _rawDataSummary;
        private set => SetProperty(ref _rawDataSummary, value);
    }
    private ConditionSection? _rawDataSummary;

    public bool IsLoading {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }
    private bool _isLoading;

    public bool IsReadingSummary {
        get => _isReadingSummary;
        private set => SetProperty(ref _isReadingSummary, value);
    }
    private bool _isReadingSummary;

    private async Task LoadAsync(AnalysisFileBeanModel? file, CancellationToken token) {
        RawDataSummary = null;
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
            IsReadingSummary = true;
            try {
                RawDataSummary = await Task.Run(() => SummaryCache.GetOrAdd(path, p => RawMetadataConditionsReader.Read(p, out _)), token).ConfigureAwait(true);
            }
            finally {
                IsReadingSummary = false;
            }
        }
    }
}
