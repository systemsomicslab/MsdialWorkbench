using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility;
using CompMs.Common.Enum;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.DataObj;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace CompMs.App.Msdial.ViewModel.Setting
{
    public class AlignmentParameterSettingViewModel : ViewModelBase, ISettingViewModel
    {
        /// <param name="ladderNoiseHint">What to say of the two steps of the ladder noise cleanup, <see cref="LadderNoiseStepsHint"/>.</param>
        public AlignmentParameterSettingViewModel(AlignmentParameterSettingModel model, IObservable<bool> isEnabled, IObservable<string>? ladderNoiseHint = null) {
            Model = model;
            IsReadOnly = model.IsReadOnly;

            AlignmentResultFileName = Model.ToReactivePropertyAsSynchronized(m => m.AlignmentResultFileName, ignoreValidationErrorValue: true)
                .SetValidateAttribute(() => AlignmentResultFileName)
                .AddTo(Disposables);
            ReferenceFile = Model.ToReactivePropertyAsSynchronized(m => m.ReferenceFile, ignoreValidationErrorValue: true)
                .SetValidateAttribute(() => ReferenceFile)
                .AddTo(Disposables);
            EqualityParameterSettings = Model.EqualityParameterSettings
                .ToReadOnlyReactiveCollection(PeakEqualityParameterSettingViewModelFactory.Create)
                .AddTo(Disposables);
            PeakCountFilter = Model.ToReactivePropertyAsSynchronized(
                m => m.PeakCountFilter,
                m => (m * 100).ToString(),
                vm => float.Parse(vm) / 100,
                ignoreValidationErrorValue: true)
                .SetValidateAttribute(() => PeakCountFilter)
                .AddTo(Disposables);
            NPercentDetectedInOneGroup = Model.ToReactivePropertyAsSynchronized(
                m => m.NPercentDetectedInOneGroup,
                m => (m * 100).ToString(),
                vm => float.Parse(vm) / 100,
                ignoreValidationErrorValue: true)
                .SetValidateAttribute(() => NPercentDetectedInOneGroup)
                .AddTo(Disposables);
            IsRemoveFeatureBasedOnBlankPeakHeightFoldChange = Model.ToReactivePropertySlimAsSynchronized(m => m.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange).AddTo(Disposables);
            BlankFiltering = Model.ToReactivePropertySlimAsSynchronized(m => m.BlankFiltering).AddTo(Disposables);
            FoldChangeForBlankFiltering = Model.ToReactivePropertyAsSynchronized(
                m => m.FoldChangeForBlankFiltering,
                m => m.ToString(),
                vm => float.Parse(vm),
                ignoreValidationErrorValue: true)
                .SetValidateAttribute(() => FoldChangeForBlankFiltering)
                .AddTo(Disposables);
            IsKeepRefMatchedMetaboliteFeatures = Model.ToReactivePropertySlimAsSynchronized(m => m.IsKeepRefMatchedMetaboliteFeatures).AddTo(Disposables);
            IsKeepSuggestedMetaboliteFeatures = Model.ToReactivePropertySlimAsSynchronized(m => m.IsKeepSuggestedMetaboliteFeatures).AddTo(Disposables);
            IsKeepRemovableFeaturesAndAssignedTagForChecking = Model.ToReactivePropertySlimAsSynchronized(m => m.IsKeepRemovableFeaturesAndAssignedTagForChecking).AddTo(Disposables);
            IsForceInsertForGapFilling = Model.ToReactivePropertySlimAsSynchronized(m => m.IsForceInsertForGapFilling).AddTo(Disposables);
            UseRefMatchedPeaksOnly = model.ToReactivePropertySlimAsSynchronized(m => m.UseRefMatchedPeaksOnly).AddTo(Disposables);
            RemoveLadderNoise = Model.ToReactivePropertySlimAsSynchronized(m => m.RemoveLadderNoise).AddTo(Disposables);
            LadderNoiseHint = (ladderNoiseHint ?? Observable.Return(string.Empty)).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
            LadderNoiseMaxRise = Model.ToReactivePropertyAsSynchronized(
                m => m.LadderNoiseMaxRisePercent,
                m => m.ToString(CultureInfo.InvariantCulture),
                vm => double.Parse(vm, CultureInfo.InvariantCulture),
                ignoreValidationErrorValue: true)
                .SetValidateAttribute(() => LadderNoiseMaxRise)
                .AddTo(Disposables);
            LadderNoiseMaxFiles = ToCountProperty(m => m.LadderNoiseMaxFiles).SetValidateAttribute(() => LadderNoiseMaxFiles).AddTo(Disposables);
            LadderNoiseMinRows = ToCountProperty(m => m.LadderNoiseMinRows).SetValidateAttribute(() => LadderNoiseMinRows).AddTo(Disposables);
            var ladderNoiseLimits = new[] { LadderNoiseMaxRise, LadderNoiseMaxFiles, LadderNoiseMinRows, };
            ShouldRunAlignment = Model.ToReactivePropertySlimAsSynchronized(m => m.ShouldRunAlignment).AddTo(Disposables);

            IsEnabled = isEnabled.ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            AutomaticRtCorrection = new AutomaticRtCorrectionSettingViewModel(model.AutomaticRtCorrection).AddTo(Disposables);
            IsReferenceFileChosenHere = AutomaticRtCorrection.Execute.Select(execute => !(execute && AutomaticRtCorrection.IsAvailable))
                .ToReadOnlyReactivePropertySlim()
                .AddTo(Disposables);
            ReferenceFileOfCorrection = AutomaticRtCorrection.Reference
                .CombineLatest(model.ObserveProperty(m => m.LastCorrectionReferenceFile), (reference, last) =>
                    reference.FileId >= 0 ? $"{reference.Label} (named in the automatic RT correction below)"
                    : last is null ? "Set by the automatic RT correction"
                    : $"Set by the automatic RT correction (last time: {last.AnalysisFileName})")
                .ToReadOnlyReactivePropertySlim(string.Empty)
                .AddTo(Disposables);

            ObserveHasErrors = new[]
            {
                AlignmentResultFileName.ObserveHasErrors,
                ReferenceFile.ObserveHasErrors,
                EqualityParameterSettings.Select(vm => vm?.ObserveHasErrors ?? Observable.Return(false)).CombineLatestValuesAreAnyTrue(),
                PeakCountFilter.ObserveHasErrors,
                NPercentDetectedInOneGroup.ObserveHasErrors,
                FoldChangeForBlankFiltering.ObserveHasErrors,
                AutomaticRtCorrection.ObserveHasErrors,
                // A number that cannot be edited because the cleanup is off does not stop the run.
                ladderNoiseLimits.Select(limit => limit.ObserveHasErrors).CombineLatestValuesAreAnyTrue().CombineLatest(RemoveLadderNoise, (error, on) => error && on),
            }.CombineLatestValuesAreAnyTrue()
            .ToReadOnlyReactivePropertySlim()
            .AddTo(Disposables);

            ObserveChanges = new[]
            {
                AlignmentResultFileName.ToUnit(),
                ReferenceFile.ToUnit(),
                EqualityParameterSettings.Select(vm => vm?.ObserveChanges ?? Observable.Never<Unit>()).Merge(),
                PeakCountFilter.ToUnit(),
                NPercentDetectedInOneGroup.ToUnit(),
                IsRemoveFeatureBasedOnBlankPeakHeightFoldChange.ToUnit(),
                BlankFiltering.ToUnit(),
                FoldChangeForBlankFiltering.ToUnit(),
                IsKeepRefMatchedMetaboliteFeatures.ToUnit(),
                IsKeepSuggestedMetaboliteFeatures.ToUnit(),
                IsKeepRemovableFeaturesAndAssignedTagForChecking.ToUnit(),
                IsForceInsertForGapFilling.ToUnit(),
                UseRefMatchedPeaksOnly.ToUnit(),
                RemoveLadderNoise.ToUnit(),
                ladderNoiseLimits.Select(limit => limit.ToUnit()).Merge(),
                AutomaticRtCorrection.ObserveChanges,
            }.Merge();

            decide = new Subject<Unit>().AddTo(Disposables);
            var changes = ObserveChanges.TakeFirstAfterEach(decide);
            ObserveChangeAfterDecision = new[]
            {
                changes.ToConstant(true),
                decide.ToConstant(false),
            }.Merge()
            .ToReadOnlyReactivePropertySlim()
            .AddTo(Disposables);
        }

        public AlignmentParameterSettingModel Model { get; }

        public bool IsReadOnly { get; }

        [Required(ErrorMessage = "Result file name required.")]
        public ReactiveProperty<string> AlignmentResultFileName { get; }

        public ReadOnlyCollection<AnalysisFileBean> AnalysisFiles => Model.AnalysisFiles;

        [Required(ErrorMessage = "Reference file is required.")]
        public ReactiveProperty<AnalysisFileBean> ReferenceFile { get; }

        /// <summary>False while the automatic RT correction, which brings its own reference file, is on.</summary>
        public ReadOnlyReactivePropertySlim<bool> IsReferenceFileChosenHere { get; }

        /// <summary>What stands in the place of the reference file's list while the automatic RT correction is on.</summary>
        public ReadOnlyReactivePropertySlim<string> ReferenceFileOfCorrection { get; }

        public ReadOnlyReactiveCollection<PeakEqualityParameterSettingViewModel?> EqualityParameterSettings { get; }

        [Required(ErrorMessage = "Peak count filter required.")]
        [RegularExpression(@"\d*\.?\d+", ErrorMessage = "Invalid format.")]
        [Range(0, 100, ErrorMessage = "Filter value should be positive value.")]
        public ReactiveProperty<string> PeakCountFilter { get; }

        [Required(ErrorMessage = "N% detected threshold required.")]
        [RegularExpression(@"\d*\.?\d+", ErrorMessage = "Invalid format.")]
        [Range(0, 100, ErrorMessage = "Threshold should be positive value.")]
        public ReactiveProperty<string> NPercentDetectedInOneGroup { get; }

        public ReactivePropertySlim<bool> IsRemoveFeatureBasedOnBlankPeakHeightFoldChange { get; }

        public ReactivePropertySlim<BlankFiltering> BlankFiltering { get; }

        [Required(ErrorMessage = "Fold change value for blank filtering required.")]
        [RegularExpression(@"\d*\.?\d+", ErrorMessage = "Invalid format.")]
        [Range(0, float.MaxValue, ErrorMessage = "Fold change value should be positive value.")]
        public ReactiveProperty<string> FoldChangeForBlankFiltering { get; }

        public ReactivePropertySlim<bool> IsKeepRefMatchedMetaboliteFeatures { get; }

        public ReactivePropertySlim<bool> IsKeepSuggestedMetaboliteFeatures { get; }

        public ReactivePropertySlim<bool> IsKeepRemovableFeaturesAndAssignedTagForChecking { get; }

        public ReactivePropertySlim<bool> IsForceInsertForGapFilling { get; }

        public ReactivePropertySlim<bool> UseRefMatchedPeaksOnly { get; }

        public bool SupportsLadderNoiseCleanup => Model.SupportsLadderNoiseCleanup;

        public ReactivePropertySlim<bool> RemoveLadderNoise { get; }

        public ReadOnlyReactivePropertySlim<string> LadderNoiseHint { get; }

        [Required(ErrorMessage = "Maximum rise required.")]
        [RegularExpression(@"\d*\.?\d+", ErrorMessage = "Invalid format.")]
        [Range(LadderNoiseRowCleanupOptions.MaxRisePercentLowerBound, LadderNoiseRowCleanupOptions.MaxRisePercentUpperBound, ErrorMessage = "Maximum rise should be between 5 and 80 %.")]
        public ReactiveProperty<string> LadderNoiseMaxRise { get; }

        // The bounds are doubles: a RangeAttribute of integers throws on a number that does not fit one.
        [Required(ErrorMessage = "Maximum number of files required.")]
        [RegularExpression(@"\d+", ErrorMessage = "Invalid format.")]
        [Range((double)LadderNoiseRowCleanupOptions.MaxFilesLowerBound, LadderNoiseRowCleanupOptions.MaxFilesUpperBound, ErrorMessage = "Maximum number of files should be between 1 and 100.")]
        public ReactiveProperty<string> LadderNoiseMaxFiles { get; }

        [Required(ErrorMessage = "Minimum number of rows required.")]
        [RegularExpression(@"\d+", ErrorMessage = "Invalid format.")]
        [Range((double)LadderNoiseRowCleanupOptions.MinRowsLowerBound, LadderNoiseRowCleanupOptions.MinRowsUpperBound, ErrorMessage = "Minimum number of rows should be between 3 and 1000.")]
        public ReactiveProperty<string> LadderNoiseMinRows { get; }

        private ReactiveProperty<string> ToCountProperty(Expression<Func<AlignmentParameterSettingModel, int>> count) =>
            Model.ToReactivePropertyAsSynchronized(
                count,
                m => m.ToString(CultureInfo.InvariantCulture),
                vm => int.Parse(vm, CultureInfo.InvariantCulture),
                ignoreValidationErrorValue: true);

        public ReactivePropertySlim<bool> ShouldRunAlignment { get; }

        public AutomaticRtCorrectionSettingViewModel AutomaticRtCorrection { get; }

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
}
