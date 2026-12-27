using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Utility;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>
/// The library of the annotation page as one row: the file, and buttons to choose and to remove it. More than one, or the
/// library of an earlier run, is only named; the part of the page with every setting has the rest.
/// </summary>
internal sealed class BasicLibraryViewModel : ViewModelBase
{
    /// <summary>Where more than one library or method is set, and what their order does.</summary>
    internal const string SeveralAreSetBelow = "Set them below, in \"All annotation settings\". Between two names of the same kind, the method higher in the list wins.";

    private readonly IdentifySettingViewModel _identification;
    private readonly IMessageBroker _broker;

    public BasicLibraryViewModel(IdentifySettingViewModel identification, IMessageBroker broker) {
        _identification = identification;
        _broker = broker;
        var changes = identification.DataBaseViewModels.CollectionChangedAsObservable().ToUnit().StartWith(Unit.Default)
            .Merge(identification.DataBaseViewModels.ObserveElementObservableProperty(library => library.DBSource).ToUnit());
        Library = changes.Select(_ => FindSingle()).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsOnlyNamed = changes.Select(_ => identification.DataBaseViewModels.Count > 0 && FindSingle() is null).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasSeveral = changes.Select(_ => identification.DataBaseViewModels.Count > 1).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        FilePath = Library.SelectSwitch(library => library?.DataBasePath ?? Observable.Return(string.Empty))
            .Select(path => string.IsNullOrEmpty(path) ? null : path).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        Name = changes.Merge(identification.DataBaseViewModels.ObserveElementObservableProperty(library => library.DataBaseID).ToUnit()).Merge(FilePath.ToUnit())
            .Select(_ => Describe()).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        Hint = changes.Select(_ => Explain()).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);

        IsFileMissing = Library.SelectSwitch(library => library?.DataBasePath.ObserveHasErrors ?? Observable.Return(false)).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsFastaNotSearched = Library.SelectSwitch(library => library?.IsFastaNotSearched ?? Observable.Return(false))
            .CombineLatest(IsFileMissing, (isNotSearched, isMissing) => isNotSearched && !isMissing).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsTypeUnknown = Library.SelectSwitch(library => library?.DBSource.ObserveHasErrors ?? Observable.Return(false))
            .CombineLatest(IsFileMissing, IsFastaNotSearched, (hasError, isMissing, isNotSearched) => hasError && !isMissing && !isNotSearched).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        ObserveHasErrors = IsFileMissing.CombineLatest(IsTypeUnknown, IsFastaNotSearched, (isMissing, isUnknown, isNotSearched) => isMissing || isUnknown || isNotSearched)
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        // The kind of a file is set after its path, so for a moment it is unknown with every file.
        IsSetBelow = changes.Select(_ => IsOfLastRun()).CombineLatest(WhenItLasts(IsTypeUnknown, 100), (isOfLastRun, isUnknown) => !identification.IsReadOnly && (isOfLastRun || isUnknown))
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);

        BrowseCommand = new ReactiveCommand().WithSubscribe(Browse).AddTo(Disposables);
        RemoveCommand = Library.Select(library => library is not null).ToReactiveCommand().WithSubscribe(Remove).AddTo(Disposables);
    }

    /// <summary>The library that the row can change; null when there is none, more than one, or one without a file to choose.</summary>
    public ReadOnlyReactivePropertySlim<DataBaseSettingViewModel?> Library { get; }

    /// <summary>The libraries are changed where every setting is.</summary>
    public ReadOnlyReactivePropertySlim<bool> IsOnlyNamed { get; }

    public ReadOnlyReactivePropertySlim<bool> HasSeveral { get; }

    /// <summary>The name of the file, the names of the libraries, or "None".</summary>
    public ReadOnlyReactivePropertySlim<string> Name { get; }

    /// <summary>What the row asks for; empty where the libraries cannot be changed.</summary>
    public ReadOnlyReactivePropertySlim<string> Hint { get; }

    /// <summary>The only library needs the part of the page with every setting: its kind is not known, or it is the one of the last run.</summary>
    public ReadOnlyReactivePropertySlim<bool> IsSetBelow { get; }

    /// <summary>The whole path of the file; null when no file is chosen.</summary>
    public ReadOnlyReactivePropertySlim<string?> FilePath { get; }

    public ReadOnlyReactivePropertySlim<bool> IsFileMissing { get; }

    /// <summary>The name of the file does not say what kind of library it is. The run would leave the library out.</summary>
    public ReadOnlyReactivePropertySlim<bool> IsTypeUnknown { get; }

    /// <summary>The file is a FASTA library, which this kind of project cannot search.</summary>
    public ReadOnlyReactivePropertySlim<bool> IsFastaNotSearched { get; }

    public ReadOnlyReactivePropertySlim<bool> ObserveHasErrors { get; }

    public ReactiveCommand BrowseCommand { get; }

    public ReactiveCommand RemoveCommand { get; }

    /// <summary>True only after the condition was true for this time; false at once.</summary>
    internal static IObservable<bool> WhenItLasts(IObservable<bool> condition, int milliseconds) =>
        condition.DistinctUntilChanged().Select(isTrue => isTrue ? Observable.Return(true).Delay(TimeSpan.FromMilliseconds(milliseconds)) : Observable.Return(false)).Switch()
            .ObserveOn(ReactivePropertyScheduler.Default);

    private DataBaseSettingViewModel? FindSingle() =>
        _identification.DataBaseViewModels.Count == 1 && _identification.DataBaseViewModels[0] is DataBaseSettingViewModel { IsDataBasePathEnabled.Value: true } library ? library : null;

    private bool IsOfLastRun() => _identification.DataBaseViewModels.Count == 1 && _identification.DataBaseViewModels[0] is LoadedDataBaseSettingViewModel;

    private string Describe() {
        // A library that was only added has no name yet.
        var name = FindSingle() is { } library
            ? library.DataBasePath.Value?.Split('\\', '/').Last()
            : string.Join(", ", _identification.DataBaseViewModels.Select(library => library.DataBaseID.Value).Where(id => !string.IsNullOrEmpty(id)));
        return !string.IsNullOrEmpty(name) ? name! : _identification.DataBaseViewModels.Count > 1 ? "No name yet" : "None";
    }

    private string Explain() {
        const string kind = "Your library, usually an MSP file of the same ion mode as your files.";
        return _identification.IsReadOnly ? string.Empty
            : _identification.DataBaseViewModels.Count == 0 ? $"{kind} The MS-DIAL web page has libraries to download."
            : _identification.DataBaseViewModels.Count > 1 ? SeveralAreSetBelow
            : IsOfLastRun() ? "The library of the last run. To use another one, select it below, remove it with - and add the new one with +."
            : FindSingle() is null ? "Change it below, in \"All annotation settings\"."
            : kind;
    }

    private void Browse() => _broker.Publish(new OpenFileRequest(Open) { Title = "Import a library file", Filter = DataBaseSettingViewModel.MoleculeFileFilter, RestoreDirectory = true, });

    /// <summary>
    /// The library is added when its file is chosen: a cancelled dialog leaves none, which is no error. Another file is
    /// another library, not another path of the first one: the search settings of the annotation page are made for
    /// the kind of the library and have its name.
    /// </summary>
    private void Open(string path) {
        Remove();
        _identification.AddDataBase(path);
    }

    private void Remove() {
        if (Library.Value is { } library) {
            _identification.DataBaseViewModel.Value = library;
            _identification.RemoveDataBaseCommand.Execute();
        }
    }
}
