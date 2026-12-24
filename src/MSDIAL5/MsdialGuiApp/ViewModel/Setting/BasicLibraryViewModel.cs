using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Utility;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>
/// The library of the identification page as one row: the file, and buttons to choose and to remove it. More than one,
/// or the library of an earlier run, is only named; that page has the rest.
/// </summary>
internal sealed class BasicLibraryViewModel : ViewModelBase
{
    private readonly IdentifySettingViewModel _identification;
    private readonly IMessageBroker _broker;

    public BasicLibraryViewModel(IdentifySettingViewModel identification, IMessageBroker broker) {
        _identification = identification;
        _broker = broker;
        Page = new SettingPageLink(identification);
        var changes = identification.DataBaseViewModels.CollectionChangedAsObservable().ToUnit().StartWith(Unit.Default)
            .Merge(identification.DataBaseViewModels.ObserveElementObservableProperty(library => library.DBSource).ToUnit());
        Library = changes.Select(_ => FindSingle()).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsOnlyNamed = changes.Select(_ => identification.DataBaseViewModels.Count > 0 && FindSingle() is null).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        FilePath = Library.SelectSwitch(library => library?.DataBasePath ?? Observable.Return(string.Empty))
            .Select(path => string.IsNullOrEmpty(path) ? null : path).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        Name = changes.Merge(identification.DataBaseViewModels.ObserveElementObservableProperty(library => library.DataBaseID).ToUnit()).Merge(FilePath.ToUnit())
            .Select(_ => Describe()).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);

        IsFileMissing = Library.SelectSwitch(library => library?.DataBasePath.ObserveHasErrors ?? Observable.Return(false)).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsFastaNotSearched = Library.SelectSwitch(library => library?.IsFastaNotSearched ?? Observable.Return(false))
            .CombineLatest(IsFileMissing, (isNotSearched, isMissing) => isNotSearched && !isMissing).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsTypeUnknown = Library.SelectSwitch(library => library?.DBSource.ObserveHasErrors ?? Observable.Return(false))
            .CombineLatest(IsFileMissing, IsFastaNotSearched, (hasError, isMissing, isNotSearched) => hasError && !isMissing && !isNotSearched).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        ObserveHasErrors = IsFileMissing.CombineLatest(IsTypeUnknown, IsFastaNotSearched, (isMissing, isUnknown, isNotSearched) => isMissing || isUnknown || isNotSearched)
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);

        BrowseCommand = new ReactiveCommand().WithSubscribe(Browse).AddTo(Disposables);
        RemoveCommand = Library.Select(library => library is not null).ToReactiveCommand().WithSubscribe(Remove).AddTo(Disposables);
    }

    /// <summary>The page that has all libraries.</summary>
    public SettingPageLink Page { get; }

    /// <summary>The library that the row can change; null when there is none, more than one, or one without a file to choose.</summary>
    public ReadOnlyReactivePropertySlim<DataBaseSettingViewModel?> Library { get; }

    /// <summary>The libraries are changed on the identification page.</summary>
    public ReadOnlyReactivePropertySlim<bool> IsOnlyNamed { get; }

    /// <summary>The name of the file, the names of the libraries, or "None".</summary>
    public ReadOnlyReactivePropertySlim<string> Name { get; }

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

    private DataBaseSettingViewModel? FindSingle() =>
        _identification.DataBaseViewModels.Count == 1 && _identification.DataBaseViewModels[0] is DataBaseSettingViewModel { IsDataBasePathEnabled.Value: true } library ? library : null;

    private string Describe() {
        var name = FindSingle() is { } library
            ? library.DataBasePath.Value?.Split('\\', '/').Last()
            : string.Join(", ", _identification.DataBaseViewModels.Select(library => library.DataBaseID.Value));
        return string.IsNullOrEmpty(name) ? "None" : name!;
    }

    private void Browse() => _broker.Publish(new OpenFileRequest(Open) { Title = "Import a library file", Filter = DataBaseSettingViewModel.MoleculeFileFilter, RestoreDirectory = true, });

    /// <summary>
    /// The library is added when its file is chosen: a cancelled dialog leaves none, which is no error. Another file is
    /// another library, not another path of the first one: the search settings of the identification page are made for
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
