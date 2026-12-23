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
/// The few settings that a person normally has to decide, on one page before all others. It has no values of its own:
/// it shows the boxes of the other pages a second time, so a change here is the same change there, with the same check.
/// </summary>
internal sealed class BasicSettingViewModel : ViewModelBase, ISettingViewModel
{
    private BasicSettingViewModel(ParameterBase parameter, IObservable<bool> isEnabled, ISettingViewModel peakDetection, ViewModelBase library, bool isReadOnlyPeakDetection, bool isReadOnlyIdentification, params (ISettingViewModel Page, IObservable<bool> HasError)[] rows) {
        KindOfData = $"{NameOf(parameter.MachineCategory)}, {(parameter.TargetOmics == TargetOmics.Lipidomics ? "lipids" : "metabolites")}";
        PeakDetection = peakDetection;
        Library = library;
        IsReadOnlyPeakDetection = isReadOnlyPeakDetection;
        IsReadOnlyIdentification = isReadOnlyIdentification;
        IsEnabled = isEnabled.ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        PagesOfErrors = rows.Select(row => row.HasError.CombineLatest(row.Page.ObserveHasErrors, (hasError, isCounted) => hasError && isCounted ? row.Page : null)).CombineLatest()
            .Select(pages => pages.OfType<ISettingViewModel>().ToArray()).ToReadOnlyReactivePropertySlim([]).AddTo(Disposables);
        ObserveHasErrors = PagesOfErrors.Select(pages => pages.Length > 0).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
    }

    private BasicSettingViewModel(ParameterBase parameter, IObservable<bool> isEnabled, DataCollectionSettingViewModel dataCollection, PeakDetectionSettingViewModel peakDetection, DeconvolutionSettingViewModel deconvolution, IdentifySettingViewModel identification, ViewModelBase library, IObservable<bool> hasLibraryError, MobilitySettingViewModel? mobility)
        : this(parameter, isEnabled, peakDetection, library, dataCollection.IsReadOnly, identification.IsReadOnly,
            (peakDetection, peakDetection.MinimumAmplitude.ObserveHasErrors), (deconvolution, deconvolution.AmplitudeCutoff.ObserveHasErrors),
            (dataCollection, dataCollection.Ms1Tolerance.ObserveHasErrors), (dataCollection, dataCollection.Ms2Tolerance.ObserveHasErrors), (identification, hasLibraryError)) {
        library.AddTo(Disposables);
        DataCollection = dataCollection;
        Deconvolution = deconvolution;
        Mobility = mobility is null ? null : new SettingPageLink(mobility);
        Instrument = new InstrumentToleranceViewModel(dataCollection.Ms1Tolerance, dataCollection.Ms2Tolerance).AddTo(Disposables);
        if (parameter.MachineCategory is MachineCategory.IFMS or MachineCategory.IMMS) {
            Ms1Selection = (ViewModelBase?)dataCollection.DimsDataCollectionSettingViewModel ?? dataCollection.ImmsDataCollectionSettingViewModel;
        }
    }

    private BasicSettingViewModel(ParameterBase parameter, IObservable<bool> isEnabled, GcmsPeakDetectionSettingViewModel peakDetection, GcmsIdentificationSettingViewModel identification)
        : this(parameter, isEnabled, peakDetection, identification, peakDetection.IsReadOnly, identification.IsReadOnly,
            (peakDetection, peakDetection.MinimumAmplitude.ObserveHasErrors), (identification, identification.MspFilePath.ObserveHasErrors),
            (identification, identification.UseRI.CombineLatest(identification.IsIndexImported, (useRi, isImported) => useRi && !isImported))) {
        MassAccuracy = peakDetection;
    }

    /// <summary>The page for a project, or null for a project that starts with the other pages as before (proteomics).</summary>
    public static BasicSettingViewModel? Create(ParameterBase parameter, IReadOnlyCollection<ISettingViewModel> pages, IObservable<bool> isEnabled) {
        if (parameter.TargetOmics == TargetOmics.Proteomics) {
            return null;
        }
        if (Find<GcmsPeakDetectionSettingViewModel>() is { } gcmsPeakDetection && Find<GcmsIdentificationSettingViewModel>() is { } gcmsIdentification) {
            return new BasicSettingViewModel(parameter, isEnabled, gcmsPeakDetection, gcmsIdentification);
        }
        if (Find<DataCollectionSettingViewModel>() is { } dataCollection && Find<PeakDetectionSettingViewModel>() is { } peakDetection
            && Find<DeconvolutionSettingViewModel>() is { } deconvolution && Find<IdentifySettingViewModel>() is { } identification) {
            if (parameter.TargetOmics == TargetOmics.Lipidomics) {
                return new BasicSettingViewModel(parameter, isEnabled, dataCollection, peakDetection, deconvolution, identification, new BasicLipidViewModel(identification), Observable.Return(false), Find<MobilitySettingViewModel>());
            }
            var library = new BasicLibraryViewModel(identification, MessageBroker.Default);
            return new BasicSettingViewModel(parameter, isEnabled, dataCollection, peakDetection, deconvolution, identification, library, library.ObserveHasErrors, Find<MobilitySettingViewModel>());
        }
        return null;

        T? Find<T>() where T : class => pages.OfType<T>().FirstOrDefault();
    }

    /// <summary>What was chosen on the page "Measurement parameters", for example "LC-MS, metabolites".</summary>
    public string KindOfData { get; }

    /// <summary>The page with the mobility type; null without ion mobility.</summary>
    public SettingPageLink? Mobility { get; }

    // The rows, in the order of the page. A row whose view model is null is not shown.

    public GcmsPeakDetectionSettingViewModel? MassAccuracy { get; }

    public InstrumentToleranceViewModel? Instrument { get; }

    /// <summary>How the one MS1 spectrum of a direct infusion file is made, without or with ion mobility; not for imaging.</summary>
    public ViewModelBase? Ms1Selection { get; }

    /// <summary>The peak detection page, whose minimum peak height every kind of project has.</summary>
    public ISettingViewModel PeakDetection { get; }

    public DeconvolutionSettingViewModel? Deconvolution { get; }

    public DataCollectionSettingViewModel? DataCollection { get; }

    /// <summary>The library, the lipid classes, or the library and the retention index of GC-MS.</summary>
    public ViewModelBase Library { get; }

    public bool IsReadOnlyPeakDetection { get; }

    public bool IsReadOnlyIdentification { get; }

    public ReadOnlyReactivePropertySlim<bool> IsEnabled { get; }

    /// <summary>An error of one of the settings shown here. The page that a setting comes from counts it, too.</summary>
    public ReadOnlyReactivePropertySlim<bool> ObserveHasErrors { get; }

    IObservable<bool> ISettingViewModel.ObserveHasErrors => ObserveHasErrors;

    /// <summary>The pages that these errors come from.</summary>
    public ReadOnlyReactivePropertySlim<ISettingViewModel[]> PagesOfErrors { get; }

    // The pages that the settings come from report their changes.
    IObservable<Unit> ISettingViewModel.ObserveChanges { get; } = Observable.Never<Unit>();

    IObservable<bool> ISettingViewModel.ObserveChangeAfterDecision { get; } = Observable.Return(false);

    public ISettingViewModel? Next(ISettingViewModel selected) => null;

    private static string NameOf(MachineCategory category) => category switch
    {
        MachineCategory.LCMS => "LC-MS",
        MachineCategory.LCIMMS => "LC-MS with ion mobility",
        MachineCategory.GCMS => "GC-MS",
        MachineCategory.IFMS => "DI-MS (direct infusion)",
        MachineCategory.IMMS => "DI-MS (direct infusion) with ion mobility",
        MachineCategory.IDIMS => "Imaging",
        MachineCategory.IIMMS => "Imaging with ion mobility",
        _ => category.ToString(),
    };
}
