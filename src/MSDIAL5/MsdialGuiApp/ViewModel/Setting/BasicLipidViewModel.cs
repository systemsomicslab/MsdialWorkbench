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
/// The lipid classes and the solvent type as one row: what is chosen, and the window of the identification page in which
/// both are chosen. The lipid library itself is loaded by the program.
/// </summary>
internal sealed class BasicLipidViewModel : ViewModelBase
{
    private readonly IdentifySettingViewModel _identification;

    public BasicLipidViewModel(IdentifySettingViewModel identification) {
        _identification = identification;
        Page = new SettingPageLink(identification);
        Library = identification.DataBaseViewModels.CollectionChangedAsObservable().ToUnit().StartWith(Unit.Default)
            .Merge(identification.DataBaseViewModels.ObserveElementObservableProperty(library => library.DBSource).ToUnit())
            .Select(_ => identification.DataBaseViewModels.OfType<DataBaseSettingViewModel>().FirstOrDefault(library => library.IsLipidDataBase.Value))
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        // The command returns when its window is closed.
        Summary = Library.SelectSwitch(library => library?.LipidDBSetCommand.ToUnit().StartWith(Unit.Default) ?? Observable.Return(Unit.Default))
            .Select(_ => Describe()).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
    }

    /// <summary>The page that has all libraries.</summary>
    public SettingPageLink Page { get; }

    /// <summary>The library whose classes can be chosen; null when there is none or when it is the one of an earlier run.</summary>
    public ReadOnlyReactivePropertySlim<DataBaseSettingViewModel?> Library { get; }

    public ReadOnlyReactivePropertySlim<string> Summary { get; }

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
