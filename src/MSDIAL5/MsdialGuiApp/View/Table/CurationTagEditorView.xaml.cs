using CompMs.App.Msdial.ViewModel.Table;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace CompMs.App.Msdial.View.Table;

public partial class CurationTagEditorView : UserControl {
    public CurationTagEditorView() {
        InitializeComponent();
    }

    private void OnKeyDown(object sender, KeyEventArgs e) {
        if (e.Key == Key.Escape && TagPopup.IsOpen) {
            TagPopup.SetCurrentValue(Popup.IsOpenProperty, false);
            TagButton.Focus();
            e.Handled = true;
        }
    }

    private void SaveTag(object sender, RoutedEventArgs e) {
        if (DataContext is PeakSpotTableViewModelBase table &&
            table.CurationTagEditor.Save() && table.CurationTagEditor.SelectedOption.Id is null) {
            TagName.Focus();
        }
    }
}

public sealed class CurationTagSelectedConverter : IMultiValueConverter {
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) {
        return values[0] is PeakSpotTag tag && values[1] is IReadOnlyList<PeakSpotTag> selected && selected.Contains(tag);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) {
        throw new NotSupportedException();
    }
}
