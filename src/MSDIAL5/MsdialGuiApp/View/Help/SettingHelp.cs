using CompMs.App.Msdial.Properties;
using CompMs.App.Msdial.ViewModel.Setting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.App.Msdial.View.Help;

/// <summary>
/// Where the tutorial explains the analysis settings. This is the only place that knows the addresses: the site, the
/// page of each settings page of the program and, in SettingHelpTopics.tsv, the page and the anchor (slug) of each
/// setting. The slugs are web addresses once released, so an existing one is never renamed.
/// </summary>
public static class SettingHelp
{
    private const string TopicsResource = "CompMs.App.Msdial.View.Help.SettingHelpTopics.tsv";

    /// <summary>
    /// The slug of the setting that an element shows. The styles of the settings rows put a <see cref="SettingHelpMark"/>
    /// beside the label of an element that has one.
    /// </summary>
    public static readonly DependencyProperty SlugProperty = DependencyProperty.RegisterAttached(
        "Slug", typeof(string), typeof(SettingHelp), new FrameworkPropertyMetadata(null));

    public static string? GetSlug(DependencyObject element) => (string?)element.GetValue(SlugProperty);

    public static void SetSlug(DependencyObject element, string? value) => element.SetValue(SlugProperty, value);

    internal static string BaseAddress => Resources.TUTORIAL_URI + "parameters/";

    internal static IReadOnlyDictionary<string, SettingHelpTopic> Topics => _topics.Value;
    private static readonly Lazy<IReadOnlyDictionary<string, SettingHelpTopic>> _topics = new(ReadTopics);

    /// <summary>The page of the tutorial for each settings page, by the view model the settings window shows.</summary>
    internal static IReadOnlyDictionary<Type, string> Pages { get; } = new Dictionary<Type, string>
    {
        [typeof(DatasetParameterSettingViewModel)] = "measurement-parameters",
        [typeof(BasicSettingViewModel)] = "basic-settings",
        [typeof(DataCollectionSettingViewModel)] = "data-collection",
        [typeof(GcmsDataCollectionSettingViewModel)] = "data-collection",
        [typeof(PeakDetectionSettingViewModel)] = "peak-detection",
        [typeof(GcmsPeakDetectionSettingViewModel)] = "peak-detection",
        [typeof(DeconvolutionSettingViewModel)] = "spectrum-deconvolution",
        [typeof(GcmsDeconvolutionSettingViewModel)] = "spectrum-deconvolution",
        [typeof(IdentifySettingViewModel)] = "identification",
        [typeof(GcmsIdentificationSettingViewModel)] = "identification",
        [typeof(MassRecalibrationSettingViewModel)] = "mass-recalibration",
        [typeof(AdductIonSettingViewModel)] = "adduct-ion",
        [typeof(AlignmentParameterSettingViewModel)] = "alignment-parameters",
        [typeof(GcmsAlignmentParameterSettingViewModel)] = "alignment-parameters",
        [typeof(MobilitySettingViewModel)] = "mobility-parameters",
        [typeof(IsotopeTrackSettingViewModel)] = "isotope-tracking",
    };

    /// <summary>Opens an address. A test puts its own here, so that no browser starts.</summary>
    internal static Action<Uri> Launcher { get; set; } = OpenInBrowser;

    internal static Uri GetAddress(string page, string? slug = null) => new(BaseAddress + page + ".html" + (slug is null ? string.Empty : "#" + slug));

    internal static void Open(string page, string? slug = null) => Launcher(GetAddress(page, slug));

    // Windows may need seconds to start a browser, so the window does not wait for it. Without an internet connection
    // the browser says so.
    private static void OpenInBrowser(Uri address) {
        Task.Run(() => {
            try {
                using (Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true, })) { }
            }
            catch (Exception) {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                    MessageBox.Show($"The browser could not be opened. The explanation is at{Environment.NewLine}{address.AbsoluteUri}", "Help", MessageBoxButton.OK, MessageBoxImage.Information));
            }
        });
    }

    private static IReadOnlyDictionary<string, SettingHelpTopic> ReadTopics() {
        using var stream = typeof(SettingHelp).Assembly.GetManifestResourceStream(TopicsResource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd()
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(line => line.Split('\t'))
            .ToDictionary(cells => cells[0], cells => new SettingHelpTopic(cells[0], cells[1], cells[2], cells[3]));
    }
}

/// <summary>One setting: its anchor, its page of the tutorial, its label and one sentence that says what it is.</summary>
internal sealed class SettingHelpTopic(string slug, string page, string label, string sentence)
{
    public string Slug { get; } = slug;
    public string Page { get; } = page;
    public string Label { get; } = label;
    public string Sentence { get; } = sentence;
}
