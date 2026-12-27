using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.App.Msdial.UiTests.Infrastructure
{
    /// <summary>
    /// The steps of the standard workflow that several tests share: create and process a project,
    /// wait for its results, load it again, look at it, save it, and export the alignment.
    /// </summary>
    internal static class Workflow
    {
        public const string ProjectTitle = "uitest";
        public const string WizardTitle = "Setting project parameters";
        private const string FileDialogTitle = "Import analysis files";
        private const string ProjectDialogTitle = "Import a project file";
        public const string ExportDialogTitle = "Alignment result export";
        // The windows the alignment's peak curation opens, by the start of their titles.
        public const string SampleTableTitle = "Chromatograms in an aligned spot";
        public const string ManualPeakEditorTitle = "Chromatogram manual peak picking viewer";

        public static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan ProcessingTimeout = TimeSpan.FromMinutes(30);

        /// <summary>
        /// Goes through the project wizard and presses Run.
        /// </summary>
        /// <param name="onMeasurementPage">
        /// Anything more to set on the "Measurement parameters" page, after the data type and
        /// polarity, such as the project metadata.
        /// </param>
        /// <param name="beforeRun">
        /// Anything more to set on the later pages (see <see cref="ShowWizardPage"/>) before Run.
        /// </param>
        /// <param name="onFilesPage">
        /// Anything more to set on the "Raw measurement files" page once the files are listed,
        /// such as their types and classes.
        /// </param>
        public static void CreateProjectAndRun(MsdialSession session, RawDataset dataset, string work, bool dragAndDrop, Action<Window>? onMeasurementPage = null, Action<Window>? beforeRun = null, Action<Window>? onFilesPage = null) {
            session.Press(session.ById(session.MainWindow, "Button_NewProject").AsButton(), "New project");
            var wizard = session.WaitForDialog(WizardTitle, DialogTimeout);

            session.ById(wizard, "TextBox_ProjectTitle", WizardTitle).AsTextBox().Enter(ProjectTitle);
            session.ById(wizard, "TextBox_ProjectFolderPath", WizardTitle).AsTextBox().Enter(work);
            Next(session, wizard);

            var fileList = session.ById(wizard, "Datagrid_AnalysisFileProperties", WizardTitle);
            if (dragAndDrop) {
                session.DragFromExplorer(work, dataset.Files, wizard, fileList, WizardTitle);
            }
            else {
                session.Press(session.ById(wizard, "Button_AnalysisFilePathsSelect", WizardTitle).AsButton(), "Browse analysis files", WizardTitle);
                session.ChooseFiles(session.WaitForDialog(FileDialogTitle, DialogTimeout, WizardTitle), work, dataset.Files.ToArray());
            }
            session.WaitFor("the analysis files being listed",
                () => fileList.FindAllChildren(cf => cf.ByControlType(ControlType.DataItem)).Length == dataset.Files.Count ? wizard : null,
                DialogTimeout,
                title => title == WizardTitle);
            onFilesPage?.Invoke(wizard);
            Next(session, wizard);

            var polarity = dataset.Polarity == Polarity.Positive ? "RadioButton_PositiveMode" : "RadioButton_NegativeMode";
            foreach (var id in new[] { "RadioButton_CentroidMode", "RadioButton_CentroidModeMS2", polarity }) {
                session.ById(wizard, id, WizardTitle).AsRadioButton().IsChecked = true;
            }
            onMeasurementPage?.Invoke(wizard);
            Next(session, wizard); // Peaks

            session.ById(wizard, "TextBox_MinimumPeakHeight", WizardTitle).AsTextBox().Enter(dataset.MinimumPeakHeight.ToString());
            beforeRun?.Invoke(wizard);
            session.Press(session.ButtonNamed(wizard, "Run", WizardTitle), "Run", WizardTitle);
        }

        /// <summary>
        /// Opens a page of the project wizard by its name in the list on the left ("Annotation",
        /// "Alignment parameters", ...), as a user jumps to it.
        /// </summary>
        public static void ShowWizardPage(MsdialSession session, Window wizard, string page) {
            var item = session.WaitFor($"finding the '{page}' page of the project settings",
                () => wizard.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
                    .FirstOrDefault(listItem => listItem.FindFirstDescendant(cf => cf.ByName(page)) is not null)?.AsListBoxItem(),
                Controls.FindTimeout,
                title => title == WizardTitle);
            item.Select();
            session.Settle($"opening the '{page}' page of the project settings", WizardTitle);
        }

        /// <summary>Opens the annotation page of the project wizard with the part that has every setting.</summary>
        public static void ShowAllAnnotationSettings(MsdialSession session, Window wizard) {
            ShowWizardPage(session, wizard, "Annotation");
            session.ById(wizard, "Expander_AllAnnotationSettings", WizardTitle).Patterns.ExpandCollapse.Pattern.Expand();
            session.Settle("opening all annotation settings", WizardTitle);
        }

        private static void Next(MsdialSession session, Window wizard) {
            session.Press(session.ButtonNamed(wizard, "Next", WizardTitle), "Next", WizardTitle);
            session.Settle("moving to the next page of the project settings", WizardTitle);
        }

        /// <summary>
        /// Waits for the results view: the main window names the dataset and lists every file
        /// and, when there is one, the alignment. Only the progress dialogs may be open meanwhile;
        /// anything else, such as "No peak information", fails the test.
        /// </summary>
        public static void WaitForResults(MsdialSession session, RawDataset dataset, string step) {
            session.WaitFor(step,
                () => session.MainWindow.Title.StartsWith("Dataset:")
                    && ItemCount(session, "ListBox_FileName") == dataset.Files.Count
                    && (!HasAlignment(dataset) || ItemCount(session, "ListBox_AlignedFiles") > 0)
                    ? session.MainWindow
                    : null,
                ProcessingTimeout,
                title => title.StartsWith("Progress"));
            session.Settle($"showing the results after {step}");
        }

        // Alignment needs more than one file to align.
        public static bool HasAlignment(RawDataset dataset) => dataset.Files.Count > 1;

        private static int ItemCount(MsdialSession session, string listId) {
            return session.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(listId))?.AsListBox().Items.Length ?? 0;
        }

        public static void LoadProject(MsdialSession session, RawDataset dataset, string projectFile) {
            session.Press(session.ById(session.MainWindow, "Button_LoadProject").AsButton(), "Load project");
            session.ChooseFiles(session.WaitForDialog(ProjectDialogTitle, DialogTimeout), Path.GetDirectoryName(projectFile)!, Path.GetFileName(projectFile));
            WaitForResults(session, dataset, "loading the project");
        }

        /// <summary>
        /// Loads an existing project, one with any number of files and alignments, and waits until
        /// the main window names its dataset and lists its files and alignments. Unlike
        /// <see cref="LoadProject"/> it needs no <see cref="RawDataset"/> to know how many to expect.
        /// </summary>
        public static void OpenProject(MsdialSession session, string projectFile) {
            session.Press(session.ById(session.MainWindow, "Button_LoadProject").AsButton(), "Load project");
            session.ChooseFiles(session.WaitForDialog(ProjectDialogTitle, DialogTimeout), Path.GetDirectoryName(Path.GetFullPath(projectFile))!, Path.GetFileName(projectFile));
            session.WaitFor("loading the project",
                () => session.MainWindow.Title.StartsWith("Dataset:")
                    && ItemCount(session, "ListBox_FileName") > 0
                    && ItemCount(session, "ListBox_AlignedFiles") > 0
                    ? session.MainWindow
                    : null,
                ProcessingTimeout,
                title => title.StartsWith("Progress"));
            session.Settle("showing the loaded project");
        }

        /// <summary>
        /// Opens every analysis file and then the alignment the way the navigator opens them, by
        /// double-clicking: selecting an item only highlights it and loads nothing.
        /// </summary>
        public static void BrowseResults(MsdialSession session, RawDataset dataset) {
            var files = session.ById(session.MainWindow, "ListBox_FileName").AsListBox();
            foreach (var item in files.Items) {
                Open(session, item, $"opening the analysis file {DisplayedName(item)}");
            }
            if (HasAlignment(dataset)) {
                OpenAlignment(session);
            }
        }

        /// <summary>
        /// Opens the alignment at <paramref name="index"/> in the navigator's list by double-clicking
        /// it, and waits until it is loaded.
        /// </summary>
        public static void OpenAlignment(MsdialSession session, int index = 0) {
            var alignment = session.ById(session.MainWindow, "ListBox_AlignedFiles").AsListBox().Items[index];
            Open(session, alignment, $"opening the alignment {DisplayedName(alignment)}");
            // Commands about the open alignment, such as Normalization, are enabled only once
            // it is loaded, which tells it was.
            SelectRibbonTab(session, "Data visualization");
            session.WaitFor("the alignment being loaded",
                () => session.MainWindow.FindFirstDescendant(cf => cf.ByName("Normalization").And(cf.ByControlType(ControlType.Button)))?.AsButton() is { IsEnabled: true } button ? button : null,
                ProcessingTimeout,
                title => title.StartsWith("Progress"));
        }

        /// <summary>
        /// Moves to the spot with <paramref name="id"/> in the open result, as a user does with
        /// "Region focus by ID" above the charts: types it into the first box and presses Enter.
        /// </summary>
        public static void FocusSpot(MsdialSession session, int id) {
            // The navigator has no AutomationId of its own; its class name is the view's type.
            var navigator = session.WaitFor("finding the region focus navigator",
                () => session.MainWindow.FindFirstDescendant(cf => cf.ByClassName("FocusNavigatorView")),
                Controls.FindTimeout);
            var box = session.WaitFor("finding the box of the spot ID",
                () => navigator.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit))?.AsTextBox(),
                Controls.FindTimeout);
            session.MainWindow.BringToFront();
            box.Focus();
            // The box hands its text to the view model as it changes; Enter runs the focus command.
            box.Text = id.ToString();
            Keyboard.Type(VirtualKeyShort.ENTER);
            session.Settle($"focusing the spot {id}");
        }

        /// <summary>
        /// Opens "Peak curation (Sample table)" from the context menu of the "EIC of aligned spot"
        /// chart for the focused spot of the open alignment.
        /// </summary>
        /// <returns>The window it opens, whose title starts with <see cref="SampleTableTitle"/>.</returns>
        public static Window OpenSampleTable(MsdialSession session) {
            // The tabs beside the charts are named after their view models.
            var tab = session.WaitFor("finding the 'EIC of aligned spot' tab",
                () => session.MainWindow.FindFirstDescendant(cf => cf.ByName("CompMs.App.Msdial.ViewModel.Chart.AlignmentEicViewModel").And(cf.ByControlType(ControlType.TabItem)))?.AsTabItem(),
                Controls.FindTimeout);
            tab.Select();
            session.Settle("showing the EIC of the aligned spot");
            var chart = session.WaitFor("finding the EIC of the aligned spot",
                () => session.MainWindow.FindFirstDescendant(cf => cf.ByClassName("AlignmentEicView")) is { IsOffscreen: false } view ? view : null,
                Controls.FindTimeout);
            session.MainWindow.BringToFront();
            chart.RightClick();
            session.MenuItemNamed("Peak curation (Sample table)").Invoke();
            return session.WaitForWindow(SampleTableTitle, DialogTimeout);
        }

        /// <summary>
        /// Opens the Manual peak editor for the row at <paramref name="row"/> of the Sample
        /// chromatogram table by double-clicking it, as a user does.
        /// </summary>
        /// <returns>The window it opens, whose title starts with <see cref="ManualPeakEditorTitle"/>.</returns>
        public static Window OpenManualPeakEditor(MsdialSession session, Window sampleTable, int row = 0) {
            bool tableOpen(string title) => title.StartsWith(SampleTableTitle);
            var item = session.WaitFor("finding a row of the sample table",
                () => sampleTable.FindFirstDescendant(cf => cf.ByAutomationId("DataGrid_RawData"))?.AsDataGridView().Rows.ElementAtOrDefault(row),
                Controls.FindTimeout,
                tableOpen);
            sampleTable.BringToFront();
            item.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
            // The editor opens for the selected row; a double-click on a cell selects it first.
            (item.Cells.FirstOrDefault() ?? (AutomationElement)item).DoubleClick();
            return session.WaitForWindow(ManualPeakEditorTitle, DialogTimeout, tableOpen);
        }

        private static void Open(MsdialSession session, AutomationElement item, string step) {
            session.MainWindow.BringToFront();
            item.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
            item.DoubleClick();
            session.Settle(step, title => title.StartsWith("Progress"));
        }

        // The items' own names are their view model types; what the user reads is the text inside.
        private static string DisplayedName(AutomationElement item) {
            return item.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text))?.Name ?? item.Name;
        }

        /// <summary>Saves the open project with the quick access toolbar's save button.</summary>
        public static void SaveProject(MsdialSession session) {
            session.Press(session.ById(session.MainWindow, "Button_QuickSaveProject").AsButton(), "Save project");
            session.Settle("saving the project", title => title.StartsWith("Progress") || title.StartsWith("Saving"));
        }

        public static void SelectRibbonTab(MsdialSession session, string name) {
            session.WaitFor($"finding the {name} tab",
                () => session.MainWindow.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.TabItem)))?.AsTabItem(),
                Controls.FindTimeout).Select();
        }

        /// <summary>
        /// Exports the open project's alignment into <paramref name="directory"/>.
        /// </summary>
        /// <param name="configure">
        /// What to choose in the export dialog before pressing Export; the default formats when null.
        /// </param>
        /// <param name="reports">
        /// The titles of the message boxes the chosen formats show when the export ends (the MassBank summary,
        /// "MassBank export"); each is waited for, read and closed with OK. Any other dialog fails the test.
        /// </param>
        /// <returns>The text of each report, by title.</returns>
        public static IReadOnlyDictionary<string, string> ExportAlignment(MsdialSession session, string directory, Action<Window>? configure = null, params string[] reports) {
            Directory.CreateDirectory(directory);
            SelectRibbonTab(session, "Export");
            session.Press(session.ButtonNamed(session.MainWindow, "Alignment result"), "Alignment result export");
            var dialog = session.WaitForDialog(ExportDialogTitle, DialogTimeout);
            session.ById(dialog, "TextBox_ExportDirectory", ExportDialogTitle).AsTextBox().Enter(directory);
            configure?.Invoke(dialog);
            bool exporting(string title) => title == ExportDialogTitle || title.StartsWith("Progress") || title.StartsWith("Export") || reports.Contains(title);
            session.Press(session.ButtonNamed(dialog, "Export", ExportDialogTitle), "Export", ExportDialogTitle);
            session.WaitFor("the alignment result being exported",
                () => !session.IsDialogOpen(ExportDialogTitle) || Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Any() ? directory : null,
                ProcessingTimeout,
                exporting);
            var texts = new Dictionary<string, string>();
            foreach (var report in reports) {
                var box = session.WaitForDialog(report, ProcessingTimeout, exporting);
                texts[report] = session.ReadText(box);
                session.ButtonNamed(box, "OK", reports.Concat(new[] { ExportDialogTitle, }).ToArray()).Invoke();
            }
            session.Settle("exporting the alignment result", ExportDialogTitle);
            // The dialog closes itself after exporting; close it only if it stayed.
            if (session.IsDialogOpen(ExportDialogTitle)) {
                session.ButtonNamed(dialog, "Cancel", ExportDialogTitle).Invoke();
                session.Settle("closing the export dialog", ExportDialogTitle);
            }
            return texts;
        }
    }
}
