using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.App.Msdial.ViewModel.Setting.Tests;
using CompMs.Common.Enum;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Setting.Tests;

/// <summary>Opens the settings window of a project with invented files, and reads and uses it as a person does.</summary>
internal static class SettingDialogDriver
{
    /// <summary>Shows the page "Peaks" of a project of this kind, or its first page where the project has no basic settings.</summary>
    public static void OnBasicPage(MachineCategory category, TargetOmics omics, Action<Window, ProcessSettingViewModel> check, ProcessOption option = ProcessOption.All) =>
        OnPage(category, omics, method => method.SettingViewModels[0], check, option);

    /// <summary>Shows the page "Annotation" of a project of this kind.</summary>
    public static void OnAnnotationPage(MachineCategory category, TargetOmics omics, Action<Window, ProcessSettingViewModel> check, ProcessOption option = ProcessOption.All) =>
        OnPage(category, omics, method => method.SettingViewModels.Single(page => page is IdentifySettingViewModel or GcmsIdentificationSettingViewModel), check, option);

    /// <summary>Shows the page "Annotation" of a project that is made in the window itself, with the values a user starts from, or of its re-analysis.</summary>
    public static void OnAnnotationPageOf(Func<SettingWindowTestProject> create, Action<Window, ProcessSettingViewModel> check, ProcessOption? reanalysis = null) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            Application.ResourceAssembly = typeof(ProjectSettingDialog).Assembly;
            using var project = create();
            using var again = reanalysis is { } option ? project.OpenAgain(option) : null;
            var wizard = again ?? project.Window;
            var window = new ProjectSettingDialog { DataContext = wizard, };
            try {
                window.Show();
                Update(window);
                if (again is null) {
                    // The project was made in one step of the dispatcher; the window tells its changes only now, as after a step back.
                    wizard.SelectedSettingViewModel.Value = wizard.DatasetSettingViewModel.Value!.SettingViewModels.Last();
                    Update(window);
                    Press(window, "Next");
                }
                wizard.MoveToIdentificationSetting();
                Update(window);
                check(window, wizard);
            }
            finally {
                window.Close();
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static void OnPage(MachineCategory category, TargetOmics omics, Func<MethodSettingViewModel, ISettingViewModel> page, Action<Window, ProcessSettingViewModel> check, ProcessOption option) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            // The window names its style files without an assembly.
            Application.ResourceAssembly = typeof(ProjectSettingDialog).Assembly;
            var file = Path.GetTempFileName();
            var broker = new MessageBroker();
            var dataset = new DatasetSettingModel(option != ProcessOption.All, new ProjectDataStorage(new ProjectParameter(DateTime.Now, Path.GetTempPath(), "sample.mdproject")), _ => { }, broker);
            var project = new ProjectSettingModel(_ => Task.CompletedTask, broker);
            project.ProjectParameterSettingModel.ProjectFolderPath = Path.GetTempPath();
            using var wizard = new ProcessSettingViewModel(project, dataset, BasicSettingTestProject.Create(category, omics, option));
            dataset.DatasetFileSettingModel.SetFiles([file]);
            var window = new ProjectSettingDialog { DataContext = wizard, };
            try {
                window.Show();
                wizard.SelectedSettingViewModel.Value = page(wizard.MethodSettingViewModel.Value!);
                Update(window);
                check(window, wizard);
            }
            finally {
                window.Close();
                File.Delete(file);
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    public static void Show<TPage>(Window window, ProcessSettingViewModel wizard) where TPage : ISettingViewModel {
        List(window).SelectedItem = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<TPage>().Single();
        Update(window);
    }

    public static ListBox List(Window window) => Visible<ListBox>(window).First(list => list.Items.Contains(((ProcessSettingViewModel)window.DataContext).SelectedSettingViewModel.Value));

    public static string[] Labels(Window window) => Visible<ListBoxItem>(List(window)).Select(item => (string)Visible<Label>(item).Single().Content).ToArray();

    /// <summary>The rows of the page "Peaks", or those on top of the page "Annotation".</summary>
    public static LabeledContent[] Rows(Window window) =>
        Visible<BasicSettingView>(window).Concat<DependencyObject>(Visible<AnnotationSettingView>(window).Select(view => (DependencyObject)view.FindName("Rows")))
            .SelectMany(Visible<LabeledContent>).ToArray();

    /// <summary>The part of the page "Annotation" that has every setting.</summary>
    public static Expander AllSettings(Window window) => Visible<Expander>(window).Single(expander => AutomationProperties.GetAutomationId(expander) == "Expander_AllAnnotationSettings");

    public static void Expand(Window window, bool isExpanded = true) {
        AllSettings(window).IsExpanded = isExpanded;
        Update(window);
    }

    /// <summary>Adds a library as the page does it, and waits for its annotation method, which follows a moment later.</summary>
    public static void AddLibrary(Window window, ProcessSettingViewModel wizard, string path) {
        var page = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        var count = page.AnnotatorViewModels.Count;
        // The page starts to look for new libraries a tenth of a second after it is made.
        WaitFor(window, () => false, 300);
        page.AddDataBase(path);
        Assert.IsTrue(WaitFor(window, () => page.AnnotatorViewModels.Count > count), "The annotation method follows.");
    }

    public static bool WaitFor(Window window, Func<bool> condition, int milliseconds = 5000) {
        var clock = Stopwatch.StartNew();
        do {
            Update(window);
            if (condition()) {
                return true;
            }
            Thread.Sleep(20);
        } while (clock.ElapsedMilliseconds < milliseconds);
        return false;
    }

    public static string[] Texts(Window window) => Visible<TextBlock>(window).Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text).ToArray();

    /// <summary>What a person can do now, in the words of the page "Annotation"; empty while something has to be done there first.</summary>
    public static string RunHint(Window window) => Visible<TextBlock>(window).SingleOrDefault(text => AutomationProperties.GetAutomationId(text) == "TextBlock_RunHint")?.Text ?? string.Empty;

    public static bool SaysEnough(Window window) => RunHint(window).StartsWith("This is enough to run:");

    public static bool SaysNoLibrary(Window window) => RunHint(window).StartsWith("You can run without a library, but then no ");

    public static TextBox Box(Window window, string id) => Visible<TextBox>(window).Single(box => AutomationProperties.GetAutomationId(box) == id);

    public static Button Button(Window window, string name) => Visible<Button>(window).Single(button => Equals(button.Content, name));

    public static void Type(TextBox box, string text) {
        box.Text = text;
        box.GetBindingExpression(TextBox.TextProperty).UpdateSource();
        Update(Window.GetWindow(box));
    }

    public static void Press(Window window, string name) {
        ((IInvokeProvider)new ButtonAutomationPeer(Button(window, name)).GetPattern(PatternInterface.Invoke)).Invoke();
        Update(window);
    }

    public static void Choose(Window window, string name) {
        ((ISelectionItemProvider)new RadioButtonAutomationPeer(Visible<RadioButton>(window).Single(button => Equals(button.Content, name))).GetPattern(PatternInterface.SelectionItem)).Select();
        Update(window);
    }

    public static void Update(Window window) {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    public static IEnumerable<T> Visible<T>(DependencyObject root) where T : UIElement {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T { IsVisible: true } element) {
                yield return element;
            }
            foreach (var descendant in Visible<T>(child)) {
                yield return descendant;
            }
        }
    }
}
