using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CompMs.App.Msdial.View.Help;

/// <summary>
/// The small "?" beside an analysis setting. It shows one sentence as its tool tip and opens the setting's explanation
/// in the tutorial. It takes the space of one character in the row of the setting.
/// </summary>
public partial class SettingHelpMark : Button
{
    static SettingHelpMark() {
        // A panel that is switched off switches off everything in it, but what a setting means is asked before it is switched on.
        IsEnabledProperty.OverrideMetadata(typeof(SettingHelpMark), new FrameworkPropertyMetadata(true, null, (_, value) => value));
        // A setting without an entry in the list has no mark rather than a link that leads nowhere.
        VisibilityProperty.OverrideMetadata(typeof(SettingHelpMark), new FrameworkPropertyMetadata(Visibility.Visible, null, (d, value) => ((SettingHelpMark)d)._topic is null ? Visibility.Collapsed : value));
    }

    public SettingHelpMark() {
        InitializeComponent();
        CoerceValue(VisibilityProperty);
    }

    public static readonly DependencyProperty SlugProperty = DependencyProperty.Register(
        nameof(Slug), typeof(string), typeof(SettingHelpMark), new PropertyMetadata(null, OnSettingChanged));

    public string? Slug {
        get => (string?)GetValue(SlugProperty);
        set => SetValue(SlugProperty, value);
    }

    private SettingHelpTopic? _topic;

    protected override void OnClick() {
        base.OnClick();
        if (_topic is not null) {
            SettingHelp.Open(_topic.Page, _topic.Slug);
        }
    }

    private static void OnSettingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        ((SettingHelpMark)d).ShowTopic();
    }

    private void ShowTopic() {
        _topic = Slug is { } slug && SettingHelp.Topics.TryGetValue(slug, out var topic) ? topic : null;
        if (_topic is not null) {
            AutomationProperties.SetName(this, "About " + _topic.Label);
            AutomationProperties.SetAutomationId(this, "Help_" + _topic.Slug);
            ToolTip = _topic.Sentence;
        }
        CoerceValue(VisibilityProperty);
    }
}
