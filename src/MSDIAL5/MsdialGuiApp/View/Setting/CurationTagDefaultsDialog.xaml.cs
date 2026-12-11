using CompMs.App.Msdial.ViewModel.Setting;
using System.Windows;
using System.Windows.Controls;

namespace CompMs.App.Msdial.View.Setting;

public partial class CurationTagDefaultsDialog : Window {
    public CurationTagDefaultsDialog() {
        InitializeComponent();
    }

    private void AddTag_Click(object sender, RoutedEventArgs e) {
        if (DataContext is CurationTagDefaultsViewModel model && CommitEdits()) {
            var row = model.AddTag();
            var nameColumn = TagsGrid.Columns[0];
            TagsGrid.ScrollIntoView(row, nameColumn);
            TagsGrid.UpdateLayout();
            TagsGrid.Focus();
            TagsGrid.CurrentCell = new DataGridCellInfo(row, nameColumn);
            TagsGrid.SelectedCells.Clear();
            TagsGrid.SelectedCells.Add(TagsGrid.CurrentCell);
            TagsGrid.BeginEdit();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) {
        if (DataContext is CurationTagDefaultsViewModel model && CommitEdits() && model.Save()) {
            DialogResult = true;
        }
    }

    private bool CommitEdits() =>
        TagsGrid.CommitEdit(DataGridEditingUnit.Cell, true) && TagsGrid.CommitEdit(DataGridEditingUnit.Row, true);
}
