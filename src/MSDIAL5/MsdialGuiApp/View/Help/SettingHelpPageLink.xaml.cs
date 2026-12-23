using System.Windows;
using System.Windows.Controls;

namespace CompMs.App.Msdial.View.Help;

/// <summary>Opens the page of the tutorial about the settings page that is shown. A page without settings has no link.</summary>
public partial class SettingHelpPageLink : TextBlock
{
    public SettingHelpPageLink() {
        InitializeComponent();
    }

    public static readonly DependencyProperty SettingProperty = DependencyProperty.Register(
        nameof(Setting), typeof(object), typeof(SettingHelpPageLink),
        new PropertyMetadata(null, (d, e) => ((SettingHelpPageLink)d).ShowPage(e.NewValue)));

    /// <summary>The view model of the settings page that is shown.</summary>
    public object? Setting {
        get => GetValue(SettingProperty);
        set => SetValue(SettingProperty, value);
    }

    private string? _page;

    private void ShowPage(object? setting) {
        _page = setting is not null && SettingHelp.Pages.TryGetValue(setting.GetType(), out var page) ? page : null;
        Visibility = _page is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Hyperlink_Click(object sender, RoutedEventArgs e) {
        if (_page is not null) {
            SettingHelp.Open(_page);
        }
    }
}
