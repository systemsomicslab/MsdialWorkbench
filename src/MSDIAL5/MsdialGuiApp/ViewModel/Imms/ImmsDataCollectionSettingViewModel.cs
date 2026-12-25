using CompMs.App.Msdial.Model.Imms;
using CompMs.App.Msdial.Utility;
using CompMs.App.Msdial.ViewModel.DataObj;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Imms
{
    public sealed class ImmsDataCollectionSettingViewModel : ViewModelBase
    {
        public ImmsDataCollectionSettingViewModel(ImmsDataCollectionSettingModel model) {
            Model = model ?? throw new ArgumentNullException(nameof(model));

            UseAverageMs1 = Model
                .ToReactivePropertySlimAsSynchronized(m => m.UseAverageMs1)
                .AddTo(Disposables);
            UseMs1WithHighestTic = Model
                .ToReactivePropertySlimAsSynchronized(m => m.UseMs1WithHighestTic)
                .AddTo(Disposables);
            TimeBegin = Model.ToNumberBox(m => m.TimeBegin).AddTo(Disposables);
            TimeEnd = Model.ToNumberBox(m => m.TimeEnd).AddTo(Disposables);
            MassTolerance = Model.ToNumberBox(m => m.MassTolerance, width => width == 0 ? "With a width of 0 all ions become one." : null).AddTo(Disposables);
            DriftTolerance = Model.ToNumberBox(m => m.DriftTolerance, width => width == 0 ? "With a width of 0 all drift times become one." : null).AddTo(Disposables);

            ObserveHasErrors = new[]
            {
                TimeBegin.ObserveHasErrors,
                TimeEnd.ObserveHasErrors,
                MassTolerance.ObserveHasErrors.CombineLatest(DriftTolerance.ObserveHasErrors, UseAverageMs1, (hasMassError, hasDriftError, isUsed) => (hasMassError || hasDriftError) && isUsed),
            }.CombineLatestValuesAreAnyTrue().ToReadOnlyReactivePropertySlim().AddTo(Disposables);

            Parameter = new MsdialImmsParameterViewModel(model.Parameter);
            PeakPickParameter = new PeakPickBaseParameterViewModel(Model.PeakPickParameter);
            ProcessParameter = new ProcessBaseParameterViewModel(Model.ProcessParameter);
        }

        public ImmsDataCollectionSettingModel Model { get; }
        public ReactivePropertySlim<bool> UseAverageMs1 { get; }
        public ReactivePropertySlim<bool> UseMs1WithHighestTic { get; }
        public ReactiveProperty<string> TimeBegin { get; }
        public ReactiveProperty<string> TimeEnd { get; }
        public ReactiveProperty<string> MassTolerance { get; }
        public ReactiveProperty<string> DriftTolerance { get; }
        /// <summary>A box is wrong. The widths count only with the average, as their boxes are grey without it.</summary>
        public ReadOnlyReactivePropertySlim<bool> ObserveHasErrors { get; }
        public MsdialImmsParameterViewModel Parameter { get; }
        public PeakPickBaseParameterViewModel PeakPickParameter { get; }
        public ProcessBaseParameterViewModel ProcessParameter { get; }

        public void Commit() {
            ProcessParameter.Commit();
        }
    }
}
