using CompMs.App.Msdial.ViewModel.Setting;
using System.Windows;
using System.Windows.Controls;

namespace CompMs.App.Msdial.View.Setting;

/// <summary>Gives the page of the basic settings its own style in the list of pages.</summary>
public sealed class SettingPageContainerStyleSelector : StyleSelector
{
    public Style? BasicSettingStyle { get; set; }

    public override Style? SelectStyle(object item, DependencyObject container) =>
        item is BasicSettingViewModel ? BasicSettingStyle : base.SelectStyle(item, container);
}
