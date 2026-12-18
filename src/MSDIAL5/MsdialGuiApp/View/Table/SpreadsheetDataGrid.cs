using CompMs.App.Msdial.View.Chart;
using CompMs.Graphics.Behavior;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Table;

/// <summary>
/// Makes a DataGrid that values are typed into work like a spreadsheet, with what the EIC table of the Display chromatograms dialog does:
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Ctrl+C copies the selected cells (with the headers when <see cref="DataGrid.ClipboardCopyMode"/> says so), and Ctrl+V pastes cells copied from Excel or from the table:
/// a block starts at the top left selected cell, a single value fills every selected cell, and a block is repeated over a selection that is a whole number of blocks.
/// Headers copied with the cells are left out, and read-only columns are skipped. A value a cell cannot take (a word in a number column) is listed in a message,
/// and an empty value leaves a cell that cannot be empty as it is.</item>
/// <item>The clipboard is read and written with <see cref="WindowsClipboard"/>, which waits while another program (Excel, the clipboard history) has it open, and says so if it cannot.</item>
/// <item>Delete clears the selected cells.</item>
/// <item>Ctrl+Z and Ctrl+Y (or Ctrl+Shift+Z) undo and redo a paste, a Delete or a cell edit. While a cell is being edited, its text box undoes the typing instead.</item>
/// <item>A key typed into a selected cell of a template column starts its edit with that key, as in a text column.</item>
/// <item>A grid without a context menu gets one with these commands.</item>
/// </list>
/// For a click to select a cell and a drag to select a range, the cells of a template column show their value in an element that takes no mouse input
/// (e.g. a TextBox with Focusable="False" IsHitTestVisible="False"), and have an editing template to type into.
/// Values are read and written through the clipboard binding of each column (the Binding of a text column, ClipboardContentBinding of a template column).
/// When the grid selects whole rows, a paste goes into the current column of the selected rows, and Delete clears every editable cell of the selected rows,
/// since the highlight shows the rows and not a column. A read-only grid only copies.
/// </remarks>
public static class SpreadsheetDataGrid
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(SpreadsheetDataGrid), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    /// <summary>Clears the selected cells, as Delete does.</summary>
    public static RoutedUICommand ClearCommand { get; } = new RoutedUICommand("Clear", "Clear", typeof(SpreadsheetDataGrid));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(SpreadsheetDataGrid));

    // What the behavior added to a grid, to be taken away again.
    private sealed class State
    {
        public DataGridCellHistory History { get; } = new();
        public List<CommandBinding> CommandBindings { get; } = [];
        public List<InputBinding> InputBindings { get; } = [];
        public ContextMenu? ContextMenu { get; set; }
    }

    private static DataGridCellHistory? History(object sender) => sender is DataGrid grid && grid.GetValue(StateProperty) is State state ? state.History : null;

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        if (d is not DataGrid grid) {
            return;
        }
        if (grid.GetValue(StateProperty) is State old) {
            foreach (var binding in old.CommandBindings) {
                grid.CommandBindings.Remove(binding);
            }
            foreach (var binding in old.InputBindings) {
                grid.InputBindings.Remove(binding);
            }
            if (old.ContextMenu is not null && grid.ContextMenu == old.ContextMenu) {
                grid.ClearValue(FrameworkElement.ContextMenuProperty);
            }
            grid.PreparingCellForEdit -= OnPreparingCellForEdit;
            grid.CellEditEnding -= OnCellEditEnding;
            grid.PreviewKeyDown -= OnPreviewKeyDown;
            grid.ClearValue(StateProperty);
        }
        if (!(bool)e.NewValue) {
            return;
        }

        var state = new State();
        // WPF only calls the preview handlers of a binding that also has the plain ones, so the same handlers are set for both.
        // The preview handlers run before the handlers of DataGrid and of the TextBox being edited, which drop a copy without a word when the clipboard is busy.
        foreach (var command in new[] { ApplicationCommands.Copy, ApplicationCommands.Cut, ApplicationCommands.Paste, }) {
            var binding = new CommandBinding(command, OnExecuteClipboard, OnCanExecuteClipboard);
            binding.PreviewCanExecute += OnCanExecuteClipboard;
            binding.PreviewExecuted += OnExecuteClipboard;
            state.CommandBindings.Add(binding);
        }
        state.CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, OnUndo, OnCanUndo));
        state.CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, OnRedo, OnCanRedo));
        state.CommandBindings.Add(new CommandBinding(ClearCommand, OnClear, OnCanClear));
        state.InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
        grid.CommandBindings.AddRange(state.CommandBindings);
        foreach (var binding in state.InputBindings) {
            grid.InputBindings.Add(binding);
        }
        if (grid.ContextMenu is null) {
            state.ContextMenu = CreateContextMenu();
            grid.ContextMenu = state.ContextMenu;
        }
        grid.PreparingCellForEdit += OnPreparingCellForEdit;
        grid.CellEditEnding += OnCellEditEnding;
        grid.PreviewKeyDown += OnPreviewKeyDown;
        grid.SetValue(StateProperty, state);
        // The application's style pastes with Ctrl+V on its own, before these commands; this grid pastes here instead.
        DataGridPasteBehavior.SetEnable(grid, false);
    }

    private static ContextMenu CreateContextMenu() {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Command = ApplicationCommands.Copy, });
        menu.Items.Add(new MenuItem { Command = ApplicationCommands.Paste, });
        menu.Items.Add(new MenuItem { Command = ClearCommand, InputGestureText = "Delete", });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Command = ApplicationCommands.Undo, });
        menu.Items.Add(new MenuItem { Command = ApplicationCommands.Redo, });
        return menu;
    }

    // A key typed into a selected cell starts the edit, but a template column does not pass that key on to the editing TextBox.
    // Put it there, so the cell takes what was typed, as DataGridTextColumn does.
    private static void OnPreparingCellForEdit(object sender, DataGridPreparingCellForEditEventArgs e) {
        History(sender)?.BeginEdit(e.Row.Item, e.Column);
        if (e.Column is not DataGridTemplateColumn || e.EditingEventArgs is not TextCompositionEventArgs { Text.Length: > 0 } input) {
            return;
        }
        e.EditingElement.ApplyTemplate();
        if (FindDescendant<TextBox>(e.EditingElement) is TextBox textBox) {
            StartWith(textBox, input.Text);
        }
        else {
            e.EditingElement.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
                if (FindDescendant<TextBox>(e.EditingElement) is TextBox loaded) {
                    StartWith(loaded, input.Text);
                }
            });
        }
    }

    // The edit goes on when the value could not be committed, so the undo step ends only once the DataGrid has finished with the cell.
    private static void OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e) {
        if (sender is not DataGrid grid || History(grid) is not DataGridCellHistory history) {
            return;
        }
        grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => {
            if (!IsEditingCell(grid)) {
                history.EndEdit();
            }
        });
    }

    // Delete on selected cells (not while a cell is being edited) clears their values, as one undo step.
    // A grid that deletes rows keeps Delete for that when whole rows are selected.
    private static void OnPreviewKeyDown(object sender, KeyEventArgs e) {
        if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is TextBox || sender is not DataGrid grid) {
            return;
        }
        if (grid.CanUserDeleteRows && grid.SelectedItems.Count > 0) {
            return;
        }
        if (CanClear(grid)) {
            Clear(grid);
            e.Handled = true;
        }
    }

    private static void OnCanClear(object sender, CanExecuteRoutedEventArgs e) {
        e.CanExecute = sender is DataGrid grid && CanClear(grid);
        e.Handled = true;
    }

    private static void OnClear(object sender, ExecutedRoutedEventArgs e) {
        e.Handled = true;
        if (sender is DataGrid grid && CanClear(grid)) {
            Clear(grid);
        }
    }

    private static bool CanClear(DataGrid grid) => !grid.IsReadOnly && !IsEditingCell(grid) && ClearedCells(grid).Any();

    // A selection of whole rows shows no column, so it clears the editable cells of those rows, as Delete on whole rows does in Excel.
    private static IEnumerable<DataGridCellInfo> ClearedCells(DataGrid grid) {
        if (grid.SelectionUnit != DataGridSelectionUnit.FullRow) {
            return DataGridRangePaste.Selection(grid).Where(cell => DataGridRangePaste.IsEditable(cell.Column));
        }
        var columns = grid.Columns
            .Where(column => column.Visibility == Visibility.Visible && DataGridRangePaste.IsEditable(column))
            .OrderBy(column => column.DisplayIndex)
            .ToList();
        return grid.Items.Cast<object>()
            .Where(item => grid.SelectedItems.Contains(item))
            .SelectMany(item => columns.Select(column => new DataGridCellInfo(item, column)));
    }

    private static void Clear(DataGrid grid) {
        var changes = new List<DataGridCellHistory.Change>();
        foreach (var cell in ClearedCells(grid).ToList()) {
            // A cell that cannot be empty (a check box, a choice from a list) keeps its value.
            if (DataGridCellValues.Get(cell.Item, cell.Column) is string before && DataGridCellValues.Set(cell.Item, cell.Column, string.Empty)) {
                changes.Add(new DataGridCellHistory.Change(cell.Item, cell.Column, before, DataGridCellValues.Get(cell.Item, cell.Column) ?? string.Empty));
            }
        }
        History(grid)?.Add(changes);
    }

    // On selected cells: Ctrl+C copies them and Ctrl+V pastes into them. While a cell is being edited: Ctrl+C and Ctrl+X take the selected text,
    // Ctrl+C with no text selected copies the cell, and Ctrl+V pastes one value into the text or several cells into the table.
    private static void OnCanExecuteClipboard(object sender, CanExecuteRoutedEventArgs e) {
        if (sender is not DataGrid grid) {
            return;
        }
        var hasCells = DataGridRangePaste.Selection(grid).Count > 0;
        if (EditingTextBox(grid, e.OriginalSource) is TextBox textBox) {
            e.CanExecute = e.Command == ApplicationCommands.Paste && !textBox.IsReadOnly
                || textBox.SelectionLength > 0 && (e.Command != ApplicationCommands.Cut || !textBox.IsReadOnly)
                || e.Command == ApplicationCommands.Copy && hasCells;
        }
        else {
            e.CanExecute = e.Command == ApplicationCommands.Copy && hasCells
                || e.Command == ApplicationCommands.Paste && hasCells && !grid.IsReadOnly;
        }
        e.Handled = true;
    }

    private static void OnExecuteClipboard(object sender, ExecutedRoutedEventArgs e) {
        if (sender is not DataGrid grid) {
            return;
        }
        e.Handled = true;
        var textBox = EditingTextBox(grid, e.OriginalSource);
        if (e.Command == ApplicationCommands.Paste) {
            Paste(grid, textBox);
        }
        else if (textBox is { SelectionLength: > 0 }) {
            if (Copy(grid, new WindowsClipboard.Content(textBox.SelectedText)) && e.Command == ApplicationCommands.Cut && !textBox.IsReadOnly) {
                textBox.SelectedText = string.Empty;
            }
        }
        else if (e.Command == ApplicationCommands.Copy && DataGridSelectionCopy.CreateContent(grid) is WindowsClipboard.Content content) {
            Copy(grid, content);
        }
    }

    private static bool Copy(DataGrid grid, WindowsClipboard.Content content) {
        if (WindowsClipboard.TryWrite(content, WindowsClipboard.DefaultTimeout)) {
            return true;
        }
        Warn(grid, "Nothing was copied because another application is using the clipboard. Please try again.", "Copy failed");
        return false;
    }

    private static void Paste(DataGrid grid, TextBox? textBox) {
        if (!WindowsClipboard.TryReadText(WindowsClipboard.DefaultTimeout, out var text)) {
            Warn(grid, "Nothing was pasted because another application is using the clipboard. Please try again.", "Paste failed");
            return;
        }
        if (string.IsNullOrEmpty(text)) {
            return;
        }
        var values = DataGridRangePaste.Parse(text!);
        if (textBox is not null) {
            if (values.Count <= 1 && values.All(row => row.Count <= 1)) {
                // One value goes into the text being edited, without the line break Excel adds after it.
                if (!textBox.IsReadOnly) {
                    textBox.SelectedText = values.FirstOrDefault()?.FirstOrDefault() ?? string.Empty;
                    textBox.Select(textBox.SelectionStart + textBox.SelectionLength, 0);
                }
                return;
            }
            // Several cells end the edit and are pasted from the edited cell on.
        }
        if (grid.IsReadOnly) {
            return;
        }
        EndCellEdit(grid);

        var cells = DataGridRangePaste.Plan(grid, values, DataGridRangePaste.Selection(grid));
        if (cells.Count == 0) {
            return;
        }
        var changes = new List<DataGridCellHistory.Change>();
        var failed = new List<DataGridRangePaste.Cell>();
        foreach (var cell in cells) {
            var before = DataGridCellValues.Get(cell.Item, cell.Column) ?? string.Empty;
            if (!DataGridCellValues.Set(cell.Item, cell.Column, cell.Value)) {
                // An empty value goes into a cell that cannot be empty (a check box, a choice from a list) as Delete does: the cell keeps its value.
                // An empty cell is what a copy of cells that were not selected, or of a column the table skips, leaves between the others.
                if (cell.Value.Length > 0) {
                    failed.Add(cell);
                }
                continue;
            }
            changes.Add(new DataGridCellHistory.Change(cell.Item, cell.Column, before, DataGridCellValues.Get(cell.Item, cell.Column) ?? string.Empty));
        }
        History(grid)?.Add(changes);
        Select(grid, cells.Select(cell => new DataGridCellInfo(cell.Item, cell.Column)).ToList());
        if (failed.Count > 0) {
            Warn(grid, FailureMessage(grid, failed), "Some values were not pasted");
        }
    }

    private static string FailureMessage(DataGrid grid, IReadOnlyList<DataGridRangePaste.Cell> failed) {
        const int Shown = 10;
        var items = grid.Items.Cast<object>().ToList();
        var lines = failed.Take(Shown).Select(cell => $"Row {items.IndexOf(cell.Item) + 1}, {cell.Column.Header}: \"{cell.Value}\"");
        var more = failed.Count > Shown ? $"{System.Environment.NewLine}... and {failed.Count - Shown} more." : string.Empty;
        return $"These cells kept their values because what was pasted is not a value they can take:{System.Environment.NewLine}{System.Environment.NewLine}"
            + string.Join(System.Environment.NewLine, lines) + more;
    }

    // Ends a cell edit that is still going on, so what it changed is an undo step before the paste.
    private static void EndCellEdit(DataGrid grid) {
        if (IsEditingCell(grid)) {
            grid.CommitEdit(DataGridEditingUnit.Cell, exitEditingMode: true);
        }
        History(grid)?.EndEdit();
    }

    private static void OnCanUndo(object sender, CanExecuteRoutedEventArgs e) {
        e.CanExecute = sender is DataGrid { IsReadOnly: false } && (History(sender)?.CanUndo ?? false);
        e.Handled = true;
    }

    private static void OnUndo(object sender, ExecutedRoutedEventArgs e) {
        e.Handled = true;
        if (sender is DataGrid grid && History(grid) is DataGridCellHistory history) {
            ShowChanges(grid, history.Undo());
        }
    }

    private static void OnCanRedo(object sender, CanExecuteRoutedEventArgs e) {
        e.CanExecute = sender is DataGrid { IsReadOnly: false } && (History(sender)?.CanRedo ?? false);
        e.Handled = true;
    }

    private static void OnRedo(object sender, ExecutedRoutedEventArgs e) {
        e.Handled = true;
        if (sender is DataGrid grid && History(grid) is DataGridCellHistory history) {
            ShowChanges(grid, history.Redo());
        }
    }

    // Selects the cells an undo or redo changed, so the change can be seen in a long table.
    private static void ShowChanges(DataGrid grid, IReadOnlyList<DataGridCellHistory.Change> changes) {
        Select(grid, changes.Where(change => grid.Items.Contains(change.Item)).Select(change => new DataGridCellInfo(change.Item, change.Column)).ToList());
    }

    // Selects the cells and scrolls to the first. A grid that selects whole rows selects their rows.
    private static void Select(DataGrid grid, IReadOnlyList<DataGridCellInfo> cells) {
        if (cells.Count == 0) {
            return;
        }
        grid.CurrentCell = cells[0];
        if (grid.SelectionUnit == DataGridSelectionUnit.FullRow) {
            grid.SelectedItems.Clear();
            foreach (var item in cells.Select(cell => cell.Item).Distinct()) {
                grid.SelectedItems.Add(item);
            }
        }
        else {
            grid.SelectedCells.Clear();
            foreach (var cell in cells) {
                grid.SelectedCells.Add(cell);
            }
        }
        grid.ScrollIntoView(cells[0].Item, cells[0].Column);
    }

    private static bool IsEditingCell(DataGrid grid) {
        return grid.CurrentCell.Column?.GetCellContent(grid.CurrentCell.Item)?.Parent is DataGridCell { IsEditing: true };
    }

    // The TextBox the command comes from, when it is in the grid: the text box of the cell being edited.
    private static TextBox? EditingTextBox(DataGrid grid, object source) {
        return source is TextBox textBox && grid.IsAncestorOf(textBox) ? textBox : null;
    }

    /// <summary>Shows a warning about the grid: a message box, replaced in tests.</summary>
    internal static System.Action<DataGrid, string, string> Warn { get; set; } = ShowMessageBox;

    private static void ShowMessageBox(DataGrid grid, string message, string caption) {
        if (Window.GetWindow(grid) is Window owner) {
            MessageBox.Show(owner, message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else {
            MessageBox.Show(message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static void StartWith(TextBox textBox, string text) {
        textBox.Text = text;
        textBox.CaretIndex = text.Length;
        textBox.Focus();
    }

    private static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) {
                return t;
            }
            if (FindDescendant<T>(child) is T found) {
                return found;
            }
        }
        return null;
    }
}
