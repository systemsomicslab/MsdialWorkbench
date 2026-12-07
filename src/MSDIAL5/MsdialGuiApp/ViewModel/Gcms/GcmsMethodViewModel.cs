using CompMs.App.Msdial.Model.Gcms;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.ViewModel.Chart;
using CompMs.App.Msdial.ViewModel.Core;
using CompMs.App.Msdial.ViewModel.DataObj;
using CompMs.App.Msdial.ViewModel.Export;
using CompMs.App.Msdial.ViewModel.Search;
using CompMs.App.Msdial.ViewModel.Service;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.App.Msdial.ViewModel.Table;
using CompMs.CommonMVVM;
using CompMs.CommonMVVM.WindowService;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System;
using System.ComponentModel;
using System.Linq.Expressions;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.App.Msdial.ViewModel.Gcms
{
    internal sealed class GcmsMethodViewModel : MethodViewModel
    {
        public bool IsNominalMass => _model.IsNominalMass;
        private readonly GcmsMethodModel _model;
        private readonly IMessageBroker _broker;
        private readonly FocusControlManager _focusControl;

        public GcmsMethodViewModel(GcmsMethodModel model, ReadOnlyReactivePropertySlim<GcmsAnalysisViewModel?> analysisFileViewModel, ReadOnlyReactivePropertySlim<GcmsAlignmentViewModel?> alignmentFileViewModel, ViewModelSwitcher chromatogramViewModels, ViewModelSwitcher massSpectrumViewModels, IMessageBroker broker, FocusControlManager focusControl)
            : base(model, analysisFileViewModel, alignmentFileViewModel, chromatogramViewModels, massSpectrumViewModels) {
            _model = model;
            _broker = broker;
            _focusControl = focusControl;
            Disposables.Add(analysisFileViewModel);
            Disposables.Add(alignmentFileViewModel);

            var batchMsfinder = model.InternalMsfinderSettingModel;
            var msfinderBatchSettingVM = new InternalMsfinderBatchSettingViewModel(model.MsfinderSettingParameter, batchMsfinder, broker).AddTo(Disposables);
            ShowMsfinderSettingViewCommand = new ReactiveCommand().WithSubscribe(() => _broker.Publish(msfinderBatchSettingVM)).AddTo(Disposables);
            ExportParameterCommand = new AsyncReactiveCommand().WithSubscribe(model.ParameterExportModel.ExportAsync).AddTo(Disposables);
        }
        public ReactiveCommand ShowMsfinderSettingViewCommand { get; }

        public AsyncReactiveCommand ExportParameterCommand { get; }

        protected override Task LoadAlignmentFileCoreAsync(AlignmentFileBeanViewModel alignmentFile, CancellationToken token) {
            if (alignmentFile?.File is null || alignmentFile.File == _model.AlignmentFile) {
                return Task.CompletedTask;
            }

            return _model.LoadAlignmentFileAsync(alignmentFile.File, token);
        }

        protected override Task LoadAnalysisFileCoreAsync(AnalysisFileBeanViewModel analysisFile, CancellationToken token) {
            if (analysisFile?.File == null || analysisFile.File == _model.AnalysisFileModel) {
                return Task.CompletedTask;
            }
            return _model.LoadAnalysisFileAsync(analysisFile.File, token);
        }

        public DelegateCommand ExportAnalysisResultCommand => _exportAnalysisResultCommand ??= new DelegateCommand(ExportAnalysis);
        private DelegateCommand? _exportAnalysisResultCommand;

        private void ExportAnalysis() {
            var m = _model.ExportAnalysis();
            using var vm = new AnalysisResultExportViewModel(m);
            _broker.Publish(vm);
        }

        public DelegateCommand ExportAlignmentResultCommand => _exportAlignmentResultCommand ??= new DelegateCommand(ExportAlignment);
        private DelegateCommand? _exportAlignmentResultCommand;

        private void ExportAlignment() {
            using var vm = new AlignmentResultExportViewModel(_model.AlignmentResultExportModel, _broker);
            _broker.Publish(vm);
        }

        public DelegateCommand ShowTicCommand => _showTicCommand ??= new DelegateCommand(ShowChromatograms(tic: true));
        private DelegateCommand? _showTicCommand;

        public DelegateCommand ShowBpcCommand => _showBpcCommand ??= new DelegateCommand(ShowChromatograms(bpc: true));
        private DelegateCommand? _showBpcCommand;

        public DelegateCommand ShowEicCommand => _showEicCommand ??= new DelegateCommand(ShowChromatograms());
        private DelegateCommand? _showEicCommand;

        public DelegateCommand ShowTicBpcRepEICCommand => _showTicBpcRepEIC ??= new DelegateCommand(ShowChromatograms(tic: true, bpc: true, highestEic: true));
        private DelegateCommand? _showTicBpcRepEIC;

        private Action ShowChromatograms(bool tic = false, bool bpc = false, bool highestEic = false) {
            void InnerShowChromatorams() {
                var m = _model.ShowChromatograms(tic, bpc, highestEic);
                if (m is null) {
                    return;
                }
                var vm = new CheckChromatogramsViewModel(m, _broker);
                _broker.Publish(vm);
            }
            return InnerShowChromatorams;
        }

        public static GcmsMethodViewModel Create(GcmsMethodModel model, IWindowService<PeakSpotTableViewModelBase> peakSpotTableService, IMessageBroker broker) {
            var focusControlManager = new FocusControlManager();
            var analysisAsObservable = ObserveResultViewModel(model, m => m.SelectedAnalysisModel, m => new GcmsAnalysisViewModel(m, peakSpotTableService, focusControlManager, broker));
            var alignmentAsObservable = ObserveResultViewModel(model, m => m.SelectedAlignmentModel, m => new GcmsAlignmentViewModel(m, focusControlManager, broker));

            var eic = analysisAsObservable.Select(vm => vm?.EicViewModel);
            var bar = alignmentAsObservable.Select(vm => vm?.BarChartViewModel);
            var alignmentEic = alignmentAsObservable.Select(vm => vm?.AlignmentEicViewModel);
            var chromatogramSwitcher = new ViewModelSwitcher(eic, bar, new IObservable<ViewModelBase?>[] { eic, bar, alignmentEic});
            var rawdec = analysisAsObservable.Select(m => m?.RawDecSpectrumsViewModel);
            var productscan = analysisAsObservable.Select(m => (m?.EiChromatogramsViewModel));
            var rawpurified = analysisAsObservable.Select(m => (m?.RawPurifiedSpectrumsViewModel));
            var repref = alignmentAsObservable.Select(m => m?.Ms2SpectrumViewModel);
            var massSpectrumSwitcher = new ViewModelSwitcher(rawdec, repref, rawdec, productscan, rawpurified, repref);
            return new GcmsMethodViewModel(model, analysisAsObservable, alignmentAsObservable, chromatogramSwitcher, massSpectrumSwitcher, broker, focusControlManager);
        }

        /// <summary>
        /// The view model of the sample or alignment result the method has open, from the one open now.
        /// The method disposes the current model before it builds the next one, so a build that fails leaves no model: no view model either,
        /// and the view model it replaces is disposed.
        /// </summary>
        internal static ReadOnlyReactivePropertySlim<TViewModel?> ObserveResultViewModel<TMethod, TModel, TViewModel>(TMethod method, Expression<Func<TMethod, TModel?>> selectedModel, Func<TModel, TViewModel> create)
            where TMethod : INotifyPropertyChanged
            where TModel : class
            where TViewModel : class, IDisposable {
            var current = selectedModel.Compile();
            return ToResultViewModel(
                Observable.Create<TModel?>(observer => {
                    observer.OnNext(current(method));
                    return method.ObserveProperty(selectedModel, isPushCurrentValueAtFirst: false).Subscribe(observer);
                }),
                create);
        }
    }
}
