using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility;
using CompMs.Common.Enum;
using CompMs.Common.Algorithm.PeakPick;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace CompMs.App.Msdial.ViewModel.Setting
{
    public class PeakDetectionSettingViewModel : ViewModelBase, ISettingViewModel
    {
        /// <param name="ladderNoiseHint">What to say of the two steps of the ladder noise cleanup, <see cref="LadderNoiseStepsHint"/>.</param>
        public PeakDetectionSettingViewModel(PeakDetectionSettingModel model, IObservable<bool> isEnabled, IObservable<string>? ladderNoiseHint = null) {
            Model = model;
            IsReadOnly = model.IsReadOnly;
            SupportsPeakCleanup = model.SupportsPeakCleanup;

            MinimumAmplitude = Model.PeakPickSettingModel.ToReactivePropertyAsSynchronized(
                m => m.MinimumAmplitude,
                m => m.ToString(CultureInfo.InvariantCulture),
                vm => double.Parse(vm, CultureInfo.InvariantCulture),
                ignoreValidationErrorValue: true
            ).SetValidateAttribute(() => MinimumAmplitude).AddTo(Disposables);

            MassSliceWidth = Model.PeakPickSettingModel.ToReactivePropertyAsSynchronized(
                m => m.MassSliceWidth,
                m => m.ToString(CultureInfo.InvariantCulture),
                vm => float.Parse(vm, CultureInfo.InvariantCulture),
                ignoreValidationErrorValue: true
            ).SetValidateAttribute(() => MassSliceWidth).AddTo(Disposables);

            SmoothingMethod = Model.PeakPickSettingModel
                .ToReactivePropertySlimAsSynchronized(m => m.SmoothingMethod).AddTo(Disposables);
            RemoveTailingPeakArtifacts = Model.PeakPickSettingModel
                .ToReactivePropertySlimAsSynchronized(m => m.RemoveTailingPeakArtifacts).AddTo(Disposables);
            TailingPeakMaxHeight = ToLimitProperty(m => m.TailingPeakMaxHeightPercent).SetValidateAttribute(() => TailingPeakMaxHeight).AddTo(Disposables);
            TailingPeakMaxProminence = ToLimitProperty(m => m.TailingPeakMaxProminencePercent).SetValidateAttribute(() => TailingPeakMaxProminence).AddTo(Disposables);
            TailingPeakMaxWidth = ToLimitProperty(m => m.TailingPeakMaxWidthPercent).SetValidateAttribute(() => TailingPeakMaxWidth).AddTo(Disposables);
            TailingPeakMaxDistance = ToLimitProperty(m => m.TailingPeakMaxDistance).SetValidateAttribute(() => TailingPeakMaxDistance).AddTo(Disposables);
            TailingPeakMinDecline = ToLimitProperty(m => m.TailingPeakMinDeclinePercent).SetValidateAttribute(() => TailingPeakMinDecline).AddTo(Disposables);
            TailingPeakMinRawSupport = ToLimitProperty(m => m.TailingPeakMinRawSupport).SetValidateAttribute(() => TailingPeakMinRawSupport).AddTo(Disposables);
            var tailingPeakLimits = new[]
            {
                TailingPeakMaxHeight, TailingPeakMaxProminence, TailingPeakMaxWidth,
                TailingPeakMaxDistance, TailingPeakMinDecline, TailingPeakMinRawSupport,
            };
            // Choosing a preset fills in its numbers; changing a number shows the preset it still is, or Custom.
            TailingPeakCleanupPreset = new ReactivePropertySlim<TailingPeakCleanupPresetItem>(FindTailingPeakCleanupPreset()).AddTo(Disposables);
            var isApplyingPreset = false;
            TailingPeakCleanupPreset.Skip(1).Subscribe(preset => {
                if (isApplyingPreset || preset?.Strength is not { } strength) {
                    return;
                }
                isApplyingPreset = true;
                Model.PeakPickSettingModel.ApplyTailingPeakCleanupPreset(strength);
                isApplyingPreset = false;
            }).AddTo(Disposables);
            tailingPeakLimits.Select(limit => limit.ToUnit()).Merge().Where(_ => !isApplyingPreset).Subscribe(_ => {
                isApplyingPreset = true;
                TailingPeakCleanupPreset.Value = FindTailingPeakCleanupPreset();
                if (TailingPeakCleanupPreset.Value.Strength is { } strength) {
                    Model.PeakPickSettingModel.TailingPeakCleanupStrength = strength;
                }
                isApplyingPreset = false;
            }).AddTo(Disposables);

            RemoveLadderNoise = Model.PeakPickSettingModel
                .ToReactivePropertySlimAsSynchronized(m => m.RemoveLadderNoise).AddTo(Disposables);
            LadderNoiseHint = (ladderNoiseHint ?? Observable.Return(string.Empty)).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
            LadderNoiseMinRippleRatio = ToLimitProperty(m => m.LadderNoiseMinRippleRatio).SetValidateAttribute(() => LadderNoiseMinRippleRatio).AddTo(Disposables);
            LadderNoiseMaxProminence = ToLimitProperty(m => m.LadderNoiseMaxProminencePercent).SetValidateAttribute(() => LadderNoiseMaxProminence).AddTo(Disposables);
            LadderNoiseRippleWindow = ToCountProperty(m => m.LadderNoiseRippleWindow).SetValidateAttribute(() => LadderNoiseRippleWindow).AddTo(Disposables);
            LadderNoiseMinRipples = ToCountProperty(m => m.LadderNoiseMinRipples).SetValidateAttribute(() => LadderNoiseMinRipples).AddTo(Disposables);
            RemoveRegularLadders = Model.PeakPickSettingModel
                .ToReactivePropertySlimAsSynchronized(m => m.RemoveRegularLadders, m => m ?? true, vm => vm).AddTo(Disposables);
            RegularLadderMinPeaks = ToCountProperty(m => m.RegularLadderMinPeaks).SetValidateAttribute(() => RegularLadderMinPeaks).AddTo(Disposables);
            RegularLadderMaxSpacingVariation = ToLimitProperty(m => m.RegularLadderMaxSpacingVariationPercent).SetValidateAttribute(() => RegularLadderMaxSpacingVariation).AddTo(Disposables);
            var ladderNoiseLimits = new[] { LadderNoiseMinRippleRatio, LadderNoiseMaxProminence, LadderNoiseRippleWindow, LadderNoiseMinRipples, };
            var regularLadderLimits = new[] { RegularLadderMinPeaks, RegularLadderMaxSpacingVariation, };
            var removesRegularLadders = RemoveLadderNoise.CombineLatest(RemoveRegularLadders, (on, regular) => on && regular);

            SmoothingLevel = Model.PeakPickSettingModel.ToReactivePropertyAsSynchronized(
                m => m.SmoothingLevel,
                m => m.ToString(CultureInfo.InvariantCulture),
                vm => int.Parse(vm, CultureInfo.InvariantCulture),
                ignoreValidationErrorValue: true
            ).SetValidateAttribute(() => SmoothingLevel).AddTo(Disposables);

            MinimumDatapoints = Model.PeakPickSettingModel.ToReactivePropertyAsSynchronized(
                m => m.MinimumDatapoints,
                m => m.ToString(CultureInfo.InvariantCulture),
                vm => double.Parse(vm, CultureInfo.InvariantCulture),
                ignoreValidationErrorValue: true
            ).SetValidateAttribute(() => MinimumDatapoints).AddTo(Disposables);

            ExcludedMassList = Model.PeakPickSettingModel.ExcludedMzQueries
                .ToReadOnlyReactiveCollection(m => new MzSearchQueryViewModel(m)).AddTo(Disposables);

            AddCommand = new[]
            {
                this.ObserveProperty(vm => vm.NewMass).ToUnit(),
                this.ObserveProperty(vm => vm.NewTolerance).ToUnit(),
            }.Merge()
            .Select(_ => CanAddQuery())
            .ToReactiveCommand()
            .WithSubscribe(() => Model.PeakPickSettingModel.AddQuery(NewMass, NewTolerance))
            .AddTo(Disposables);

            RemoveCommand = this.ObserveProperty(vm => vm.SelectedQuery)
                .Select(q => q is not null)
                .ToReactiveCommand()
                .WithSubscribe(() => Model.PeakPickSettingModel.RemoveQuery(SelectedQuery!.Model))
                .AddTo(Disposables);

            IsEnabled = isEnabled.ToReadOnlyReactivePropertySlim().AddTo(Disposables);

            // A number that cannot be edited because the cleanup is off does not stop the run.
            ObserveHasErrors = tailingPeakLimits.Select(limit => ErrorsWhile(RemoveTailingPeakArtifacts, limit))
                .Concat(ladderNoiseLimits.Select(limit => ErrorsWhile(RemoveLadderNoise, limit)))
                .Concat(regularLadderLimits.Select(limit => ErrorsWhile(removesRegularLadders, limit))).Concat(new[]
            {
                MinimumAmplitude.ObserveHasErrors,
                MassSliceWidth.ObserveHasErrors,
                SmoothingLevel.ObserveHasErrors,
                MinimumDatapoints.ObserveHasErrors,
                // CombineLatest waits for every source, and the list says nothing until it changes.
                new[]
                {
                    ExcludedMassList.ObserveElementPropertyChanged().ToUnit(),
                    ExcludedMassList.CollectionChangedAsObservable().ToUnit(),
                }.Merge()
                .StartWith(Unit.Default)
                .Select(_ => ExcludedMassList.Any(vm => vm.HasValidationErrors)),
            }).CombineLatestValuesAreAllFalse()
            .Inverse()
            .Select(hasErrors => hasErrors && !IsReadOnly)
            .ToReadOnlyReactivePropertySlim()
            .AddTo(Disposables);

            ObserveChanges = tailingPeakLimits.Concat(ladderNoiseLimits).Concat(regularLadderLimits).Select(limit => limit.ToUnit()).Concat(new[]
            {
                MinimumAmplitude.ToUnit(),
                MassSliceWidth.ToUnit(),
                SmoothingMethod.ToUnit(),
                SmoothingLevel.ToUnit(),
                MinimumDatapoints.ToUnit(),
                RemoveTailingPeakArtifacts.ToUnit(),
                RemoveLadderNoise.ToUnit(),
                RemoveRegularLadders.ToUnit(),
                ExcludedMassList.ObserveElementPropertyChanged().ToUnit(),
            }).Merge();

            decide = new Subject<Unit>().AddTo(Disposables);
            ObserveChangeAfterDecision = Observable.Merge(new[]
            {
                ObserveChanges.TakeFirstAfterEach(decide).ToConstant(true),
                decide.ToConstant(false)
            })
            .ToReadOnlyReactivePropertySlim()
            .AddTo(Disposables);
        }

        public PeakDetectionSettingModel Model { get; }

        public bool IsReadOnly { get; }

        public bool SupportsPeakCleanup { get; }

        // A peak height and a peak width are whole numbers (Hiroshi Tsugawa, 2026-10-21), as the console reads them.
        // The ranges compare doubles: an int range throws OverflowException for a number past int.MaxValue.
        [Required(ErrorMessage = "Minimum amplitude is required.")]
        [RegularExpression(@"\d+", ErrorMessage = "Amplitude should be zero or a positive whole number.")]
        [Range(0d, int.MaxValue, ErrorMessage = "Amplitude should be between 0 and 2147483647.")]
        public ReactiveProperty<string> MinimumAmplitude { get; }

        [Required(ErrorMessage = "Mass slice width is required.")]
        [RegularExpression(@"\d*\.?\d+", ErrorMessage = "Invalid character entered.")]
        [Range(0.0001, int.MaxValue, ErrorMessage = "Width should be positive value.")]
        public ReactiveProperty<string> MassSliceWidth { get; }

        public ReactivePropertySlim<SmoothingMethod> SmoothingMethod { get; }

        [Required(ErrorMessage = "Smoothing level is required.")]
        [RegularExpression(@"\d+", ErrorMessage = "Invalid character entered.")]
        [Range(0d, int.MaxValue, ErrorMessage = "Smoothing level should be between 0 and 2147483647.")]
        public ReactiveProperty<string> SmoothingLevel { get; }

        [Required(ErrorMessage = "Minimum datapoint is required.")]
        [RegularExpression(@"\d+", ErrorMessage = "Data points should be a positive whole number.")]
        [Range(1d, int.MaxValue, ErrorMessage = "Data points should be between 1 and 2147483647.")]
        public ReactiveProperty<string> MinimumDatapoints { get; }

        public ReactivePropertySlim<bool> RemoveTailingPeakArtifacts { get; }

        public IReadOnlyList<TailingPeakCleanupPresetItem> TailingPeakCleanupPresets { get; } = new[]
        {
            new TailingPeakCleanupPresetItem("Conservative", TailingPeakCleanupStrength.Conservative),
            new TailingPeakCleanupPresetItem("Balanced", TailingPeakCleanupStrength.Balanced),
            new TailingPeakCleanupPresetItem("Strong", TailingPeakCleanupStrength.Strong),
            new TailingPeakCleanupPresetItem("Custom", null),
        };

        public ReactivePropertySlim<TailingPeakCleanupPresetItem> TailingPeakCleanupPreset { get; }

        [Required(ErrorMessage = "Maximum height is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(0d, TailingPeakCleanupOptions.PercentUpperBound, ErrorMessage = "Maximum height should be between 0 and 100 %.")]
        public ReactiveProperty<string> TailingPeakMaxHeight { get; }

        [Required(ErrorMessage = "Maximum prominence is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(0d, TailingPeakCleanupOptions.PercentUpperBound, ErrorMessage = "Maximum prominence should be between 0 and 100 %.")]
        public ReactiveProperty<string> TailingPeakMaxProminence { get; }

        [Required(ErrorMessage = "Maximum width is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(0d, TailingPeakCleanupOptions.WidthPercentUpperBound, ErrorMessage = "Maximum width should be between 0 and 1000 %.")]
        public ReactiveProperty<string> TailingPeakMaxWidth { get; }

        [Required(ErrorMessage = "Maximum distance is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(0d, TailingPeakCleanupOptions.DistanceUpperBound, ErrorMessage = "Maximum distance should be between 0 and 100 peak widths.")]
        public ReactiveProperty<string> TailingPeakMaxDistance { get; }

        [Required(ErrorMessage = "Minimum decline is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(0d, TailingPeakCleanupOptions.PercentUpperBound, ErrorMessage = "Minimum decline should be between 0 and 100 %.")]
        public ReactiveProperty<string> TailingPeakMinDecline { get; }

        [Required(ErrorMessage = "Raw signal support is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(0d, TailingPeakCleanupOptions.RawSupportUpperBound, ErrorMessage = "Raw signal support should be between 0 and 1000 times the noise.")]
        public ReactiveProperty<string> TailingPeakMinRawSupport { get; }

        public ReactivePropertySlim<bool> RemoveLadderNoise { get; }

        public ReadOnlyReactivePropertySlim<string> LadderNoiseHint { get; }

        [Required(ErrorMessage = "Minimum ratio to the ripples is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(LadderNoiseCleanupOptions.MinRippleRatioLowerBound, LadderNoiseCleanupOptions.MinRippleRatioUpperBound, ErrorMessage = "Minimum ratio to the ripples should be between 1 and 10.")]
        public ReactiveProperty<string> LadderNoiseMinRippleRatio { get; }

        [Required(ErrorMessage = "Maximum prominence is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(LadderNoiseCleanupOptions.MaxProminencePercentLowerBound, LadderNoiseCleanupOptions.MaxProminencePercentUpperBound, ErrorMessage = "Maximum prominence should be between 5 and 80 %.")]
        public ReactiveProperty<string> LadderNoiseMaxProminence { get; }

        // The ranges compare doubles: an int range throws OverflowException for a number past int.MaxValue.
        [Required(ErrorMessage = "Ripple window is required.")]
        [RegularExpression(@"\d+", ErrorMessage = "Ripple window should be a whole number.")]
        [Range((double)LadderNoiseCleanupOptions.RippleWindowLowerBound, LadderNoiseCleanupOptions.RippleWindowUpperBound, ErrorMessage = "Ripple window should be between 30 and 1000 scans.")]
        public ReactiveProperty<string> LadderNoiseRippleWindow { get; }

        [Required(ErrorMessage = "Minimum number of ripples is required.")]
        [RegularExpression(@"\d+", ErrorMessage = "Minimum number of ripples should be a whole number.")]
        [Range((double)LadderNoiseCleanupOptions.MinRipplesLowerBound, LadderNoiseCleanupOptions.MinRipplesUpperBound, ErrorMessage = "Minimum number of ripples should be between 3 and 20.")]
        public ReactiveProperty<string> LadderNoiseMinRipples { get; }

        public ReactivePropertySlim<bool> RemoveRegularLadders { get; }

        [Required(ErrorMessage = "Minimum number of regular peaks is required.")]
        [RegularExpression(@"\d+", ErrorMessage = "Minimum number of regular peaks should be a whole number.")]
        [Range((double)LadderNoiseCleanupOptions.MinRegularPeaksLowerBound, LadderNoiseCleanupOptions.MinRegularPeaksUpperBound, ErrorMessage = "Minimum number of regular peaks should be between 6 and 50.")]
        public ReactiveProperty<string> RegularLadderMinPeaks { get; }

        [Required(ErrorMessage = "Maximum spacing variation is required.")]
        [RegularExpression(NumberPattern, ErrorMessage = "Invalid character entered.")]
        [Range(LadderNoiseCleanupOptions.MaxSpacingVariationPercentLowerBound, LadderNoiseCleanupOptions.MaxSpacingVariationPercentUpperBound, ErrorMessage = "Maximum spacing variation should be between 1 and 30 %.")]
        public ReactiveProperty<string> RegularLadderMaxSpacingVariation { get; }

        private const string NumberPattern = @"\d*\.?\d+";

        private static IObservable<bool> ErrorsWhile(IObservable<bool> isOn, ReactiveProperty<string> limit) =>
            limit.ObserveHasErrors.CombineLatest(isOn, (error, on) => error && on);

        private ReactiveProperty<string> ToCountProperty(Expression<Func<PeakPickBaseParameterModel, int?>> limit) =>
            Model.PeakPickSettingModel.ToReactivePropertyAsSynchronized(
                limit,
                m => m?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                vm => int.Parse(vm, CultureInfo.InvariantCulture),
                ignoreValidationErrorValue: true);

        private ReactiveProperty<string> ToLimitProperty(Expression<Func<PeakPickBaseParameterModel, double?>> limit) =>
            Model.PeakPickSettingModel.ToReactivePropertyAsSynchronized(
                limit,
                m => m?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                vm => double.Parse(vm, CultureInfo.InvariantCulture),
                ignoreValidationErrorValue: true);

        private TailingPeakCleanupPresetItem FindTailingPeakCleanupPreset() {
            var preset = Model.PeakPickSettingModel.FindTailingPeakCleanupPreset();
            return TailingPeakCleanupPresets.First(item => item.Strength == preset);
        }

        public ReadOnlyReactiveCollection<MzSearchQueryViewModel> ExcludedMassList { get; }

        public MzSearchQueryViewModel? SelectedQuery {
            get => selectedQuery;
            set => SetProperty(ref selectedQuery, value);
        }
        private MzSearchQueryViewModel? selectedQuery;

        [Range(0d, double.MaxValue, ErrorMessage = "Mass should be zero or positive value.")]
        public double NewMass {
            get => newMass;
            set => SetProperty(ref newMass, value);
        }
        private double newMass;

        [Range(0.0001d, double.MaxValue, ErrorMessage = "Tolerance should be positive value.")]
        public double NewTolerance {
            get => newTolerance;
            set => SetProperty(ref newTolerance, value);
        }
        private double newTolerance;

        // The values are checked rather than their recorded errors: a value nobody has typed has none,
        // and the tolerance starts at 0, which would add an entry that removes nothing.
        private bool CanAddQuery() {
            return IsValidValue(nameof(NewMass), NewMass) && IsValidValue(nameof(NewTolerance), NewTolerance);
        }

        private bool IsValidValue(string propertyName, double value) {
            return Validator.TryValidateProperty(value, new ValidationContext(this) { MemberName = propertyName }, null);
        }

        public ReactiveCommand AddCommand { get; }

        public ReactiveCommand RemoveCommand { get; }

        public ReadOnlyReactivePropertySlim<bool> IsEnabled { get; }

        public ReadOnlyReactivePropertySlim<bool> ObserveHasErrors { get; }
        IObservable<bool> ISettingViewModel.ObserveHasErrors => ObserveHasErrors;

        public IObservable<Unit> ObserveChanges { get; }

        private readonly Subject<Unit> decide;
        public ReadOnlyReactivePropertySlim<bool> ObserveChangeAfterDecision { get; }
        IObservable<bool> ISettingViewModel.ObserveChangeAfterDecision => ObserveChangeAfterDecision;

        public ISettingViewModel? Next(ISettingViewModel selected) {
            decide.OnNext(Unit.Default);
            return null;
        }
    }

    /// <summary>A choice of the tail cleanup's preset list; no strength means that the numbers were changed.</summary>
    public sealed class TailingPeakCleanupPresetItem
    {
        public TailingPeakCleanupPresetItem(string label, TailingPeakCleanupStrength? strength) {
            Label = label;
            Strength = strength;
        }

        public string Label { get; }
        public TailingPeakCleanupStrength? Strength { get; }

        public override string ToString() => Label;
    }
}
