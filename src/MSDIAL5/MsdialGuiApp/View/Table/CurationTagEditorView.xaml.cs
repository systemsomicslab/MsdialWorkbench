using CompMs.App.Msdial.ViewModel.Table;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace CompMs.App.Msdial.View.Table;

public partial class CurationTagEditorView : UserControl {
    public CurationTagEditorView() {
        InitializeComponent();
    }

    private void CreateTag(object sender, RoutedEventArgs e) {
        if (DataContext is not PeakSpotTableViewModelBase table) {
            return;
        }
        try {
            table.CurationTags.Create(TagName.Text, TagGlyph.Text);
        }
        catch (ArgumentException error) {
            ErrorText.Text = error.Message;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        TagName.Clear();
        TagGlyph.Clear();
        ErrorText.Visibility = Visibility.Collapsed;
        TagName.Focus();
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
