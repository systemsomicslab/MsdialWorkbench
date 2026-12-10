using CompMs.CommonMVVM;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace CompMs.App.Msdial.ViewModel.PeakCuration;

/// <summary>The Manual peak editor's work on one sample's aligned peak.</summary>
internal interface IManualPeakEdit : INotifyPropertyChanged
{
    /// <summary>True while the peak has a change that has not been written.</summary>
    bool IsEdited { get; }

    /// <summary>False when the peak can be viewed but never written.</summary>
    bool CanWrite { get; }

    /// <summary>Writes the change into the aligned peak; false when there was nothing to write.</summary>
    bool Write();
}

/// <summary>What the person chose when moving away from a sample with an unsaved edit.</summary>
internal enum UnsavedEditChoice
{
    UpdateAndMove,
    DiscardAndMove,
    Stay,
}

internal enum UpdateAndNextResult
{
    Moved,
    StayedOnLast,
}

/// <summary>One sample of the spot, as the Manual peak editor lists it.</summary>
internal sealed class ManualPeakEditorSample<TRow> : BindableBase
{
    public ManualPeakEditorSample(TRow row, int number) {
        Row = row;
        Number = number;
    }

    public TRow Row { get; }

    /// <summary>The sample's place in the list, counted from 1.</summary>
    public int Number { get; }

    public bool HasUnsavedEdit {
        get => _hasUnsavedEdit;
        internal set => SetProperty(ref _hasUnsavedEdit, value);
    }
    private bool _hasUnsavedEdit;
}

/// <summary>
/// Which sample of an alignment spot the Manual peak editor shows, and what moving to another one does
/// with the current sample's unsaved edit.
/// </summary>
internal sealed class ManualPeakEditorNavigation<TRow> : BindableBase
{
    private readonly Func<TRow, IManualPeakEdit> _open;
    private readonly Func<UnsavedEditChoice> _askUnsavedEdit;

    /// <param name="rows">The samples, in the order the editor walks them.</param>
    /// <param name="start">The index of the sample to show first.</param>
    /// <param name="open">Starts editing a sample afresh from what is written in it.</param>
    /// <param name="askUnsavedEdit">Asks the person what to do with an unsaved edit before a move.</param>
    public ManualPeakEditorNavigation(IReadOnlyList<TRow> rows, int start, Func<TRow, IManualPeakEdit> open, Func<UnsavedEditChoice> askUnsavedEdit) {
        if (rows.Count == 0) {
            throw new ArgumentException("There is no sample to show.", nameof(rows));
        }
        if (start < 0 || start >= rows.Count) {
            throw new ArgumentOutOfRangeException(nameof(start));
        }
        _open = open;
        _askUnsavedEdit = askUnsavedEdit;
        Samples = rows.Select((row, i) => new ManualPeakEditorSample<TRow>(row, i + 1)).ToList();
        _currentIndex = start;
        _edit = Open(start);
    }

    public IReadOnlyList<ManualPeakEditorSample<TRow>> Samples { get; }

    public int CurrentIndex => _currentIndex;
    private int _currentIndex;

    public ManualPeakEditorSample<TRow> Current => Samples[_currentIndex];

    /// <summary>The edit of the current sample.</summary>
    public IManualPeakEdit Edit => _edit;
    private IManualPeakEdit _edit;

    public bool CanGoBack => _currentIndex > 0;
    public bool CanGoNext => _currentIndex < Samples.Count - 1;
    public bool IsLast => !CanGoNext;
    public bool CanUpdate => _edit.CanWrite;

    /// <summary>True while the current sample has a change that can be written and has not been.</summary>
    public bool HasUnsavedEdit => _edit.IsEdited && _edit.CanWrite;

    /// <summary>True once any sample has been written since the editor opened.</summary>
    public bool AnyWritten {
        get => _anyWritten;
        private set => SetProperty(ref _anyWritten, value);
    }
    private bool _anyWritten;

    public bool Back() => CanGoBack && MoveTo(_currentIndex - 1);

    public bool Next() => CanGoNext && MoveTo(_currentIndex + 1);

    /// <summary>
    /// Shows another sample. With an unsaved edit the person is asked first; false when they chose to
    /// stay, or when <paramref name="index"/> is the current sample.
    /// </summary>
    public bool MoveTo(int index) {
        if (index == _currentIndex || index < 0 || index >= Samples.Count) {
            return false;
        }
        if (HasUnsavedEdit) {
            switch (_askUnsavedEdit()) {
                case UnsavedEditChoice.UpdateAndMove:
                    Update();
                    break;
                case UnsavedEditChoice.DiscardAndMove:
                    break;
                default:
                    return false;
            }
        }
        Show(index);
        return true;
    }

    /// <summary>Writes the current sample's edit and stays on it; false when nothing was written.</summary>
    public bool Update() {
        if (!_edit.Write()) {
            return false;
        }
        AnyWritten = true;
        return true;
    }

    /// <summary>Writes the current sample's edit, if any, without asking, then shows the next sample.</summary>
    public UpdateAndNextResult UpdateAndNext() {
        if (HasUnsavedEdit) {
            Update();
        }
        if (IsLast) {
            return UpdateAndNextResult.StayedOnLast;
        }
        Show(_currentIndex + 1);
        return UpdateAndNextResult.Moved;
    }

    private void Show(int index) {
        _edit.PropertyChanged -= OnEditPropertyChanged;
        Current.HasUnsavedEdit = false;
        _currentIndex = index;
        _edit = Open(index);
        OnPropertyChanged(nameof(CurrentIndex));
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Edit));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(IsLast));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(HasUnsavedEdit));
    }

    private IManualPeakEdit Open(int index) {
        var edit = _open(Samples[index].Row);
        edit.PropertyChanged += OnEditPropertyChanged;
        Samples[index].HasUnsavedEdit = edit.IsEdited && edit.CanWrite;
        return edit;
    }

    private void OnEditPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName is nameof(IManualPeakEdit.IsEdited) or nameof(IManualPeakEdit.CanWrite) or null or "") {
            Current.HasUnsavedEdit = HasUnsavedEdit;
            OnPropertyChanged(nameof(HasUnsavedEdit));
        }
    }
}
