using CompMs.App.Msdial.Utility;
using CompMs.App.Msdial.ViewModel.DataObj;
using CompMs.Common.DataObj.Result;
using CompMs.CommonMVVM;
using Reactive.Bindings.Extensions;
using System;
using System.Linq;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>
/// The tolerances of the only annotation method as a few rows. They are the boxes of that method on the same page, shown
/// a second time.
/// </summary>
internal sealed class BasicSearchViewModel : ViewModelBase
{
    public BasicSearchViewModel(IAnnotatorSettingViewModel method, bool hasRetentionTime) {
        Parameter = method.ParameterViewModel;
        HasMs2 = method.Model.AnnotationSource != SourceType.TextDB;
        HasRetentionTime = hasRetentionTime;
        ObserveHasErrors = new[]
        {
            Parameter.Ms1Tolerance.ObserveHasErrors,
            HasMs2 ? Parameter.Ms2Tolerance.ObserveHasErrors : Observable.Return(false),
            HasRetentionTime ? Parameter.RtTolerance.ObserveHasErrors : Observable.Return(false),
        }.CombineLatestValuesAreAnyTrue();
    }

    public MsRefSearchParameterBaseViewModel Parameter { get; }

    /// <summary>A text library has masses and no spectra, so its method has no MS2 tolerance.</summary>
    public bool HasMs2 { get; }

    public bool HasRetentionTime { get; }

    /// <summary>One of the boxes shown here is wrong.</summary>
    public IObservable<bool> ObserveHasErrors { get; }
}
