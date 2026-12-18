using CompMs.App.Msdial.Model.Setting;
using CompMs.MsdialCore.DataObj;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Core
{
    internal interface IProjectModel : INotifyPropertyChanged
    {
        IDatasetModel? CurrentDataset { get; set; }

        ObservableCollection<IDatasetModel> Datasets { get; }

        ProjectDataStorage Storage { get; }

        DatasetSettingModel DatasetSettingModel { get; }

        Task SaveAsync();

        /// <summary>True when the dataset on screen has edits that are not saved.</summary>
        bool HasUnsavedChanges { get; }

        Task SaveAsAsync();
    }
}