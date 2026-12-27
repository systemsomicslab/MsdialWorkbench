using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.ViewModel.DataObj;
using Reactive.Bindings;
using System;
using System.ComponentModel;

namespace CompMs.App.Msdial.ViewModel.Setting
{
    public interface IAnnotatorSettingViewModel : IDisposable, INotifyPropertyChanged
    {
        IAnnotatorSettingModel Model { get; }
        MsRefSearchParameterBaseViewModel ParameterViewModel { get; }
        ReactiveProperty<string> AnnotatorID { get; }
        ReadOnlyReactivePropertySlim<bool> ObserveHasErrors { get; }
    }

    public interface IAnnotatorSettingViewModelFactory
    {
        IAnnotatorSettingViewModel Create(IAnnotatorSettingModel model);
    }
}
