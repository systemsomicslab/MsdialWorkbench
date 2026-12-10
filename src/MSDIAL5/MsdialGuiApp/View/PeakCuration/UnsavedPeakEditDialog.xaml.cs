using CompMs.App.Msdial.ViewModel.PeakCuration;
using System.Windows;

namespace CompMs.App.Msdial.View.PeakCuration;

/// <summary>Asks what to do with an unsaved peak edit before the Manual peak editor moves to another sample.</summary>
public partial class UnsavedPeakEditDialog : Window
{
    public UnsavedPeakEditDialog() {
        InitializeComponent();
        Loaded += (_, _) => Button_UpdateAndMove.Focus();
    }

    /// <summary>The choice; Stay when the dialog was closed any other way (Esc included).</summary>
    internal UnsavedEditChoice Choice { get; private set; } = UnsavedEditChoice.Stay;

    internal static UnsavedEditChoice Ask(Window owner) {
        var dialog = new UnsavedPeakEditDialog { Owner = owner };
        dialog.ShowDialog();
        return dialog.Choice;
    }

    private void Button_UpdateAndMove_Click(object sender, RoutedEventArgs e) {
        Choice = UnsavedEditChoice.UpdateAndMove;
        DialogResult = true;
    }

    private void Button_DiscardAndMove_Click(object sender, RoutedEventArgs e) {
        Choice = UnsavedEditChoice.DiscardAndMove;
        DialogResult = true;
    }
}
