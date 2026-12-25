using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;

namespace CompMs.App.Msdial.View.Table;

/// <summary>
/// Undo and redo for the cells of a DataGrid that works as a spreadsheet: a paste, a Delete and a cell edit are one step each.
/// </summary>
/// <remarks>
/// The history keeps the text of each changed cell before and after the step, read and written through the column's clipboard binding.
/// A value changed in another way since (a check box clicked, a "Set to all" button) is not undone over: a cell is put back only while it still holds what the step left in it.
/// The history keeps the last <see cref="Capacity"/> steps.
/// </remarks>
internal sealed class DataGridCellHistory
{
    private const int Capacity = 100;

    private readonly LinkedList<Change[]> _undo = new();
    private readonly Stack<Change[]> _redo = new();
    private (object Item, DataGridColumn Column, string Before)? _editing;

    /// <summary>One value changed by a step.</summary>
    public sealed class Change(object item, DataGridColumn column, string before, string after)
    {
        public object Item { get; } = item;
        public DataGridColumn Column { get; } = column;
        public string Before { get; } = before;
        public string After { get; } = after;
    }

    /// <summary>A cell is being edited: between <see cref="BeginEdit"/> and <see cref="EndEdit"/>.</summary>
    public bool IsEditing => _editing is not null;

    public bool CanUndo => !IsEditing && _undo.Count > 0;
    public bool CanRedo => !IsEditing && _redo.Count > 0;

    /// <summary>The changes of one action become a step. Nothing happens when nothing changed.</summary>
    public void Add(IEnumerable<Change> changes) {
        var step = changes.Where(change => change.Before != change.After).ToArray();
        if (step.Length == 0) {
            return;
        }
        _undo.AddLast(step);
        if (_undo.Count > Capacity) {
            _undo.RemoveFirst();
        }
        _redo.Clear();
    }

    /// <summary>The edit of a cell starts: what the cell holds now is its value before the step.</summary>
    public void BeginEdit(object item, DataGridColumn column) {
        EndEdit();
        if (DataGridCellValues.Get(item, column) is string before) {
            _editing = (item, column, before);
        }
    }

    /// <summary>The edit of the cell is over: if it changed the value, that is a step.</summary>
    public void EndEdit() {
        if (_editing is not var (item, column, before)) {
            return;
        }
        _editing = null;
        if (DataGridCellValues.Get(item, column) is string after) {
            Add([new Change(item, column, before, after)]);
        }
    }

    /// <summary>Puts back the values from before the last step. Returns the changes it undid, none when there is nothing to undo.</summary>
    public IReadOnlyList<Change> Undo() {
        if (IsEditing || _undo.Last is not { Value: var step }) {
            return [];
        }
        _undo.RemoveLast();
        var undone = Restore(step, change => change.After, change => change.Before);
        if (undone.Length > 0) {
            _redo.Push(undone);
        }
        return undone;
    }

    /// <summary>Makes the last undone step again. Returns the changes it made, none when there is nothing to redo.</summary>
    public IReadOnlyList<Change> Redo() {
        if (IsEditing || _redo.Count == 0) {
            return [];
        }
        var step = _redo.Pop();
        var redone = Restore(step, change => change.Before, change => change.After);
        if (redone.Length > 0) {
            _undo.AddLast(redone);
        }
        return redone;
    }

    private static Change[] Restore(IEnumerable<Change> step, System.Func<Change, string> expected, System.Func<Change, string> value) {
        return step
            .Where(change => DataGridCellValues.Get(change.Item, change.Column) == expected(change) && DataGridCellValues.Set(change.Item, change.Column, value(change)))
            .ToArray();
    }
}
