using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.Core;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Export;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Model.Statistics;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.Graphics.UI.ProgressBar;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.Algorithm.Annotation.LipidRt;
using CompMs.MsdialCore.Algorithm.MassCalibration;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Algorithm.Alignment;
using CompMs.MsdialLcMsApi.Export;
using CompMs.MsdialLcMsApi.Process;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Lcms
{

    internal sealed class LcmsMethodModel : MethodModelBase
    {
        private static readonly ChromatogramSerializer<ChromatogramSpotInfo> CHROMATOGRAM_SPOT_SERIALIZER;

        static LcmsMethodModel() {
            CHROMATOGRAM_SPOT_SERIALIZER = ChromatogramSerializerFactory.CreateSpotSerializer("CSS1", ChromXType.RT);
        }

        /// <summary>
        /// The most threads the automatic budget gives one file here. Each MS/MS deconvolution thread holds one
        /// feature's chromatograms, which on dense all-ion data is large, so raising "Number of threads" on a laptop
        /// with one file must not multiply that without limit. "Threads per file", when set, is not limited by it.
        /// </summary>
        private const int AutomaticThreadsPerFileCeiling = 4;

        private readonly IDataProviderFactory<AnalysisFileBean> _providerFactory;
        private readonly BrowsingDataProviderFactory _browsingProviderFactory;
        private readonly FilePropertiesModel _fileProperties;
        private readonly StudyContextModel _studyContext;
        private readonly IMessageBroker _broker;
        private readonly IMsdialDataStorage<MsdialLcmsParameter> _storage;
        private readonly FacadeMatchResultEvaluator _matchResultEvaluator;
        private readonly PeakSpotFiltering<AlignmentSpotPropertyModel> _spotFiltering;
        private readonly PeakSpotFiltering<ChromatogramPeakFeatureModel> _peakFiltering;
        private readonly MsfinderSearcherFactory _msfinderSearcherFactory;

        public LcmsMethodModel(
            AnalysisFileBeanModelCollection analysisFileBeanModelCollection,
            AlignmentFileBeanModelCollection alignmentFileBeanModelCollection,
            IMsdialDataStorage<MsdialLcmsParameter> storage,
            IDataProviderFactory<AnalysisFileBean> providerFactory,
            FilePropertiesModel fileProperties,
            StudyContextModel studyContext,
            IMessageBroker broker)
            : base(analysisFileBeanModelCollection, alignmentFileBeanModelCollection, fileProperties, broker) {

            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _matchResultEvaluator = FacadeMatchResultEvaluator.FromDataBases(storage.DataBases);
            _providerFactory = providerFactory ?? throw new ArgumentNullException(nameof(providerFactory));
            _browsingProviderFactory = new BrowsingDataProviderFactory(_providerFactory);
            _fileProperties = fileProperties ?? throw new ArgumentNullException(nameof(fileProperties));
            _studyContext = studyContext;
            _broker = broker;
            PeakFilterModel = new PeakFilterModel(DisplayFilter.All & ~DisplayFilter.CcsMatched);
            CanShowProteinGroupTable = Observable.Return(storage.Parameter.TargetOmics == TargetOmics.Proteomics);

            List<AnalysisFileBean> analysisFiles = analysisFileBeanModelCollection.AnalysisFiles.Select(f => f.File).ToList();
            var filterEnabled = FilterEnableStatus.All & ~FilterEnableStatus.Dt & ~FilterEnableStatus.Protein;
            if (storage.Parameter.TargetOmics == TargetOmics.Proteomics) {
                filterEnabled |= FilterEnableStatus.Protein;
            }
            _peakFiltering = new PeakSpotFiltering<ChromatogramPeakFeatureModel>(filterEnabled).AddTo(Disposables);
            _spotFiltering = new PeakSpotFiltering<AlignmentSpotPropertyModel>(filterEnabled).AddTo(Disposables);
            var filter = _spotFiltering.CreateFilter(PeakFilterModel, _matchResultEvaluator.Contramap((AlignmentSpotPropertyModel spot) => spot.ScanMatchResult), filterEnabled);
            var currentAlignmentResult = this.ObserveProperty(m => m.AlignmentModel).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            AlignmentFilesForExport alignmentFilesForExport = new AlignmentFilesForExport(alignmentFileBeanModelCollection.Files, this.ObserveProperty(m => m.AlignmentFile)).AddTo(Disposables);

            var isNormalized = alignmentFilesForExport.CanExportNormalizedData(currentAlignmentResult.Select(r => r?.NormalizationSetModel.IsNormalized ?? Observable.Return(false)).Switch()).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            AlignmentPeakSpotSupplyer peakSpotSupplyer = new AlignmentPeakSpotSupplyer(currentAlignmentResult, filter);
            var stats = new List<StatsValue> { StatsValue.Average, StatsValue.Stdev, };
            List<ExportType> quantTypes =
            [
                new ExportType("Raw data (Height)", new LegacyQuantValueAccessor("Height", storage.Parameter), "Height", stats, true),
                new ExportType("Raw data (Area)", new LegacyQuantValueAccessor("Area", storage.Parameter), "Area", stats),
                new ExportType("Normalized data (Height)", new LegacyQuantValueAccessor("Normalized height", storage.Parameter), "NormalizedHeight", stats, isNormalized),
                new ExportType("Normalized data (Area)", new LegacyQuantValueAccessor("Normalized area", storage.Parameter), "NormalizedArea", stats, isNormalized),
                new ExportType("Peak ID", new LegacyQuantValueAccessor("ID", storage.Parameter), "PeakID"),
                new ExportType("m/z", new LegacyQuantValueAccessor("MZ", storage.Parameter), "Mz"),
                new ExportType("Retention time", new LegacyQuantValueAccessor("RT", storage.Parameter), "Rt"),
                new ExportType("S/N", new LegacyQuantValueAccessor("SN", storage.Parameter), "SN"),
                new ExportType("MS/MS included", new LegacyQuantValueAccessor("MSMS", storage.Parameter), "MsmsIncluded"),
                new ExportType("Identification method", new AnnotationMethodAccessor(), "IdentificationMethod"),
            ];
            var peakMeta = new AccessPeakMetaModel(new LcmsAlignmentMetadataAccessorFactory(storage.DataBaseMapper, storage.Parameter));
            var fileMeta = new AccessFileMetaModel(fileProperties).AddTo(Disposables);
            var peakGroup = new AlignmentExportGroupModel(
                "Peaks",
                new ExportMethod(analysisFiles, ExportFormat.Tsv, ExportFormat.Csv),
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
            var massBank = new AlignmentResultMassBankRecordExportModel(peakSpotSupplyer, storage.Parameter.ProjectParam, studyContext, _matchResultEvaluator, broker);
            var productions = new AlignmentReferenceMatchedProductIonExportModel(peakSpotSupplyer, analysisFileBeanModelCollection, _matchResultEvaluator, storage.DataBaseMapper, storage.Parameter.ProjectParam.TargetOmics);
            var spectraAndReference = new AlignmentMatchedSpectraExportModel(peakSpotSupplyer, storage.DataBaseMapper, analysisFileBeanModelCollection.IncludedAnalysisFiles, CompoundSearcherCollection.BuildSearchers(storage.DataBases, storage.DataBaseMapper));
            var mztabm = new AlignmentMztabMExportModel(analysisFileBeanModelCollection, peakSpotSupplyer, storage.DataBases, quantTypes.GetRange(0, 4), peakMeta);
            var exportGroups = new List<IAlignmentResultExportModel> { peakGroup, spectraGroup, massBank, mztabm, gnps, productions, spectraAndReference, };
            if (storage.Parameter.TargetOmics == TargetOmics.Proteomics) {
                exportGroups.Add(new ProteinGroupExportModel(new ProteinGroupExporter(), analysisFiles));
            }

            AlignmentResultExportModel = new AlignmentResultExportModel(exportGroups, alignmentFilesForExport, peakSpotSupplyer, storage.Parameter.DataExportParam, broker);
            var currentFileResult = this.ObserveProperty(m => m.AnalysisModel).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
            MolecularNetworkingSettingModel = new MolecularNetworkingSettingModel(storage.Parameter.MolecularSpectrumNetworkingBaseParam, currentFileResult, currentAlignmentResult).AddTo(Disposables);

            ParameterExportModel = new ParameterExportModel(storage.DataBases, storage.Parameter, broker);

            AlignmentPeakSpotSupplyer peakSpotSupplyerForMsfinder = new AlignmentPeakSpotSupplyer(currentAlignmentResult, filter)
            {
                UseFilter = true,
            };
            var exportMatForMsfinder = new AlignmentSpectraExportGroupModel(
                new[]
                {
                    ExportspectraType.deconvoluted,
                },
                peakSpotSupplyerForMsfinder,
                new AlignmentSpectraExportFormat("Mat", "mat", new AlignmentMatExporter(storage.DataBaseMapper, storage.Parameter))
                {
                    IsSelected = true,
                })
            {
                ExportIndividually = true,
            };

            var currentAlignmentFile = this.ObserveProperty(m => (IAlignmentModel?)m.AlignmentModel).ToReadOnlyReactivePropertySlim().AddTo(Disposables);

            var notameExportModel = new AlignmentExportGroupModel(
                "Peaks",
                new ExportMethod(analysisFiles, ExportFormat.Tsv) { IsLongFormat = false, },
                new[] {
                    new ExportType("Raw data (Height)", new LegacyQuantValueAccessor("Height", storage.Parameter), "Height", new List<StatsValue>(0), true),
                    new ExportType("Raw data (Area)", new LegacyQuantValueAccessor("Area", storage.Parameter), "Area", new List<StatsValue>(0)),
                    new ExportType("Normalized data (Height)", new LegacyQuantValueAccessor("Normalized height", storage.Parameter), "NormalizedHeight", new List<StatsValue>(0), isNormalized),
                    new ExportType("Normalized data (Area)", new LegacyQuantValueAccessor("Normalized area", storage.Parameter), "NormalizedArea", new List<StatsValue>(0), isNormalized),
                },
                new AccessPeakMetaModel(new IdentityAlignmentMetadataAccessorFactory(
                    new LcmsMetadataAccessor(storage.DataBaseMapper, storage.Parameter, trimSpectrumToExcelLimit: true)
                        .Insert("Ion mode", 34, (p, _) => {
                            switch (p.IonMode) {
                                case IonMode.Positive:
                                    return "RP_pos";
                                case IonMode.Negative:
                                    return "RP_neg";
                                default:
                                    return "null";
                            }
                        }))),
                new AccessFileMetaModel(fileProperties) { EnableMultiClass = true, NumberOfClasses = 2, }.AddTo(Disposables),
                new[] { ExportspectraType.deconvoluted, },
                peakSpotSupplyer);
            Notame = new Notame(alignmentFilesForExport, peakSpotSupplyer, notameExportModel, storage.Parameter.DataExportParam, storage.Parameter);

            _msfinderSearcherFactory = new MsfinderSearcherFactory(storage.DataBases, storage.DataBaseMapper, storage.Parameter, "MS-FINDER").AddTo(Disposables);

            MsfinderSettingParameter = MsfinderParameterSetting.CreateSetting(storage.Parameter.ProjectParam);
            InternalMsfinderSettingModel = new InternalMsfinderSettingModel(MsfinderSettingParameter, exportMatForMsfinder, currentAlignmentFile);
        }

        public InternalMsfinderSettingModel InternalMsfinderSettingModel { get; }
        public MsfinderParameterSetting MsfinderSettingParameter { get; }

        public PeakFilterModel PeakFilterModel { get; }

        public IObservable<bool> CanShowProteinGroupTable { get; }

        public LcmsAnalysisModel? AnalysisModel {
            get => _analysisModel;
            private set => SetProperty(ref _analysisModel, value);
        }
        private LcmsAnalysisModel? _analysisModel;

        public LcmsAlignmentModel? AlignmentModel {
            get => _alignmentModel;
            set => SetProperty(ref _alignmentModel, value);
        }
        private LcmsAlignmentModel? _alignmentModel;

        public AlignmentResultExportModel AlignmentResultExportModel { get; }
        public MolecularNetworkingSettingModel MolecularNetworkingSettingModel { get; }
        public ParameterExportModel ParameterExportModel { get; }

        // The LC-MS sample viewer draws what the project stores when the raw data are missing.
        public override BrowsingWithoutRawData BrowsingWithoutRawData => BrowsingWithoutRawData.Supported;

        protected override IAnalysisModel LoadAnalysisFileCore(AnalysisFileBeanModel analysisFile) {
            if (AnalysisModel != null) {
                AnalysisModel.Dispose();
                Disposables.Remove(AnalysisModel);
                // Nothing stays bound to the disposed model if the next one cannot be built.
                AnalysisModel = null;
            }
            // A sample whose raw data file is missing gets a provider that returns nothing at once, instead of
            // the 5 x 5 s retry on the UI thread and the exception after it. Processing keeps _providerFactory.
            var provider = _browsingProviderFactory.Create(analysisFile);
            return AnalysisModel = new LcmsAnalysisModel(
                analysisFile,
                provider,
                _storage.DataBases,
                _storage.DataBaseMapper,
                _matchResultEvaluator,
                _storage.Parameter,
                PeakFilterModel,
                _peakFiltering,
                _fileProperties,
                _msfinderSearcherFactory,
                _broker)
            .AddTo(Disposables);
        }

        protected override IAlignmentModel LoadAlignmentFileCore(AlignmentFileBeanModel alignmentFileModel) {
            if (AlignmentModel != null) {
                AlignmentModel.Dispose();
                Disposables.Remove(AlignmentModel);
                // Nothing stays bound to the disposed model if the next one cannot be built.
                AlignmentModel = null;
            }

            return AlignmentModel = new LcmsAlignmentModel(
                alignmentFileModel,
                _matchResultEvaluator,
                _storage.DataBases,
                _spotFiltering,
                PeakFilterModel,
                _storage.DataBaseMapper,
                _storage.Parameter,
                _fileProperties,
                _storage.AnalysisFiles,
                AnalysisFileModelCollection,
                _msfinderSearcherFactory,
                _broker)
            .AddTo(Disposables);
        }

        public override async Task RunAsync(ProcessOption processOption, CancellationToken token) {
            // Set analysis param
            var parameter = _storage.Parameter;
            var starttimestamp = DateTime.Now.ToString("yyyyMMddHHmm");
            var stopwatch = Stopwatch.StartNew();
            var lipidRtRuns = new List<(string Unit, LipidRtUnitRun? Run)>();
            string? recalibrationNotice = null;
            IReadOnlyList<PeakCleanupSummary> cleanups = [];
            (int Count, AlignmentFileBeanModel File)? removedRows = null;

            // Run Identification
            if (processOption.HasFlag(ProcessOption.Identification)) {
                IAnnotationProcess annotationProcess;
                if (parameter.TargetOmics == TargetOmics.Proteomics) {
                    annotationProcess = BuildProteoMetabolomicsAnnotationProcess();
                }
                else if(parameter.TargetOmics == TargetOmics.Lipidomics && 
                    (parameter.CollistionType == CollisionType.EIEIO || parameter.CollistionType == CollisionType.OAD || parameter.CollistionType == CollisionType.EID)) {
                    annotationProcess = BuildEadLipidomicsAnnotationProcess();
                }
                else {
                    annotationProcess = BuildAnnotationProcess();
                }
                MassRecalibrationProcess? recalibration = null;
                if (processOption.HasFlag(ProcessOption.PeakSpotting)) {
                    recalibration = MassRecalibrationProcess.FromParameter(parameter.MassRecalibrationParam, _storage.DataBases, parameter.TargetOmics, out var refusal);
                    if (refusal is not null) {
                        _broker.Publish(new ShortMessageRequest($"{refusal} Change the Identification or the Mass recalibration step, or turn mass recalibration off, and run again. Nothing was processed."));
                        return;
                    }
                    // Picking the peaks again clears each file's recalibration, so an earlier run's audit would no longer
                    // describe the files; it goes whether or not this run recalibrates, as the Console's does. A refused
                    // run leaves the files as they were, and so their audit too.
                    if (!TryRemoveEarlierRecalibrationAudit(parameter.ProjectFolderPath)) {
                        return;
                    }
                }
                // At the default of 2 threads: one file at a time, on 2 threads, as before the budget.
                var fileWorkers = LcmsThreadBudget.FileWorkers(_storage.Parameter.ProcessBaseParam);
                var threadsPerFile = LcmsThreadBudget.ThreadsPerFile(_storage.Parameter.ProcessBaseParam, fileWorkers, _storage.AnalysisFiles.Count, AutomaticThreadsPerFileCeiling);
                var processor = new MsdialLcMsApi.Process.FileProcess(_providerFactory, _storage, annotationProcess, _matchResultEvaluator, threadsPerFile, recalibration);
                var runner = new ProcessRunner(processor, fileWorkers);
                if (!ProcessFiles(_storage.AnalysisFiles, runner, processOption)) {
                    return;
                }
                lipidRtRuns.AddRange(processor.LipidRtFailures.Select(failure => (failure.File, (LipidRtUnitRun?)failure.Run)));
                cleanups = processor.PeakCleanups;
                if (recalibration is not null) {
                    recalibrationNotice = WriteRecalibrationAudit(parameter.ProjectFolderPath, recalibration);
                }
            }

            // Run second process
            if (parameter.TargetOmics == TargetOmics.Proteomics) {
                if (!ProcessSeccondAnnotaion4ShotgunProteomics(_storage))
                    return;
            } 
            
            // Run Alignment
            if (processOption.HasFlag(ProcessOption.Alignment)) {
                if (!ProcessAlignment(_storage, lipidRtRuns, out removedRows))
                    return;
            }
            stopwatch.Stop();
            var ts = stopwatch.Elapsed;
            AutoParametersSave(starttimestamp, ts, parameter);

            // The lipid RT check reports a failure only on the Console, which the GUI does not show; tell the person once,
            // after processing, rather than leave results without verdicts looking like ones where it found nothing.
            if (LipidRtCheckDescription.ProcessingFailures(lipidRtRuns) is string lipidRtNotice) {
                _broker.Publish(new ShortMessageRequest(lipidRtNotice));
            }
            if (recalibrationNotice is not null) {
                _broker.Publish(new ShortMessageRequest(recalibrationNotice));
            }
            if (CreatePeakCleanupNotice(cleanups, removedRows) is { } cleanupNotice) {
                _broker.Publish(cleanupNotice);
            }

            await LoadAnalysisFileAsync(AnalysisFileModelCollection.AnalysisFiles.FirstOrDefault(), token).ConfigureAwait(false);
        }

        /// <summary>
        /// What to tell the person after a run with a peak cleanup: how many peaks it removed, in all and from each file,
        /// how many alignment rows the second step of the ladder noise cleanup removed, and where both are listed. Null
        /// when no cleanup ran.
        /// </summary>
        /// <param name="removedRows">The rows removed from the alignment in the file; null when that step did not run.</param>
        internal static MessageRequest? CreatePeakCleanupNotice(IReadOnlyList<PeakCleanupSummary> cleanups, (int Count, AlignmentFileBeanModel File)? removedRows) {
            var content = new List<string>();
            if (cleanups.Count > 0) {
                content.Add($"{PeakCleanupSummary.Describe(cleanups)}. Each file's removed peaks are listed with the reason in [file]{RemovedPeakWriter.FileSuffix} in {Path.GetDirectoryName(cleanups[0].TablePath)}.");
            }
            if (removedRows is var (count, alignment)) {
                content.Add($"Alignment rows removed as ladder noise: {count}. The removed rows are listed in {alignment.FileName}{RemovedLadderNoiseRowWriter.FileSuffix} in {Path.GetDirectoryName(alignment.FilePath)}.");
            }
            if (content.Count == 0) {
                return null;
            }
            return new MessageRequest
            {
                Caption = "Peak cleanup",
                Content = string.Join(Environment.NewLine, content),
                Details = cleanups.Count == 0 ? null : string.Join(Environment.NewLine, cleanups.Select(file => $"{file.FileName}: {file.Describe()}"
                    + (file.TableError is null ? string.Empty : $"; the list could not be written: {file.TableError}"))),
                Severity = cleanups.Any(file => file.TableError is not null) ? MessageSeverity.Warning : MessageSeverity.Information,
            };
        }

        // False, having told the person, when an earlier run's recalibration audit in the project folder cannot be
        // removed (open in a spreadsheet, say); nothing is processed then.
        private bool TryRemoveEarlierRecalibrationAudit(string projectFolder) {
            try {
                MassRecalibrationAudit.RemoveEarlier(projectFolder);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                _broker.Publish(new ShortMessageRequest($"The mass recalibration files of an earlier run in {Path.Combine(projectFolder, MassRecalibrationAudit.FolderName)} cannot be replaced: {ex.Message} Close them and run again. Nothing was processed."));
                return false;
            }
        }

        // Writes what the recalibration found for each file to the project folder, and returns what to tell the person.
        private string WriteRecalibrationAudit(string projectFolder, MassRecalibrationProcess recalibration) {
            var summary = MassRecalibrationAudit.Summarize(_storage.AnalysisFiles, recalibration);
            try {
                var modelsPath = MassRecalibrationAudit.Write(projectFolder, recalibration);
                return $"Mass recalibration: {summary}. The models and the reason for each decision are in {modelsPath}.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return $"Mass recalibration: {summary}. Its record could not be written to {Path.Combine(projectFolder, MassRecalibrationAudit.FolderName)}: {ex.Message}";
            }
        }

        private IAnnotationProcess BuildAnnotationProcess() {
            return new StandardAnnotationProcess(_storage.CreateAnnotationQueryFactoryStorage().MoleculeQueryFactories, _matchResultEvaluator, _storage.DataBaseMapper);
        }

        private IAnnotationProcess BuildProteoMetabolomicsAnnotationProcess() {
            var queryFactories = _storage.CreateAnnotationQueryFactoryStorage();
            return new AnnotationProcessOfProteoMetabolomics(queryFactories.MoleculeQueryFactories, queryFactories.PeptideQueryFactories, _matchResultEvaluator, _storage.DataBaseMapper, _storage.DataBaseMapper);
        }

        private IAnnotationProcess BuildEadLipidomicsAnnotationProcess() {
            var queryFactories = _storage.CreateAnnotationQueryFactoryStorage();
            return new EadLipidomicsAnnotationProcess(queryFactories.MoleculeQueryFactories, queryFactories.SecondQueryFactories, _storage.DataBaseMapper, _matchResultEvaluator);
        }

        private bool ProcessFiles(List<AnalysisFileBean> analysisFiles, ProcessRunner runner, ProcessOption processOption) {
            var request = new ProgressBarMultiContainerRequest(
                vm_ => runner.RunAllAsync(
                    analysisFiles, processOption,
                    vm_.ProgressBarVMs.Select(pbvm => new Progress<int>(v => pbvm.CurrentValue = v)),
                    vm_.Increment,
                    default),
                analysisFiles.Select(file => file.AnalysisFileName).ToArray());
            _broker.Publish(request);
            return request.Result ?? false;
        }

        public bool ProcessSeccondAnnotaion4ShotgunProteomics(IMsdialDataStorage<MsdialLcmsParameter> storage) {
            var request = new ProgressBarRequest("Process second annotation..", isIndeterminate: false,
                async vm =>
                {
                    var proteomicsAnnotator = new ProteomeDataAnnotator();
                    var progress = new Progress<int>(v => vm.CurrentValue = v);
                    await Task.Run(() => proteomicsAnnotator.ExecuteSecondRoundAnnotationProcess(
                        storage.AnalysisFiles,
                        storage.DataBaseMapper,
                        _matchResultEvaluator,
                        storage.DataBases,
                        storage.Parameter,
                        progress)).ConfigureAwait(false);
                });
            _broker.Publish(request);
            return request.Result ?? false;
        }

        public bool ProcessAlignment(IMsdialDataStorage<MsdialLcmsParameter> storage) {
            return ProcessAlignment(storage, null, out _);
        }

        /// <param name="lipidRtRuns">Receives what the lipid RT check did on the alignment (hook B), when not null.</param>
        /// <param name="removedRows">The rows that the ladder noise cleanup removed from the alignment; null when it did not run.</param>
        private bool ProcessAlignment(IMsdialDataStorage<MsdialLcmsParameter> storage, List<(string Unit, LipidRtUnitRun? Run)>? lipidRtRuns, out (int Count, AlignmentFileBeanModel File)? removedRows) {
            removedRows = null;
            (string Unit, LipidRtUnitRun? Run)? lipidRtRun = null;
            (int, AlignmentFileBeanModel)? removed = null;
            var isotopeTracking = storage.Parameter.IsotopeTrackingBaseParam;
            if (isotopeTracking.TrackingIsotopeLabels && isotopeTracking.Problem(storage.AnalysisFiles.Count) is { } isotopeTrackingProblem) {
                _broker.Publish(new ShortMessageRequest($"{isotopeTrackingProblem} The files were not aligned."));
                return false;
            }
            // The automatic alignment RT correction is made here as the Console makes it, by the same
            // library code: its settings and anchor library are checked before anything is read, and a
            // run that cannot apply it stops rather than aligning without it.
            var rtCorrectionReporter = new CollectingAutomaticRtCorrectionReporter();
            AutomaticRtCorrectionInputs? rtCorrectionInputs = null;
            if (storage.Parameter.AlignmentBaseParam.AutomaticRtCorrection.Execute) {
                if (AutomaticAlignmentRtCorrectionWorkflow.ExclusiveWithLegacyRtCorrection(storage.Parameter) is string exclusive) {
                    PublishRtCorrectionMessage(exclusive, MessageSeverity.Error);
                    return false;
                }
                rtCorrectionInputs = AutomaticAlignmentRtCorrectionWorkflow.PrepareInputs(storage.Parameter, rtCorrectionReporter);
                if (rtCorrectionInputs is null) {
                    PublishRtCorrectionMessage(string.Join(Environment.NewLine, rtCorrectionReporter.Lines.Select(line => line.Line)), MessageSeverity.Error);
                    return false;
                }
            }
            var rtCorrectionFailed = false;
            var request = new ProgressBarRequest("Process alignment..", isIndeterminate: false,
                async vm =>
                {
                    var alignmentFileModel = AlignmentFiles.Files.Last();
                    AlignmentRetentionTimeCorrectionCollection? rtCorrection = null;
                    if (rtCorrectionInputs is not null) {
                        vm.Label = "Automatic alignment RT correction..";
                        var rtCorrectionResult = await Task.Run(() => AutomaticAlignmentRtCorrectionWorkflow.RunForAlignment(
                            storage.AnalysisFiles, storage.Parameter, rtCorrectionInputs, alignmentFileModel.AlignmentFileBean, _providerFactory, rtCorrectionReporter)).ConfigureAwait(false);
                        if (rtCorrectionResult is null) {
                            rtCorrectionFailed = true;
                            return;
                        }
                        rtCorrection = rtCorrectionResult.Correction;
                        vm.Label = "Process alignment..";
                    }
                    else {
                        // A map an earlier alignment left under this name must not describe this one.
                        AutomaticAlignmentRtCorrectionWorkflow.RemoveMap(alignmentFileModel.AlignmentFileBean);
                    }

                    var factory = new LcmsAlignmentProcessFactory(storage, _matchResultEvaluator)
                    {
                        Progress = new Progress<int>(v => vm.CurrentValue = v),
                        AlignmentRtCorrection = rtCorrection,
                        // None at the default 2 threads; with more, at most one file ahead unless three times the
                        // first file's decoded size is free (AlignmentSpectraPrefetch, OrderedPrefetcher).
                        SpectraPrefetch = MsdialCore.Algorithm.Alignment.AlignmentSpectraPrefetch.ForHost(storage.Parameter.ProcessBaseParam, interactiveHost: true),
                    };

                    var aligner = factory.CreatePeakAligner();
                    aligner.ProviderFactory = _providerFactory; // TODO: I'll remove this later.

                    var result = await Task.Run(() => alignmentFileModel.RunAlignment(aligner, CHROMATOGRAM_SPOT_SERIALIZER)).ConfigureAwait(false);
                    lipidRtRun = (alignmentFileModel.FileName, aligner.LipidRtRun);
                    removed = aligner.RemovedLadderNoiseRows is { } rows ? (rows.Count, alignmentFileModel) : null;

                    if (storage.DataBases.ProteomicsDataBases.Any()) {
                        new ProteomeDataAnnotator().MappingToProteinDatabase(
                            alignmentFileModel.ProteinAssembledResultFilePath,
                            result,
                            storage.DataBases.ProteomicsDataBases,
                            storage.DataBaseMapper,
                            _matchResultEvaluator,
                            storage.Parameter);
                    }

                    var tasks = new[]
                    {
                        alignmentFileModel.SaveAlignmentResultAsync(result),
                        alignmentFileModel.SaveMSDecResultsAsync(alignmentFileModel.LoadMSDecResultsFromEachFiles(result.AlignmentSpotProperties)),
                    };
                    await Task.WhenAll(tasks).ConfigureAwait(false);
                });
            _broker.Publish(request);
            removedRows = removed;
            if (lipidRtRun.HasValue) {
                lipidRtRuns?.Add(lipidRtRun.Value);
            }
            var alignmentFile = AlignmentFiles.Files.Last().AlignmentFileBean;
            if (rtCorrectionFailed) {
                RtCorrectionReport.Announce(_broker, alignmentFile,
                    "The alignment was not made: the automatic alignment RT correction failed." + Environment.NewLine + Environment.NewLine
                    + string.Join(Environment.NewLine, rtCorrectionReporter.Lines.Select(line => line.Line)),
                    MessageSeverity.Error);
                return false;
            }
            if (rtCorrectionInputs is not null && (request.Result ?? false)) {
                RtCorrectionReport.Announce(_broker, alignmentFile,
                    string.Join(Environment.NewLine, rtCorrectionReporter.Lines.Select(line => line.Line)),
                    rtCorrectionReporter.HasWarnings ? MessageSeverity.Warning : MessageSeverity.Information);
            }
            return request.Result ?? false;
        }

        private void PublishRtCorrectionMessage(string content, MessageSeverity severity) {
            _broker.Publish(new MessageRequest
            {
                Caption = "Automatic alignment RT correction",
                Content = content,
                Severity = severity,
            });
        }

        public AnalysisResultExportModel ExportAnalysis() {
            var models = CreateAnalysisExports(_providerFactory, _storage.DataBaseMapper, _storage.Parameter, _studyContext, _matchResultEvaluator, _broker);
            return new AnalysisResultExportModel(AnalysisFileModelCollection, _storage.Parameter.ProjectParam.ProjectFolderPath, _broker, models);
        }

        /// <summary>
        /// The per-sample exports of Export &gt; Peak list result, over the raw data provider factory that processing uses.
        /// </summary>
        internal static IMsdialAnalysisExport[] CreateAnalysisExports(IDataProviderFactory<AnalysisFileBean> providerFactory, DataBaseMapper dataBaseMapper, MsdialLcmsParameter parameter, StudyContextModel studyContext, FacadeMatchResultEvaluator evaluator, IMessageBroker broker) {
            // The peak table reads the raw data only for its MS1 isotope column, which it writes as null without them.
            // Centroid spectra are read from the raw data, so a sample without them stops the export at once and says why.
            var tableProviderFactory = new RawDataOptionalProviderFactory(providerFactory);
            var centroidProviderFactory = new RawDataRequiredProviderFactory(providerFactory);
            var spectraTypes = new List<SpectraType>
            {
                //new SpectraType(
                //    ExportspectraType.deconvoluted,
                //    new LcmsAnalysisMetadataAccessor(dataBaseMapper, parameter, ExportspectraType.deconvoluted)),
                new SpectraType(
                    ExportspectraType.deconvoluted,
                    new ChromatogramShapeMetadataAccessorDecorator(new LcmsAnalysisMetadataAccessor(dataBaseMapper, parameter, ExportspectraType.deconvoluted)),
                    tableProviderFactory),
                //new SpectraType(
                //    ExportspectraType.centroid,
                //    new LcmsAnalysisMetadataAccessor(dataBaseMapper, parameter, ExportspectraType.centroid)),
                //new SpectraType(
                //    ExportspectraType.profile,
                //    new LcmsAnalysisMetadataAccessor(dataBaseMapper, parameter, ExportspectraType.profile)),
            };
            var spectraFormats = new[]
            {
                new SpectraFormat(ExportSpectraFileFormat.txt, new AnalysisCSVExporterFactory(separator: "\t")),
            };

            var models = new IMsdialAnalysisExport[]
            {
                new MsdialAnalysisTableExportModel(spectraTypes, spectraFormats, broker),
                new SpectraTypeSelectableMsdialAnalysisExportModel(new Dictionary<ExportspectraType, IAnalysisExporter<ChromatogramPeakFeatureCollection>> {
                    [ExportspectraType.deconvoluted] = new AnalysisMspExporter(dataBaseMapper, parameter),
                    [ExportspectraType.centroid] = new AnalysisMspExporter(dataBaseMapper, parameter, file => new CentroidMsScanPropertyLoader(centroidProviderFactory.Create(file), parameter.MS2DataType)),
                })
                {
                    FilePrefix = "Msp",
                    FileSuffix = "msp",
                    Label = "Nist format (*.msp)"
                },
                new SpectraTypeSelectableMsdialAnalysisExportModel(new Dictionary<ExportspectraType, IAnalysisExporter<ChromatogramPeakFeatureCollection>> {
                    [ExportspectraType.deconvoluted] = new AnalysisMgfExporter(file => new MSDecLoader(file.DeconvolutionFilePath, file.DeconvolutionFilePathList)),
                    [ExportspectraType.centroid] = new AnalysisMgfExporter(file => new CentroidMsScanPropertyLoader(centroidProviderFactory.Create(file), parameter.MS2DataType)),
                })
                {
                    FilePrefix = "Mgf",
                    FileSuffix = "mgf",
                    Label = "MASCOT format (*.mgf)"
                },
                new SpectraTypeSelectableMsdialAnalysisExportModel(new Dictionary<ExportspectraType, IAnalysisExporter<ChromatogramPeakFeatureCollection>> {
                    [ExportspectraType.deconvoluted] = new AnalysisSdfExporter(file => new MSDecLoader(file.DeconvolutionFilePath, file.DeconvolutionFilePathList),parameter),
                    [ExportspectraType.centroid] = new AnalysisSdfExporter(file => new CentroidMsScanPropertyLoader(centroidProviderFactory.Create(file), parameter.MS2DataType),parameter),
                })
                {
                    FilePrefix = "Sdf",
                    FileSuffix = "sdf",
                    Label = "MDL SDfile (*.sdf)"
                },
                new MsdialAnalysisMassBankRecordExportModel(parameter.ProjectParam, studyContext, evaluator, broker),
            };
            return models;
        }

        public CheckChromatogramsModel? ShowChromatograms(bool tic = false, bool bpc = false, bool highestEic = false) {
            var analysisModel = AnalysisModel;
            if (analysisModel is null) {
                return null;
            }
            if (!analysisModel.EnsureRawDataAvailable("Displaying the TIC, BPC and EIC")) {
                return null;
            }

            var loadChromatogramsUsecase = analysisModel.LoadChromatogramsUsecase();
            loadChromatogramsUsecase.InsertTic = tic;
            loadChromatogramsUsecase.InsertBpc = bpc;
            loadChromatogramsUsecase.InsertHighestEic = highestEic;
            var model = new CheckChromatogramsModel(loadChromatogramsUsecase, analysisModel.AccumulateSpectraUsecase, analysisModel.CompoundSearcher, _storage.Parameter.AdvancedProcessOptionBaseParam, analysisModel.AnalysisFileModel, _broker);
            model.Update();
            return model;
        }


        public Notame Notame {  get; }

        public FragmentQuerySettingModel ShowShowFragmentSearchSettingView() {
            return new FragmentQuerySettingModel(_storage.Parameter.AdvancedProcessOptionBaseParam, AnalysisModel, AlignmentModel);
        }

        public MassqlSettingModel? ShowShowMassqlSearchSettingView(IResultModel model) {
            if (model is null) {
                return null;
            }
            return new MassqlSettingModel(model, _storage.Parameter.AdvancedProcessOptionBaseParam);
        }

        public MscleanrSettingModel? ShowShowMscleanrFilterSettingView() {
            if (AlignmentModel is null) {
                return null;
            }
            return new MscleanrSettingModel(_storage.Parameter, AlignmentModel.Ms1Spots);
        }

        /// <summary>
        /// The "Re-run lipid RT check" settings for the loaded alignment result, or null when none is loaded. The run saves
        /// the result the way the GUI saves it when another result is opened or the project is saved.
        /// </summary>
        public LipidRtCheckSettingModel? ShowLipidRtCheckSettingView() {
            var alignmentModel = AlignmentModel;
            if (alignmentModel is null) {
                return null;
            }
            return new LipidRtCheckSettingModel(_storage.Parameter, alignmentModel.Ms1Spots, _storage.DataBases, alignmentModel.SaveAsync, alignmentModel.UndoManager, alignmentModel.PeakSpotNavigatorModel.RefreshCollectionViews);
        }
    }
}
