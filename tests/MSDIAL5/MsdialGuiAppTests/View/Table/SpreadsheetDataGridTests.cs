using CompMs.App.Msdial.Model.DataObj.Tests;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.View.Chart;
using CompMs.App.Msdial.View.Setting;
using CompMs.App.Msdial.ViewModel.DataObj;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.Table.Tests;

/// <summary>
/// The raw data input table (the analysis file table of the new project dialog) as a spreadsheet: clicking, copying, pasting from Excel, Delete, undo and redo.
/// </summary>
/// <remarks>
/// The clipboard is shared with every other program on the machine. When it stays busy for seconds, a test cannot tell anything and is inconclusive.
/// </remarks>
[TestClass]
public class SpreadsheetDataGridTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    // The columns as the table shows them.
    private const int FilePath = 0, FileName = 1, Type = 2, ClassId = 3, Batch = 5, Order = 6, Factor = 7, Included = 8;

    // What the view binds to: the rows, and whether the table can be edited.
    internal sealed class Source
    {
        public ObservableCollection<AnalysisFileBeanViewModel> AnalysisFilePropertyCollection { get; } = [];
        public bool IsReadOnly { get; set; }
    }

    private sealed class Table
    {
        public List<AnalysisFileBeanViewModel> Rows = null!;
        public DataGrid Grid = null!;
        public Window Window = null!;
        public List<(string Message, string Caption)> Warnings = [];

        public void Select(params (int Row, int Column)[] cells) {
            Grid.SelectedCells.Clear();
            foreach (var (row, column) in cells) {
                Grid.SelectedCells.Add(new DataGridCellInfo(Rows[row], Grid.Columns[column]));
            }
            if (cells.Length > 0) {
                Grid.CurrentCell = new DataGridCellInfo(Rows[cells[0].Row], Grid.Columns[cells[0].Column]);
            }
        }

        public string Row(int row) {
            var r = Rows[row];
            return $"{r.AnalysisFileName.Value}|{r.AnalysisFileType.Value}|{r.AnalysisFileClass.Value}|{r.AnalysisBatch.Value}|{r.AnalysisFileAnalyticalOrder.Value}|{r.DilutionFactor.Value}|{r.AnalysisFileIncluded.Value}";
        }

        public void Paste(string text) {
            SetClipboardText(text);
            Assert.IsTrue(ApplicationCommands.Paste.CanExecute(null, Grid));
            ApplicationCommands.Paste.Execute(null, Grid);
        }

        public (object, DataGridColumn)[] SelectedCells() => Grid.SelectedCells.Select(cell => (cell.Item, cell.Column)).ToArray();

        public (object, DataGridColumn) Cell(int row, int column) => (Rows[row], Grid.Columns[column]);
    }

    private static void OnUi(Action action) => Application.Current.Dispatcher.Invoke(action);

    private static Table Open(bool isReadOnly = false) {
        TestApplication.Ensure();
        var table = new Table();
        OnUi(() => {
            var source = new Source { IsReadOnly = isReadOnly, };
            table.Rows = Enumerable.Range(0, 4).Select(i => {
                var model = AnalysisFileBeanModelTestHelper.Create();
                model.AnalysisFileName = "file" + i;
                model.AnalysisFileClass = "1";
                model.AnalysisBatch = 1;
                model.AnalysisFileAnalyticalOrder = i + 1;
                model.DilutionFactor = 1d;
                model.AnalysisFileIncluded = true;
                return new AnalysisFileBeanViewModel(model);
            }).ToList();
            foreach (var row in table.Rows) {
                source.AnalysisFilePropertyCollection.Add(row);
            }
            var view = new DatasetFileSettingView { DataContext = source, };
            table.Window = new Window { Content = view, Width = 1200, Height = 600, Left = -3000, Top = -3000, ShowActivated = false, ShowInTaskbar = false, };
            table.Window.Show();
            table.Grid = (DataGrid)view.FindName("Datagrid_AnalysisFileProperties");
            SpreadsheetDataGrid.Warn = (_, message, caption) => table.Warnings.Add((message, caption));
        });
        TestApplication.WaitForBackgroundWork();
        return table;
    }

    private static void Run(Action<Table> test, bool isReadOnly = false) {
        var table = Open(isReadOnly);
        try {
            test(table);
        }
        finally {
            OnUi(() => {
                table.Window.Close();
                foreach (var row in table.Rows) {
                    row.Dispose();
                }
            });
        }
    }

    private static void SetClipboardText(string text) {
        if (!WindowsClipboard.TryWrite(new WindowsClipboard.Content(text), TestTimeout)) {
            Assert.Inconclusive("Another program kept the clipboard busy.");
        }
    }

    private static string? GetClipboardText() {
        if (!WindowsClipboard.TryReadText(TestTimeout, out var text)) {
            Assert.Inconclusive("Another program kept the clipboard busy.");
        }
        return text;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) {
                yield return t;
            }
            foreach (var descendant in Descendants<T>(child)) {
                yield return descendant;
            }
        }
    }

    [TestMethod]
    [Timeout(60000)]
    public void TheCellsTakeNoMouseInputSoAClickSelectsTheCell() => Run(table => OnUi(() => {
        // Every text box a cell shows its value in leaves the mouse to the cell; only the check boxes of "Included" take a click.
        var textBoxes = Descendants<TextBox>(table.Grid).ToList();
        Assert.IsTrue(textBoxes.Count >= table.Rows.Count * 6, textBoxes.Count.ToString());
        Assert.IsTrue(textBoxes.All(textBox => !textBox.IsHitTestVisible && !textBox.Focusable));
        Assert.AreEqual(table.Rows.Count, Descendants<CheckBox>(table.Grid).Count(checkBox => checkBox.IsHitTestVisible));
    }));

    [TestMethod]
    [Timeout(60000)]
    public void PastesABlockCopiedFromExcelFromTheTopLeftSelectedCell() => Run(table => OnUi(() => {
        table.Select((1, Type));
        table.Paste("QC\tA\r\nblank\tB\r\n");
        Assert.AreEqual("file0|Sample|1|1|1|1|True", table.Row(0));
        Assert.AreEqual("file1|QC|A|1|2|1|True", table.Row(1));
        Assert.AreEqual("file2|Blank|B|1|3|1|True", table.Row(2), "The type is read whatever its case.");
        Assert.AreEqual("file3|Sample|1|1|4|1|True", table.Row(3));
        CollectionAssert.AreEquivalent(new[] { table.Cell(1, Type), table.Cell(1, ClassId), table.Cell(2, Type), table.Cell(2, ClassId) }, table.SelectedCells(), "The pasted cells are selected.");
        Assert.AreEqual(0, table.Warnings.Count);
    }));

    [TestMethod]
    [Timeout(60000)]
    public void PastesPastTheReadOnlyFilePathAndStopsAtTheLastRow() => Run(table => OnUi(() => {
        // A whole Excel sheet laid out as the table, file paths included, pasted from the first cell.
        table.Select((2, FilePath));
        table.Paste("C:\\other\\a.abf\tA\tQC\tqc\tDDA\t2\t10\t0.5\tFALSE\r\nC:\\other\\b.abf\tB\tBlank\tblank\tDDA\t2\t11\t0.5\tFALSE\r\nC:\\other\\c.abf\tC\tBlank\tblank\tDDA\t2\t12\t0.5\tFALSE\r\n");
        Assert.AreEqual("file0|Sample|1|1|1|1|True", table.Row(0));
        Assert.AreEqual("A|QC|qc|2|10|0.5|False", table.Row(2));
        Assert.AreEqual("B|Blank|blank|2|11|0.5|False", table.Row(3));
        Assert.AreNotEqual("C:\\other\\a.abf", table.Rows[2].AnalysisFilePath.Value, "The file path is read-only.");
        Assert.AreEqual(0, table.Warnings.Count);
    }));

    [TestMethod]
    [Timeout(60000)]
    public void OneValueFillsTheSelectionAndABlockIsRepeatedOverIt() => Run(table => OnUi(() => {
        table.Select((0, ClassId), (1, ClassId), (2, ClassId), (3, ClassId));
        table.Paste("Control\r\n");
        Assert.IsTrue(table.Rows.All(row => row.AnalysisFileClass.Value == "Control"));

        table.Select((0, Batch), (1, Batch), (2, Batch), (3, Batch), (0, Order), (1, Order), (2, Order), (3, Order));
        table.Paste("2\t10\r\n3\t20\r\n");
        CollectionAssert.AreEqual(new[] { "2", "3", "2", "3" }, table.Rows.Select(row => row.AnalysisBatch.Value).ToArray());
        CollectionAssert.AreEqual(new[] { "10", "20", "10", "20" }, table.Rows.Select(row => row.AnalysisFileAnalyticalOrder.Value).ToArray());

        // Three rows are not a whole number of two-row blocks, so the block goes in once.
        table.Select((0, ClassId), (1, ClassId), (2, ClassId));
        table.Paste("X\r\nY\r\n");
        CollectionAssert.AreEqual(new[] { "X", "Y", "Control", "Control" }, table.Rows.Select(row => row.AnalysisFileClass.Value).ToArray());
    }));

    [TestMethod]
    [Timeout(60000)]
    public void CopiesTheSelectionAndPastesItBackWithoutItsHeaders() => Run(table => OnUi(() => {
        table.Rows[0].AnalysisFileClass.Value = "A";
        table.Rows[1].AnalysisFileClass.Value = "B";
        table.Select((0, ClassId), (1, ClassId), (0, Batch), (1, Batch));
        SetClipboardText("previous");
        ApplicationCommands.Copy.Execute(null, table.Grid);
        Assert.AreEqual("Class ID\tAcquisiotion type\tBatch\r\nA\t\t1\r\nB\t\t1\r\n", GetClipboardText());

        table.Select((2, ClassId));
        ApplicationCommands.Paste.Execute(null, table.Grid);
        Assert.AreEqual("file2|Sample|A|1|3|1|True", table.Row(2));
        Assert.AreEqual("file3|Sample|B|1|4|1|True", table.Row(3));
        Assert.AreEqual(0, table.Warnings.Count, "The empty acquisition type cells are not pasted over the choices.");
    }));

    [TestMethod]
    [Timeout(60000)]
    public void AValueACellCannotTakeIsReportedAndTheRestIsPasted() => Run(table => OnUi(() => {
        table.Select((0, Type));
        table.Paste("Sampel\tA\r\nQC\tB\r\n");
        Assert.AreEqual("file0|Sample|A|1|1|1|True", table.Row(0));
        Assert.AreEqual("file1|QC|B|1|2|1|True", table.Row(1));
        Assert.AreEqual(1, table.Warnings.Count);
        StringAssert.Contains(table.Warnings[0].Message, "Row 1, Type: \"Sampel\"");
    }));

    [TestMethod]
    [Timeout(60000)]
    public void DeleteClearsTheTextCellsAndUndoAndRedoFollowEachStep() => Run(table => OnUi(() => {
        table.Select((0, ClassId), (0, Type), (0, Included), (1, ClassId), (1, Order));
        Assert.IsTrue(SpreadsheetDataGrid.ClearCommand.CanExecute(null, table.Grid));
        SpreadsheetDataGrid.ClearCommand.Execute(null, table.Grid);
        Assert.AreEqual("file0|Sample||1|1|1|True", table.Row(0), "The type and the check box cannot be empty and keep their values.");
        Assert.AreEqual("file1|Sample||1||1|True", table.Row(1));

        table.Select((2, Factor));
        table.Paste("2.5");
        Assert.AreEqual("file2|Sample|1|1|3|2.5|True", table.Row(2));

        Assert.IsTrue(ApplicationCommands.Undo.CanExecute(null, table.Grid));
        ApplicationCommands.Undo.Execute(null, table.Grid);
        Assert.AreEqual("file2|Sample|1|1|3|1|True", table.Row(2));
        CollectionAssert.AreEqual(new[] { table.Cell(2, Factor) }, table.SelectedCells(), "The undone cells are selected.");
        ApplicationCommands.Undo.Execute(null, table.Grid);
        Assert.AreEqual("file0|Sample|1|1|1|1|True", table.Row(0));
        Assert.AreEqual("file1|Sample|1|1|2|1|True", table.Row(1));
        Assert.IsFalse(ApplicationCommands.Undo.CanExecute(null, table.Grid));

        ApplicationCommands.Redo.Execute(null, table.Grid);
        Assert.AreEqual("file1|Sample||1||1|True", table.Row(1));

        // A cell changed in another way since is not undone over.
        table.Rows[1].AnalysisFileClass.Value = "typed elsewhere";
        ApplicationCommands.Undo.Execute(null, table.Grid);
        Assert.AreEqual("file1|Sample|typed elsewhere|1|2|1|True", table.Row(1));
    }));

    [TestMethod]
    [Timeout(60000)]
    public void AReadOnlyTableCopiesButTakesNoPasteOrDelete() => Run(table => OnUi(() => {
        table.Select((0, ClassId));
        SetClipboardText("X");
        Assert.IsTrue(ApplicationCommands.Copy.CanExecute(null, table.Grid));
        Assert.IsFalse(ApplicationCommands.Paste.CanExecute(null, table.Grid));
        Assert.IsFalse(SpreadsheetDataGrid.ClearCommand.CanExecute(null, table.Grid));
        Assert.AreEqual("1", table.Rows[0].AnalysisFileClass.Value);
    }), isReadOnly: true);

    [TestMethod]
    [Timeout(60000)]
    public void ATypedKeyStartsTheEditOfATemplateCellWithThatKey() => Run(table => {
        TextBox textBox = null!;
        OnUi(() => {
            table.Select((0, ClassId));
            // What DataGrid does when a key is typed into the selected cell.
            var cell = (DataGridCell)table.Grid.Columns[ClassId].GetCellContent(table.Rows[0]).Parent;
            var input = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, cell, "Q")) { RoutedEvent = TextCompositionManager.TextInputEvent, };
            Assert.IsTrue(table.Grid.BeginEdit(input));
        });
        TestApplication.WaitForBackgroundWork();
        OnUi(() => {
            textBox = Descendants<TextBox>(table.Grid.Columns[ClassId].GetCellContent(table.Rows[0])).Single();
            Assert.AreEqual("Q", textBox.Text);
            Assert.IsTrue(table.Grid.CommitEdit(DataGridEditingUnit.Cell, exitEditingMode: true));
        });
        TestApplication.WaitForBackgroundWork();
        OnUi(() => {
            Assert.AreEqual("Q", table.Rows[0].AnalysisFileClass.Value);
            ApplicationCommands.Undo.Execute(null, table.Grid);
            Assert.AreEqual("1", table.Rows[0].AnalysisFileClass.Value, "The edit is one undo step.");
        });
    });
}
