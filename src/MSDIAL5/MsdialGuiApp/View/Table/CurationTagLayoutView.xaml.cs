using CompMs.App.Msdial.Model.Table;
using CompMs.App.Msdial.ViewModel.Table;
using CompMs.MsdialCore.DataObj;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Table;

public partial class CurationTagLayoutView : UserControl {
    private CurationTagLayout? _layout;
    private bool _updatingPin;

    public CurationTagLayoutView() {
        InitializeComponent();
        DataContextChanged += OnTableChanged;
    }

    private void OnTableChanged(object sender, DependencyPropertyChangedEventArgs e) {
        if (_layout is not null) {
            WeakEventManager<CurationTagLayout, EventArgs>.RemoveHandler(_layout, nameof(CurationTagLayout.Changed), OnLayoutChanged);
        }
        _layout = (e.NewValue as PeakSpotTableViewModelBase)?.CurationTagLayout;
        LayoutTags.ItemsSource = _layout?.OrderedDefinitions;
        if (_layout is not null) {
            WeakEventManager<CurationTagLayout, EventArgs>.AddHandler(_layout, nameof(CurationTagLayout.Changed), OnLayoutChanged);
        }
        UpdateControls();
    }

    private void OnOpened(object? sender, EventArgs e) {
        if (LayoutTags.SelectedIndex < 0 && LayoutTags.Items.Count > 0) {
            LayoutTags.SelectedIndex = 0;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => {
            if (LayoutPopup.IsOpen) {
                LayoutTags.Focus();
            }
        }));
    }

    private void OnKeyDown(object sender, KeyEventArgs e) {
        if (e.Key == Key.Escape) {
            LayoutPopup.SetCurrentValue(Popup.IsOpenProperty, false);
            LayoutButton.Focus();
            e.Handled = true;
        }
    }

    private void OnLayoutChanged(object? sender, EventArgs e) => UpdateControls();
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateControls();

    private void UpdateControls() {
        var definition = LayoutTags.SelectedItem as PeakSpotTagDefinition;
        int id = definition?.Id ?? 0;

        _updatingPin = true;
        try {
            PinTag.IsChecked = _layout?.IsPinned(id) == true;
            PinTag.IsEnabled = _layout?.CanPin(id) == true;
        }
        finally {
            _updatingPin = false;
        }

        MoveTagUp.IsEnabled = _layout?.CanMove(id, -1) == true;
        MoveTagDown.IsEnabled = _layout?.CanMove(id, 1) == true;
    }

    private void OnPinChanged(object sender, RoutedEventArgs e) {
        if (!_updatingPin && LayoutTags.SelectedItem is PeakSpotTagDefinition definition) {
            _layout?.SetPinned(definition.Id, PinTag.IsChecked == true);
        }
    }

    private void OnMoveUp(object sender, RoutedEventArgs e) => Move(-1);
    private void OnMoveDown(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int offset) {
        if (LayoutTags.SelectedItem is PeakSpotTagDefinition definition) {
            _layout?.Move(definition.Id, offset);
            LayoutTags.ScrollIntoView(definition);

            // Repeated keyboard moves should continue to work at either end of the list.
            if (offset < 0 ? !MoveTagUp.IsEnabled : !MoveTagDown.IsEnabled) {
                LayoutTags.Focus();
            }
        }
    }
}
