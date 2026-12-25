using CompMs.App.Msdial.Model.Core;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.Common.Enum;
using CompMs.Common.DataObj.Property;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialIntegrate.Parser;
using MessagePack;
using Reactive.Bindings.Notifiers;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Setting
{
    internal sealed class MethodSettingModel : BindableBase
    {
        public MethodSettingModel(ProcessOption option, AnalysisFileBeanModelCollection analysisFileBeanModelCollection, AlignmentFileBeanModelCollection alignmentFileModelCollection, IMsdialDataStorage<ParameterBase> storage, Func<MethodSettingModel, IMethodModel, CancellationToken, Task> asyncHandler, FilePropertiesModel fileProperties, StudyContextModel studyContext, IMessageBroker broker) {
            Storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _asyncHandler = asyncHandler;
            _broker = broker;
            settingModelFactory = new MethodSettingModelFactory(analysisFileBeanModelCollection, alignmentFileModelCollection, storage, fileProperties, studyContext, option, broker);
            DataCollectionSettingModel = settingModelFactory.CreateDataCollectionSetting();
            PeakDetectionSettingModel = settingModelFactory.CreatePeakDetectionSetting();
            DeconvolutionSettingModel = settingModelFactory.CreateDeconvolutionSetting();
            IdentifySettingModel = settingModelFactory.CreateIdentifySetting();
            AdductIonSettingModel = settingModelFactory.CreateAdductIonSetting();
            AlignmentParameterSettingModel = settingModelFactory.CreateAlignmentParameterSetting();
            MobilitySettingModel = settingModelFactory.CreateMobilitySetting();
            IsotopeTrackSettingModel = settingModelFactory.CreateIsotopeTrackSetting();
            MassRecalibrationSettingModel = settingModelFactory.CreateMassRecalibrationSetting();
            LinkLadderNoiseSteps();

            Option = option;
            IsReadOnlyPeakPickParameter = !option.HasFlag(ProcessOption.PeakSpotting);
            IsReadOnlyAnnotationParameter = !option.HasFlag(ProcessOption.Identification);
            IsReadOnlyAlignmentParameter = !option.HasFlag(ProcessOption.Alignment);
        }

        public IMsdialDataStorage<ParameterBase> Storage { get; }

        private readonly Func<MethodSettingModel, IMethodModel, CancellationToken, Task> _asyncHandler;
        private readonly IMessageBroker _broker;
        private readonly IMethodSettingModelFactory settingModelFactory;

        public ProcessOption Option {
            get => option;
            set => SetProperty(ref option, value);
        }
        private ProcessOption option;

        public IDataCollectionSettingModel? DataCollectionSettingModel { get; }

        public IPeakDetectionSettingModel? PeakDetectionSettingModel { get; }

        public DeconvolutionSettingModel? DeconvolutionSettingModel { get; }

        public IIdentificationSettingModel? IdentifySettingModel { get; }

        public AdductIonSettingModel? AdductIonSettingModel { get; }

        public IAlignmentParameterSettingModel? AlignmentParameterSettingModel { get; }

        public MobilitySettingModel? MobilitySettingModel { get; }

        public IsotopeTrackSettingModel? IsotopeTrackSettingModel { get; }

        /// <summary>The mass recalibration step; LC-MS only, null for the other methods.</summary>
        public MassRecalibrationSettingModel? MassRecalibrationSettingModel { get; }

        /// <summary>
        /// The two steps of the ladder noise cleanup have their switches on two pages. Switching the first one, at peak
        /// detection, sets the second one, at alignment, as well; that one can then be changed by itself. A project, a
        /// parameter file or a method file sets each as it has it, so that a method file means here what it means in the
        /// Console.
        /// </summary>
        private void LinkLadderNoiseSteps() {
            if (PeakDetectionSettingModel is not PeakDetectionSettingModel { SupportsPeakCleanup: true, IsReadOnly: false } peakDetection
                || AlignmentParameterSettingModel is not AlignmentParameterSettingModel { SupportsLadderNoiseCleanup: true, IsReadOnly: false } alignment) {
                return;
            }
            var peakPick = peakDetection.PeakPickSettingModel;
            peakPick.PropertyChanged += (_, e) => {
                if (e.PropertyName == nameof(peakPick.RemoveLadderNoise) && !_isLoadingParameterFile) {
                    alignment.RemoveLadderNoise = peakPick.RemoveLadderNoise;
                }
            };
        }
        private bool _isLoadingParameterFile;

        public bool IsReadOnlyPeakPickParameter { get; }

        public bool IsReadOnlyAnnotationParameter { get; }

        public bool IsReadOnlyAlignmentParameter { get; }

        public async Task<bool> TryRunAsync(CancellationToken token) {
            if (Option.HasFlag(ProcessOption.PeakSpotting)) {
                // Before anything is committed, so that the project and these settings stay as they are.
                if (RemovedPeakWriter.FindNotReplaceable(Storage.AnalysisFiles, folder: null) is { Count: > 0 } tables) {
                    _broker.Publish(new MessageRequest
                    {
                        Caption = "Peak cleanup",
                        Content = "The list of removed peaks of an earlier run cannot be replaced, because it is open in another program or write-protected. "
                            + "Close it and run again. Nothing was processed." + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, tables),
                        Severity = MessageSeverity.Error,
                    });
                    return false;
                }
                if (DataCollectionSettingModel is null || !DataCollectionSettingModel.TryCommit()) {
                    return false;
                }

                PeakDetectionSettingModel?.Commit();
                DeconvolutionSettingModel?.Commit();
                if (MassRecalibrationSettingModel is not null && !MassRecalibrationSettingModel.TryCommit()) {
                    return false;
                }
            }
            if (Option.HasFlag(ProcessOption.Identification)) {
                if (IdentifySettingModel != null) {
                    if (!IdentifySettingModel.IsReadOnly ) {
                        Storage.DataBases = IdentifySettingModel.Create(Storage.DataBaseMapper);
                        Storage.DataBases.SetDataBaseMapper(Storage.DataBaseMapper);
                    }
                }
                if (!(AdductIonSettingModel is null || AdductIonSettingModel.TryCommit())) {
                    return false;
                }
            }
            if (Option.HasFlag(ProcessOption.Alignment)) {
                if (AlignmentParameterSettingModel is null || !AlignmentParameterSettingModel.TryCommit()) {
                    return false;
                }

                if (!AlignmentParameterSettingModel.ShouldRunAlignment) {
                    Option &= ~ProcessOption.Alignment;
                }
            }
            IsotopeTrackSettingModel?.Commit();
            if (MobilitySettingModel != null && !MobilitySettingModel.TryCommit()) {
                return false;
            }
            var method = settingModelFactory.BuildMethod();
            if (!(_asyncHandler is null)) {
                await _asyncHandler(this, method, token).ConfigureAwait(false);
            }
            return true;
        }

        public void LoadParameter() {
            var request = new OpenFileRequest(LoadParameterFile)
            {
                Title = "Load parameter file",
                Filter = "MS-DIAL analysis settings (*.mdparameter, *.txt)|*.mdparameter;*.txt|Binary parameter files (*.mdparameter)|*.mdparameter|Text method files (*.txt)|*.txt|All files (*.*)|*.*",
            };
            _broker.Publish(request);
        }

        internal void LoadParameterFile(string file) {
            _isLoadingParameterFile = true;
            try {
                if (BinaryAnalysisParameterFile.HasExtension(file)) {
                    using var stream = File.OpenRead(file);
                    ParameterBase parameter;
                    Dictionary<string, bool> adductSelections;
                    using (AdductIon.CaptureSelections(out adductSelections)) {
                        parameter = BinaryAnalysisParameterFile.RequireMode(Storage.LoadParameter(stream), Storage.Parameter.MachineCategory);
                    }
                    DataCollectionSettingModel?.LoadParameter(parameter);
                    PeakDetectionSettingModel?.LoadParameter(parameter.PeakPickBaseParam);
                    DeconvolutionSettingModel?.LoadParameter(parameter.ChromDecBaseParam);
                    IdentifySettingModel?.LoadParameter(parameter);
                    if (AdductIonSettingModel is { IsReadOnly: false } adducts) {
                        var included = parameter.SearchedAdductIons
                            .Where(ion => adductSelections.TryGetValue(ion.AdductIonName, out var selected) && selected)
                            .Select(ion => ion.AdductIonName).ToArray();
                        adducts.LoadSearchedAdducts(parameter.SearchedAdductIons, included);
                    }
                    AlignmentParameterSettingModel?.LoadParameter(parameter);
                    MassRecalibrationSettingModel?.LoadParameter(parameter);
                    var binarySkipped = new List<string>();
                    if (MobilitySettingModel is { IsReadOnly: false } mobility) {
                        if (parameter is CompMs.MsdialImmsCore.Parameter.MsdialImmsParameter imms) {
                            mobility.IonMobilityType = imms.IonMobilityType;
                            if (imms.FileID2CcsCoefficients?.Count > 0 || imms.IsAllCalibrantDataImported) {
                                binarySkipped.Add("CCS calibration coefficients: the current dataset's calibration is retained because saved file IDs may refer to different samples.");
                            }
                        }
                        else if (parameter is CompMs.MsdialLcImMsApi.Parameter.MsdialLcImMsParameter lcimms) {
                            mobility.IonMobilityType = lcimms.IonMobilityType;
                            if (lcimms.FileID2CcsCoefficients?.Count > 0 || lcimms.IsAllCalibrantDataImported) {
                                binarySkipped.Add("CCS calibration coefficients: the current dataset's calibration is retained because saved file IDs may refer to different samples.");
                            }
                        }
                    }
                    if (IsotopeTrackSettingModel is not null) {
                        binarySkipped.Add("Isotope tracking settings and reference files: the current dataset's settings are retained because saved file IDs may refer to different samples.");
                    }
                    if (IdentifySettingModel is IdentifySettingModel) {
                        binarySkipped.Add("Annotation libraries and annotator settings: these are stored in the source project, not in this parameter file.");
                    }
                    binarySkipped.Add("Alignment reference file and alignment execution selection: the current dataset's selections are retained.");
                    if (AlignmentParameterSettingModel is AlignmentParameterSettingModel { IsReadOnly: false } alignment && alignment.AutomaticRtCorrection.IsAvailable) {
                        binarySkipped.Add("Automatic RT correction reference file: the current dataset's selection is retained because saved file IDs may refer to different samples.");
                    }
                    binarySkipped.Add("Project properties, library paths, isotope tracking and other settings outside the analysis settings screen are not imported.");
                    if (IsReadOnlyPeakPickParameter) {
                        binarySkipped.Add("Peak detection and deconvolution: these settings are read-only for the current operation.");
                    }
                    if (IsReadOnlyAlignmentParameter) {
                        binarySkipped.Add("Alignment: these settings are read-only for the current operation.");
                    }
                    if (IsReadOnlyAnnotationParameter) {
                        binarySkipped.Add("Annotation and adduct settings: these settings are read-only for the current operation.");
                    }
                    if (binarySkipped.Count > 0) {
                        _broker.Publish(new MessageRequest {
                            Caption = "Parameter file import",
                            Content = "Some settings were not applied.",
                            Details = string.Join(Environment.NewLine, binarySkipped),
                            Severity = MessageSeverity.Warning,
                        });
                    }
                    return;
                }

                var skipped = MethodFileImport.Apply(file, this);
                if (skipped.Count > 0) {
                    _broker.Publish(new MessageRequest {
                        Caption = "Method file import",
                        Content = "Some settings were not applied.",
                        Details = string.Join(Environment.NewLine, skipped),
                        Severity = MessageSeverity.Warning,
                    });
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is MessagePackSerializationException) {
                _broker.Publish(new MessageRequest {
                    Caption = "Could not load parameter file",
                    Content = ex.Message,
                    Severity = MessageSeverity.Error,
                });
            }
            finally {
                _isLoadingParameterFile = false;
            }
        }
    }
}
