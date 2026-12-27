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
    private BasicAnnotationViewModel(IdentifySettingViewModel page, ViewModelBase library, IObservable<bool> hasLibraryError, bool hasRetentionTime) {
        Page = page;
        Library = library.AddTo(Disposables);
        PartsBelow = "several libraries, order of the methods, score cut offs, mass range";
        IsReadOnly = page.IsReadOnly;

        var changes = page.DataBaseViewModels.CollectionChangedAsObservable().ToUnit().Merge(page.AnnotatorViewModels.CollectionChangedAsObservable().ToUnit()).StartWith(Unit.Default);
        Search = changes.Select(_ => page.DataBaseViewModels.Count == 1 && page.AnnotatorViewModels.Count == 1 ? page.AnnotatorViewModels[0] : null).DistinctUntilChanged()
            .Select(method => method is null ? null : new BasicSearchViewModel(method, hasRetentionTime)).DisposePreviousValue()
            .ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        HasSeveral = changes.Select(_ => page.DataBaseViewModels.Count > 1 || page.AnnotatorViewModels.Count > 1).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        MethodNames = changes.Merge(page.AnnotatorViewModels.ObserveElementObservableProperty(method => method.AnnotatorID).ToUnit())
            .Select(_ => page.AnnotatorViewModels.Count == 0 ? "None" : string.Join(", ", page.AnnotatorViewModels.Select(method => method.AnnotatorID.Value)))
            .ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        HasSeveral.Where(hasSeveral => hasSeveral).Subscribe(_ => IsExpanded = true).AddTo(Disposables);

        ObserveHasErrors = page.ObserveHasErrors;
        HasErrorBelow = ObserveErrorBelow(hasLibraryError.CombineLatest(Search.SelectSwitch(search => search?.ObserveHasErrors ?? Observable.Return(false)), (isLibrary, isSearch) => isLibrary || isSearch));
    }

    private BasicAnnotationViewModel(GcmsIdentificationSettingViewModel page) {
        Page = page;
        Library = page;
        PartsBelow = "score cut offs, m/z range, use of the retention for scoring and filtering";
        IsReadOnly = page.IsReadOnly;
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
        var hasRetentionTime = parameter.MachineCategory is MachineCategory.LCMS or MachineCategory.LCIMMS;
        if (parameter.TargetOmics == TargetOmics.Lipidomics) {
            return new BasicAnnotationViewModel(page, new BasicLipidViewModel(page), Observable.Return(false), hasRetentionTime);
        }
        var library = new BasicLibraryViewModel(page, MessageBroker.Default);
        return new BasicAnnotationViewModel(page, library, library.ObserveHasErrors, hasRetentionTime);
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

    /// <summary>The names of the methods in their order.</summary>
    public ReadOnlyReactivePropertySlim<string>? MethodNames { get; }

    /// <summary>The page below the rows is open. It opens by itself when there is more than one library or method.</summary>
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
