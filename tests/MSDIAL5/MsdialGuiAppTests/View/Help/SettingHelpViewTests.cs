using CompMs.App.Msdial.Lipidomics;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.View.Setting;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Query;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.DataObj;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.DataObj;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.DataObj;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Help.Tests;

/// <summary>
/// The settings window as a person sees it, with every part of its pages open: each setting has one help mark, the mark
/// works where the setting is switched off, and no row is taller for it. No test starts a browser.
/// </summary>
[TestClass]
public class SettingHelpViewTests
{
    // Not settings of the analysis: where the project is, what describes the study, and the boxes that add one mass to
    // the exclusion list, which has a mark itself.
    private static readonly string[] _withoutMark = [
        "Project folder:", "Project name:",
        "Instrument type:", "MassBank style:", "Instrument:", "Authors:", "License:", "Collision energy:", "Comment:",
        "Mass:", "Tolerance:",
    ];

    private static readonly (string, TargetOmics)[] _projects = [
        ("LC-MS", TargetOmics.Metabolomics), ("LC-MS", TargetOmics.Lipidomics), ("LC-MS", TargetOmics.Proteomics),
        ("DIMS", TargetOmics.Metabolomics), ("IMMS", TargetOmics.Metabolomics), ("LC-IM-MS", TargetOmics.Metabolomics),
        ("GC-MS", TargetOmics.Metabolomics), ("GC-MS, RT", TargetOmics.Metabolomics),
    ];

    [TestMethod]
    [TestCategory("UI")]
    public void EverySettingHasOneHelpMark() {
        var shown = new HashSet<string>();
        foreach (var (mode, omics) in _projects) {
            OnSettingsWindow(mode, omics, (window, page) => {
                var name = $"{mode}, {omics}, {page.GetType().Name}";
                var marks = Marks(window);
                // The page "Annotation" has a few of its settings twice: on top, and in the part with every setting.
                var top = Descendants(window).OfType<AnnotationSettingView>().SelectMany(view => Marks((DependencyObject)view.FindName("Rows"))).ToArray();
                var others = marks.Except(top).Select(mark => mark.Slug).ToArray();
                CollectionAssert.AllItemsAreUnique(others, name);
                CollectionAssert.AllItemsAreUnique(top.Select(mark => mark.Slug).ToArray(), name);
                shown.UnionWith(marks.Select(mark => mark.Slug!));

                if (page is MobilitySettingViewModel) return; // The mobility page is not covered yet.
                if (mode.StartsWith("GC-MS") && page is not BasicSettingViewModel) return; // Nor are the other pages of GC-MS.
                CollectionAssert.IsSubsetOf(top.Select(mark => mark.Slug).ToArray(), others, name);
                // One row on top has the tolerance beside its check box, with a mark of its own.
                var missing = Settings(window).Where(setting => setting.Marks != (setting.Label == "Use retention time for filtering:" ? 2 : 1)).Select(setting => setting.Label);
                // On the basic settings every row has a mark: "Instrument" is a setting there, not a note about the study.
                Assert.AreEqual(string.Empty, string.Join(", ", missing.Except(page is BasicSettingViewModel ? [] : _withoutMark)), $"{name}: settings without a help mark. Add them to SettingHelpTopics.tsv and set help:SettingHelp.Slug on their rows.");
            });
        }
        OnWindowsOpenedFromThePages(window => shown.UnionWith(Marks(window).Select(mark => mark.Slug!)));

        Assert.AreEqual(string.Empty, string.Join(", ", SettingHelp.Topics.Keys.Except(shown)), "entries of the list that no page shows");
    }

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(12d)]
    [DataRow(18d)]
    public void AMarkIsVisibleAndOpensItsAnchorAlsoWhereTheSettingIsSwitchedOff(double fontSize) {
        var opened = new List<Uri>();
        var launcher = SettingHelp.Launcher;
        SettingHelp.Launcher = opened.Add;
        try {
            var offCount = 0;
            OnSettingsWindow("LC-MS", TargetOmics.Metabolomics, (window, page) => {
                foreach (var mark in Marks(window)) {
                    mark.BringIntoView();
                    window.UpdateLayout();
                    var center = mark.TranslatePoint(new Point(mark.ActualWidth / 2, mark.ActualHeight / 2), window);
                    Assert.IsTrue(window.InputHitTest(center) is DependencyObject hit && mark.IsAncestorOf(hit), $"{mark.Slug} is covered or cut off");
                    Assert.IsTrue(mark.Focusable && mark.IsTabStop, $"{mark.Slug} is not reached with the keyboard");

                    var peer = new ButtonAutomationPeer(mark);
                    StringAssert.StartsWith(peer.GetName(), "About ");
                    Assert.AreEqual(SettingHelp.Topics[mark.Slug!].Sentence, mark.ToolTip);
                    offCount += mark.Parent is UIElement { IsEnabled: false } ? 1 : 0;

                    opened.Clear();
                    ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                    Update(window);
                    Assert.AreEqual(
                        $"https://systemsomicslab.github.io/msdial5tutorial/parameters/{SettingHelpTests.TutorialPages[mark.Slug!]}.html#{mark.Slug}",
                        opened.Single().AbsoluteUri);
                }
            }, fontSize);
            Assert.AreNotEqual(0, offCount, "the pages have settings that are switched off");
        }
        finally {
            SettingHelp.Launcher = launcher;
        }
    }

    [TestMethod]
    [TestCategory("UI")]
    public void TheMarksMakeNoRowTaller() {
        foreach (var (mode, omics) in _projects) {
            OnSettingsWindow(mode, omics, (window, page) => {
                var boxes = Descendants(window).OfType<Control>()
                    .Where(box => box is TextBox or ComboBox or ToggleButton or GroupBox or DataGrid && box.IsVisible)
                    .ToArray();
                string Rows() => string.Join(Environment.NewLine, boxes.Select(box => $"{box}: from {box.TranslatePoint(new Point(), window).Y:F2}, {box.ActualHeight:F2} high"));

                var with = Rows();
                foreach (var mark in Marks(window)) {
                    mark.Slug = null;
                }
                Update(window);
                Assert.AreEqual(Rows(), with, $"{mode}, {page.GetType().Name}");
            });
        }
    }

    [TestMethod]
    [TestCategory("UI")]
    public void AboutThisPageOpensThePageThatIsShown() {
        var opened = new List<Uri>();
        var launcher = SettingHelp.Launcher;
        SettingHelp.Launcher = opened.Add;
        try {
            var expected = new Queue<string>([
                "measurement-parameters", "basic-settings", "identification", "data-collection", "peak-detection", "spectrum-deconvolution",
                "mass-recalibration", "adduct-ion", "alignment-parameters", "isotope-tracking",
            ]);
            OnSettingsWindow("LC-MS", TargetOmics.Metabolomics, (window, page) => {
                var link = Descendants(window).OfType<SettingHelpPageLink>().Single();
                Assert.IsTrue(link.IsVisible);
                var hyperlink = link.Inlines.OfType<Hyperlink>().Single();
                ((IInvokeProvider)new HyperlinkAutomationPeer(hyperlink).GetPattern(PatternInterface.Invoke)).Invoke();
                Update(window);
                Assert.AreEqual($"https://systemsomicslab.github.io/msdial5tutorial/parameters/{expected.Dequeue()}.html", opened.Last().AbsoluteUri);

                link.SetCurrentValue(SettingHelpPageLink.SettingProperty, null);
                Assert.IsFalse(link.IsVisible, "a page without settings has no link");
            });
            Assert.AreEqual(0, expected.Count);
        }
        finally {
            SettingHelp.Launcher = launcher;
        }
    }

    [TestMethod]
    [TestCategory("UI")]
    public void InTheRtCorrectionWindowAMarkFollowsItsSettingInTheTabOrder() {
        var settings = new Dictionary<string, string>();
        OnWindowsOpenedFromThePages(window => {
            if (window is not RetentionTimeCorrectionWinLegacy) return;
            foreach (var mark in Marks(window).Where(mark => mark.Slug != "rt-standards-table")) {
                // The controls of the window have no tab index, so Tab follows the order of the children.
                var children = ((Panel)mark.Parent).Children;
                var before = (FrameworkElement)children[children.IndexOf(mark) - 1];
                Assert.IsTrue(before is ComboBox or TextBox or CheckBox, $"{mark.Slug} follows a {before.GetType().Name}");
                Assert.AreEqual(Middle(before), Middle(mark), 5d, $"{mark.Slug} follows the setting of another row, {before.Name}");
                settings.Add(before.Name, mark.Slug!);

                double Middle(FrameworkElement element) => element.TranslatePoint(new Point(0, element.ActualHeight / 2), window).Y;
            }
        });
        Assert.AreEqual(7, settings.Count);
    }

    [TestMethod]
    public void ASettingWithoutAnEntryHasNoMark() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var mark = new SettingHelpMark();
            Assert.AreEqual(Visibility.Collapsed, mark.Visibility);
            mark.Slug = "no-such-setting";
            Assert.AreEqual(Visibility.Collapsed, mark.Visibility);
            mark.Slug = "minimum-peak-height";
            Assert.AreEqual(Visibility.Visible, mark.Visibility);
            Assert.AreEqual("About Minimum peak height", AutomationProperties.GetName(mark));
        });
    }

    private static SettingHelpMark[] Marks(DependencyObject root) => Descendants(root).OfType<SettingHelpMark>().Where(mark => mark.IsVisible).ToArray();

    /// <summary>What a page shows as one setting, with its marks: a row with a label, a check box with its text, or a group of choices.</summary>
    private static IEnumerable<(string Label, int Marks)> Settings(DependencyObject root) {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { IsVisible: false } or DataGrid) continue;
            var label = child switch
            {
                LabeledContent row => row.PrependLabel as string,
                LabeledBar row => TextOf(row.Label),
                ExecutableBar row => TextOf(row.Label),
                CheckBox or RadioButton => TextOf(((ContentControl)child).Content),
                _ => null,
            };
            if (string.IsNullOrEmpty(label)) {
                foreach (var inner in Settings(child)) {
                    yield return inner;
                }
            }
            else if (child is not ToggleButton) {
                yield return (label!, Marks(child).Length);
            }
            else if (child is CheckBox && Marks(VisualTreeHelper.GetParent(child)) is { Length: 1 }) {
                yield return (label!, 1);
            }
            else {
                // One of the choices of a group, which has its mark beside its header.
                var group = child;
                while (group is not GroupBox) {
                    group = VisualTreeHelper.GetParent(group);
                }
                yield return (label!, Marks(group).Count(mark => !((Visual)((GroupBox)group).Content).IsAncestorOf(mark)));
            }
        }
    }

    private static string TextOf(object? content) => content switch
    {
        string text => text,
        ContentControl { Content: { } inner } => TextOf(inner),
        Panel panel => string.Concat(panel.Children.OfType<ContentControl>().Where(child => child is not SettingHelpMark).Select(TextOf)),
        _ => string.Empty,
    };

    internal static void OnSettingsWindow(string mode, TargetOmics omics, Action<Window, ISettingViewModel> check, double fontSize = 12d) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            // The window names its style files without an assembly.
            Application.ResourceAssembly = typeof(ProjectSettingDialog).Assembly;
            var date = new DateTime(2026, 12, 23);
            using var measurement = new DatasetParameterSettingViewModel(new DatasetParameterSettingModel(date, new DatasetFileSettingModel(date), _ => { }, new MessageBroker()), Observable.Return(true));
            var model = CreateModel(mode, omics);
            if (model.IdentifySettingModel is IdentifySettingModel identifyModel) {
                AddLibrary(identifyModel, omics);
            }
            using var method = new MethodSettingViewModel(model, Observable.Return(true));
            if (method.SettingViewModels.OfType<IdentifySettingViewModel>().SingleOrDefault() is { } identify) {
                identify.DataBaseViewModel.Value = identify.DataBaseViewModels.Last();
                identify.AnnotatorViewModel.Value = identify.AnnotatorViewModels.Last();
            }

            var wizard = new Wizard(measurement, method);
            var window = new ProjectSettingDialog { DataContext = wizard, FontSize = fontSize, Height = 1400, ShowActivated = false, };
            try {
                window.Show();
                foreach (var page in new ISettingViewModel[] { measurement }.Concat(method.SettingViewModels)) {
                    wizard.SelectedSettingViewModel.Value = page;
                    Update(window);
                    // Some of them are inside others.
                    while (Descendants(window).OfType<Expander>().Where(expander => !expander.IsExpanded).ToArray() is { Length: > 0 } closed) {
                        Array.ForEach(closed, expander => expander.IsExpanded = true);
                        Update(window);
                    }
                    check(window, page);
                }
            }
            finally {
                window.Close();
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    /// <summary>The windows that a button or a check box of a page opens.</summary>
    internal static void OnWindowsOpenedFromThePages(Action<Window> check) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            Application.ResourceAssembly = typeof(ProjectSettingDialog).Assembly;
            using var lipids = new LipidDbSetVM(new LipidQueryBean(), IonMode.Positive);
            var correction = new RetentionTimeCorrectionWinLegacy(CreateFiles(), new MsdialLcmsParameter());
            // It asks a question when it closes, which would wait for an answer here.
            correction.Closing -= (CancelEventHandler)Delegate.CreateDelegate(typeof(CancelEventHandler), correction, "Window_Closing");
            foreach (var window in new Window[] { correction, new LipidDbSetWindow { DataContext = lipids, }, new EnzymeSettingWin(), new ModificationSettingWin(), }) {
                window.ShowActivated = false;
                try {
                    window.Show();
                    Update(window);
                    check(window);
                }
                finally {
                    window.Close();
                }
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static void Update(Window window) {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static List<AnalysisFileBean> CreateFiles() => [
        new() { AnalysisFileId = 0, AnalysisFileName = "sample" },
        new() { AnalysisFileId = 1, AnalysisFileName = "second sample" },
    ];

    private static MethodSettingModel CreateModel(string mode, TargetOmics omics) {
        var files = CreateFiles();
        IMsdialDataStorage<ParameterBase> storage = mode switch
        {
            "LC-MS" => new MsdialLcmsDataStorage { AnalysisFiles = files, MsdialLcmsParameter = new MsdialLcmsParameter() },
            "DIMS" => new MsdialDimsDataStorage { AnalysisFiles = files, MsdialDimsParameter = new MsdialDimsParameter() },
            "IMMS" => new MsdialImmsDataStorage { AnalysisFiles = files, MsdialImmsParameter = new MsdialImmsParameter() },
            "LC-IM-MS" => new MsdialLcImMsDataStorage { AnalysisFiles = files, MsdialLcImMsParameter = new MsdialLcImMsParameter() },
            "GC-MS" => new MsdialGcmsDataStorage { AnalysisFiles = files, MsdialGcmsParameter = new MsdialGcmsParameter { RetentionType = RetentionType.RI } },
            "GC-MS, RT" => new MsdialGcmsDataStorage { AnalysisFiles = files, MsdialGcmsParameter = new MsdialGcmsParameter { RetentionType = RetentionType.RT } },
            _ => throw new ArgumentException(mode),
        };
        storage.Parameter.ProjectParam.TargetOmics = omics;
        storage.Parameter.ProjectParam.ProjectFolderPath = Path.GetTempPath();
        return new MethodSettingModel(ProcessOption.All, new AnalysisFileBeanModelCollection(files), new AlignmentFileBeanModelCollection([], files),
            storage, (_, _, _) => Task.CompletedTask,
            new FilePropertiesModel(storage.Parameter.ProjectParam), new StudyContextModel(storage.Parameter.ProjectParam), new MessageBroker());
    }

    /// <summary>A library with its annotation method; the page shows most of its settings only then.</summary>
    private static void AddLibrary(IdentifySettingModel model, TargetOmics omics) {
        var library = model.AddDataBase();
        (library.DataBasePath, library.DBSource) = omics switch
        {
            TargetOmics.Lipidomics => ("library.lbm2", DataBaseSource.Lbm),
            TargetOmics.Proteomics => ("library.fasta", DataBaseSource.Fasta),
            _ => ("library.msp", DataBaseSource.Msp),
        };
        library.DataBaseID = "library";
        model.AddAnnotator(library);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root) {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) {
                yield return descendant;
            }
        }
    }

    /// <summary>What the settings window binds to, with the pages of one project in place of the wizard's steps.</summary>
    private sealed class Wizard(DatasetParameterSettingViewModel measurement, MethodSettingViewModel method)
    {
        public ReactivePropertySlim<object?> ProjectSettingViewModel { get; } = new();
        public ReactivePropertySlim<Group> DatasetSettingViewModel { get; } = new(new Group(measurement));
        public ReactivePropertySlim<MethodSettingViewModel> MethodSettingViewModel { get; } = new(method);
        public ReactivePropertySlim<ISettingViewModel?> SelectedSettingViewModel { get; } = new();
    }

    private sealed class Group(ISettingViewModel page)
    {
        public ObservableCollection<ISettingViewModel> SettingViewModels { get; } = [ page ];
    }
}
