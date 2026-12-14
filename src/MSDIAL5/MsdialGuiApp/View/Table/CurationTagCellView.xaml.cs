using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Table;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Table;

public partial class CurationTagCellView : UserControl {
    public static readonly DependencyProperty LayoutProperty = DependencyProperty.Register(
        nameof(Layout), typeof(CurationTagLayout), typeof(CurationTagCellView),
        new PropertyMetadata(null, OnLayoutChanged));

    private IInputElement? _popupReturnFocus;

    public CurationTagCellView() {
        InitializeComponent();
        DataContextChanged += OnRowChanged;
        Unloaded += (_, _) => MoreTagsPopup.SetCurrentValue(Popup.IsOpenProperty, false);
    }

    public CurationTagLayout? Layout {
        get => (CurationTagLayout?)GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    private static void OnLayoutChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) {
        var view = (CurationTagCellView)sender;
        if (e.OldValue is CurationTagLayout previous) {
            WeakEventManager<CurationTagLayout, EventArgs>.RemoveHandler(previous, nameof(CurationTagLayout.Changed), view.OnTagsChanged);
        }
        if (e.NewValue is CurationTagLayout layout) {
            WeakEventManager<CurationTagLayout, EventArgs>.AddHandler(layout, nameof(CurationTagLayout.Changed), view.OnTagsChanged);
        }
        view.Refresh();
    }

    private void OnRowChanged(object sender, DependencyPropertyChangedEventArgs e) {
        MoreTagsPopup.SetCurrentValue(Popup.IsOpenProperty, false);
        CompactTags.Items.Clear();
        if (e.OldValue is INotifyPropertyChanged previous) {
            PropertyChangedEventManager.RemoveHandler(previous, OnSelectedTagsChanged, nameof(IPeakSpotTagEditable.SelectedTags));
        }
        if (e.NewValue is INotifyPropertyChanged row) {
            PropertyChangedEventManager.AddHandler(row, OnSelectedTagsChanged, nameof(IPeakSpotTagEditable.SelectedTags));
        }
        Refresh();
    }

    private void OnTagsChanged(object? sender, EventArgs e) => Refresh();
    private void OnSelectedTagsChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh() {
        if (DataContext is not IPeakSpotTagEditable row || Layout is null) {
            CompactTags?.Items.Clear();
            return;
        }

        var tags = Layout.GetRow(row);
        var popupName = tags.HiddenAppliedCount > 0 ? $"Open tags ({tags.HiddenAppliedCount} more applied)" : "Open tags";
        MoreTagsButton.Content = tags.HiddenAppliedCount > 0 ? $"+{tags.HiddenAppliedCount}" : "…";
        AutomationProperties.SetName(MoreTagsButton, popupName);
        MoreTagsButton.ToolTip = popupName;

        bool hadCompactFocus = CompactTags.IsKeyboardFocusWithin;
        UpdateTagItems(CompactTags.Items, tags.VisibleTags, row);
        if (hadCompactFocus && !CompactTags.IsKeyboardFocusWithin) {
            MoreTagsButton.Focus();
        }
        if (MoreTagsPopup.IsOpen) {
            UpdateTagItems(PopupTags.Items, tags.PopupTags, row);
        }
    }

    private static void UpdateTagItems(ItemCollection items, IReadOnlyList<PeakSpotTagDefinition> definitions, IPeakSpotTagEditable row) {
        for (int i = 0; i < definitions.Count; i++) {
            var definition = definitions[i];
            if (i < items.Count && items[i] is TagChoice existing && existing.Matches(definition, row)) {
                existing.Refresh();
            }
            else {
                var choice = new TagChoice(definition, row);
                if (i < items.Count) {
                    items[i] = choice;
                }
                else {
                    items.Add(choice);
                }
            }
        }
        while (items.Count > definitions.Count) {
            items.RemoveAt(items.Count - 1);
        }
    }

    private void OnTagMouseDown(object sender, MouseButtonEventArgs e) {
        if (e.ChangedButton == MouseButton.Left && sender is ToggleButton button) {
            // A DataGridCell selects its row on the bubbling press, even if a normal button handled it.
            e.Handled = true;
            button.CaptureMouse();
        }
    }

    private void OnTagMouseUp(object sender, MouseButtonEventArgs e) {
        if (e.ChangedButton == MouseButton.Left && sender is ToggleButton { IsMouseCaptured: true } button) {
            e.Handled = true;
            bool click = button.IsEnabled && new Rect(button.RenderSize).Contains(e.GetPosition(button));
            button.ReleaseMouseCapture();
            if (click) {
                button.SetCurrentValue(ToggleButton.IsCheckedProperty, button.IsChecked != true);
            }
        }
    }

    private void OnPopupOpened(object? sender, EventArgs e) {
        _popupReturnFocus = Keyboard.FocusedElement;
        Refresh();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => {
            if (MoreTagsPopup.IsOpen && MoreTagsPopup.Child is FrameworkElement popup) {
                popup.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        }));
    }

    private void OnPopupClosed(object? sender, EventArgs e) {
        _popupReturnFocus = null;
        PopupTags.Items.Clear();
    }

    private void OnPopupKeyDown(object sender, KeyEventArgs e) {
        if (e.Key == Key.Escape) {
            var returnFocus = _popupReturnFocus;
            MoreTagsPopup.SetCurrentValue(Popup.IsOpenProperty, false);
            if (returnFocus is not null) {
                Keyboard.Focus(returnFocus);
            }
            e.Handled = true;
        }
    }

    private sealed class TagChoice : BindableBase {
        private bool _isApplied;

        public TagChoice(PeakSpotTagDefinition definition, IPeakSpotTagEditable row) {
            Definition = definition;
            Row = row;
            Refresh();
        }

        public PeakSpotTagDefinition Definition { get; }
        public IPeakSpotTagEditable Row { get; }
        public string AutomationId => $"PeakSpotTag{Definition.Id}";
        public string PopupAutomationId => $"Popup{AutomationId}";
        public string AutomaticName => $"{Definition.Label} (automatic, {(IsApplied ? "applied" : "not applied")})";
        public string Palette => Definition.Id == PeakSpotTag.CONFIRMED.Id ? "Positive" : Definition.CanonicalName is null ? "Neutral" : "Negative";

        public string ManualToolTip {
            get {
                if (Definition.CanonicalName is null) {
                    return Definition.Label;
                }
                var label = $"{Definition.Label} (Ctrl+{Definition.Id})";
                var details = Definition.Tag.Equals(PeakSpotTag.CONFIRMED) ? Row.ConfirmedDetail : null;
                return details is null ? label : label + Environment.NewLine + details;
            }
        }

        public bool IsApplied {
            get => _isApplied;
            set {
                if (!Definition.IsAutomatic && value != Row.SelectedTags.Contains(Definition.Tag)) {
                    Row.SwitchPeakSpotTag(Definition.Tag);
                }
                Refresh();
            }
        }

        public bool Matches(PeakSpotTagDefinition definition, IPeakSpotTagEditable row) =>
            ReferenceEquals(Definition, definition) && ReferenceEquals(Row, row);

        public void Refresh() {
            if (SetProperty(ref _isApplied, Row.SelectedTags.Contains(Definition.Tag), nameof(IsApplied)) && Definition.IsAutomatic) {
                OnPropertyChanged(nameof(AutomaticName));
            }
            if (Definition.Tag.Equals(PeakSpotTag.CONFIRMED)) {
                OnPropertyChanged(nameof(ManualToolTip));
            }
        }
    }
}
