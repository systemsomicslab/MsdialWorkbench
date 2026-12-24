using CompMs.Common.Enum;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace CompMs.App.Msdial.Model.Setting
{
    public class IsotopeTrackSettingModel : BindableBase {
        private readonly ParameterBase parameter;

        public IsotopeTrackSettingModel(ParameterBase parameter, List<AnalysisFileBean> files, ProcessOption process) {
            System.Diagnostics.Debug.Assert(files.Count > 0);
            this.parameter = parameter;
            AnalysisFiles = files.AsReadOnly();
            IsReadOnly = (process & ProcessOption.Alignment) == 0;
            TrackingIsotopeLabels = parameter.IsotopeTrackingBaseParam.TrackingIsotopeLabels;
            IsotopeTrackingDictionary = parameter.IsotopeTrackingBaseParam.IsotopeTrackingDictionary;
            NonLabeledReference = files.FirstOrDefault(f => f.AnalysisFileId == parameter.IsotopeTrackingBaseParam.NonLabeledReferenceID);
            UseTargetFormulaLibrary = parameter.IsotopeTrackingBaseParam.UseTargetFormulaLibrary;
            IsotopeTextDBFilePath = parameter.ReferenceFileParam.IsotopeTextDBFilePath;
            SetFullyLabeledReferenceFile = parameter.IsotopeTrackingBaseParam.SetFullyLabeledReferenceFile;
            FullyLabeledReference = files.FirstOrDefault(f => f.AnalysisFileId == parameter.IsotopeTrackingBaseParam.FullyLabeledReferenceID);
        }

        public bool IsReadOnly { get; }

        public bool TrackingIsotopeLabels {
            get => trackingIsotopeLabels;
            set => SetProperty(ref trackingIsotopeLabels, value);
        }
        private bool trackingIsotopeLabels;

        public IsotopeTrackingDictionary IsotopeTrackingDictionary { get; }

        public AnalysisFileBean? NonLabeledReference {
            get => nonLabeledReference;
            set => SetProperty(ref nonLabeledReference, value);
        }
        private AnalysisFileBean? nonLabeledReference;

        public bool UseTargetFormulaLibrary {
            get => useTargetFormulaLibrary;
            set => SetProperty(ref useTargetFormulaLibrary, value);
        }
        private bool useTargetFormulaLibrary;

        public string IsotopeTextDBFilePath {
            get => isotopeTextDBFilePath;
            set => SetProperty(ref isotopeTextDBFilePath, value);
        }
        private string isotopeTextDBFilePath = string.Empty;

        public bool SetFullyLabeledReferenceFile {
            get => setFullyLabeledReferenceFile;
            set => SetProperty(ref setFullyLabeledReferenceFile, value);
        }
        public bool setFullyLabeledReferenceFile;

        public AnalysisFileBean? FullyLabeledReference {
            get => fullyLabeledReference;
            set => SetProperty(ref fullyLabeledReference, value);
        }
        private AnalysisFileBean? fullyLabeledReference;

        public ReadOnlyCollection<AnalysisFileBean> AnalysisFiles { get; }

        /// <summary>Why the labels cannot be tracked with these settings; null when they can, or when labels are not tracked.</summary>
        /// <param name="usesRefMatchedPeaksOnly">The setting of the alignment page.</param>
        public string? Problem(bool usesRefMatchedPeaksOnly = false) {
            if (IsReadOnly || !TrackingIsotopeLabels) {
                return null;
            }
            if (usesRefMatchedPeaksOnly) {
                return "Labeled forms match no reference, so they get no spot while 'Do alignment for ref.matched peaks only' is on. Switch it off on the Alignment parameters page.";
            }
            if (NonLabeledReference is null) {
                return "Select the non-labeled reference file.";
            }
            if (SetFullyLabeledReferenceFile && FullyLabeledReference is null) {
                return "Select the fully-labeled reference file.";
            }
            if (SetFullyLabeledReferenceFile && FullyLabeledReference == NonLabeledReference) {
                return "The fully-labeled reference file must be another file than the non-labeled one.";
            }
            return null;
        }

        public void Commit() {
            if (IsReadOnly) {
                return;
            }
            parameter.IsotopeTrackingBaseParam.TrackingIsotopeLabels = TrackingIsotopeLabels;
            parameter.IsotopeTrackingBaseParam.NonLabeledReferenceID = NonLabeledReference?.AnalysisFileId ?? AnalysisFiles.First().AnalysisFileId;
            parameter.IsotopeTrackingBaseParam.UseTargetFormulaLibrary = UseTargetFormulaLibrary;
            parameter.ReferenceFileParam.IsotopeTextDBFilePath = IsotopeTextDBFilePath;
            parameter.IsotopeTrackingBaseParam.SetFullyLabeledReferenceFile = SetFullyLabeledReferenceFile;
            parameter.IsotopeTrackingBaseParam.FullyLabeledReferenceID = FullyLabeledReference?.AnalysisFileId ?? AnalysisFiles.First().AnalysisFileId;
        }
    }
}
