using CompMs.App.Msdial.ViewModel.Setting;
using System.Windows;
using System.Windows.Controls;

namespace CompMs.App.Msdial.View.Setting;

/// <summary>Gives the pages of the basic settings their own styles in the list of pages.</summary>
public sealed class SettingPageContainerStyleSelector : StyleSelector
{
    public Style? BasicSettingStyle { get; set; }

    public Style? AnnotationStyle { get; set; }

    public override Style? SelectStyle(object item, DependencyObject container) => item switch
    {
        BasicSettingViewModel => BasicSettingStyle,
        IdentifySettingViewModel or GcmsIdentificationSettingViewModel => AnnotationStyle,
        _ => base.SelectStyle(item, container),
    };
}
