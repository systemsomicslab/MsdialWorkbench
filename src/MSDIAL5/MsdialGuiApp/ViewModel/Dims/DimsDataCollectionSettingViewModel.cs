using CompMs.App.Msdial.Model.Dims;
using CompMs.App.Msdial.Utility;
using CompMs.App.Msdial.ViewModel.DataObj;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Dims
{
    public sealed class DimsDataCollectionSettingViewModel : ViewModelBase
    {
        public DimsDataCollectionSettingViewModel(DimsDataCollectionSettingModel model) {
            Model = model ?? throw new ArgumentNullException(nameof(model));

            UseMs1WithHighestTic = Model
                .ToReactivePropertySlimAsSynchronized(m => m.UseMs1WithHighestTic)
                .AddTo(Disposables);
            UseMs1WithHighestBpi = Model
                .ToReactivePropertySlimAsSynchronized(m => m.UseMs1WithHighestBpi)
                .AddTo(Disposables);
            UseAverageMs1 = Model
                .ToReactivePropertySlimAsSynchronized(m => m.UseAverageMs1)
                .AddTo(Disposables);
            UseAccumulateMs1 = Model
                .ToReactivePropertySlimAsSynchronized(m => m.UseAccumulateMs1)
                .AddTo(Disposables);
            TimeBegin = Model.ToNumberBox(m => m.TimeBegin).AddTo(Disposables);
            TimeEnd = Model.ToNumberBox(m => m.TimeEnd).AddTo(Disposables);
            MassTolerance = Model.ToNumberBox(m => m.MassTolerance, width => width == 0 ? "With a width of 0 all ions become one." : null).AddTo(Disposables);
            IsMassToleranceUsed = UseAverageMs1.CombineLatest(UseAccumulateMs1, (isAverage, isSum) => isAverage || isSum).ToReadOnlyReactivePropertySlim().AddTo(Disposables);

            ObserveHasErrors = new[]
            {
                TimeBegin.ObserveHasErrors,
                TimeEnd.ObserveHasErrors,
                MassTolerance.ObserveHasErrors.CombineLatest(IsMassToleranceUsed, (hasError, isUsed) => hasError && isUsed),
            }.CombineLatestValuesAreAnyTrue().ToReadOnlyReactivePropertySlim().AddTo(Disposables);

            PeakPickParameter = new PeakPickBaseParameterViewModel(model.PeakPickParameter);
            ProcessParameter = new ProcessBaseParameterViewModel(model.ProcessParameter);
        }

        public void Commit() {
            ProcessParameter.Commit();
        }

        public DimsDataCollectionSettingModel Model { get; }

        public ReactivePropertySlim<bool> UseMs1WithHighestTic { get; }
        public ReactivePropertySlim<bool> UseMs1WithHighestBpi { get; }
        public ReactivePropertySlim<bool> UseAverageMs1 { get; }
        public ReactivePropertySlim<bool> UseAccumulateMs1 { get; }
        public ReactiveProperty<string> TimeBegin { get; }
        public ReactiveProperty<string> TimeEnd { get; }
        public ReactiveProperty<string> MassTolerance { get; }
        /// <summary>The average and the sum put the ions of all scans together, as wide as this. The other methods take one scan.</summary>
        public ReadOnlyReactivePropertySlim<bool> IsMassToleranceUsed { get; }
        /// <summary>A box is wrong. A width that is not used does not count, as its box is grey.</summary>
        public ReadOnlyReactivePropertySlim<bool> ObserveHasErrors { get; }
        public PeakPickBaseParameterViewModel PeakPickParameter { get; }
        public ProcessBaseParameterViewModel ProcessParameter { get; }
    }
}
