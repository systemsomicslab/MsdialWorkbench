using CompMs.App.Msdial.Model.DataObj;
using CompMs.Common.Enum;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.Parameter;

namespace CompMs.App.Msdial.Model.Setting
{
    public interface IPeakDetectionSettingModel {
        bool IsReadOnly { get; }
        void LoadParameter(PeakPickBaseParameter parameter);
        void Commit();
    }

    public sealed class PeakDetectionSettingModel : BindableBase, IPeakDetectionSettingModel
    {

        /// <param name="supportsPeakCleanup">
        /// Whether this analysis mode runs the peak cleanups, which only LC-MS peak spotting does; the settings screen
        /// shows them only then.
        /// </param>
        public PeakDetectionSettingModel(PeakPickBaseParameterModel peakPickBaseParameterModel, ProcessOption process, bool supportsPeakCleanup = false) {
            PeakPickSettingModel = peakPickBaseParameterModel;
            SupportsPeakCleanup = supportsPeakCleanup;
            IsReadOnly = (process & ProcessOption.PeakSpotting) == 0;
        }

        public PeakPickBaseParameterModel PeakPickSettingModel { get; }

        public bool IsReadOnly { get; }

        public bool SupportsPeakCleanup { get; }

        public void Commit() {
            if (IsReadOnly) {
                return;
            }
            PeakPickSettingModel.Commit();
        }

        public void LoadParameter(PeakPickBaseParameter parameter) {
            if (IsReadOnly) {
                return;
            }
            PeakPickSettingModel.LoadParameter(parameter);
        }
    }
}
