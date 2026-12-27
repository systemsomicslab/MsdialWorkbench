using CompMs.App.Msdial.Lipidomics;
using CompMs.App.Msdial.Utility;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>
/// The lipid classes and the solvent type as one row: what is chosen, and the window of the annotation page in which both
/// are chosen. The program sets the lipid library that lies next to it.
/// </summary>
internal sealed class BasicLipidViewModel : ViewModelBase
{
    private readonly IdentifySettingViewModel _identification;

    public BasicLipidViewModel(IdentifySettingViewModel identification) {
        _identification = identification;
        var changes = identification.DataBaseViewModels.CollectionChangedAsObservable().ToUnit().StartWith(Unit.Default)
            .Merge(identification.DataBaseViewModels.ObserveElementObservableProperty(library => library.DBSource).ToUnit());
        Library = changes.Select(_ => identification.DataBaseViewModels.OfType<DataBaseSettingViewModel>().FirstOrDefault(library => library.IsLipidDataBase.Value))
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        // The command returns when its window is closed.
        Summary = Library.SelectSwitch(library => library?.LipidDBSetCommand.ToUnit().StartWith(Unit.Default) ?? Observable.Return(Unit.Default)).Merge(changes)
            .Select(_ => Describe()).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        OtherLibraries = changes.Merge(identification.DataBaseViewModels.ObserveElementObservableProperty(library => library.DataBaseID).ToUnit())
            .Select(_ => string.Join(", ", identification.DataBaseViewModels.Where(library => Library.Value is null ? library is not LoadedDataBaseSettingViewModel : library != Library.Value).Select(library => library.DataBaseID.Value)))
            .ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        Hint = changes.Select(_ => Explain()).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        OtherLibrariesHint = OtherLibraries.Select(names => identification.IsReadOnly || names.Length == 0 ? string.Empty : BasicLibraryViewModel.SeveralAreSetBelow)
            .ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        FilePath = Library.SelectSwitch(library => library?.DataBasePath ?? Observable.Return(string.Empty))
            .Select(path => string.IsNullOrEmpty(path) ? null : path).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        FileHint = FilePath.Select(path => identification.IsReadOnly || path is null ? string.Empty : $"Library file: {path.Split('\\', '/').Last()}. Another one can be chosen below.")
            .ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        IsSetBelow = changes.Select(_ => !identification.IsReadOnly && (identification.DataBaseViewModels.Count == 0 || Library.Value is null && HasLoaded()))
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);
    }

    /// <summary>The library whose classes can be chosen; null when there is none or when it is the one of an earlier run.</summary>
    public ReadOnlyReactivePropertySlim<DataBaseSettingViewModel?> Library { get; }

    public ReadOnlyReactivePropertySlim<string> Summary { get; }

    /// <summary>The names of the libraries that the summary leaves out; empty when there is none.</summary>
    public ReadOnlyReactivePropertySlim<string> OtherLibraries { get; }

    /// <summary>What the row asks for; empty where the libraries cannot be changed.</summary>
    public ReadOnlyReactivePropertySlim<string> Hint { get; }

    /// <summary>Where the other libraries are set; empty when there is none.</summary>
    public ReadOnlyReactivePropertySlim<string> OtherLibrariesHint { get; }

    /// <summary>The whole path of the lipid library; null when there is none.</summary>
    public ReadOnlyReactivePropertySlim<string?> FilePath { get; }

    /// <summary>Which lipid library is searched, and where another one is chosen.</summary>
    public ReadOnlyReactivePropertySlim<string> FileHint { get; }

    /// <summary>The library needs the part of the page with every setting: there is none, or it is the one of the last run.</summary>
    public ReadOnlyReactivePropertySlim<bool> IsSetBelow { get; }

    private bool HasLoaded() => _identification.DataBaseViewModels.OfType<LoadedDataBaseSettingViewModel>().Any();

    private string Explain() =>
        _identification.IsReadOnly ? string.Empty
            : Library.Value is not null ? "Keep only the classes that can be in your sample, and choose the salt in your solvent."
            : HasLoaded() ? "The library and the classes of the last run. To change them, select the library below, remove it with - and add it again with +."
            : "Add the file below, in \"All annotation settings\", with +.";

    private string Describe() {
        if (Library.Value is not { } library) {
            var names = _identification.DataBaseViewModels.OfType<LoadedDataBaseSettingViewModel>().Select(loaded => loaded.DataBaseID.Value).ToArray();
            return names.Length == 0 ? "No lipid library file (LBM) is set." : $"Loaded with the project: {string.Join(", ", names)}";
        }
        // Counts what that window shows: the lines of the ion mode and the solvent type.
        var query = library.Model.LipidQueryContainer;
        using var window = new LipidDbSetVM(query, query.IonMode);
        var classes = window.LbmQueryView.Cast<LbmQueryVM>().ToLookup(line => line.LbmClass, line => line.IsSelected);
        return $"{classes.Count(lines => lines.Contains(true))} of {classes.Count} classes, {query.SolventType}";
    }
}
