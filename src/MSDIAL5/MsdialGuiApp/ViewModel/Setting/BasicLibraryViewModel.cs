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
/// The library of the identification page as one row: the path of the library when there is one, a button to choose one
/// when there is none. More than one, or the library of an earlier run, is only named; that page has the rest.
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
        IsEmpty = changes.Select(_ => identification.DataBaseViewModels.Count == 0).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsOnlyNamed = changes.Select(_ => identification.DataBaseViewModels.Count > 0 && FindSingle() is null).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        Names = changes.Merge(identification.DataBaseViewModels.ObserveElementObservableProperty(library => library.DataBaseID).ToUnit())
            .Select(_ => string.Join(", ", identification.DataBaseViewModels.Select(library => library.DataBaseID.Value)))
            .ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        ObserveHasErrors = Library.SelectSwitch(library => library?.DataBasePath.ObserveHasErrors ?? Observable.Return(false))
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        BrowseCommand = new ReactiveCommand().WithSubscribe(Browse).AddTo(Disposables);
        RemoveCommand = Library.Select(library => library is not null).ToReactiveCommand().WithSubscribe(Remove).AddTo(Disposables);
    }

    /// <summary>The page that has all libraries.</summary>
    public SettingPageLink Page { get; }

    /// <summary>The library whose path the row shows; null when there is none, more than one, or one without a path to choose.</summary>
    public ReadOnlyReactivePropertySlim<DataBaseSettingViewModel?> Library { get; }

    public ReadOnlyReactivePropertySlim<bool> IsEmpty { get; }

    /// <summary>The row shows <see cref="Names"/>, and the libraries are changed on the identification page.</summary>
    public ReadOnlyReactivePropertySlim<bool> IsOnlyNamed { get; }

    public ReadOnlyReactivePropertySlim<string> Names { get; }

    public ReadOnlyReactivePropertySlim<bool> ObserveHasErrors { get; }

    public ReactiveCommand BrowseCommand { get; }

    public ReactiveCommand RemoveCommand { get; }

    private DataBaseSettingViewModel? FindSingle() =>
        _identification.DataBaseViewModels.Count == 1 && _identification.DataBaseViewModels[0] is DataBaseSettingViewModel { IsDataBasePathEnabled.Value: true } library ? library : null;

    private void Browse() {
        if (Library.Value is { } library) {
            library.BrowseCommand.Execute();
            return;
        }
        // The library is added when its file is chosen: a cancelled dialog leaves none, which is no error.
        _broker.Publish(new OpenFileRequest(_identification.AddDataBase) { Title = "Import a library file", Filter = DataBaseSettingViewModel.FileFilter, });
    }

    private void Remove() {
        if (Library.Value is { } library) {
            _identification.DataBaseViewModel.Value = library;
            _identification.RemoveDataBaseCommand.Execute();
        }
    }
}
