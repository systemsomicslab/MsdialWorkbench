using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.Core;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Export;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.Graphics.UI.ProgressBar;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialGcMsApi.Algorithm;
using CompMs.MsdialGcMsApi.Algorithm.Alignment;
using CompMs.MsdialGcMsApi.Export;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialGcMsApi.Parser;
using CompMs.MsdialGcMsApi.Process;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Gcms
{
    internal sealed class GcmsMethodModel : MethodModelBase
    {
        public bool IsNominalMass => _storage.Parameter.AccuracyType == AccuracyType.IsNominal;
        private readonly IMsdialDataStorage<MsdialGcmsParameter> _storage;
        private readonly FilePropertiesModel _fileProperties;
        private readonly StudyContextModel _studyContext;
        private readonly FacadeMatchResultEvaluator _evaluator;
        private readonly IMessageBroker _broker;
        private readonly IDataProviderFactory<AnalysisFileBean> _providerFactory;
        private readonly PeakFilterModel _peakFilterModel;
        private readonly PeakSpotFiltering<AlignmentSpotPropertyModel> _peakSpotFiltering;
        private readonly List<CalculateMatchScore> _calculateMatchScores;
        private readonly ChromatogramSerializer<ChromatogramSpotInfo>? _chromatogramSpotSerializer;
        private readonly MsfinderSearcherFactory _msfinderSearcherFactory;

        public GcmsMethodModel(AnalysisFileBeanModelCollection analysisFileBeanModelCollection, AlignmentFileBeanModelCollection alignmentFiles, IMsdialDataStorage<MsdialGcmsParameter> storage, FilePropertiesModel fileProperties, StudyContextModel studyContext, IMessageBroker broker, IDataProviderFactory<AnalysisFileBean>? providerFactory = null) : base(analysisFileBeanModelCollection, alignmentFiles, fileProperties, broker) {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _fileProperties = fileProperties;
            _studyContext = studyContext;
            _evaluator = FacadeMatchResultEvaluator.FromDataBases(storage.DataBases);
            _broker = broker;
            _providerFactory = providerFactory ?? new StandardDataProviderFactory(retry: 5, isGuiProcess: true);
            _peakFilterModel = new PeakFilterModel(DisplayFilter.RefMatched | DisplayFilter.Unknown | DisplayFilter.Blank);
            _peakSpotFiltering = new PeakSpotFiltering<AlignmentSpotPropertyModel>(FilterEnableStatus.All & ~FilterEnableStatus.Dt & ~FilterEnableStatus.Protein).AddTo(Disposables);
            switch (storage.Parameter.RetentionType) {
                case RetentionType.RI:
                    _calculateMatchScores = storage.DataBases.MetabolomicsDataBases.Select(db => new CalculateMatchScore(db, storage.Parameter.MspSearchParam, RetentionType.RI, storage.Parameter.RiCompoundType)).ToList();
                    break;
                case RetentionType.RT:
                default:
                    _calculateMatchScores = storage.DataBases.MetabolomicsDataBases.Select(db => new CalculateMatchScore(db, storage.Parameter.MspSearchParam, RetentionType.RT, storage.Parameter.RiCompoundType)).ToList();
                    break;
            }
            switch (storage.Parameter.AlignmentIndexType) {
                case AlignmentIndexType.RI:
                    _chromatogramSpotSerializer = ChromatogramSerializerFactory.CreateSpotSerializer("CSS1", ChromXType.RI);
                    if (_chromatogramSpotSerializer is not null) {
                        _chromatogramSpotSerializer = new RIChromatogramSerializerDecorator(_chromatogramSpotSerializer, storage.Parameter.GetRIHandlers());
                    }
                    break;
                case AlignmentIndexType.RT:
                default:
                    _chromatogramSpotSerializer = ChromatogramSerializerFactory.CreateSpotSerializer("CSS1", ChromXType.RT);
                    break;
            }

            var filterEnabled = FilterEnableStatus.All & ~FilterEnableStatus.Dt & ~FilterEnableStatus.Protein & ~FilterEnableStatus.Adduct;
            var filter = _peakSpotFiltering.CreateFilter(_peakFilterModel, _evaluator.Contramap((AlignmentSpotPropertyModel spot) => spot.ScanMatchResult), filterEnabled);
            var currentAlignmentResult = this.ObserveProperty(m => m.SelectedAlignmentModel).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            AlignmentFilesForExport alignmentFilesForExport = new AlignmentFilesForExport(alignmentFiles.Files, this.ObserveProperty(m => m.AlignmentFile)).AddTo(Disposables);
            var isNormalized = alignmentFilesForExport.CanExportNormalizedData(currentAlignmentResult.Select(r => r?.NormalizationSetModel.IsNormalized ?? Observable.Return(false)).Switch()).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            AlignmentPeakSpotSupplyer peakSpotSupplyer = new AlignmentPeakSpotSupplyer(currentAlignmentResult, filter);
            var stats = new List<StatsValue> { StatsValue.Average, StatsValue.Stdev, };
            var metadataAccessorFactory = new GcmsAlignmentMetadataAccessorFactory(storage.DataBaseMapper, storage.Parameter);
            ExportType[] quantTypes =
                [
                    new ExportType("Raw data (Height)", new LegacyQuantValueAccessor("Height", storage.Parameter), "Height", stats, true),
                    new ExportType("Raw data (Area)", new LegacyQuantValueAccessor("Area", storage.Parameter), "Area", stats),
                    new ExportType("Normalized data (Height)", new LegacyQuantValueAccessor("Normalized height", storage.Parameter), "NormalizedHeight", stats, isNormalized),
                    new ExportType("Normalized data (Area)", new LegacyQuantValueAccessor("Normalized area", storage.Parameter), "NormalizedArea", stats, isNormalized),
                    new ExportType("Peak ID", new LegacyQuantValueAccessor("ID", storage.Parameter), "PeakID"),
                    new ExportType("Quant mass", new LegacyQuantValueAccessor("MZ", storage.Parameter), "Quant mass"),
                    new ExportType("Retention time", new LegacyQuantValueAccessor("RT", storage.Parameter), "Rt"),
                    new ExportType("Retention index", new LegacyQuantValueAccessor("RI", storage.Parameter), "Ri"),
                    new ExportType("S/N", new LegacyQuantValueAccessor("SN", storage.Parameter), "SN"),
                    //new ExportType("Annotation method", new AnnotationMethodAccessor(), "IdentificationMethod"),
                ];
            AccessPeakMetaModel peakMeta = new(metadataAccessorFactory);
            AccessFileMetaModel fileMeta = new AccessFileMetaModel(fileProperties).AddTo(Disposables);
            var peakGroup = new AlignmentExportGroupModel(
                "Peaks",
                new ExportMethod([.. analysisFileBeanModelCollection.AnalysisFiles.Select(f => f.File)], ExportFormat.Tsv, ExportFormat.Csv),
                quantTypes,
                peakMeta,
                fileMeta,
                [ ExportspectraType.deconvoluted, ],
                peakSpotSupplyer);
            var spectraGroup = new AlignmentSpectraExportGroupModel(
                [ ExportspectraType.deconvoluted, ],
                peakSpotSupplyer,
                new AlignmentSpectraExportFormat("Msp", "msp", new AlignmentMspExporter(storage.DataBaseMapper, storage.Parameter)),
                new AlignmentSpectraExportFormat("Mgf", "mgf", new AlignmentMgfExporter()),
                new AlignmentSpectraExportFormat("Sdf", "sdf", new AlignmentSdfExporter(false, storage.Parameter)),
                new AlignmentSpectraExportFormat("Mat", "mat", new AlignmentMatExporter(storage.DataBaseMapper, storage.Parameter)));
            var gnps = new AlignmentGnpsExportModel("GNPS", quantTypes, new GnpsMetadataAccessor(storage.DataBaseMapper, storage.Parameter), peakMeta.GetAccessor(), fileMeta.GetAccessor(), analysisFileBeanModelCollection);
            var exportGroups = new List<IAlignmentResultExportModel> { peakGroup, spectraGroup, gnps, };

            AlignmentResultExportModel = new AlignmentResultExportModel(exportGroups, alignmentFilesForExport, peakSpotSupplyer, storage.Parameter.DataExportParam, broker);
            ParameterExportModel = new ParameterExportModel(storage.DataBases, storage.Parameter, broker);

            AlignmentPeakSpotSupplyer peakSpotSupplyerForMsfinder = new AlignmentPeakSpotSupplyer(currentAlignmentResult, filter) {
                UseFilter = true,
            };
            var exportMatForMsfinder = new AlignmentSpectraExportGroupModel(
                new[] 
                {
                    ExportspectraType.deconvoluted,
                },
                peakSpotSupplyerForMsfinder,
                new AlignmentSpectraExportFormat("Mat", "mat", new AlignmentMatExporter(storage.DataBaseMapper, storage.Parameter)) {
                    IsSelected = true,
                })
            {
                ExportIndividually = true,
            };

            var currentAlignmentFile = this.ObserveProperty(m => m.AlignmentModelBase).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            _msfinderSearcherFactory = new MsfinderSearcherFactory(storage.DataBases, storage.DataBaseMapper, storage.Parameter, "MS-FINDER").AddTo(Disposables);

            MsfinderSettingParameter = MsfinderParameterSetting.CreateSetting(storage.Parameter.ProjectParam);
            InternalMsfinderSettingModel = new InternalMsfinderSettingModel(MsfinderSettingParameter, exportMatForMsfinder, currentAlignmentFile);
        }
        public InternalMsfinderSettingModel InternalMsfinderSettingModel { get; }
        public MsfinderParameterSetting MsfinderSettingParameter { get; }

        public GcmsAnalysisModel? SelectedAnalysisModel {
            get => _selectedAnalysisModel;
            private set {
                var old = _selectedAnalysisModel;
                if (SetProperty(ref _selectedAnalysisModel, value)) {
                    if (value != null) {
                        Disposables.Add(value);
                    }
                    if (old != null && Disposables.Contains(old)) {
                        Disposables.Remove(old);
                    }
                }
            }
        }
        private GcmsAnalysisModel? _selectedAnalysisModel;

        public GcmsAlignmentModel? SelectedAlignmentModel {
            get => _selectedAlignmentModel;
            private set {
                var old = _selectedAlignmentModel;
                if (SetProperty(ref _selectedAlignmentModel, value)) {
                    if (value != null) {
                        Disposables.Add(value);
                    }
                    if (old != null && Disposables.Contains(old)) {
                        Disposables.Remove(old);
                    }
                }
            }
        }
        private GcmsAlignmentModel? _selectedAlignmentModel;

        public override async Task RunAsync(ProcessOption option, CancellationToken token) {
            var parameter = _storage.Parameter;
            var starttimestamp = DateTime.Now.ToString("yyyyMMddHHmm");
            var stopwatch = Stopwatch.StartNew();
            if (option.HasFlag(ProcessOption.Identification)) {
                var numParallel = Math.Max(1, _storage.Parameter.ProcessBaseParam.UsableNumThreads / 2);
                var processor = new FileProcess(_providerFactory, _storage, _calculateMatchScores.FirstOrDefault(), numParallel, _storage.AnalysisFiles.Count);
                var runner = new ProcessRunner(processor, numParallel);
                if (!RunFileProcess(runner, option, token)) {
                    return;
                }
            }

            if (option.HasFlag(ProcessOption.Alignment)) {
                if (!RunAlignment()) {
                    return;
                }
            }

            stopwatch.Stop();
            var ts = stopwatch.Elapsed;
            AutoParametersSave(starttimestamp, ts, parameter);

            await LoadAnalysisFileAsync(AnalysisFileModelCollection.AnalysisFiles.FirstOrDefault(), token).ConfigureAwait(false);
        }

        private bool RunFileProcess(ProcessRunner runner, ProcessOption processOption, CancellationToken token) {
            var request = new ProgressBarMultiContainerRequest(
                async vm => {
                    try {
                        await runner.RunAllAsync(
                            _storage.AnalysisFiles,
                            processOption,
                            vm.ProgressBarVMs.Select(pbvm => new Progress<int>(v => pbvm.CurrentValue = v)),
                            vm.Increment,
                            token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException ex) when (ex.CancellationToken == token && token.IsCancellationRequested) {
                        // Let the progress window close before propagating cancellation to the caller.
                    }
                },
                _storage.AnalysisFiles.Select(file => file.AnalysisFileName).ToArray());
            _broker.Publish(request);
            token.ThrowIfCancellationRequested();
            return request.Result ?? false;
        }

        private bool RunAlignment() {
            var request = new ProgressBarRequest("Process alignment..", isIndeterminate: false,
                async vm => {
                    var factory = new GcmsAlignmentProcessFactory(_storage)
                    {
                        Progress = new Progress<int>(v => vm.CurrentValue = v)
                    };
                    var aligner = factory.CreatePeakAligner();
                    aligner.ProviderFactory = _providerFactory; // TODO: I'll remove this later.

                    var alignmentFileModel = AlignmentFiles.Files.Last();
                    var result = await Task.Run(() => alignmentFileModel.RunAlignment(aligner, _chromatogramSpotSerializer)).ConfigureAwait(false);

                    var tasks = new[]
                    {
                        alignmentFileModel.SaveAlignmentResultAsync(result),
                        alignmentFileModel.SaveMSDecResultsAsync(alignmentFileModel.LoadMSDecResultsFromEachFiles(result.AlignmentSpotProperties)),
                    };
                    await Task.WhenAll(tasks).ConfigureAwait(false);
                });
            _broker.Publish(request);
            return request.Result ?? false;
        }

        protected override IAlignmentModel LoadAlignmentFileCore(AlignmentFileBeanModel alignmentFileModel) {
            // The previous result goes first, as in the other method types: if the next one cannot be built,
            // nothing is left on screen that the project would no longer save.
            SelectedAlignmentModel = null;
            var factory = new GcmsAlignmentProcessFactory(_storage);
            return SelectedAlignmentModel = new GcmsAlignmentModel(alignmentFileModel, _evaluator, _storage.DataBases, _peakSpotFiltering, _peakFilterModel, _storage.DataBaseMapper, _storage.Parameter, _fileProperties, _storage.AnalysisFiles, AnalysisFileModelCollection, _calculateMatchScores.FirstOrDefault(), factory.CreatePeakQuantCalculation(_providerFactory), _msfinderSearcherFactory, _broker);
        }

        protected override IAnalysisModel LoadAnalysisFileCore(AnalysisFileBeanModel analysisFile) {
            SelectedAnalysisModel = null;
            var providerFactory = _providerFactory.ContraMap((AnalysisFileBeanModel fileModel) => fileModel.File);
            return SelectedAnalysisModel = new GcmsAnalysisModel(analysisFile, providerFactory, _storage.Parameter, _storage.DataBaseMapper, _storage.DataBases, _fileProperties, _peakFilterModel, _calculateMatchScores.FirstOrDefault(), _msfinderSearcherFactory, _broker);
        }

        public CheckChromatogramsModel? ShowChromatograms(bool tic, bool bpc, bool highestEic) {
            var analysisModel = SelectedAnalysisModel;
            if (analysisModel is null) {
                return null;
            }

            var loadChromatogramsUsecase = analysisModel.LoadChromatogramsUsecase();
            loadChromatogramsUsecase.InsertTic = tic;
            loadChromatogramsUsecase.InsertBpc = bpc;
            loadChromatogramsUsecase.InsertHighestEic = highestEic;
            var model = new CheckChromatogramsModel(loadChromatogramsUsecase, analysisModel.AccumulateSpectraUsecase, null, _storage.Parameter.AdvancedProcessOptionBaseParam, analysisModel.AnalysisFileModel, _broker, isNominalMass: IsNominalMass);
            model.Update();
            return model;
        }

        public AnalysisResultExportModel ExportAnalysis() {
            var spectraTypes = new ISpectraType[]
            {
                new SpectraType<SpectrumFeature>(
                    ExportspectraType.deconvoluted,
                    new GcmsAnalysisMetadataAccessor(_storage.DataBaseMapper, new DelegateMsScanPropertyLoader<SpectrumFeature>(spectrum => spectrum.AnnotatedMSDecResult.MSDecResult)),
                    f => f.LoadSpectrumFeatures().Items),
                //new SpectraType(
                //    ExportspectraType.centroid,
                //    new LcmsAnalysisMetadataAccessor(_storage.DataBaseMapper, _storage.Parameter, ExportspectraType.centroid)),
                //new SpectraType(
                //    ExportspectraType.profile,
                //    new LcmsAnalysisMetadataAccessor(_storage.DataBaseMapper, _storage.Parameter, ExportspectraType.profile)),
            };
            var spectraFormats = new[]
            {
                new SpectraFormat(ExportSpectraFileFormat.txt, new AnalysisCSVExporterFactory(separator: "\t")),
            };

            var models = new IMsdialAnalysisExport[]
            {
                new MsdialAnalysisTableExportModel(spectraTypes, spectraFormats, _broker),
                // TODO: Export msp and mgf files by using SpectrumFeature not ChromatogramPeakFeature
                //new SpectraTypeSelectableMsdialAnalysisExportModel(new Dictionary<ExportspectraType, IAnalysisExporter<ChromatogramPeakFeatureCollection>> {
                //    [ExportspectraType.deconvoluted] = new AnalysisMspExporter(_storage.DataBaseMapper, _storage.Parameter),
                //    [ExportspectraType.centroid] = new AnalysisMspExporter(_storage.DataBaseMapper, _storage.Parameter, file => new CentroidMsScanPropertyLoader(_providerFactory.Create(file), _storage.Parameter.MS2DataType)),
                //})
                //{
                //    FilePrefix = "Msp",
                //    FileSuffix = "msp",
                //    Label = "Nist format (*.msp)"
                //},
                //new SpectraTypeSelectableMsdialAnalysisExportModel(new Dictionary<ExportspectraType, IAnalysisExporter<ChromatogramPeakFeatureCollection>> {
                //    [ExportspectraType.deconvoluted] = new AnalysisMgfExporter(file => new MSDecLoader(file.DeconvolutionFilePath)),
                //    [ExportspectraType.centroid] = new AnalysisMgfExporter(file => new CentroidMsScanPropertyLoader(_providerFactory.Create(file), _storage.Parameter.MS2DataType)),
                //})
                //{
                //    FilePrefix = "Mgf",
                //    FileSuffix = "mgf",
                //    Label = "MASCOT format (*.mgf)"
                //},
                // new MsdialAnalysisMassBankRecordExportModel(_storage.Parameter.ProjectParam, _studyContext),
            };
            return new AnalysisResultExportModel(AnalysisFileModelCollection, _storage.Parameter.ProjectParam.ProjectFolderPath, _broker, models);
        }

        public AlignmentResultExportModel AlignmentResultExportModel { get; }

        public ParameterExportModel ParameterExportModel { get; }
    }
}
