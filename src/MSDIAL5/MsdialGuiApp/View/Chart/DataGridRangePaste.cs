using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace CompMs.App.Msdial.View.Chart;

/// <summary>
/// Where pasted text goes in a DataGrid, as in Excel: a block of cells starts at the top left cell of the selection, a single value fills every selected cell,
/// and a block is repeated over a selection that is a whole number of blocks.
/// </summary>
internal static class DataGridRangePaste
{
    /// <summary>One value to put into one cell.</summary>
    public sealed class Cell(object item, DataGridColumn column, string value)
    {
        public object Item { get; } = item;
        public DataGridColumn Column { get; } = column;
        public string Value { get; } = value;
    }

    /// <summary>
    /// The rows and cells of copied text: rows end with a line break, cells are separated by tabs, and a cell in double quotes may hold either (as Excel copies them).
    /// The line break after the last row is not a row of its own.
    /// </summary>
    public static List<List<string>> Parse(string text) {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var atCellStart = true;
        for (int i = 0; i < text.Length; i++) {
            var c = text[i];
            if (atCellStart && c == '"' && text.IndexOf('"', i + 1) > 0) {
                for (i++; i < text.Length; i++) {
                    if (text[i] != '"') {
                        cell.Append(text[i]);
                    }
                    else if (i + 1 < text.Length && text[i + 1] == '"') {
                        cell.Append('"');
                        i++;
                    }
                    else {
                        break;
                    }
                }
                atCellStart = false;
            }
            else if (c == '\t') {
                row.Add(cell.ToString());
                cell.Clear();
                atCellStart = true;
            }
            else if (c == '\r' || c == '\n') {
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = new List<string>();
                atCellStart = true;
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') {
                    i++;
                }
            }
            else {
                cell.Append(c);
                atCellStart = false;
            }
        }
        if (!atCellStart || cell.Length > 0 || row.Count > 0) {
            row.Add(cell.ToString());
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>
    /// The cells the pasted values go into, with the values trimmed. Cells of read-only columns, and rows or columns past the end of the table, are left out.
    /// </summary>
    public static List<Cell> Plan(DataGrid grid, IReadOnlyList<IReadOnlyList<string>> values) {
        return Plan(grid, values, Selection(grid));
    }

    /// <summary>
    /// The cells a paste goes into: the selected cells, or the current cell when none is selected.
    /// When the grid selects whole rows, the cells of the current column in the selected rows, so a paste goes into that column as it would into a selection of its cells.
    /// </summary>
    public static List<DataGridCellInfo> Selection(DataGrid grid) {
        List<DataGridCellInfo> selected;
        if (grid.SelectionUnit == DataGridSelectionUnit.FullRow && grid.CurrentCell.Column is DataGridColumn current) {
            var items = grid.SelectedItems.Cast<object>().ToList();
            if (items.Count == 0 && grid.CurrentCell.Item is not null) {
                items.Add(grid.CurrentCell.Item);
            }
            selected = items.Where(item => item != CollectionView.NewItemPlaceholder).Select(item => new DataGridCellInfo(item, current)).ToList();
        }
        else {
            selected = grid.SelectedCells.Where(cell => cell.IsValid && cell.Column.Visibility == Visibility.Visible).ToList();
        }
        if (selected.Count == 0 && grid.CurrentCell.IsValid) {
            selected.Add(grid.CurrentCell);
        }
        return selected;
    }

    /// <summary>
    /// The cells the pasted values go into when <paramref name="selected"/> are the cells pasted into.
    /// A block of values starts at the top left of those cells. When they form a rectangle as many times as tall and as wide as the block, the block is repeated to fill it, as Excel does.
    /// </summary>
    public static List<Cell> Plan(DataGrid grid, IReadOnlyList<IReadOnlyList<string>> values, IReadOnlyList<DataGridCellInfo> selected) {
        var result = new List<Cell>();
        if (values.Count == 0 || values.All(row => row.Count == 0) || selected.Count == 0) {
            return result;
        }

        if (values.Count == 1 && values[0].Count == 1) {
            var value = values[0][0].Trim();
            result.AddRange(selected.Where(cell => IsEditable(cell.Column)).Select(cell => new Cell(cell.Item, cell.Column, value)));
            return result;
        }

        var items = grid.Items.Cast<object>().Where(item => item != CollectionView.NewItemPlaceholder).ToList();
        var columns = grid.Columns.Where(column => column.Visibility == Visibility.Visible).OrderBy(column => column.DisplayIndex).ToList();
        var rowIndices = selected.Select(cell => items.IndexOf(cell.Item)).ToList();
        var columnIndices = selected.Select(cell => columns.IndexOf(cell.Column)).ToList();
        var top = rowIndices.Min();
        var left = columnIndices.Min();
        if (top < 0 || left < 0) {
            return result;
        }
        // The table copies its headers too, so a copy pasted back starts with them; they are not values.
        var first = IsHeaderRow(values[0], columns, left) ? 1 : 0;
        var height = values.Count - first;
        var width = values.Skip(first).Select(row => row.Count).DefaultIfEmpty(0).Max();
        if (height <= 0 || width <= 0) {
            return result;
        }

        var (timesDown, timesAcross) = (1, 1);
        var selectedHeight = rowIndices.Max() - top + 1;
        var selectedWidth = columnIndices.Max() - left + 1;
        if (selectedHeight % height == 0 && selectedWidth % width == 0
            && new HashSet<(int, int)>(rowIndices.Zip(columnIndices, (row, column) => (row, column))).Count == selectedHeight * selectedWidth) {
            (timesDown, timesAcross) = (selectedHeight / height, selectedWidth / width);
        }

        for (int i = 0; i < height * timesDown && top + i < items.Count; i++) {
            var row = values[first + i % height];
            for (int j = 0; j < width * timesAcross && left + j < columns.Count; j++) {
                if (j % width >= row.Count) {
                    continue;
                }
                var column = columns[left + j];
                if (IsEditable(column)) {
                    result.Add(new Cell(items[top + i], column, row[j % width].Trim()));
                }
            }
        }
        return result;
    }

    private static bool IsHeaderRow(IReadOnlyList<string> row, IReadOnlyList<DataGridColumn> columns, int left) {
        return row.Count > 0
            && left + row.Count <= columns.Count
            && row.Select((value, j) => (value.Trim(), columns[left + j].Header?.ToString() ?? string.Empty)).All(pair => pair.Item1 == pair.Item2);
    }

    /// <summary>A column a value can be pasted into: it is not read-only and has a clipboard binding to write through.</summary>
    public static bool IsEditable(DataGridColumn column) => !column.IsReadOnly && column.ClipboardContentBinding is not null;
}
