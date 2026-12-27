using CompMs.App.Msdial.Utility;
using CompMs.Common.Enum;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.Parameter;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>
/// The page "Annotation" of a project with basic settings: the few settings that a person normally has to decide on top,
/// and the whole page below them. It has no values of its own: the rows on top are boxes of that page, shown a second time.
/// </summary>
internal sealed class BasicAnnotationViewModel : ViewModelBase
{
    private const string Enough = "This is enough to run: press Run. More annotation settings are below; all other settings come with Next.";
    private const string WithoutLibrary = "You can run without a library, but then no {0} gets a name. All other settings come with Next.";

    private BasicAnnotationViewModel(IdentifySettingViewModel page, ViewModelBase library, IObservable<bool> hasLibraryError, IObservable<bool> isLibrarySetBelow, ParameterBase parameter) {
        Page = page;
        Library = library.AddTo(Disposables);
        IsReadOnly = page.IsReadOnly;
        var isLipidomics = parameter.TargetOmics == TargetOmics.Lipidomics;
        var hasRetentionTime = parameter.MachineCategory is MachineCategory.LCMS or MachineCategory.LCIMMS;
        var hasMobility = parameter.MachineCategory is MachineCategory.LCIMMS or MachineCategory.IMMS or MachineCategory.IIMMS;
        PartsBelow = string.Join(", ", new[]
        {
            isLipidomics ? "another library file" : null, "several libraries and their priority", "score cut offs", "mass range",
            hasRetentionTime ? "retention time for scoring" : null, hasMobility ? "collision cross section" : null,
        }.Where(part => part is not null));

        var changes = page.DataBaseViewModels.CollectionChangedAsObservable().ToUnit().Merge(page.AnnotatorViewModels.CollectionChangedAsObservable().ToUnit()).StartWith(Unit.Default);
        Search = changes.Select(_ => page.DataBaseViewModels.Count == 1 && page.AnnotatorViewModels.Count == 1 ? page.AnnotatorViewModels[0] : null).DistinctUntilChanged()
            .Select(method => method is null ? null : new BasicSearchViewModel(method, hasRetentionTime)).DisposePreviousValue()
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasSeveral = changes.Select(_ => page.DataBaseViewModels.Count > 1 || page.AnnotatorViewModels.Count > 1).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        MethodNames = changes.Merge(page.AnnotatorViewModels.ObserveElementObservableProperty(method => method.AnnotatorID).ToUnit())
            .Select(_ => page.DataBaseViewModels.Count == 1 && page.AnnotatorViewModels.Count > 1 ? string.Join(", ", page.AnnotatorViewModels.Select(method => method.AnnotatorID.Value)) : string.Empty)
            .ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        var isNotSearched = changes.Merge(page.DataBaseViewModels.ObserveElementObservableProperty(library => library.ObserveHasErrors).ToUnit())
            .Select(_ => !IsReadOnly && page.DataBaseViewModels.Any(library => !library.ObserveHasErrors.Value && page.AnnotatorViewModels.All(method => method.Model.DataBaseSettingModel != library.Model)));
        // The program adds the method of a new library a moment later.
        IsNotSearched = BasicLibraryViewModel.WhenItLasts(isNotSearched, 500).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsShownTwice = Search.CombineLatest(page.AnnotatorViewModel, (search, selected) => search is not null && selected is not null && !IsReadOnly).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        RunHint = changes.Select(_ => page.DataBaseViewModels.Count > 0 ? Enough : string.Format(WithoutLibrary, isLipidomics ? "lipid" : "compound"))
            .ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        new[] { HasSeveral, isLibrarySetBelow, IsNotSearched }.Merge().Where(isNeeded => isNeeded).Subscribe(_ => IsExpanded = true).AddTo(Disposables);

        ObserveHasErrors = page.ObserveHasErrors;
        HasErrorBelow = ObserveErrorBelow(hasLibraryError.CombineLatest(Search.SelectSwitch(search => search?.ObserveHasErrors ?? Observable.Return(false)), (isLibrary, isSearch) => isLibrary || isSearch));
    }

    private BasicAnnotationViewModel(GcmsIdentificationSettingViewModel page) {
        Page = page;
        Library = page;
        PartsBelow = "score cut offs, m/z range and tolerance, use of the retention for filtering, quant masses, number of hits";
        IsReadOnly = page.IsReadOnly;
        IsShownTwice = Observable.Never<bool>().ToReadOnlyReactivePropertySlim(!IsReadOnly).AddTo(Disposables);
        RunHint = page.MspFilePath.Select(path => string.IsNullOrWhiteSpace(path) ? string.Format(WithoutLibrary, "compound") : Enough)
            .ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        ObserveHasErrors = page.ObserveHasErrors.ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        var search = page.SearchParameter;
        HasErrorBelow = ObserveErrorBelow(new[]
        {
            page.MspFilePath.ObserveHasErrors,
            page.UseRI.CombineLatest(page.IsIndexImported, (useRi, isImported) => useRi && !isImported),
            page.UseRI.CombineLatest(search.RiTolerance.ObserveHasErrors, search.RtTolerance.ObserveHasErrors, (useRi, isRiWrong, isRtWrong) => useRi ? isRiWrong : isRtWrong),
        }.CombineLatestValuesAreAnyTrue());
    }

    /// <summary>The rows for a project, or null for a project whose page starts with every setting as before (proteomics).</summary>
    public static BasicAnnotationViewModel? Create(ParameterBase parameter, IReadOnlyCollection<ISettingViewModel> pages) {
        if (parameter.TargetOmics == TargetOmics.Proteomics) {
            return null;
        }
        if (pages.OfType<GcmsIdentificationSettingViewModel>().FirstOrDefault() is { } gcms) {
            return new BasicAnnotationViewModel(gcms);
        }
        if (pages.OfType<IdentifySettingViewModel>().FirstOrDefault() is not { } page) {
            return null;
        }
        if (parameter.TargetOmics == TargetOmics.Lipidomics) {
            var lipids = new BasicLipidViewModel(page);
            return new BasicAnnotationViewModel(page, lipids, Observable.Return(false), lipids.IsSetBelow, parameter);
        }
        var library = new BasicLibraryViewModel(page, MessageBroker.Default);
        return new BasicAnnotationViewModel(page, library, library.ObserveHasErrors, library.IsSetBelow, parameter);
    }

    /// <summary>The page with every setting. It is the one in the list of the window, and it counts the errors and the changes.</summary>
    public ISettingViewModel Page { get; }

    /// <summary>What is only below the rows, in a few words.</summary>
    public string PartsBelow { get; }

    /// <summary>The library, the lipid classes, or the library and the retention index of GC-MS.</summary>
    public ViewModelBase Library { get; }

    /// <summary>The tolerances, when one library is searched with one method. GC-MS has them in its library.</summary>
    public ReadOnlyReactivePropertySlim<BasicSearchViewModel?>? Search { get; }

    /// <summary>More than one library or method is set. They are named on top, and the page below has their settings.</summary>
    public ReadOnlyReactivePropertySlim<bool>? HasSeveral { get; }

    /// <summary>The methods of the only library in their order, when it has more than one; else empty.</summary>
    public ReadOnlyReactivePropertySlim<string>? MethodNames { get; }

    /// <summary>Where these methods are set; empty where they cannot be changed.</summary>
    public string MethodsHint => IsReadOnly ? string.Empty : BasicLibraryViewModel.SeveralAreSetBelow;

    /// <summary>A library has no method, so the run would leave it out without a word.</summary>
    public ReadOnlyReactivePropertySlim<bool>? IsNotSearched { get; }

    /// <summary>The page below shows the rows on top once more, and they can be changed.</summary>
    public ReadOnlyReactivePropertySlim<bool> IsShownTwice { get; }

    /// <summary>What a person can do now, when nothing is wrong.</summary>
    public ReadOnlyReactivePropertySlim<string> RunHint { get; }

    /// <summary>The page below the rows is open. It opens by itself when something has to be set there.</summary>
    public bool IsExpanded {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }
    private bool _isExpanded;

    public ReadOnlyReactivePropertySlim<bool> ObserveHasErrors { get; }

    /// <summary>What is wrong on the page is none of the rows on top.</summary>
    public ReadOnlyReactivePropertySlim<bool> HasErrorBelow { get; }

    public bool IsReadOnly { get; }

    private ReadOnlyReactivePropertySlim<bool> ObserveErrorBelow(IObservable<bool> isOnTop) =>
        ObserveHasErrors.CombineLatest(isOnTop, (hasError, isOnTop) => hasError && !isOnTop).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
}
